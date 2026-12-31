using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace EnhancedGunsmith;

internal sealed class BackgroundModule(ConfigFile config) : EditorModule("background", ModuleSettings.Background)
{
    internal static bool Enabled { get; private set; }

    protected override void Install(Harmony harmony) => Backdrop.Install(config, harmony);

    protected override void Enable(bool startup)
    {
        Backdrop.Reset();
        Enabled = true;
        Plugin.Logger.LogInfo($"[EG:background] orbit={PreviewOrbit.Installed}");
    }

    protected override void Disable()
    {
        Enabled = false;
        Clear();
    }

    internal override void Tick(bool listen)
    {
        if (!listen) return;
        if (Hotkeys.Background.Down())
        {
            if (Workbench.FindEditor()) Backdrop.Cycle();
            else if (HideoutView.Capture()) Backdrop.SelectStill();
        }
        else if (Hotkeys.ResetPose.Down() && Workbench.FindEditor())
        {
            Backdrop.RequestReset(Workbench.Editor);
        }
    }

    internal override void LateTick() => Backdrop.LateTick(Workbench.Editor);
    internal override void Close() => Backdrop.Close();

    private static void Clear()
    {
        try { Backdrop.Reset(); }
        finally { HideoutView.Clear(); }
    }

    internal override void Logout()
    {
        if (Active) Clear();
    }
}
