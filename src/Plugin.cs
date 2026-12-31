using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using EFT;
using EFT.UI;
using HarmonyLib;
using Object = UnityEngine.Object;

namespace EnhancedGunsmith;

[BepInPlugin(Id, "Enhanced Gunsmith", "0.11.1")]
[BepInDependency("com.bepis.bepinex.configurationmanager", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("com.sptushonka.core", "5.0.0")]
public sealed class Plugin : BasePlugin
{
    internal const string Id = "local.spt.enhancedgunsmith";
    internal static ManualLogSource Logger;
    internal static Rules Configured;
    internal static bool RecoilEnabled;

    private readonly Harmony recoil = new(Id + ".recoil");
    private readonly Harmony ui = new(Id + ".ui");
    private readonly Harmony entry = new(Id + ".entry");
    private static readonly HashSet<string> warned = new();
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

        Hotkeys.Bind(Config);
        try
        {
            Hotkeys.ConnectMenu();
        }
        catch (Exception e)
        {
            Warn("F12 window detection", e);
        }

        try
        {
            string rulesPath = Path.Combine(Path.GetDirectoryName(GetType().Assembly.Location), "attachments.json");
            Configured = Rules.Read(rulesPath);
        }
        catch (Exception e)
        {
            Log.LogError($"Invalid attachment rules, plugin disabled: {e}");
            return;
        }

        if (Configured.ApplyInGame)
        {
            try
            {
                Recoil.Install(recoil);
                Handling.Install(recoil);
                RecoilEnabled = true;
            }
            catch (Exception e)
            {
                recoil.UnpatchSelf();
                Warn("recoil/handling disabled", e);
            }
        }

        try
        {
            driver = AddComponent<Driver>();
            ui.Patch(
                AccessTools.DeclaredMethod(typeof(EditBuildScreen), nameof(EditBuildScreen.UpdateItem)),
                postfix: new HarmonyMethod(typeof(Plugin), nameof(Watch)));
            ui.Patch(
                AccessTools.DeclaredMethod(typeof(EditBuildScreen), nameof(EditBuildScreen.WeaponUpdate)),
                postfix: new HarmonyMethod(typeof(Plugin), nameof(Watch)));
            ui.Patch(
                AccessTools.DeclaredMethod(typeof(EditBuildScreen), nameof(EditBuildScreen.Close)),
                prefix: new HarmonyMethod(typeof(Plugin), nameof(Closing)));
            // TarkovApplication.Logout is inlined in 48982; OnLogoutDone is not.
            ui.Patch(
                AccessTools.DeclaredMethod(typeof(TarkovApplication), nameof(TarkovApplication.OnLogoutDone)),
                prefix: new HarmonyMethod(typeof(Plugin), nameof(Logout)));

            // Instant hover comparison hooks on native CharacteristicsPanel (none are inlined in 48982).
            var comparePostfix = new HarmonyMethod(typeof(Plugin), nameof(AfterCompare));
            ui.Patch(
                AccessTools.DeclaredMethod(typeof(CharacteristicsPanel), nameof(CharacteristicsPanel.Show)),
                postfix: comparePostfix);
            ui.Patch(
                AccessTools.DeclaredMethod(typeof(CharacteristicsPanel), nameof(CharacteristicsPanel.OnCompareRequired)),
                postfix: comparePostfix);
            ui.Patch(
                AccessTools.DeclaredMethod(typeof(CharacteristicsPanel), nameof(CharacteristicsPanel.ResetCompare)),
                postfix: comparePostfix);

            // Start the native backdrop during preset selection, before UpdateItem finishes
            // loading the first weapon. The existing item hooks also work without this one.
            ui.Patch(AccessTools.DeclaredMethod(typeof(EditBuildScreen), nameof(EditBuildScreen.Show),
                new[] { typeof(EditBuildScreen.EditBuildScreenController) }),
                postfix: new HarmonyMethod(typeof(Plugin), nameof(Watch)));
        }
        catch (Exception e)
        {
            Warn($"UI hooks ({Hotkeys.Panel.Label} also searches for the editor)", e);
        }

        try
        {
            Backdrop.Install(Config, ui);
        }
        catch (Exception e)
        {
            Warn("workshop-disabled", e);
        }

        bool entryReady = false;
        try
        {
            HideoutEntry.Install(entry);
            entryReady = true;
        }
        catch (Exception e)
        {
            entry.UnpatchSelf();
            Warn("hideout-entry-disabled", e);
        }

        Log.LogInfo(
            $"[EG:ready] {version}, rules={Configured.Count}, recoil={RecoilEnabled}, "
            + $"animSpeed={Configured.EnableAnimSpeed}, UI={driver != null}, entry={entryReady}, "
            + $"bias={Configured.RecoilBias != null}, stable={Configured.EnableStableIndexShot}, orbit={PreviewOrbit.Installed}");
    }

    private static void Watch(EditBuildScreen __instance) => Workbench.Watch(__instance);

    private static void AfterCompare(CharacteristicsPanel __instance)
    {
        try
        {
            Workbench.OnCompareChanged(__instance);
        }
        catch (Exception e)
        {
            Warn("compare", e);
        }
    }

    private static void Closing(EditBuildScreen __instance)
    {
        try
        {
            if (Workbench.Editor == __instance)
            {
                Workbench.Close();
            }
        }
        catch (Exception e)
        {
            Warn("close", e);
        }
    }

    private static void Logout()
    {
        Recoil.Clear();
        Handling.Clear();
        try
        {
            Workbench.Reset();
        }
        catch (Exception e)
        {
            Warn("reset", e);
        }
    }

    internal static void Warn(string source, Exception e)
    {
        if (warned.Add(source))
        {
            Logger.LogWarning($"[EG:{source}] {e}");
        }
    }

    public override bool Unload()
    {
        RecoilEnabled = false;
        entry.UnpatchSelf();
        ui.UnpatchSelf();
        recoil.UnpatchSelf();
        if (driver)
        {
            Object.Destroy(driver);
        }

        Logout();
        return true;
    }
}
