using System;
using EFT.UI;
using Object = UnityEngine.Object;

namespace EnhancedGunsmith;

// The host owns only the native screen, notifications and dispatch. No module calls
// a sibling, and an exception in a frame or cleanup never skips the next module.
internal static class Workbench
{
    private static EditorModule[] modules = Array.Empty<EditorModule>();
    internal static EditBuildScreen Editor { get; private set; }

    internal static void Start(params EditorModule[] features)
    {
        modules = features;
        foreach (var module in modules) module.Sync(startup: true);
    }

    internal static void Watch(EditBuildScreen screen)
    {
        if (Editor == screen) return;
        if (!ReferenceEquals(Editor, null)) Close();
        Editor = screen;
    }

    // Fallback if another plugin prevented a native editor hook from running.
    internal static EditBuildScreen FindEditor()
    {
        if (!Editor)
        {
            var screen = Object.FindFirstObjectByType<EditBuildScreen>();
            if (screen && screen.isActiveAndEnabled) Watch(screen);
        }
        return Editor;
    }

    internal static void Tick()
    {
        if (!ReferenceEquals(Editor, null) && (!Editor || !Editor.isActiveAndEnabled)) Close();
        bool listen = !Hotkeys.MenuOpen();
        foreach (var module in modules)
        {
            try
            {
                module.Sync();
                if (module.Active) module.Tick(listen);
            }
            catch (Exception e) { module.Report("update", e); }
        }
    }

    internal static void LateTick()
    {
        foreach (var module in modules)
        {
            if (!module.Active) continue;
            try { module.LateTick(); }
            catch (Exception e) { module.Report("late-update", e); }
        }
    }

    internal static void Close()
    {
        Editor = null;
        foreach (var module in modules)
        {
            if (!module.Active) continue;
            try { module.Close(); }
            catch (Exception e) { module.Report("close", e); }
        }
    }

    internal static void Reset(bool unload = false)
    {
        Editor = null;
        // Inactive modules can still have per-profile data (e.g. a paused draft).
        foreach (var module in modules)
        {
            try
            {
                if (unload) module.Unload();
                else module.Logout();
            }
            catch (Exception e) { module.Report("reset", e); }
        }
        if (unload) modules = Array.Empty<EditorModule>();
    }

    internal static void Notify(string message, bool warning = false)
    {
        Plugin.Logger.LogInfo("[EG] " + message);
        Toast.Show(message, warning);
    }
}
