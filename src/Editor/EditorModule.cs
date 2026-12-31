using System;
using BepInEx.Configuration;
using HarmonyLib;

namespace EnhancedGunsmith;

// Apply config changes only on Unity's thread. Install a module's hooks on first use,
// then gate callbacks rather than repeatedly detouring IL2CPP methods on every toggle.
internal abstract class EditorModule(string name, ConfigEntry<bool> setting)
{
    private Harmony patches;
    private bool requested;
    internal bool Active { get; private set; }

    protected abstract void Install(Harmony harmony);
    protected abstract void Enable(bool startup);
    protected abstract void Disable();
    internal abstract void Tick(bool listen);
    internal virtual void LateTick() { }
    internal virtual void Close() { }
    internal abstract void Logout();

    internal void Sync(bool startup = false)
    {
        bool next = setting.Value;
        if (next == requested) return;
        requested = next; // A failed installation retries only after an explicit off/on.
        if (!next)
        {
            Stop();
            return;
        }

        try
        {
            if (patches == null)
            {
                var owner = new Harmony(Plugin.Id + "." + name);
                try { Install(owner); }
                catch
                {
                    owner.UnpatchSelf();
                    throw;
                }
                patches = owner;
            }
            Enable(startup);
            Active = true;
            Plugin.Logger.LogInfo($"[EG:module] {name}=on");
        }
        catch (Exception e)
        {
            Active = false;
            Plugin.Logger.LogError($"[EG:module] {name} disabled: {e}");
            try { Disable(); }
            catch (Exception cleanup) { Report("rollback", cleanup); }
        }
    }

    private void Stop()
    {
        if (!Active) return;
        Active = false;
        try { Disable(); }
        catch (Exception e) { Report("disable", e); }
        Plugin.Logger.LogInfo($"[EG:module] {name}=off");
    }

    internal void Unload()
    {
        Stop();
        try { Logout(); }
        finally { patches?.UnpatchSelf(); }
    }

    internal void Report(string operation, Exception e) => Plugin.Warn(name + "-" + operation, e);
}
