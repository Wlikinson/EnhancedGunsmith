// Narrow doubles for the dispatcher and the three shipping modules. The offline
// suite separately checks real BepInEx serialization and the 48982 interop build.
using System;
using System.Collections.Generic;
using System.Reflection;
using EFT;
using EFT.Animations;
using EFT.Animations.NewRecoil;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using UObject = UnityEngine.Object;

namespace BepInEx.Configuration
{
    class ConfigEntry<T>(T value) { public T Value = value; }
    class ConfigFile
    {
        public ConfigEntry<T> Bind<T>(string section, string key, T value, string help) => new(value);
    }
}
namespace EnhancedGunsmith
{
    static class MenuText
    {
        internal const string Modules = "Modules";
        internal static BepInEx.Configuration.ConfigEntry<T> Bind<T>(BepInEx.Configuration.ConfigFile file,
            string section, string key, string name, T value, string zh, string en) => file.Bind(section, key, value, en);
    }
}
namespace HarmonyLib
{
    static class AccessTools { public static string DeclaredMethod(Type t, string name) => name; }
    class HarmonyMethod(Type t, string name)
    {
        public MethodInfo Handler = t.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
    }
    class Harmony(string id)
    {
        public static readonly Dictionary<string, (string owner, MethodInfo handler)> Hooks = new();
        public void Patch(string name, HarmonyMethod prefix = null, HarmonyMethod postfix = null) =>
            Hooks.Add(name, (id, (prefix ?? postfix).Handler));
        public void UnpatchSelf()
        {
            foreach (var pair in Hooks) if (pair.Value.owner == id) Hooks.Remove(pair.Key);
        }
        public static void Invoke(string name, params object[] args)
        {
            if (Hooks.TryGetValue(name, out var patch)) patch.handler.Invoke(null, args);
        }
    }
}
namespace UnityEngine
{
    enum FindObjectsSortMode { None }
    class Object
    {
        static int serial;
        public IntPtr Pointer = ++serial;
        public static implicit operator bool(Object o) => o != null;
        public T TryCast<T>() where T : class => this as T;
        public static T FindFirstObjectByType<T>() => default;
        public static ProceduralWeaponAnimation[] Rigs = Array.Empty<ProceduralWeaponAnimation>();
        public static T[] FindObjectsByType<T>(FindObjectsSortMode sort) => Rigs as T[];
    }
    static class Time { public static float unscaledTime; }
}
namespace EFT.UI
{
    class EditBuildScreen : UObject
    {
        public bool isActiveAndEnabled = true;
        public Weapon Item = new();
        public CharacteristicsPanel _characteristics = new();
    }
    class CharacteristicsPanel : UObject
    {
        public Weapon _compareItem => null;
        public T GetComponentInParent<T>() => default;
        public void Show() { }
        public void OnCompareRequired() { }
        public void ResetCompare() { }
    }
}
namespace EFT.InventoryLogic
{
    class Mod : UObject { public string StringTemplateId = "0123456789abcdef01234567"; }
    class Stock : Mod { }
    class Weapon : Mod
    {
        public string Id = Guid.NewGuid().ToString();
        public bool Folded => false;
        public Mod[] Mods = { new() };
        public float TotalWeight = 4, ErgonomicsTotal = 50, RecoilBase = 200;
        public bool WithAnimatorAiming => false;
        public Template Template = new();
    }
    class Template
    {
        public float RecolDispersion = 10, RecoilCategoryMultiplierHandRotation = .2f, RecoilDampingHandRotation = .85f,
            RecoilReturnSpeedHandRotation = 2.5f, RecoilReturnPathDampingHandRotation = .48f, RecoilCamera = .04f, RecoilAngle = 90;
        public int RecoilStableIndexShot = 4;
    }
}
namespace EFT
{
    enum EPhysicalCondition { LeftArmDamaged, RightArmDamaged }
    static class AnimationControllerParametersTable { public const int FLOAT_SPEEDDRAW = 1, FLOAT_SPEEDRELOAD = 2; }
    class Animator
    {
        public float Reload = 1.25f, Draw = 1;
        public float GetAnimatorParameter(int key) => key == 1 ? Draw : Reload;
        public void SetSpeedParameters(float reload, float draw) => (Reload, Draw) = (reload, draw);
    }
    class Player : UObject
    {
        public bool IsYourPlayer = true;
        public FirearmController HandsController;
        public ProceduralWeaponAnimation ProceduralWeaponAnimation;
        public Player MovementContext => this;
        public Animator PlayerAnimator = new();
        public bool PhysicalConditionIs(EPhysicalCondition condition) => false;
        public class FirearmController : UObject
        {
            public bool Destroyed => false;
            public Player _player = new();
            public Weapon Item = new();
            public Animator _firearmsAnimator = new();
            public float ErgonomicWeight = 3;
            public void ErgonomicWeightFunc() { }
            public void SetAnimatorAndProceduralValues() { }
            public void RecalculateErgonomic()
            {
                object[] args = { this, 3f };
                Harmony.Invoke(nameof(ErgonomicWeightFunc), args);
                ErgonomicWeight = (float)args[1];
            }
        }
    }
}
namespace EFT.Animations
{
    class ProceduralWeaponAnimation : UObject
    {
        public ShotEffector Shootingg = new();
        public float _aimingSpeed = 2, AimSwayStartsThreshold = 3, _ergonomicWeight = 3, Speed = .5f, SwayFalloff = 1;
        public ProceduralWeaponAnimation _aimSwayBlender => this;
        public ProceduralWeaponAnimation _firearmAnimationData => this;
        public Weapon Weapon => Shootingg.Item;
        public ProceduralWeaponAnimation()
        {
            var gun = Shootingg._firearmController;
            gun._player.HandsController = gun;
            gun._player.ProceduralWeaponAnimation = this;
        }
        public void UpdateWeaponVariables() { }
        public void UpdateSwayFactors() { }
        public void InitWeaponData() { }
    }
    class NewRotationRecoilProcess : UObject
    {
        public float ReturnSpeed = 2.5f, Damping = .85f, CategoryIntensityMultiplier = .2f, ReturnTrajectoryDumping = .48f;
    }
}
namespace EFT.Animations.NewRecoil
{
    class NewRecoilShotEffect : UObject
    {
        public Player.FirearmController _firearmController;
        public int _autoFireShotIndex = 0, RecoilStableShotIndex = 4;
        public void AddRecoilForce() { }
    }
}
class ShotEffector
{
    public Player.FirearmController _firearmController = new();
    public NewRecoilShotEffect NewShotRecoil = new();
    public ShotEffector() => NewShotRecoil._firearmController = _firearmController;
    public ShotEffector _weapon => this;
    public ShotEffector _buffs => this;
    public ShotEffector AimingConfig => this;
    public ShotEffector CurrentRecoilEffect => this;
    public bool IsUnderbarrelWeapon => false;
    public Weapon Item => _firearmController.Item;
    public Template WeaponTemplate => Item.Template;
    public float RecoilConvergenceMult = 1, Spread = 10;
    public (float x, float y) RecoilSupression => (0, 0);
    public (float x, float y) DegreeRecoil => (0, 0);
    public class Channel(float value) { public float IntensityMultiplicator = value; }
    public Channel[] RecoilProcessValues = { null, null, null, new(.04f), new(-.04f) };
    public NewRotationRecoilProcess HandRotationRecoilEffect = new();
    public void CalculateBaseRecoilParameters(float a, float b, float c, object d) => Spread = c;
    public void SubscribeToWeapon() { }
    public void OnWeaponParametersChanged() { }
    public void CalculateRecoilParameters() { }
}
namespace EnhancedGunsmith
{
    static class Plugin
    {
        public const string Id = "mock";
        public static int Errors, Warnings;
        public static class Logger
        {
            public static void LogInfo(string text) { }
            public static void LogError(string text) => Errors++;
        }
        public static void Warn(string where, Exception e)
        {
            if (e.Message != "simulated fault") throw new Exception(where, e);
            Warnings++;
        }
    }
    static class Toast { public static void Show(string text, bool warning) { } }
    static class Hotkeys
    {
        public class Key { public bool Press; public bool Down() => Press; }
        public static Key Store = new(), Recall = new(), Background = new(), ResetPose = new(), Panel = new();
        public static bool Capturing;
        public static bool MenuOpen() => Capturing;
    }
    static class Backdrop
    {
        public static bool FailInstall, FailCycle, FailClose;
        public static int Late, Cycles, Poses, Installed;
        public static void Install(BepInEx.Configuration.ConfigFile cfg, Harmony owner)
        {
            if (FailInstall) throw new Exception("simulated fault");
            Installed++;
        }
        public static void Reset() { }
        public static void Close() { if (FailClose) throw new Exception("simulated fault"); }
        public static void SelectStill() { }
        public static void Cycle() { if (FailCycle) throw new Exception("simulated fault"); Cycles++; }
        public static void LateTick(EditBuildScreen editor) => Late++;
        public static void RequestReset(EditBuildScreen editor) => Poses++;
    }
    static class PreviewOrbit { public static bool Installed => true; }
    static class HideoutView
    {
        public static bool Still;
        public static bool Capture() => Still = true;
        public static void Clear() => Still = false;
    }
    static class HideoutEntry
    {
        public static bool Enabled;
        public static void Install(Harmony h) { }
        public static void Reset() { }
    }
    static class RangeTrial
    {
        public static bool Loading;
        public static void Clear() => Loading = false;
        public static void Tick(bool pressed, bool listen) { if (listen && pressed) Loading = true; }
    }
    static class Preset
    {
        public static bool Showing;
        public static int Saves;
        public static Weapon Draft;
        public static void Clear() { Release(); RangeTrial.Clear(); Draft = null; }
        public static void Release() => Showing = false;
        public static void Save(EditBuildScreen editor, Weapon weapon) { Draft = weapon; Saves++; }
        public static void Toggle() => Showing = !Showing;
        public static void Tick() { }
    }
    class Panel
    {
        public static bool Open;
        public bool Alive = true;
        public Panel(EditBuildScreen editor) { Open = true; }
        public void TickBlink() { }
        public void Render(Result current, Result? hover, float? marker) { }
        public void RefreshIconsIfNeeded(CharacteristicsPanel c) { }
        public void Show(bool visible) => Open = visible;
        public void Dispose() => Open = Alive = false;
    }
}
