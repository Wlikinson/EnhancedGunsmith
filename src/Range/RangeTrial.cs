using System;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using Il2CppSystem.Threading;
using Il2CppSystem.Threading.Tasks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EnhancedGunsmith;

// One main-thread request at a time. Never intercept a slot key or complete a switch
// from an asynchronous continuation: the player may already have left the range.
internal sealed class RangeTrial
{
    private static RangeTrial current;
    private enum Stage { Loading, Drawing, Held }
    private Stage stage;
    private HideoutPlayerOwner owner;
    private HideoutPlayer player;
    private InventoryController range;
    private Weapon weapon;
    private IntPtr originalHands, pool;
    private float deadline;
    private int rounds;
    private Task load;
    private CancellationTokenSource cancel;

    internal static void Clear()
    {
        var request = current;
        current = null;
        // After SetInHands the native process owns the item and its parent chain. Never
        // detach it mid-animation. ReleaseShootingRangeInventory already empties hands.
        if (request?.cancel == null) return;
        try
        {
            if (request.load != null && !request.load.IsCompleted) request.cancel.Cancel();
            request.cancel.Dispose();
        }
        catch (Exception e)
        {
            Plugin.Warn("range-cancel", e);
        }
    }

    internal static void Tick(bool pressed, bool listen)
    {
        if (current == null && !pressed) return;
        try
        {
            if (current != null)
            {
                current.Update(pressed, listen);
                return;
            }
            if (!listen) return;
            var local = Object.FindFirstObjectByType<HideoutPlayerOwner>();
            if (!local || !local.InShootingRange || local.IsGuest || !local.HideoutPlayer) return;
            var p = local.HideoutPlayer;
            if (!p.IsYourPlayer || string.IsNullOrEmpty(p.ProfileId)) return;
            if (!Preset.BelongsTo(p.ProfileId))
            {
                if (Preset.Stored) Preset.Clear();
                Workbench.Notify(Language.Pick($"请先在预设编辑器按 {Hotkeys.Store.Label} 暂存本存档的武器",
                    $"Press {Hotkeys.Store.Label} in the preset editor to store a build for this profile first."), warning: true);
                return;
            }
            current = new RangeTrial { owner = local, player = p, range = p.ShootingRangeInventory };
            current.Begin();
        }
        catch (Exception e)
        {
            Clear();
            Plugin.Warn("range", e);
            Workbench.Notify(Language.Pick("靶场试用未完成，请查看 BepInEx 日志", "Range trial failed. Check the BepInEx log."), warning: true);
        }
    }

    private static void Stop(string reason)
    {
        Clear();
        Workbench.Notify(reason, warning: true);
    }

    private bool SameRange()
    {
        if (!owner || !owner.isActiveAndEnabled || !owner.InShootingRange || owner.IsGuest || !player
            || owner.HideoutPlayer != player || !player.IsYourPlayer || player.IsUpdateHideoutPlayerInventoryInProgress
            || range == null || player.ShootingRangeInventory?.Pointer != range.Pointer
            || player.InventoryController?.Pointer != range.Pointer || !Preset.BelongsTo(player.ProfileId)) return false;
        var original = player.OriginalInventory;
        var equipment = range.Inventory?.Equipment;
        var saved = original?.Inventory?.Equipment;
        return original != null && original.Pointer != range.Pointer && saved != null && equipment != null
            && saved.Pointer != equipment.Pointer;
    }

    private bool CanSwitch()
    {
        static bool Blocked(string reason)
        {
            Plugin.Logger.LogInfo($"[EG:range] blocked={reason}");
            return false;
        }
        if (!owner.FirstPersonMode || GamePlayerOwner.IgnoreInput || !Application.isFocused || Time.timeScale <= 0f
            || player.IsInventoryOpened) return Blocked("input");
        if (player.IsInPatrol || player.IsSprintEnabled || player.IsAI || !player.StateIsSuitableForHandInput
            || (player.IsInBufferZone && !player.CanManipulateWithHandsInBufferZone)) return Blocked("stance");
        if (player.ProcessStatus != Player.EProcessStatus.None || player.ScheduledProcess != null
            || range.IsChangingWeapon || player.LeftHandController?.InAction != false) return Blocked("process");
        var move = player.MovementContext;
        if (move == null || move.BlockFirearms || move.IsInMountedState || move.IsStationaryWeaponInHands)
            return Blocked("movement");
        var hands = player.HandsController;
        if (!hands || hands.Destroyed || !hands.CanRemove() || hands.InCanNotBeInterruptedOperation()
            || hands.IsInInteractionStrictCheck()) return Blocked("hands");
        var gun = hands.TryCast<Player.FirearmController>();
        if (gun) return (!gun.IsTriggerPressed && !gun.IsInReloadOperation() && !gun.IsInRemoveOperation()) || Blocked("firearm");
        return hands.TryCast<Player.EmptyHandsController>() || hands.TryCast<Player.KnifeController>() || Blocked("item");
    }

