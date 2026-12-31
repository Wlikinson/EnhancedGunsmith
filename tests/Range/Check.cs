using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EnhancedGunsmith;
using UnityEngine;
using UObject = UnityEngine.Object;

// Compile the production classes with Client.cs, never with UnityEngine or the game loaded.
static class RangeCheck
{
    static HideoutPlayerOwner owner;
    static HideoutPlayer player;
    static ObjectsFactory factory;
    static int checks;

    static void Require(bool ok, string label)
    {
        if (!ok) throw new InvalidDataException(label);
        checks++;
    }

    static void Setup()
    {
        Preset.Clear();
        Preset.Saved = new Weapon();
        UObject.Scene = owner = new();
        player = owner.HideoutPlayer;
        Singleton<ObjectsFactory>.Instance = factory = new();
        Application.isFocused = true;
        Time.timeScale = 1;
        GamePlayerOwner.IgnoreInput = false;
    }

    static void Handoff()
    {
        Setup();
        var real = player.OriginalInventory.Equipment;
        var range = player.ShootingRangeInventory.Equipment;
        var carried = new Weapon();
        var primary = range.GetSlot(EquipmentSlot.FirstPrimaryWeapon);
        primary.ContainedItem = carried;
        var native = new Player.FirearmController { Item = carried };
        player.HandsController = native;
        RangeTrial.Tick(true, true);
        RangeTrial.Tick(true, true);
        Require(factory.Attempts == 1 && player.Draws == 0 && player.HandsController == native, "double request or early draw");
        var trial = Preset.Copy;
        Require(trial.Owner == player.ShootingRangeInventory && ((Slot)trial.CurrentAddress).Root != range
            && ((Slot)trial.CurrentAddress).Root != real && primary.ContainedItem == carried, "private parent");
        factory.Complete();
        RangeTrial.Tick(false, true);
        RangeTrial.Tick(true, true);
        Require(player.Pending == trial && player.Draws == 1 && player.Stows == 0, "one native draw");
        player.FinishDraw();
        RangeTrial.Tick(false, true);
        trial.Mag.Cartridges.Items.Clear(); // Simulate use of the trial, then an ordinary weapon slot selection.
        player.HandsController = native;
        RangeTrial.Tick(false, true);
        Require(player.HandsController.Item == carried && player.Stows == 0, "slot selection must win");
        RangeTrial.Tick(true, true);
        factory.Complete();
        RangeTrial.Tick(false, true);
        Require(player.Draws == 2 && player.Pending != trial && player.Pending.Mag.Cartridges.Count == 30, "fresh second draw");
        player.FinishDraw();
        RangeTrial.Tick(false, true);
        RangeTrial.Tick(true, false);
        Require(player.Stows == 0, "F12 capture");
        RangeTrial.Tick(true, true);
        RangeTrial.Tick(false, true);
        Require(player.Stows == 1 && player.HandsController is Player.EmptyHandsController && Preset.Stored, "stow to empty");
        RangeTrial.Tick(true, true);
        factory.Complete();
        RangeTrial.Tick(false, true);
        player.FinishDraw();
        RangeTrial.Tick(false, true);
        owner.InShootingRange = false;
        RangeTrial.Tick(true, true);
        Require(player.Draws == 3 && player.Stows == 1 && Preset.Stored, "leave to native cleanup");
        Require(real == player.OriginalInventory.Equipment && range == player.InventoryController.Equipment
            && real.GetSlot(EquipmentSlot.FirstPrimaryWeapon).ContainedItem == null && primary.ContainedItem == carried
            && carried.CurrentAddress == null && carried.Mag.Cartridges.Count == 0, "inventory untouched");
    }

