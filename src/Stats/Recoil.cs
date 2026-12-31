using System;
using System.Collections.Generic;
using EFT.Animations;
using EFT.Animations.NewRecoil;
using EFT.InventoryLogic;
using HarmonyLib;
using static EnhancedGunsmith.Stat;

namespace EnhancedGunsmith;

internal static class Recoil
{
    // Remember which fields need reverting when the last matching attachment comes off.
    // No references to Unity objects, and no edits to shared template data.
    private static readonly Dictionary<IntPtr, (string id, int mask)> touched = new();
    private static string lastMessage;
    private static IntPtr stableEffect;
    private static string stableWeapon;

    internal static Result Resolve(Weapon weapon, bool restore = false)
    {
        var template = weapon.Template;
        float evoErgo = Rules.ComputeErgonomicWeight(weapon.TotalWeight, weapon.ErgonomicsTotal);
        float[] baseline =
        {
            template.RecolDispersion,
            template.RecoilCategoryMultiplierHandRotation,
            template.RecoilDampingHandRotation,
            template.RecoilReturnSpeedHandRotation,
            template.RecoilReturnPathDampingHandRotation,
            template.RecoilCamera,
            evoErgo,
            1f,
            1f,
            template.RecoilStableIndexShot
        };
        if (restore) return new Result(baseline, baseline, 0, 0, 1f);
        return StatsModule.Configured.Evaluate(baseline, Mounted(weapon), weapon.RecoilBase);
    }

    internal static IEnumerable<string> Mounted(Weapon weapon)
    {
        // Match EFT's folded-stock filter, including stock-class children. Use the IL2CPP cast.
        bool folded = weapon.Folded;
        IEnumerable<Mod> mods = weapon.Mods;
        foreach (var mod in mods)
        {
            if (mod != null && (!folded || mod.TryCast<Stock>() == null))
            {
                yield return mod.StringTemplateId;
            }
        }
    }

    internal static void Clear()
    {
        touched.Clear();
        lastMessage = null;
        stableEffect = IntPtr.Zero;
        stableWeapon = null;
    }

    private static void BeforeBurst(NewRecoilShotEffect __instance)
    {
        try
        {
            if (!StatsModule.Writes || __instance == null || __instance._autoFireShotIndex != 0)
            {
                return;
            }
            var controller = __instance._firearmController;
            if (!controller || !controller._player || !controller._player.IsYourPlayer)
            {
                return;
            }
            var shot = controller._player.ProceduralWeaponAnimation?.Shootingg;
            var active = shot?._weapon;
            if (active == null || active.IsUnderbarrelWeapon || shot.NewShotRecoil?.Pointer != __instance.Pointer)
            {
                return;
            }
            var weapon = active.Item?.TryCast<Weapon>();
            if (weapon == null)
            {
                return;
            }

            int baseline = weapon.Template.RecoilStableIndexShot;
            bool modified = StatsModule.Configured.TryEvaluateSingle(RecoilStableIndexShot, baseline, Mounted(weapon),
                out float value, out _) && value != baseline;
            if (modified || (stableEffect == __instance.Pointer && stableWeapon == weapon.Id))
            {
                __instance.RecoilStableShotIndex = (int)value;
                stableEffect = modified ? __instance.Pointer : IntPtr.Zero;
                stableWeapon = modified ? weapon.Id : null;
                if (StatsModule.Configured.Diagnostics)
                {
                    Plugin.Logger.LogInfo($"[EG:stable] tpl={weapon.StringTemplateId} index={baseline}->{value}");
                }
            }
        }
        catch (Exception e)
        {
            Plugin.Warn("stable-index", e);
        }
    }

