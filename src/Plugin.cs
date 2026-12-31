using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using EFT;
using EFT.UI;
using HarmonyLib;
using Object = UnityEngine.Object;

[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: AssemblyInformationalVersion("1.0.0")]

namespace EnhancedGunsmith;

[BepInPlugin(Id, "Enhanced Gunsmith", "1.0.0")]
[BepInDependency("com.bepis.bepinex.configurationmanager", BepInDependency.DependencyFlags.SoftDependency)]
// Require SPT Core to load first, without pinning its semantic version.
[BepInDependency("com.sptushonka.core", BepInDependency.DependencyFlags.HardDependency)]
public sealed class Plugin : BasePlugin
{
    internal const string Id = "local.spt.enhancedgunsmith";
    internal static ManualLogSource Logger;
    private static readonly HashSet<string> warned = new();
    private readonly Harmony ui = new(Id + ".ui");
    private Driver driver;

    public override void Load()
    {
        Logger = Log;
        var version = FileVersionInfo.GetVersionInfo(BepInEx.Paths.ExecutablePath).ProductVersion;
        if (version != "1.3.5.1-48982-6fb17acb")
        {
            Log.LogWarning($"Unsupported client {version}; no patches applied.");
            return;
        }

        ModuleSettings.Bind(Config);
        Hotkeys.Bind(Config);
        try { Hotkeys.ConnectMenu(); }
        catch (Exception e) { Warn("F12 window detection", e); }

        driver = AddComponent<Driver>();
        // Only screen lifetime is shared. A missing optional hook must not prevent
        // the other hooks, in particular logout and the pooled-screen close event.
        void Observe(Type owner, string method, string handler, bool before = false, Type[] args = null)
        {
            try
            {
                var callback = new HarmonyMethod(typeof(Plugin), handler);
                ui.Patch(AccessTools.DeclaredMethod(owner, method, args),
                    prefix: before ? callback : null, postfix: before ? null : callback);
            }
            catch (Exception e) { Warn("ui-" + method, e); }
        }
        Observe(typeof(TarkovApplication), nameof(TarkovApplication.OnLogoutDone), nameof(Logout), before: true);
        Observe(typeof(EditBuildScreen), nameof(EditBuildScreen.Close), nameof(Closing), before: true);
        Observe(typeof(EditBuildScreen), nameof(EditBuildScreen.UpdateItem), nameof(Watch));
        Observe(typeof(EditBuildScreen), nameof(EditBuildScreen.WeaponUpdate), nameof(Watch));
        Observe(typeof(EditBuildScreen), nameof(EditBuildScreen.Show), nameof(Watch),
            args: new[] { typeof(EditBuildScreen.EditBuildScreenController) });

        var background = new BackgroundModule(Config);
        var stats = new StatsModule(Path.Combine(Path.GetDirectoryName(GetType().Assembly.Location), "attachments.json"));
        var presets = new PresetModule();
        Workbench.Start(background, stats, presets);
        Log.LogInfo($"[EG:ready] {version}, background={background.Active}, stats={stats.Active}, presets={presets.Active}");
    }

    private static void Watch(EditBuildScreen __instance) => Workbench.Watch(__instance);
    private static void Closing(EditBuildScreen __instance)
    {
        if (Workbench.Editor == __instance) Workbench.Close();
    }
    private static void Logout() => Workbench.Reset();

    internal static void Warn(string source, Exception e)
    {
        if (warned.Add(source)) Logger.LogWarning($"[EG:{source}] {e}");
    }

    public override bool Unload()
    {
        Workbench.Reset(unload: true);
        ui.UnpatchSelf();
        if (driver) Object.Destroy(driver);
        return true;
    }
}
