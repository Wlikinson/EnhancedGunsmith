using System;
using EFT;
using EFT.Animations;
using EFT.InventoryLogic;
using HarmonyLib;

namespace EnhancedGunsmith;

// Effective ergonomics and two independent animation rates: procedural ADS and Animator SpeedDraw.
internal static class Handling
{
    // 48982 constructor default, overridden by the local animation rig when available.
    internal static float AimSwayStart { get; private set; } = 3f;
    private static string lastErgoMessage;
    private static string lastAnimMessage;

    // Remember values, not Unity objects. Do not overwrite a newer native or modded
    // animation rate on a live disable, or reuse a value after the rig changes guns.
    private readonly record struct Rate(IntPtr Owner, string Weapon, float Before, float After)
    {
        internal bool Matches(IntPtr owner, string weapon, float value) =>
            Owner == owner && Weapon == weapon && Math.Abs(value - After) < .0001f;
    }
    private static Rate aim, draw;

    internal static void Refresh(Player.FirearmController gun, ProceduralWeaponAnimation rig)
    {
        var weapon = gun.Item;
        if (rig._firearmAnimationData?.Weapon?.Pointer != weapon.Pointer) return;
        if (!StatsModule.Writes)
        {
            if (aim.Matches(rig.Pointer, weapon.Id, rig._aimingSpeed))
            {
                rig._aimingSpeed = aim.Before;
                if (rig._aimSwayBlender != null) rig._aimSwayBlender.Speed = rig.SwayFalloff / aim.Before;
            }
            var animator = gun._firearmsAnimator;
            if (animator != null && draw.Owner == gun.Pointer && draw.Matches(gun.Pointer, weapon.Id,
                animator.GetAnimatorParameter(AnimationControllerParametersTable.FLOAT_SPEEDDRAW)))
            {
                float reload = animator.GetAnimatorParameter(AnimationControllerParametersTable.FLOAT_SPEEDRELOAD);
                if (float.IsFinite(reload) && reload > 0)
                {
                    animator.SetSpeedParameters(reload, draw.Before);
                    gun._player.MovementContext?.PlayerAnimator?.SetSpeedParameters(reload, draw.Before);
                }
            }
        }
        else
        {
            AfterWeaponVariables(rig);
            AfterAnimatorValues(gun);
        }

        gun.RecalculateErgonomic();
        rig._ergonomicWeight = gun.ErgonomicWeight;
        rig.UpdateSwayFactors();
    }

    internal static void Clear()
    {
        AimSwayStart = 3f;
        aim = draw = default;
        lastErgoMessage = null;
        lastAnimMessage = null;
    }

    internal static void Install(Harmony harmony)
    {
        // ErgonomicWeightFunc is invoked by Deferred<float> on FirearmController whenever
        // ergonomics or weight changes, feeding both Physical.Aim stamina drain and PWA sway.
        harmony.Patch(
            AccessTools.DeclaredMethod(typeof(Player.FirearmController), nameof(Player.FirearmController.ErgonomicWeightFunc)),
            postfix: new HarmonyMethod(typeof(Handling), nameof(AfterErgonomicWeight)));

        if (!StatsModule.Configured.EnableAnimSpeed)
        {
            return;
        }

        // UpdateWeaponVariables recomputes _aimingSpeed from scratch on every weapon change.
        harmony.Patch(
            AccessTools.DeclaredMethod(typeof(ProceduralWeaponAnimation), nameof(ProceduralWeaponAnimation.UpdateWeaponVariables)),
            postfix: new HarmonyMethod(typeof(Handling), nameof(AfterWeaponVariables)));

        // SetAnimatorAndProceduralValues writes SpeedDraw to FirearmsAnimator and PlayerAnimator.
        harmony.Patch(
            AccessTools.DeclaredMethod(typeof(Player.FirearmController), nameof(Player.FirearmController.SetAnimatorAndProceduralValues)),
            postfix: new HarmonyMethod(typeof(Handling), nameof(AfterAnimatorValues)));
    }

    private static void AfterErgonomicWeight(Player.FirearmController __instance, ref float __result)
    {
        try
        {
            if (!StatsModule.Writes || __instance == null)
            {
                return;
            }

            var player = __instance._player;
            if (!player || !player.IsYourPlayer)
            {
                return;
            }

            var weapon = __instance.Item;
            if (weapon == null || !float.IsFinite(__result))
            {
                return;
            }

            float raw = __result;
            if (!StatsModule.Configured.TryEvaluateSingle(Stat.ErgonomicWeight, raw, Recoil.Mounted(weapon),
                    out float effective, out int hits, weapon.RecoilBase))
            {
                return;
            }

            __result = effective;
            if (!StatsModule.Configured.Diagnostics)
            {
                return;
            }

            string msg =
                $"[EG:ergo] tpl={weapon.StringTemplateId} hits={hits} weight={weapon.TotalWeight:0.###} "
                + $"paperErgo={weapon.ErgonomicsTotal:0.##} evoErgo={raw:0.####}->{effective:0.####}";
            if (msg != lastErgoMessage)
            {
                Plugin.Logger.LogInfo(lastErgoMessage = msg);
            }
        }
        catch (Exception e)
        {
            Plugin.Warn("ergo", e);
        }
    }