    internal static void Install(Harmony harmony)
    {
        var after = new HarmonyMethod(typeof(Recoil), nameof(AfterEffector));
        string[] effectorMethods =
        {
            nameof(ShotEffector.SubscribeToWeapon),
            nameof(ShotEffector.OnWeaponParametersChanged),
            nameof(ShotEffector.CalculateRecoilParameters)
        };
        foreach (string name in effectorMethods)
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ShotEffector), name), postfix: after);
        }

        if (StatsModule.Configured.EnableStableIndexShot)
        {
            // Check the threshold before the game increments the counter, never change it mid-burst.
            harmony.Patch(AccessTools.DeclaredMethod(typeof(NewRecoilShotEffect), nameof(NewRecoilShotEffect.AddRecoilForce)),
                prefix: new HarmonyMethod(typeof(Recoil), nameof(BeforeBurst)));
        }

        // InitWeaponData writes spring parameters *after* SubscribeToWeapon.
        harmony.Patch(
            AccessTools.DeclaredMethod(typeof(ProceduralWeaponAnimation), nameof(ProceduralWeaponAnimation.InitWeaponData)),
            postfix: new HarmonyMethod(typeof(Recoil), nameof(AfterAnimation)));
    }

    private static void AfterAnimation(ProceduralWeaponAnimation __instance)
    {
        try
        {
            Apply(__instance.Shootingg);
        }
        catch (Exception e)
        {
            Plugin.Warn("animation", e);
        }
    }

    private static void AfterEffector(ShotEffector __instance)
    {
        try
        {
            Apply(__instance);
        }
        catch (Exception e)
        {
            Plugin.Warn("effector", e);
        }
    }

    internal static void Refresh(ShotEffector shot)
    {
        bool restore = !StatsModule.Writes;
        if (restore && stableEffect != IntPtr.Zero && shot.NewShotRecoil?.Pointer == stableEffect
            && shot._weapon?.Item?.Id == stableWeapon && shot._weapon.Item.TryCast<Weapon>() is { } weapon)
        {
            shot.NewShotRecoil.RecoilStableShotIndex = weapon.Template.RecoilStableIndexShot;
        }
        Apply(shot, restore);
    }

    private static void Apply(ShotEffector shot, bool restore = false)
    {
        if ((!StatsModule.Writes && !restore) || shot == null)
        {
            return;
        }

        var controller = shot._firearmController;
        if (!controller || !controller._player || !controller._player.IsYourPlayer)
        {
            return;
        }

        var active = shot._weapon;
        if (active == null || active.IsUnderbarrelWeapon)
        {
            return;
        }

        var weapon = active.Item?.TryCast<Weapon>();
        var effect = shot.CurrentRecoilEffect;
        if (weapon == null || effect == null || shot._buffs == null)
        {
            return;
        }

        var hand = effect.HandRotationRecoilEffect;
        if (hand == null)
        {
            return;
        }

        var resolved = Resolve(weapon, restore);
        int currentMask = resolved.Mask & Rules.RecoilMask;

        var key = hand.Pointer;
        string id = weapon.Id;
        touched.TryGetValue(key, out var previous);
        int mask = currentMask | (previous.id == id ? previous.mask : 0);
        if (mask == 0)
        {
            touched.Remove(key);
            return;
        }

        bool Write(Stat stat) => (mask & (1 << (int)stat)) != 0;

        var modern = hand.TryCast<NewRotationRecoilProcess>();
        var camera = Write(RecoilCamera) ? effect.RecoilProcessValues : null;
        if (Write(RecoilCamera) && (camera == null || camera.Length < 5 || camera[3] == null || camera[4] == null))
        {
            throw new InvalidOperationException("Unexpected camera recoil layout");
        }

        // Retain the pending restore mask if any interop write throws.
        touched[key] = (id, mask);

        if (Write(RecolDispersion))
        {
            // Re-enter the game's base calculation, not ShotEffector. Null preserves its existing shot groups.
            effect.CalculateBaseRecoilParameters(
                shot._buffs.RecoilSupression.y,
                active.WeaponTemplate.RecoilAngle,
                resolved[RecolDispersion],
                null);
        }

        if (Write(RecoilReturnSpeedHandRotation))
        {
            hand.ReturnSpeed = resolved[RecoilReturnSpeedHandRotation] * shot.AimingConfig.RecoilConvergenceMult;
        }

        if (modern != null)
        {
            if (Write(RecoilDampingHandRotation))
            {
                modern.Damping = resolved[RecoilDampingHandRotation];
            }

            if (Write(RecoilCategoryMultiplierHandRotation))
            {
                modern.CategoryIntensityMultiplier = resolved[RecoilCategoryMultiplierHandRotation];
            }

            if (Write(RecoilReturnPathDampingHandRotation))
            {
                modern.ReturnTrajectoryDumping = resolved[RecoilReturnPathDampingHandRotation];
            }
        }

        if (camera != null)
        {
            camera[3].IntensityMultiplicator = resolved[RecoilCamera];
            camera[4].IntensityMultiplicator = -resolved[RecoilCamera];
        }

        if (currentMask == 0)
        {
            touched.Remove(key);
        }
        else
        {
            touched[key] = (id, currentMask);
        }

        if (!StatsModule.Configured.Diagnostics)
        {
            return;
        }

        var range = effect.DegreeRecoil;
        string message =
            $"[EG:apply] tpl={weapon.StringTemplateId} hits={resolved.Matches} new={modern != null} "
            + $"base={weapon.RecoilBase:0.##} bias={resolved.Factor:0.####} "
            + $"disp={resolved[RecolDispersion]:0.####} range=({range.x:0.###},{range.y:0.###}) "
            + $"damping={hand.Damping:0.####} speed={hand.ReturnSpeed:0.####}";
        if (modern != null)
        {
            message += $" category={modern.CategoryIntensityMultiplier:0.####} path={modern.ReturnTrajectoryDumping:0.####}";
        }

        if (camera != null)
        {
            message += $" camera=({camera[3].IntensityMultiplicator:0.####},{camera[4].IntensityMultiplicator:0.####})";
        }

        if (message != lastMessage)
        {
            Plugin.Logger.LogInfo(lastMessage = message);
        }
    }
}
