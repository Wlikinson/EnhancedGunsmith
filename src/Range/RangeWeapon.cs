using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using Diz.Jobs;
using EFT;
using EFT.InventoryLogic;
using Il2CppSystem.Threading;
using Il2CppSystem.Threading.Tasks;
using Items = EFT.InventoryLogic.ItemExtensions;

namespace EnhancedGunsmith;

// Only ever passed an unowned, second-generation copy of the editor snapshot.
internal static class RangeWeapon
{
    private static string NewId() => new MongoID(false).ConvertToString();

    internal static string Prepare(Weapon weapon, InventoryController range, out int rounds)
    {
        rounds = 0;
        if (weapon == null || weapon.CurrentAddress != null)
            return Language.Pick("试用副本无效，请重新暂存预设", "Invalid trial copy. Store the preset again.");
        if (weapon.IsOneOff || weapon.IsStationaryWeapon || weapon.IsGrenadeLauncher || weapon.IsFlareGun
            || weapon.Template.weapClass is "grenadeLauncher" or "specialWeapon")
            return Language.Pick("靶场试用暂不支持发射器、信号器材或固定武器", "Range trials do not support launchers, flare guns or mounted weapons.");
        if (((IEnumerable<Slot>)weapon.MissingVitalParts).Any())
            return Language.Pick("预设缺少必要部件，请在编辑器补齐后重新暂存", "Missing essential parts. Complete the build and store it again.");
        if (weapon.Repairable?.Durability <= 0f || weapon.MalfState.State != Weapon.EMalfunctionState.None)
            return Language.Pick("无法试用损坏或故障中的预设", "Cannot test a broken or malfunctioning weapon.");

        var magazine = weapon.GetCurrentMagazine();
        if (magazine == null && weapon.ReloadMode != Weapon.EReloadMode.OnlyBarrel)
            return Language.Pick("请先在预设中装上兼容的弹匣，再重新暂存", "Fit a compatible magazine and store the preset again.");
        var ammo = weapon.Template.DefAmmoTemplate;
        if (ammo == null || ammo.StackMaxSize < 1 || weapon.Chambers == null || weapon.ShellsInChamberCount != 0
            || !Fill(weapon, magazine, ammo, out rounds))
            return Language.Pick("试用弹药不兼容，请检查预设中的弹匣与弹药", "Incompatible trial ammo. Check the magazine and ammunition.");

        // FirearmController dereferences Item.Parent. Supply a private equipment root, NOT a
        // slot from either of the player's inventories. Link upwards only after all edits.
        var template = range.Inventory.Equipment.Template.TryCast<InventoryEquipmentTemplate>();
        if (template == null) return Language.Pick("无法创建靶场临时装备栏", "Could not create a temporary equipment slot at the range.");
        var root = new InventoryEquipment(NewId(), template);
        var slot = root.GetSlot(EquipmentSlot.FirstPrimaryWeapon);
        if (!slot.CheckCompatibility(weapon)) slot = root.GetSlot(EquipmentSlot.Holster);
        if (slot.AddInternal(weapon, false, false, false).Failed || slot.ContainedItem?.Pointer != weapon.Pointer)
            return Language.Pick("该预设不符合游戏的持枪条件", "The game cannot equip this build.");
        root.CurrentAddress = range.CreateItemAddress();
        if (weapon.Owner?.Pointer != range.Pointer || weapon.CheckAction(null).Failed)
            return Language.Pick("靶场未接受临时试用枪", "The range did not accept the trial weapon.");
        return null;
    }

    private static bool Fill(Weapon weapon, Magazine mag, AmmoTemplate ammo, out int rounds)
    {
        rounds = 0;
        var chambers = weapon.Chambers;
        foreach (var slot in chambers)
        {
            if (!FillSingle(slot, ammo)) return false;
            rounds++;
        }
        if (mag == null) return rounds > 0;

        var cylinder = mag.TryCast<CylinderMagazine>();
        if (cylinder != null)
        {
            var slots = cylinder.Camoras;
            if (slots == null || slots.Length == 0) return false;
            foreach (var slot in slots)
            {
                if (!FillSingle(slot, ammo)) return false;
                rounds++;
            }
            return true;
        }

        var stack = mag.Cartridges;
        if (stack == null || stack.MaxCount is < 1 or > 500 || stack.Count < 0 || stack.Count > stack.MaxCount)
            return false;
        // Keep any valid rounds the editor included. A magazine may accept multiple calibres.
        IEnumerable<Item> existing = stack.Items;
        foreach (var item in existing)
        {
            var round = item.TryCast<Ammo>();
            if (round == null || round.IsUsed || !stack.CheckCompatibility(round)
                || (chambers.Length != 0 && !chambers[0].CheckCompatibility(round))) return false;
        }
        for (int remaining = stack.MaxCount - stack.Count; remaining > 0;)
        {
            int count = Math.Min(remaining, ammo.StackMaxSize);
            var part = new Ammo(NewId(), ammo) { StackObjectsCount = count };
            if ((chambers.Length != 0 && !chambers[0].CheckCompatibility(part)) || stack.Add(part, false).Failed)
                return false;
            remaining -= count;
        }
        rounds += stack.Count;
        return stack.Count == stack.MaxCount;
    }

    private static bool FillSingle(Slot slot, AmmoTemplate template)
    {
        if (slot.ContainedItem == null)
        {
            var part = new Ammo(NewId(), template) { StackObjectsCount = 1 };
            if (slot.AddInternal(part, false, false, false).Failed) return false;
        }
        var round = slot.ContainedItem?.TryCast<Ammo>();
        return round != null && !round.IsUsed && round.StackObjectsCount == 1 && slot.CheckCompatibility(round);
    }

    internal static Task Load(Weapon weapon, CancellationToken token, out IntPtr pool)
    {
        var factory = Singleton<ObjectsFactory>.Instance;
        var pools = factory?.GetPools(ObjectsFactory.PoolsCategory.Raid);
        if (pools == null || string.IsNullOrEmpty(weapon.Prefab?.path))
            throw new InvalidOperationException("No local range pool or weapon prefab");
        pool = pools.Pointer;
        var resources = new Il2CppSystem.Collections.Generic.List<ResourceKey>();
        IEnumerable<Item> tree = Items.GetAllItems(weapon);
        foreach (var item in tree)
        {
            IEnumerable<ResourceKey> keys = item.Template.AllResources;
            foreach (var key in keys)
                if (!string.IsNullOrEmpty(key?.path)) resources.Add(key);
        }
        // Same category and assembly type as HideoutPlayer.UpdateHideoutBundles. The factory
        // deduplicates by ResourceKey, not just bundle path (a bundle can hold several assets).
        return factory.LoadBundlesAndCreatePools(ObjectsFactory.PoolsCategory.Raid, ObjectsFactory.AssemblyType.Local,
            resources.Cast<Il2CppSystem.Collections.Generic.ICollection<ResourceKey>>(), JobYieldPriority.General, null, token);
    }

    internal static bool Ready(Weapon weapon, IntPtr pool)
    {
        var pools = Singleton<ObjectsFactory>.Instance?.GetPools(ObjectsFactory.PoolsCategory.Raid);
        if (pools == null || pools.Pointer != pool || !pools.PoolsDictionary.TryGetValue(weapon.Prefab, out var data))
            return false;
        var task = data.Source?.Task;
        return task != null && task.IsCompleted && !task.IsCanceled && !task.IsFaulted && task.Result != null;
    }
}
