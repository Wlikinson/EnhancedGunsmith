using System;
using EFT.Animations;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EnhancedGunsmith;

// The rule file, overlay and all gameplay writes belong to this module alone.
internal sealed class StatsModule(string path) : EditorModule("stats", ModuleSettings.Stats)
{
    private static StatsModule running;
    internal static Rules Configured { get; private set; }
    internal static bool Writes => running != null && Configured.ApplyInGame;
    private Panel panel;
    private bool panelFailed, visible = true;
    private string panelCulture;
    private float next;
    private IntPtr lastItem;

    protected override void Install(Harmony harmony)
    {
        Configured = Rules.Read(path);
        if (Configured.ApplyInGame)
        {
            Recoil.Install(harmony);
            Handling.Install(harmony);
        }

        // Without the optional instant comparison hook the normal panel poll still works.
        var after = new HarmonyMethod(typeof(StatsModule), nameof(AfterCompare));
        foreach (string method in new[] { nameof(CharacteristicsPanel.Show), nameof(CharacteristicsPanel.OnCompareRequired),
                     nameof(CharacteristicsPanel.ResetCompare) })
        {
            try { harmony.Patch(AccessTools.DeclaredMethod(typeof(CharacteristicsPanel), method), postfix: after); }
            catch (Exception e) { Plugin.Warn("compare-" + method, e); }
        }
    }

    protected override void Enable(bool startup)
    {
        running = this;
        visible = true;
        if (!startup && Writes) RefreshLocalWeapon();
        Plugin.Logger.LogInfo($"[EG:stats] rules={Configured.Count}, recoil={Writes}, animSpeed={Configured.EnableAnimSpeed}, "
            + $"bias={Configured.RecoilBias != null}, stable={Configured.EnableStableIndexShot}");
    }

    protected override void Disable()
    {
        bool restore = Writes;
        running = null; // Close the gate before invalidating any cached game values.
        try { if (restore) RefreshLocalWeapon(); }
        finally { Logout(); }
    }

    // Only on a live switch. Never call InitWeaponData or replay a draw event, which
    // would reset the native shooting process or charge quickdraw stamina a second time.
    private static void RefreshLocalWeapon()
    {
        try
        {
            foreach (var rig in Object.FindObjectsByType<ProceduralWeaponAnimation>(FindObjectsSortMode.None))
            {
                var shot = rig ? rig.Shootingg : null;
                var gun = shot?._firearmController;
                if (!gun || gun.Destroyed || !gun._player || !gun._player.IsYourPlayer
                    || gun._player.HandsController != gun || gun._player.ProceduralWeaponAnimation != rig
                    || gun.Item == null || shot._weapon?.Item?.Pointer != gun.Item.Pointer) continue;
                try { Recoil.Refresh(shot); }
                catch (Exception e) { Plugin.Warn("recoil-refresh", e); }
                try { Handling.Refresh(gun, rig); }
                catch (Exception e) { Plugin.Warn("handling-refresh", e); }
            }
        }
        catch (Exception e) { Plugin.Warn("stats-refresh", e); }
    }

    internal override void Logout()
    {
        Recoil.Clear();
        Handling.Clear();
        Close();
    }

    internal override void Close()
    {
        var old = panel;
        panel = null;
        panelFailed = false;
        lastItem = IntPtr.Zero;
        next = 0;
        old?.Dispose();
    }

    private static void AfterCompare(CharacteristicsPanel __instance)
    {
        if (running == null || !__instance) return;
        try
        {
            if (!Workbench.Editor)
            {
                var screen = __instance.GetComponentInParent<EditBuildScreen>();
                if (screen && screen.isActiveAndEnabled && screen._characteristics == __instance) Workbench.Watch(screen);
            }
            if (Workbench.Editor && Workbench.Editor._characteristics == __instance) running.Render(Workbench.Editor);
        }
        catch (Exception e) { Plugin.Warn("compare", e); }
    }

    internal override void Tick(bool listen)
    {
        bool toggle = listen && Hotkeys.Panel.Down();
        var editor = Workbench.Editor;
        if (toggle && !editor)
        {
            editor = Workbench.FindEditor();
            visible = true;
            toggle = false;
        }
        if (!editor) return;
        if (toggle)
        {
            visible = !visible;
            panel?.Show(visible);
            next = 0;
        }
        if (!visible || panelFailed) return;
        panel?.TickBlink();
        var item = editor.Item?.Pointer ?? IntPtr.Zero;
        if (item == lastItem && Time.unscaledTime < next) return;
        lastItem = item;
        next = Time.unscaledTime + .4f;
        Render(editor);
    }

    private void Render(EditBuildScreen editor)
    {
        if (!visible || panelFailed) return;
        var weapon = editor.Item?.TryCast<Weapon>();
        if (weapon == null)
        {
            panel?.Show(false);
            return;
        }
        if (panel == null || !panel.Alive || panelCulture != Language.Culture)
        {
            try
            {
                panel?.Dispose();
                panelCulture = Language.Culture;
                panel = new Panel(editor);
            }
            catch (Exception e)
            {
                panelFailed = true;
                Plugin.Warn("panel-init", e);
                return;
            }
        }
        var compare = editor._characteristics?._compareItem?.TryCast<Weapon>();
        Result current = Recoil.Resolve(weapon);
        Result? hovered = compare != null ? Recoil.Resolve(compare) : null;
        panel.RefreshIconsIfNeeded(editor._characteristics);
        panel.Show(true);
        var selected = compare ?? weapon;
        var marker = Configured.OverswingMarker(selected.TotalWeight, Handling.AimSwayStart,
            Recoil.Mounted(selected), selected.RecoilBase);
        panel.Render(current, hovered, marker);
    }
}
