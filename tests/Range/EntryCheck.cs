// Run the shipping HideoutEntry callbacks on the same mock player who just left the range.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using EFT;
using EFT.Hideout;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.Screens;
using EnhancedGunsmith;
using Controller = EFT.UI.EditBuildScreen.EditBuildScreenController;
using UObject = UnityEngine.Object;

namespace HarmonyLib
{
    // Bind the same callbacks selected by Install; do not load Unity or patch the test process.
    static class AccessTools
    {
        public static MethodInfo DeclaredMethod(Type t, string name, Type[] types) => t.GetMethod(name, types);
    }
    class HarmonyMethod(Type t, string name)
    {
        public MethodInfo Method = t.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);
    }
    class Harmony
    {
        public Action<HideoutPlayerOwner, HideoutArea, AvailableInteractionState> Append;
        public Action<EditBuildScreen, Controller> Show;
        public Func<EditBuildScreen, bool, bool> Picker;
        public void Patch(MethodInfo target, HarmonyMethod prefix = null, HarmonyMethod postfix = null)
        {
            switch (target.Name)
            {
                case "GetAvailableActions": Append = postfix.Method.CreateDelegate<Action<HideoutPlayerOwner, HideoutArea, AvailableInteractionState>>(); break;
                case "Show": Show = prefix.Method.CreateDelegate<Action<EditBuildScreen, Controller>>(); break;
                case "OpenSelectBodyWindow": Picker = prefix.Method.CreateDelegate<Func<EditBuildScreen, bool, bool>>(); break;
                default: throw new InvalidDataException(target.Name);
            }
        }
    }
}
namespace EFT
{
    static class InteractionContextHelper { public static void GetAvailableActions(HideoutPlayerOwner owner, HideoutArea area) { } }
}
namespace EFT.Hideout
{
    enum EAreaType { Workbench, Stash }
    class AreaData
    {
        public AreaData Template => this;
        public EAreaType Type;
        public int CurrentLevel = 1;
        public bool Enabled = true;
    }
    class HideoutArea : UObject { public AreaData Data = new(); }
}
namespace EFT.UI.Screens
{
    enum EEftScreenType { EditBuild }
    class EftScreenManager
    {
        public static EftScreenManager Instance = new();
        public bool Showing;
        public bool CheckCurrentScreen(EEftScreenType type) => Showing;
    }
}
namespace EFT.UI
{
    class InteractionAction { public string Name; public Action Action; }
    class AvailableInteractionState { public List<InteractionAction> Actions = new(); }
    class ItemUiContext : UObject { public static ItemUiContext Instance = new(); public Action<Weapon> OnShowWeaponBuildsField; }
    class EditBuildScreen
    {
        public class EditBuildScreenController(Weapon source)
        {
            public class SessionProfile { public string Id = "own"; }
            public SessionProfile Profile = new();
            public Item Item = source, BuildItem = Preset.Clone(source);
        }
        public Item Item, _itemBody;
        public void Show(Controller controller) { }
        public void OpenSelectBodyWindow(bool force) { }
    }
}

static class EntryCheck
{
    public static void Run(HideoutPlayerOwner owner)
    {
        int count = 0;
        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidDataException("Workbench: " + name);
            count++;
        }
        var patch = new HarmonyLib.Harmony();
        HideoutEntry.Install(patch);
        var area = new HideoutArea();
        var player = owner.HideoutPlayer;
        var native = new InteractionAction { Name = "Switch to (Workbench)" };
        List<InteractionAction> Options()
        {
            var state = new AvailableInteractionState();
            state.Actions.Add(native);
            patch.Append(owner, area, state);
            patch.Append(owner, area, state);
            return state.Actions;
        }
        Check(Options().Count == 1, "disabled at startup");
        HideoutEntry.Enabled = true;
        var empty = new AvailableInteractionState();
        patch.Append(owner, area, null);
        patch.Append(owner, area, empty);
        Check(empty.Actions.Count == 0, "no standalone list");
        owner.IsGuest = true; Check(Options().Count == 1, "guest"); owner.IsGuest = false;
        owner.InShootingRange = true; Check(Options().Count == 1, "range"); owner.InShootingRange = false;
        owner.AvailableForInteractions = false; Check(Options().Count == 1, "busy"); owner.AvailableForInteractions = true;
        area.Data.CurrentLevel = 0; Check(Options().Count == 1, "unbuilt"); area.Data.CurrentLevel = 1;
        area.Data.Type = EAreaType.Stash; Check(Options().Count == 1, "stash"); area.Data.Type = EAreaType.Workbench;
        area.Data.Enabled = false; Check(Options().Count == 1, "disabled"); area.Data.Enabled = true;
        player.ProfileId = "other"; Check(Options().Count == 2, "other profile"); player.ProfileId = "own";
        player.IsYourPlayer = false; Check(Options().Count == 2, "not local"); player.IsYourPlayer = true;

