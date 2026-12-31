// Stand-ins for a separate console test. Neither this file nor the tests go into the plugin.
// No Unity boot: let the tests explicitly complete a pool load and a native hand transition.
using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using Il2CppSystem.Threading;
using Il2CppSystem.Threading.Tasks;
using UObject = UnityEngine.Object;

namespace UnityEngine
{
    class Object
    {
        private static int next;
        public readonly IntPtr Pointer = ++next;
        public static Object Scene;
        public static T FindFirstObjectByType<T>() where T : Object => Scene as T;
        public static implicit operator bool(Object value) => value != null;
        public T TryCast<T>() where T : class => this as T;
    }
    static class Application { public static bool isFocused = true; }
    static class Time { public static float unscaledTime, timeScale = 1; }
}
namespace Comfort.Common
{
    static class Singleton<T> { public static T Instance; }
    delegate void Callback<T>(T result);
}
namespace Diz.Jobs { enum JobYieldPriority { General } }
namespace Il2CppSystem.Threading
{
    class CancellationToken { public bool Cancelled; }
    class CancellationTokenSource
    {
        public CancellationToken Token = new();
        public void Cancel() => Token.Cancelled = true;
        public void Dispose() { }
    }
}
namespace Il2CppSystem.Threading.Tasks
{
    class Task
    {
        public bool IsCompleted, IsCanceled, IsFaulted;
        public string Exception => "pool fault";
        public object Result = new();
    }
}
namespace Il2CppSystem.Collections.Generic
{
    interface ICollection<T> : System.Collections.Generic.ICollection<T> { }
    class List<T> : System.Collections.Generic.List<T>, ICollection<T> { public U Cast<U>() => (U)(object)this; }
}
namespace EFT
{
    class MongoID { public MongoID(bool newProcess) { } public string ConvertToString() => Guid.NewGuid().ToString("N"); }
    record ResourceKey(string path);
    class ObjectsFactory
    {
        public enum PoolsCategory { Raid }
        public enum AssemblyType { Local }
        public class Pool : UObject { public Dictionary<ResourceKey, Entry> PoolsDictionary = new(); }
        public class Entry { public Entry Source => this; public Task Task = new(); }
        public Pool Resources = new();
        public CancellationToken Token;
        public Task Load;
        public int Attempts;
        public Pool GetPools(PoolsCategory category) => Resources;
        public Task LoadBundlesAndCreatePools(PoolsCategory category, AssemblyType assembly,
            Il2CppSystem.Collections.Generic.ICollection<ResourceKey> keys, Diz.Jobs.JobYieldPriority priority,
            object progress, CancellationToken token)
        {
            if (keys.Count == 0 || keys.Any(k => string.IsNullOrEmpty(k.path))) throw new Exception("resources");
            Attempts++;
            Token = token;
            foreach (var key in keys) Resources.PoolsDictionary[key] = new Entry();
            return Load = new Task();
        }
        public void Complete()
        {
            Load.IsCompleted = true;
            foreach (var resource in Resources.PoolsDictionary.Values) resource.Task.IsCompleted = true;
        }
    }
    class GamePlayerOwner : UObject { public static bool IgnoreInput; }
    class HideoutPlayerOwner : GamePlayerOwner
    {
        public bool isActiveAndEnabled = true, InShootingRange = true, IsGuest, FirstPersonMode = true;
        public HideoutPlayer HideoutPlayer = new();
        public bool AvailableForInteractions = true;
    }
    interface IFirearmHandsController { }
    interface IEmptyHandsController { }
    class Player : UObject
    {
        public enum EProcessStatus { None, Scheduled }
        public class Hands : UObject
        {
            public Item Item;
            public bool Destroyed, Busy;
            public bool CanRemove() => !Busy;
            public bool InCanNotBeInterruptedOperation() => Busy;
            public bool IsInInteractionStrictCheck() => Busy;
        }
        public class FirearmController : Hands
        {
            public bool IsTriggerPressed, Reload;
            public bool IsInReloadOperation() => Reload;
            public bool IsInRemoveOperation() => Busy;
        }
        public class EmptyHandsController : Hands { }
        public class KnifeController : Hands { }
        public class Movement { public bool BlockFirearms, IsInMountedState, IsStationaryWeaponInHands; }
        public class Left { public bool InAction; }
        public Movement MovementContext = new();
        public Left LeftHandController = new();
        public Hands HandsController = new EmptyHandsController();
        public bool IsYourPlayer = true, IsInventoryOpened, IsInPatrol, IsSprintEnabled, IsAI, StateIsSuitableForHandInput = true;
        public bool IsInBufferZone, CanManipulateWithHandsInBufferZone;
        public EProcessStatus ProcessStatus;
        public object ScheduledProcess;
        public int Draws, Stows;
        public Weapon Pending;
        public Action Changing;
        public void StopBlindFire() { }
        public void RemoveLeftHandItem(float speed) { }
        public void RaiseHandsChanging() => Changing?.Invoke();
        public void SetInHands(Weapon weapon, Callback<IFirearmHandsController> cb)
        {
            Pending = weapon;
            Draws++;
            ProcessStatus = EProcessStatus.Scheduled;
        }
        public void SetEmptyHands(Callback<IEmptyHandsController> cb) { Stows++; HandsController = new EmptyHandsController(); }
        public void FinishDraw()
        {
            HandsController = new FirearmController { Item = Pending };
            Pending = null;
            ProcessStatus = EProcessStatus.None;
        }
    }
    class HideoutPlayer : Player
    {
        public string ProfileId = "own";
        public bool IsUpdateHideoutPlayerInventoryInProgress;
        public InventoryController OriginalInventory = new(), ShootingRangeInventory = new(), InventoryController;
        public HideoutPlayer() => InventoryController = ShootingRangeInventory;
    }
}
namespace EFT.InventoryLogic
{
    record struct Operation(bool Failed);
    class Template : UObject
    {
        public string weapClass = "assaultRifle";
        public AmmoTemplate DefAmmoTemplate;
        public ResourceKey Prefab = new("model");
        public IEnumerable<ResourceKey> AllResources => new[] { Prefab, new ResourceKey("") };
    }
    class InventoryEquipmentTemplate : Template { }
    class AmmoTemplate : Template { public int StackMaxSize = 60; }
    class Item : UObject
    {
        public string Id => Pointer.ToString();
        public Template Template = new();
        public int StackObjectsCount = 1;
        public object CurrentAddress;
        public InventoryController Owner => ((CurrentAddress as Slot)?.Root?.CurrentAddress as InventoryController);
        public bool Blocked;
        public Operation CheckAction(object location) => new(Blocked);
    }
    class Ammo : Item
    {
        public Ammo(string id, AmmoTemplate template) { Template = template; }
        public bool IsUsed;
    }
    class Weapon : Item
    {
        public enum EReloadMode { ExternalMagazine, OnlyBarrel }
        public enum EMalfunctionState { None, Jam }
        public class Fault { public EMalfunctionState State; }
        public class Condition { public float Durability = 100; }
        public bool IsOneOff, IsStationaryWeapon, IsGrenadeLauncher, IsFlareGun;
        public Slot[] MissingVitalParts = Array.Empty<Slot>(), Chambers = { new Slot() };
        public int ShellsInChamberCount;
        public Condition Repairable = new();
        public Fault MalfState = new();
        public EReloadMode ReloadMode;
        public Magazine Mag = new();
        public Magazine GetCurrentMagazine() => Mag;
        public string StringTemplateId => "test";
        public ResourceKey Prefab => Template.Prefab;
        public Weapon() => Template.DefAmmoTemplate = new AmmoTemplate();
    }
    class Magazine : Item { public StackSlot Cartridges = new(); }
    class CylinderMagazine : Magazine { public Slot[] Camoras; }
    class StackSlot
    {
        public int MaxCount = 30;
        public List<Item> Items = new();
        public int Count => Items.Sum(i => i.StackObjectsCount);
        public bool Accept = true;
        public bool CheckCompatibility(Item item) => Accept;
        public Operation Add(Ammo item, bool simulate)
        {
            if (simulate || !Accept || item.StackObjectsCount > ((AmmoTemplate)item.Template).StackMaxSize
                || item.StackObjectsCount + Count > MaxCount || item.CurrentAddress != null) return new(true);
            Items.Add(item);
            item.CurrentAddress = this;
            return new(false);
        }
    }
    class Slot
    {
        public InventoryEquipment Root;
        public Item ContainedItem;
        public bool Accept = true, Pistol;
        public bool CheckCompatibility(Item item) => Accept && (Root == null || Pistol == (item.Template.weapClass == "pistol"));
        public Operation AddInternal(Item item, bool unrestricted, bool ignoreFault, bool simulate)
        {
            if (unrestricted || ignoreFault || simulate || item.CurrentAddress != null || ContainedItem != null
                || !CheckCompatibility(item) || Root?.CurrentAddress != null) return new(true);
            ContainedItem = item;
            item.CurrentAddress = this;
            return new(false);
        }
    }
    enum EquipmentSlot { FirstPrimaryWeapon, Holster }
    class InventoryEquipment : Item
    {
        readonly Slot primary, holster;
        public InventoryEquipment(string id, InventoryEquipmentTemplate template)
        {
            Template = template;
            primary = new Slot { Root = this };
            holster = new Slot { Root = this, Pistol = true };
        }
        public Slot GetSlot(EquipmentSlot slot) => slot == EquipmentSlot.Holster ? holster : primary;
    }
    class InventoryController : UObject
    {
        public bool IsChangingWeapon;
        public InventoryController Inventory => this;
        public InventoryEquipment Equipment = new("inventory", new InventoryEquipmentTemplate());
        public object CreateItemAddress() => this;
    }
    static class ItemExtensions
    {
        public static IEnumerable<Item> GetAllItems(Weapon weapon)
        {
            yield return weapon;
            if (weapon.Mag != null) yield return weapon.Mag;
        }
    }
}
namespace EnhancedGunsmith
{
    static class Preset
    {
        public static Weapon Saved, Copy;
        public static bool Stored => Saved != null;
        public static string StoredId => Saved?.Id;
        public static bool BelongsTo(string id) => Stored && id == "own";
        // Only the fixture's changed parts matter here. The plugin uses the native tree clone.
        public static Weapon Clone(Weapon weapon) => weapon == null ? null : new Weapon
        {
            Mag = weapon.Mag == null ? null : new Magazine(),
            MissingVitalParts = weapon.MissingVitalParts.ToArray()
        };
        public static Weapon CopyStored(string id) => BelongsTo(id) ? Copy = Clone(Saved) : null;
        public static void Clear() { Saved = null; RangeTrial.Clear(); }
        public static void Release() { }
    }
    static class Hotkeys { public static class Store { public const string Label = "Ctrl+Ins"; } }
    static class Workbench
    {
        public static int Warnings;
        public static void Notify(string text, bool warning = false) { if (warning) Warnings++; }
    }
    static class Plugin
    {
        public static class Configured { public static bool Diagnostics = true; }
        public static void Warn(string source, Exception e) => throw new Exception(source, e);
        public static class Logger { public static void LogInfo(string text) { } public static void LogWarning(string text) { } }
    }
}
