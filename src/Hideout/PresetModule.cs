using System;
using EFT.InventoryLogic;
using HarmonyLib;

namespace EnhancedGunsmith;

internal sealed class PresetModule() : EditorModule("presets", ModuleSettings.Presets)
{
    protected override void Install(Harmony harmony)
    {
        // A conflict at the optional bench menu must not disable saving or trial use.
        try { HideoutEntry.Install(harmony); }
        catch (Exception e) { Plugin.Warn("hideout-entry-disabled", e); }
    }

    protected override void Enable(bool startup) => HideoutEntry.Enabled = true;

    protected override void Disable()
    {
        HideoutEntry.Enabled = false;
        RangeTrial.Clear();
        Preset.Release(); // The detached draft is still owned by this login.
    }

    internal override void Logout()
    {
        HideoutEntry.Reset();
        Preset.Clear();
    }

    internal override void Tick(bool listen)
    {
        bool store = listen && Hotkeys.Store.Down();
        bool recall = listen && Hotkeys.Recall.Down();
        var editor = store || recall ? Workbench.FindEditor() : Workbench.Editor;
        Preset.Tick();
        RangeTrial.Tick(!editor && store, !editor && listen);
        if (!editor)
        {
            if (recall) Preset.Toggle();
            return;
        }

        if (Preset.Showing) Preset.Release();
        if (!store) return;
        try { Preset.Save(editor, editor.Item?.TryCast<Weapon>()); }
        catch (Exception e)
        {
            Plugin.Warn("snapshot", e);
            Workbench.Notify(Language.Pick("暂存预设失败，请查看 BepInEx 日志",
                "Could not store the preset. Check the BepInEx log."), warning: true);
        }
    }
}