        var trial = Preset.Copy;
        Language.Select("fr");
        Check(Options()[1].Name == "Resume Stored Preset", "English fallback for non-Chinese clients");
        Language.Select("ch");
        var menu = Options();
        Check(menu.Count == 3 && menu[0] == native && menu[1].Name == "继续编辑暂存预设" && menu[2].Name == "Editbuild",
            "order and deduplication");
        Check(Preset.Copy == trial && trial.Mag.Cartridges.Count == 30, "listing must not clone or touch trial");
        var resume = menu[1].Action;
        int warnings = Workbench.Warnings;
        resume();
        Check(Workbench.Warnings == warnings + 1 && Preset.Copy == trial, "handler not ready");
        var queue = new Queue<Controller>();
        ItemUiContext.Instance.OnShowWeaponBuildsField = w => queue.Enqueue(new Controller(w));
        player.ProfileId = "other"; resume(); player.ProfileId = "own";
        owner.IsGuest = true; resume(); owner.IsGuest = false;
        owner.InShootingRange = true; resume(); owner.InShootingRange = false;
        player.IsUpdateHideoutPlayerInventoryInProgress = true; resume(); player.IsUpdateHideoutPlayerInventoryInProgress = false;
        EftScreenManager.Instance.Showing = true; resume(); EftScreenManager.Instance.Showing = false;
        Check(queue.Count == 0 && Preset.Copy == trial, "recheck stale commands");
        menu[2].Action();
        var browser = queue.Dequeue();
        Check(browser.Item == null && browser.BuildItem == null, "browser without preselection");

        resume();
        resume();
        Check(queue.Count == 1, "double click before controller delivery");
        var request = queue.Dequeue();
        var source = (Weapon)request.Item;
        Check(source != trial && source != Preset.Saved && source.CurrentAddress == null && source.Mag.Cartridges.Count == 0,
            "resume a detached copy, not the loaded range gun");
        var owned = new Weapon { CurrentAddress = new object() };
        var editor = new EditBuildScreen { _itemBody = owned };
        var unrelated = new Controller(owned);
        patch.Show(editor, unrelated);
        editor.Item = unrelated.BuildItem;
        Check(unrelated.Item == owned && editor._itemBody == owned && patch.Picker(editor, false), "unrelated queued screen");
        patch.Show(editor, request);
        editor.Item = request.BuildItem;
        Check(request.Item == null && editor._itemBody == null && editor.Item != null && editor.Item != source,
            "no stale assembly target; retain native build");
        Check(patch.Picker(new EditBuildScreen { Item = unrelated.BuildItem }, false), "do not suppress other weapons");
        Check(patch.Picker(editor, true) && !patch.Picker(editor, false) && patch.Picker(editor, false), "one auto prompt only");
        ((Weapon)editor.Item).Mag = null;
        resume();
        var next = queue.Dequeue();
        patch.Show(editor, next);
        Check(next.BuildItem != editor.Item && ((Weapon)next.BuildItem).Mag != null && Preset.Saved.Mag != null,
            "discard local changes, reopen fresh");
        Preset.Saved = new Weapon { Mag = null, MissingVitalParts = new[] { new Slot() } };
        resume();
        var incomplete = queue.Dequeue();
        patch.Show(editor, incomplete);
        Check(incomplete.BuildItem is Weapon { Mag: null, MissingVitalParts.Length: 1 }, "latest unfinished draft without trial validation");
        Check(trial.Mag.Cartridges.Count == 30 && player.Draws == 3 && player.HandsController.Item == trial,
            "no range or hand mutation");

        resume();
        var interrupted = queue.Dequeue();
        var saved = Preset.Saved;
        HideoutEntry.Enabled = false;
        resume();
        menu[2].Action();
        Check(Options().Count == 1 && queue.Count == 0 && patch.Picker(editor, false), "disabled menu and stale commands");
        HideoutEntry.Enabled = true;
        resume();
        menu[2].Action();
        Check(queue.Count == 0 && Preset.Saved == saved, "previous menu remains invalid after re-enable");
        patch.Show(editor, interrupted);
        Check(interrupted.Item == null && interrupted.BuildItem == null && patch.Picker(editor, false), "discard queued resume on toggle");
        menu = Options();
        resume = menu[1].Action;
        resume();
        queue.Dequeue(); // Native screen request dropped during a menu switch.
        UnityEngine.Time.unscaledTime += 3f;
        resume();
        Check(queue.Count == 1, "can retry a dropped request");
        patch.Show(editor, queue.Dequeue());
        foreach (var invalidate in new Action<Controller>[] {
            c => c.Profile.Id = "other", c => c.BuildItem = c.Item, c => c.BuildItem.CurrentAddress = new(),
            c => c.BuildItem = null, c => Preset.Saved = new Weapon(), c => Preset.Clear() })
        {
            resume();
            var stale = queue.Dequeue();
            invalidate(stale);
            patch.Show(editor, stale);
            Check(stale.Item == null && stale.BuildItem == null && patch.Picker(editor, false), "invalid queued request falls back to browser");
        }
        resume();
        Check(queue.Count == 0 && Options().Count == 2 && Options()[1].Name == "Editbuild", "logout and no snapshot");
        Console.WriteLine($"PASS: {count} simulated workbench assertions: trial -> resume, menu, isolation, queued profile, one-shot picker and browser");
    }
}