    static void Cancellation()
    {
        Action[] guards = {
            () => owner.IsGuest = true, () => owner.InShootingRange = false, () => owner.FirstPersonMode = false,
            () => owner.isActiveAndEnabled = false, () => player.IsYourPlayer = false, () => player.IsAI = true,
            () => player.IsInPatrol = true, () => player.IsInventoryOpened = true, () => player.IsSprintEnabled = true,
            () => player.ProfileId = "other", () => player.IsUpdateHideoutPlayerInventoryInProgress = true,
            () => player.InventoryController = player.OriginalInventory, () => player.ShootingRangeInventory = new(),
            () => player.OriginalInventory.Equipment = player.ShootingRangeInventory.Equipment,
            () => player.OriginalInventory = player.ShootingRangeInventory, () => player.LeftHandController.InAction = true,
            () => player.MovementContext.BlockFirearms = true, () => player.MovementContext.IsInMountedState = true,
            () => player.MovementContext.IsStationaryWeaponInHands = true, () => player.StateIsSuitableForHandInput = false,
            () => player.IsInBufferZone = true, () => player.InventoryController.IsChangingWeapon = true,
            () => player.ScheduledProcess = new(), () => player.ProcessStatus = Player.EProcessStatus.Scheduled,
            () => player.HandsController.Busy = true, () => player.HandsController.Destroyed = true,
            () => player.HandsController = new Player.FirearmController { IsTriggerPressed = true },
            () => player.HandsController = new Player.FirearmController { Reload = true },
            () => Preset.Clear(), () => Application.isFocused = false, () => Time.timeScale = 0,
            () => GamePlayerOwner.IgnoreInput = true
        };
        foreach (var change in guards)
        {
            Setup();
            change();
            RangeTrial.Tick(true, true);
            Require(factory.Attempts == 0 && player.Draws == 0, "initial guard " + change.Method.Name);
        }
        foreach (var change in guards.Concat(new Action[] {
            () => player.HandsController = new Player.KnifeController(), () => owner.HideoutPlayer = new(),
            () => Time.unscaledTime += 31f, () => RangeTrial.Tick(false, false) }))
        {
            Setup();
            RangeTrial.Tick(true, true);
            change();
            RangeTrial.Tick(false, true);
            Require(factory.Token.Cancelled, "cancel pending " + change.Method.Name);
            factory.Complete();
            RangeTrial.Tick(false, true);
            Require(player.Draws == 0 && player.Stows == 0, "late result " + change.Method.Name);
        }
        foreach (var change in new Action[] {
            () => factory.Load.IsFaulted = true, () => factory.Load.IsCanceled = true, () => factory.Resources = new(),
            () => factory.Resources.PoolsDictionary.Clear(), () => factory.Resources.PoolsDictionary[Preset.Copy.Prefab].Task.IsCompleted = false,
            () => Preset.Copy.Blocked = true, () => Preset.Copy.CurrentAddress = null,
            () => player.Changing = () => player.ScheduledProcess = new(), () => player.Changing = Preset.Clear })
        {
            Setup();
            RangeTrial.Tick(true, true);
            factory.Complete();
            change();
            RangeTrial.Tick(false, true);
            RangeTrial.Tick(false, true);
            Require(player.Draws == 0, "invalid handoff " + change.Method.Name);
        }
        Setup();
        player.HandsController = new Player.KnifeController();
        player.IsInBufferZone = player.CanManipulateWithHandsInBufferZone = true;
        RangeTrial.Tick(true, true);
        factory.Complete();
        RangeTrial.Tick(false, true);
        Require(player.Draws == 1, "permitted handoff from a knife");
        Time.unscaledTime += 13;
        RangeTrial.Tick(false, true);
        Require(player.Draws == 1 && player.Stows == 0 && player.Pending != null, "do not interrupt native animation on timeout");
    }

    static void InvalidPresets()
    {
        Setup();
        foreach (var invalid in new Action<Weapon>[] {
            w => w.CurrentAddress = new(), w => w.MissingVitalParts = new[] { new Slot() }, w => w.IsStationaryWeapon = true,
            w => w.IsFlareGun = true, w => w.IsGrenadeLauncher = true, w => w.Template.weapClass = "specialWeapon",
            w => w.IsOneOff = true, w => w.Repairable.Durability = 0, w => w.MalfState.State = Weapon.EMalfunctionState.Jam,
            w => w.Mag = null, w => w.Chambers = null, w => w.Template.DefAmmoTemplate = null, w => w.Template.DefAmmoTemplate.StackMaxSize = 0,
            w => w.ShellsInChamberCount = 1, w => w.Mag.Cartridges.MaxCount = 999, w => w.Chambers[0].Accept = false,
            w => w.Mag.Cartridges.Accept = false, w => w.Mag = new CylinderMagazine { Camoras = Array.Empty<Slot>() },
            w => w.Chambers[0].ContainedItem = new Ammo("used", new()) { IsUsed = true },
            w => w.Mag.Cartridges.Items.Add(new Ammo("used", new()) { IsUsed = true }), w => w.Blocked = true })
        {
            var w = new Weapon();
            invalid(w);
            Require(RangeWeapon.Prepare(w, player.InventoryController, out _) != null, "invalid preset " + invalid.Method.Name);
        }
        var gun = new Weapon();
        var first = new Ammo("existing", new());
        gun.Mag.Cartridges.Items.Add(first);
        gun.Mag.Cartridges.MaxCount = 100;
        gun.Template.DefAmmoTemplate.StackMaxSize = 40;
        Require(RangeWeapon.Prepare(gun, player.InventoryController, out int count) == null && count == 101
            && gun.Mag.Cartridges.Items.First() == first && gun.Mag.Cartridges.Items.Select(i => i.StackObjectsCount)
                .SequenceEqual(new[] { 1, 40, 40, 19 }), "preserve loaded rounds and split stacks");
    }