    private static void AfterWeaponVariables(ProceduralWeaponAnimation __instance)
    {
        try
        {
            if (!StatsModule.Writes || !StatsModule.Configured.EnableAnimSpeed || __instance == null)
            {
                return;
            }

            var shot = __instance.Shootingg;
            var controller = shot?._firearmController;
            if (!controller || !controller._player || !controller._player.IsYourPlayer)
            {
                return;
            }

            float threshold = __instance.AimSwayStartsThreshold;
            if (float.IsFinite(threshold) && threshold > 0f) AimSwayStart = threshold;
            var active = shot._weapon;
            if (active == null || active.IsUnderbarrelWeapon)
            {
                return;
            }

            // Match the game's early return. If no data was bound this call didn't reset
            // _aimingSpeed, so multiplying the previous frame's value would compound.
            var weapon = __instance._firearmAnimationData?.Weapon;
            if (weapon == null || active.Item?.Pointer != weapon.Pointer
                || !StatsModule.Configured.TryEvaluateSingle(Stat.AimingSpeed, 1f, Recoil.Mounted(weapon),
                    out float mult, out int hits, weapon.RecoilBase))
            {
                return;
            }

            // 48982 AimingLerpSpeed already multiplies _aimingSpeed by the curve's
            // InSpeedMultiplier. Changing both would square the advertised ADS boost.
            // Keep the native curve, ADS-out timing and the shared template intact.
            float rawSpeed = __instance._aimingSpeed;
            // A stopped or nonstandard animation must not jump to our absolute guard
            // and exceed the relative limit already applied to the multiplier.
            if (!(rawSpeed is >= 0.1f and <= 20f)) return;
            float nextSpeed = Math.Clamp(rawSpeed * mult, 0.1f, 20f);
            aim = new Rate(__instance.Pointer, weapon.Id, rawSpeed, nextSpeed);
            __instance._aimingSpeed = nextSpeed;
            if (__instance._aimSwayBlender != null && nextSpeed > 0.001f)
            {
                __instance._aimSwayBlender.Speed = __instance.SwayFalloff / nextSpeed;
            }

            if (!StatsModule.Configured.Diagnostics)
            {
                return;
            }

            string msg =
                $"[EG:anim] tpl={weapon.StringTemplateId} kind=aim hits={hits} mult={mult:0.###} "
                + $"aimSpeed={rawSpeed:0.####}->{nextSpeed:0.####} animatorAim={weapon.WithAnimatorAiming}";
            if (msg != lastAnimMessage)
            {
                Plugin.Logger.LogInfo(lastAnimMessage = msg);
            }
        }
        catch (Exception e)
        {
            Plugin.Warn("anim-aim", e);
        }
    }

    private static void AfterAnimatorValues(Player.FirearmController __instance)
    {
        try
        {
            if (!StatsModule.Writes || !StatsModule.Configured.EnableAnimSpeed || __instance == null)
            {
                return;
            }

            var player = __instance._player;
            if (!player || !player.IsYourPlayer)
            {
                return;
            }

            var movement = player.MovementContext;
            if (movement == null
                || movement.PhysicalConditionIs(EPhysicalCondition.LeftArmDamaged)
                || movement.PhysicalConditionIs(EPhysicalCondition.RightArmDamaged))
            {
                return;
            }

            var weapon = __instance.Item;
            var animator = __instance._firearmsAnimator;
            if (weapon == null || animator == null)
            {
                return;
            }

            if (!StatsModule.Configured.TryEvaluateSingle(Stat.DrawSpeed, 1f, Recoil.Mounted(weapon),
                    out float mult, out int hits, weapon.RecoilBase))
            {
                return;
            }

            float reload = animator.GetAnimatorParameter(AnimationControllerParametersTable.FLOAT_SPEEDRELOAD);
            float baseDraw = animator.GetAnimatorParameter(AnimationControllerParametersTable.FLOAT_SPEEDDRAW);
            // SetSpeedParameters writes both channels. Never guess a reload speed if the
            // animator is not ready or has temporarily stopped an action.
            if (!float.IsFinite(reload) || reload <= 0 || !(baseDraw is >= 0.5f and <= 3.5f))
            {
                return;
            }

            float nextDraw = Math.Clamp(baseDraw * mult, 0.5f, 3.5f);
            draw = new Rate(__instance.Pointer, weapon.Id, baseDraw, nextDraw);
            animator.SetSpeedParameters(reload, nextDraw);
            movement.PlayerAnimator?.SetSpeedParameters(reload, nextDraw);

            if (!StatsModule.Configured.Diagnostics)
            {
                return;
            }

            string msg =
                $"[EG:anim] tpl={weapon.StringTemplateId} kind=draw hits={hits} mult={mult:0.###} "
                + $"speedDraw={baseDraw:0.###}->{nextDraw:0.###} reload={reload:0.###}";
            if (msg != lastAnimMessage)
            {
                Plugin.Logger.LogInfo(lastAnimMessage = msg);
            }
        }
        catch (Exception e)
        {
            Plugin.Warn("anim-draw", e);
        }
    }
}
