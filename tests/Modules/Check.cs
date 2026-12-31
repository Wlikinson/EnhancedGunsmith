using System;
using System.IO;
using BepInEx.Configuration;
using EnhancedGunsmith;
using EFT.Animations;
using EFT.UI;
using HarmonyLib;
using UnityEngine;
using UObject = UnityEngine.Object;

static class ModuleCheck
{
    private const string Json = """
        {"EnableAnimSpeed":true,"EnableStableIndexShot":true,"Attachments":{"0123456789abcdef01234567":{
          "RecoilDampingHandRotation":{"Add":-0.02},"RecoilCamera":{"Multiply":0.8},
          "RecolDispersion":{"Add":-1},"RecoilReturnSpeedHandRotation":{"Multiply":1.1},
          "ErgonomicWeight":{"Multiply":0.9},"RecoilStableIndexShot":{"Add":-1},
          "AimingSpeed":{"Multiply":1.2},"DrawSpeed":{"Multiply":1.1}}}}
        """;
    private static readonly string PathName = Path.Combine(AppContext.BaseDirectory, $"modules-{Guid.NewGuid():N}.json");
    private static int checks;
    private static void Check(bool ok, string hint)
    {
        if (!ok) throw new InvalidDataException(hint);
        checks++;
    }
    private static void Set(int mask)
    {
        ModuleSettings.Background.Value = (mask & 1) != 0;
        ModuleSettings.Stats.Value = (mask & 2) != 0;
        ModuleSettings.Presets.Value = (mask & 4) != 0;
    }
    private static void Start(int mask)
    {
        var cfg = new ConfigFile();
        ModuleSettings.Bind(cfg);
        Set(mask);
        Workbench.Start(new BackgroundModule(cfg), new StatsModule(PathName), new PresetModule());
        Workbench.Watch(new EditBuildScreen());
    }
    private static void Frame()
    {
        Time.unscaledTime += 1;
        Workbench.Tick();
        Workbench.LateTick();
    }
    private static void State(int mask)
    {
        bool background = (mask & 1) != 0, stats = (mask & 2) != 0, presets = (mask & 4) != 0;
        int cycles = Backdrop.Cycles, late = Backdrop.Late, poses = Backdrop.Poses, saves = Preset.Saves;
        Set(mask);
        Hotkeys.Background.Press = Hotkeys.Store.Press = true;
        Frame();
        Hotkeys.Background.Press = Hotkeys.Store.Press = false;
        Hotkeys.ResetPose.Press = true;
        Frame();
        Hotkeys.ResetPose.Press = false;
        Check(BackgroundModule.Enabled == background && Backdrop.Late - late == (background ? 2 : 0)
            && Backdrop.Cycles - cycles == (background ? 1 : 0) && Backdrop.Poses - poses == (background ? 1 : 0), "preview " + mask);
        Harmony.Invoke("Show", Workbench.Editor._characteristics);
        Check(StatsModule.Writes == stats && Panel.Open == stats, "compare and gameplay " + mask);
        Check(HideoutEntry.Enabled == presets && Preset.Saves - saves == (presets ? 1 : 0), "save " + mask);
        Hotkeys.Capturing = Hotkeys.Panel.Press = Hotkeys.Store.Press = Hotkeys.Background.Press = true;
        Frame();
        Check(Panel.Open == stats && Backdrop.Cycles - cycles == (background ? 1 : 0)
            && Preset.Saves - saves == (presets ? 1 : 0), "F12 input " + mask);
        Hotkeys.Capturing = Hotkeys.Panel.Press = Hotkeys.Store.Press = Hotkeys.Background.Press = false;
    }
    private static void Matrix()
    {
        for (int from = 0; from < 8; from++)
        for (int to = 0; to < 8; to++)
        {
            int installed = Backdrop.Installed;
            Start(from);
            State(from);
            Check(Harmony.Hooks.ContainsKey("ErgonomicWeightFunc") == ((from & 2) != 0), "cold hook isolation");
            State(to);
            State(from);
            Check(Backdrop.Installed - installed == (((from | to) & 1) != 0 ? 1 : 0), "install once");
            Workbench.Reset(unload: true);
            Check(Harmony.Hooks.Count == 0 && !BackgroundModule.Enabled && !StatsModule.Writes
                && !Panel.Open && !HideoutEntry.Enabled && Preset.Draft == null, "unload");
        }
        Check(Plugin.Errors == 0 && Plugin.Warnings == 0, "matrix exceptions");
    }
    private static void Pause()
    {
        Start(7);
        State(7);
        var draft = Preset.Draft;
        Workbench.Close();
        Hotkeys.Recall.Press = Hotkeys.Store.Press = Hotkeys.Background.Press = true;
        Frame();
        Hotkeys.Recall.Press = Hotkeys.Store.Press = Hotkeys.Background.Press = false;
        Check(Preset.Showing && RangeTrial.Loading && HideoutView.Still, "outside editor");
        Set(5); Frame();
        Check(Preset.Showing && RangeTrial.Loading && HideoutView.Still, "stats switch must not reset other modules");
        Set(1); Frame();
        Check(!Preset.Showing && !RangeTrial.Loading && HideoutView.Still && draft == Preset.Draft, "suspend draft");
        Set(4); Frame();
        Check(!HideoutView.Still && !RangeTrial.Loading && draft == Preset.Draft, "resume without delayed draw");
        Set(0); Frame();
        Workbench.Reset();
        Check(Preset.Draft == null, "paused logout");
        Workbench.Reset(unload: true);
    }
    private static void Runtime()
    {
        var rig = new ProceduralWeaponAnimation();
        var remote = new ProceduralWeaponAnimation();
        remote.Shootingg._firearmController._player.IsYourPlayer = false;
        UObject.Rigs = new[] { remote, rig };
        var shot = rig.Shootingg;
        var gun = shot._firearmController;
        var hand = shot.HandRotationRecoilEffect;
        var animator = gun._firearmsAnimator;
        Start(5);
        static bool Near(float a, float b) => Math.Abs(a - b) < .0001f;
        for (int i = 0; i < 5; i++)
        {
            Set(7); Frame();
            Harmony.Invoke("AddRecoilForce", shot.NewShotRecoil);
            Check(Near(hand.Damping, .83f) && Near(hand.ReturnSpeed, 2.75f) && Near(shot.Spread, 9)
                && Near(shot.RecoilProcessValues[4].IntensityMultiplicator, -.032f)
                && shot.NewShotRecoil.RecoilStableShotIndex == 3, "apply current recoil");
            Check(Near(rig._aimingSpeed, 2.4f) && Near(animator.Draw, 1.1f) && Near(rig._ergonomicWeight, 2.7f), "apply current handling");
            Set(5); Frame();
            Harmony.Invoke("AddRecoilForce", shot.NewShotRecoil);
            Harmony.Invoke("CalculateRecoilParameters", shot);
            Harmony.Invoke("UpdateWeaponVariables", rig);
            Harmony.Invoke("SetAnimatorAndProceduralValues", gun);
            Check(Near(hand.Damping, .85f) && Near(hand.ReturnSpeed, 2.5f) && Near(shot.Spread, 10)
                && Near(shot.RecoilProcessValues[4].IntensityMultiplicator, -.04f)
                && shot.NewShotRecoil.RecoilStableShotIndex == 4, "restore current recoil and gate callbacks");
            Check(Near(rig._aimingSpeed, 2) && Near(rig._aimSwayBlender.Speed, .5f) && Near(animator.Draw, 1)
                && Near(gun._player.PlayerAnimator.Draw, 1) && Near(animator.Reload, 1.25f) && Near(rig._ergonomicWeight, 3), "restore handling");
            Check(Near(remote._aimingSpeed, 2) && Near(remote.Shootingg.HandRotationRecoilEffect.Damping, .85f), "remote player");
        }
        Set(7); Frame();
        rig._aimingSpeed = 3;
        animator.Draw = 1.5f;
        Set(0); Frame();
        Check(Near(rig._aimingSpeed, 3) && Near(animator.Draw, 1.5f), "do not undo a newer animation rate");
        Workbench.Reset(unload: true);
        UObject.Rigs = Array.Empty<ProceduralWeaponAnimation>();
    }
    private static void Failures()
    {
        File.WriteAllText(PathName, "{bad json}");
        Start(5); State(5);
        Check(Plugin.Errors == 0, "disabled stats must not parse rules");
        Set(7); Frame(); Frame();
        Check(Plugin.Errors == 1 && BackgroundModule.Enabled && HideoutEntry.Enabled && !StatsModule.Writes, "invalid rules isolated");
        File.WriteAllText(PathName, Json);
        State(5); State(7);
        Workbench.Reset(unload: true);
        Backdrop.FailInstall = true;
        Start(7); Frame();
        Check(Plugin.Errors == 2 && !BackgroundModule.Enabled && StatsModule.Writes && HideoutEntry.Enabled, "scene install isolated");
        Backdrop.FailInstall = false;
        State(6); State(7);
        Backdrop.FailCycle = Hotkeys.Background.Press = Hotkeys.Store.Press = true;
        int saves = Preset.Saves;
        Frame();
        Check(Plugin.Warnings == 1 && Preset.Saves == saves + 1 && Panel.Open, "frame exception isolated");
        Backdrop.FailCycle = Hotkeys.Background.Press = Hotkeys.Store.Press = false;
        Backdrop.FailClose = true;
        Workbench.Close();
        Check(Plugin.Warnings == 2 && !Panel.Open, "cleanup exception isolated");
        Backdrop.FailClose = false;
        Workbench.Reset(unload: true);
        File.WriteAllText(PathName, "{\"ApplyInGame\":false}");
        Start(2); Frame();
        Check(!StatsModule.Writes && Panel.Open && !Harmony.Hooks.ContainsKey("ErgonomicWeightFunc"), "preview-only");
        Workbench.Reset(unload: true);
    }
    public static void Main()
    {
        try
        {
            File.WriteAllText(PathName, Json);
            Matrix(); Pause(); Runtime(); Failures();
            Console.WriteLine($"PASS: {checks} simulated module checks: 8 x 8 transitions, live stats, pause/logout, input, failure isolation");
        }
        finally { File.Delete(PathName); } // Only this unique test fixture inside obj/.
    }
}