    // Use the game's real slot filters and capacities as inputs, not arbitrary per-gun tables.
    static void StockPresets(string database)
    {
        using var items = JsonDocument.Parse(File.ReadAllText(Path.Combine(database, "templates", "items.json")));
        using var globals = JsonDocument.Parse(File.ReadAllText(Path.Combine(database, "globals.json")));
        JsonElement Props(string id) => items.RootElement.GetProperty(id).GetProperty("_props");
        string Get(JsonElement j, string key) => j.TryGetProperty(key, out var value) ? value.GetString() : null;
        int stacks = 0, cylinders = 0, barrels = 0, missing = 0;
        foreach (var entry in globals.RootElement.GetProperty("ItemPresets").EnumerateObject())
        {
            if (string.IsNullOrEmpty(Get(entry.Value, "_encyclopedia"))) continue;
            var list = entry.Value.GetProperty("_items");
            var id = Get(list[0], "_tpl");
            var props = Props(id);
            var kind = Get(props, "weapClass");
            if (kind is null or "grenadeLauncher" or "specialWeapon" || props.GetProperty("IsStationaryWeapon").GetBoolean()) continue;
            string ammo = Get(props, "defAmmo");
            bool Accepts(JsonElement slot) => slot.GetProperty("_props").GetProperty("filters")[0].GetProperty("Filter")
                .EnumerateArray().Any(f => f.GetString() == ammo);
            Slot[] Slots(JsonElement slots) => slots.EnumerateArray().Select(s => new Slot { Accept = Accepts(s) }).ToArray();
            var w = new Weapon { Mag = null, Chambers = Slots(props.GetProperty("Chambers")) };
            w.Template.weapClass = kind;
            w.Template.DefAmmoTemplate.StackMaxSize = Props(ammo).GetProperty("StackMaxSize").GetInt32();
            var mag = list.EnumerateArray().FirstOrDefault(i => Get(i, "slotId") == "mod_magazine" && Get(i, "parentId") == Get(list[0], "_id"));
            int expected = w.Chambers.Length;
            if (mag.ValueKind != JsonValueKind.Undefined)
            {
                var mp = Props(Get(mag, "_tpl"));
                var stack = mp.GetProperty("Cartridges")[0];
                var slots = mp.GetProperty("Slots");
                int capacity = stack.GetProperty("_max_count").GetInt32();
                expected += capacity;
                if (slots.GetArrayLength() != 0 && Get(slots[0], "_name").StartsWith("camora_"))
                {
                    w.Mag = new CylinderMagazine { Camoras = Slots(slots) };
                    cylinders++;
                }
                else
                {
                    w.Mag = new Magazine { Cartridges = new StackSlot { MaxCount = capacity, Accept = Accepts(stack) } };
                    stacks++;
                }
            }
            else if (Get(props, "ReloadMode") == "OnlyBarrel")
            {
                w.ReloadMode = Weapon.EReloadMode.OnlyBarrel;
                barrels++;
            }
            else
            {
                Require(RangeWeapon.Prepare(w, player.InventoryController, out _) != null, "missing magazine " + id);
                missing++;
                continue;
            }
            var result = RangeWeapon.Prepare(w, player.InventoryController, out int rounds);
            Require(result == null && rounds == expected && rounds > 0, $"{id}: {result} {rounds}/{expected}");
        }
        Require(stacks > 100 && cylinders > 0 && barrels > 0, "preset coverage");
        Console.WriteLine($"PASS: SPT feed fixtures: {stacks} stack, {cylinders} cylinder, {barrels} barrel, {missing} missing magazine rejected");
    }

    static void Main(string[] args)
    {
        Handoff();
        EntryCheck.Run(owner);
        Cancellation();
        InvalidPresets();
        Console.WriteLine($"PASS: {checks} simulated range assertions: handoff, reload from snapshot, isolation, cancellation and invalid input");
        StockPresets(args[0]);
    }
}
