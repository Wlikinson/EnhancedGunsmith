using System;
using EFT.InventoryLogic;
using EFT.UI;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EnhancedGunsmith;

internal static class Workbench
{
    internal static EditBuildScreen Editor;

    private static Panel panel;
    private static bool panelFailed;
    private static bool visible = true;
    private static float next;
    private static string status = "";
    private static float until;

    internal static void Watch(EditBuildScreen screen)
    {
        if (Editor != screen)
        {
            panelFailed = false;
        }

        Editor = screen;
        next = 0;
    }

    internal static void OnCompareChanged(CharacteristicsPanel source)
    {
        if (!source)
        {
            return;
        }

        if (!Editor)
        {
            var screen = source.GetComponentInParent<EditBuildScreen>();
            if (screen && screen.isActiveAndEnabled && screen._characteristics == source)
            {
                Watch(screen);
            }
        }

        if (!Editor || Editor._characteristics != source)
        {
            return;
        }

        RenderNow();
    }

    internal static void Close()
    {
        Editor = null;
        Backdrop.Close();
        panel?.Dispose();
        panel = null;
        panelFailed = false;
        status = "";
    }

    internal static void Reset()
    {
        Close();
        HideoutView.Clear();
        Preset.Clear();
        Backdrop.Reset();
    }

    internal static void Notify(string message, bool warning = false)
    {
        status = message;
        until = Time.unscaledTime + 5f;
        next = 0;
        Plugin.Logger.LogInfo("[EG] " + message);
        Toast.Show(message, warning);
    }

    private static void RenderNow()
    {
        if (!Editor || !visible || panelFailed)
        {
            return;
        }

        var weapon = Editor.Item?.TryCast<Weapon>();
        if (weapon == null)
        {
            panel?.Show(false);
            return;
        }

        if (panel == null || !panel.Alive)
        {
            try
            {
                panel = new Panel(Editor);
            }
            catch (Exception e)
            {
                panelFailed = true;
                Plugin.Warn("panel-init", e);
                return;
            }
        }

        var compareWeapon = Editor._characteristics?._compareItem?.TryCast<Weapon>();
        Result current = Recoil.Resolve(weapon);
        Result? hovered = compareWeapon != null ? Recoil.Resolve(compareWeapon) : null;

        panel.RefreshIconsIfNeeded(Editor._characteristics);
        panel.Show(true);
        var selected = compareWeapon ?? weapon;
        var marker = Plugin.Configured.OverswingMarker(selected.TotalWeight, Handling.AimSwayStart,
            Recoil.Mounted(selected), selected.RecoilBase);
        panel.Render(current, hovered, Time.unscaledTime < until ? status : "", Backdrop.Label, marker);
    }

    internal static void Tick()
    {
        // Keep preview cleanup, viewport sync and compare blink running while F12 captures a key.
        bool listen = !Hotkeys.MenuOpen();
        bool toggle = listen && Hotkeys.Panel.Down();
        bool save = listen && Hotkeys.Store.Down();
        bool photo = listen && Hotkeys.Background.Down();
        bool recall = listen && Hotkeys.Recall.Down();
        bool reset = listen && !toggle && !save && !photo && !recall && Hotkeys.ResetPose.Down();

        if (!ReferenceEquals(Editor, null) && (!Editor || !Editor.isActiveAndEnabled))
        {
            Close();
        }

        if (!Editor && (toggle || save || photo || recall || reset))
        {
            var screen = Object.FindFirstObjectByType<EditBuildScreen>();
            if (screen && screen.isActiveAndEnabled)
            {
                Watch(screen);
                visible = true;
                toggle = false;
            }
        }

        Preset.Tick();
        RangeTrial.Tick(!Editor && save, !Editor && listen);
        if (!Editor)
        {
            if (photo && HideoutView.Capture())
            {
                Backdrop.SelectStill();
            }

            if (recall)
            {
                Preset.Toggle();
            }

            return;
        }

        if (Preset.Showing)
        {
            Preset.Release();
        }

        panel?.TickBlink();

        if (toggle)
        {
            visible = !visible;
            panel?.Show(visible);
            next = 0;
        }

        if (photo)
        {
            Backdrop.Cycle();
        }

        if (reset)
        {
            Backdrop.RequestReset(Editor);
        }

        if (!save && Time.unscaledTime < next)
        {
            return;
        }

        next = Time.unscaledTime + 0.4f;
        var weapon = Editor.Item?.TryCast<Weapon>();
        if (save)
        {
            try
            {
                Preset.Save(Editor, weapon);
            }
            catch (Exception e)
            {
                Plugin.Warn("snapshot", e);
                Notify("暂存预设失败，请查看 BepInEx 日志", warning: true);
            }
        }

        RenderNow();
    }
}