    private void Begin()
    {
        if (!SameRange())
        {
            Stop(Language.Pick("靶场独立库存尚未就绪，请稍后重试", "Range inventory not ready. Try again shortly."));
            return;
        }
        if (!CanSwitch())
        {
            Stop(Language.Pick("请面向靶位，等待当前动作结束后再试", "Face the targets and finish your current action, then try again."));
            return;
        }
        originalHands = player.HandsController.Pointer;
        weapon = Preset.CopyStored(player.ProfileId);
        string error = RangeWeapon.Prepare(weapon, range, out rounds);
        if (error != null)
        {
            Stop(error);
            return;
        }
        Preset.Release();
        deadline = Time.unscaledTime + 30f;
        cancel = new CancellationTokenSource();
        load = RangeWeapon.Load(weapon, cancel.Token, out pool);
        Plugin.Logger.LogInfo($"[EG:range] loading tpl={weapon.StringTemplateId} rounds={rounds}");
        if (!load.IsCompleted) Workbench.Notify(Language.Pick("正在加载靶场试用枪…", "Loading trial weapon..."));
    }

    private void Update(bool pressed, bool listen)
    {
        if (stage == Stage.Held)
        {
            // The next native slot selection owns the entire holster/draw transition.
            if (!owner || !owner.InShootingRange || !player || player.HandsController?.Item?.Pointer != weapon.Pointer
                || player.ShootingRangeInventory?.Pointer != range.Pointer)
            {
                Clear();
                return;
            }
            if (pressed && listen && SameRange() && CanSwitch())
            {
                // Also allow a player who brought no weapons at all to stow the trial.
                player.SetEmptyHands((Callback<IEmptyHandsController>)null);
            }
            return;
        }
        if (!SameRange())
        {
            Clear();
            return;
        }
        if (stage == Stage.Drawing)
        {
            if (player.HandsController?.Item?.Pointer == weapon.Pointer)
            {
                stage = Stage.Held;
                Plugin.Logger.LogInfo($"[EG:range] held tpl={weapon.StringTemplateId} local={player.IsYourPlayer}");
                Workbench.Notify(Language.Pick($"已取出试用枪（{rounds} 发）— 原武器键切枪，{Hotkeys.Store.Label} 收起",
                    $"Trial ready ({rounds} rounds). Use a weapon key to switch or {Hotkeys.Store.Label} to stow."));
            }
            else if (player.ProcessStatus == Player.EProcessStatus.None || Time.unscaledTime > deadline)
            {
                Stop(Language.Pick("未取出试用枪，已保留游戏当前的持枪状态",
                    "Could not draw the trial weapon. Your current equipment is unchanged."));
            }
            return;
        }

        if (!listen || !CanSwitch() || player.HandsController.Pointer != originalHands)
        {
            Stop(Language.Pick("操作状态已改变，已取消试用加载", "Action changed. Trial loading canceled."));
            return;
        }
        if (Time.unscaledTime > deadline)
        {
            Stop(Language.Pick("靶场试用资源加载超时，请重试", "Trial weapon load timed out. Try again."));
            return;
        }
        if (!load.IsCompleted) return;
        if (load.IsFaulted || load.IsCanceled || !RangeWeapon.Ready(weapon, pool))
        {
            if (load.IsFaulted) Plugin.Logger.LogWarning($"[EG:range] {load.Exception}");
            Stop(Language.Pick("试用枪模型未就绪，未切换武器", "Trial model not ready. Weapon unchanged."));
            return;
        }
        cancel.Dispose();
        cancel = null;
        load = null;
        if (weapon.Owner?.Pointer != range.Pointer || weapon.CheckAction(null).Failed)
        {
            Stop(Language.Pick("试用枪状态已变化，未切换武器", "Trial state changed. Weapon unchanged."));
            return;
        }

        // Use the typed local firearm process. SetInHands(Item, ...) is for an existing
        // inventory binding and would fall back to the player's first reachable weapon.
        player.StopBlindFire();
        player.RemoveLeftHandItem(2f);
        player.RaiseHandsChanging();
        // Event subscribers may have started their own handoff or closed the scene.
        if (current != this) return;
        if (!SameRange() || player.HandsController?.Pointer != originalHands
            || player.ProcessStatus != Player.EProcessStatus.None || player.ScheduledProcess != null || range.IsChangingWeapon)
        {
            Clear();
            return;
        }
        stage = Stage.Drawing;
        deadline = Time.unscaledTime + 12f;
        player.SetInHands(weapon, (Callback<IFirearmHandsController>)null);
    }
}
