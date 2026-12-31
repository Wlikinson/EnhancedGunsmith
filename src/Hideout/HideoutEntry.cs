using System;
using EFT;
using EFT.Hideout;
using EFT.UI;
using EFT.UI.Screens;
using HarmonyLib;

namespace EnhancedGunsmith;

internal static class HideoutEntry
{
    // InteractionButton localizes this key itself (ch: 编辑预设, en: EDIT BUILD).
    private const string EditBuild = "Editbuild";
    private const string ResumeZh = "继续编辑暂存预设", ResumeEn = "Resume Stored Preset";

    // Screen creation may be queued. Correlate by the unique source ID, not by the next
    // screen to open or the weapon template. Never keep a reference to a trial or editor item.
    private static (string Item, string Snapshot, float Started) pending;
    private static string skipPickerId;
    private static bool resumeEnabled;
    private static int generation;
    private static bool enabled;

    internal static bool Enabled
    {
        get => enabled;
        set
        {
            enabled = value;
            if (!value) Reset();
        }
    }

    internal static void Reset()
    {
        generation++;
        skipPickerId = null;
        // A native screen may already be queued with our detached item as its body.
        // Keep only the ID needed to reject that request on delivery, even after re-enable.
        pending.Snapshot = null;
    }

    internal static void Install(Harmony harmony)
    {
        // Only the first-person area's action list, not the crafting panel's AreaData overload.
        var target = AccessTools.DeclaredMethod(typeof(InteractionContextHelper),
            nameof(InteractionContextHelper.GetAvailableActions), new[] { typeof(HideoutPlayerOwner), typeof(HideoutArea) });
        harmony.Patch(target, postfix: new HarmonyMethod(typeof(HideoutEntry), nameof(Append)));
        // Keep the ordinary preset browser available even if another mod conflicts here.
        resumeEnabled = false;
        try
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(EditBuildScreen), nameof(EditBuildScreen.Show),
                    new[] { typeof(EditBuildScreen.EditBuildScreenController) }),
                prefix: new HarmonyMethod(typeof(HideoutEntry), nameof(BeforeShow)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(EditBuildScreen), nameof(EditBuildScreen.OpenSelectBodyWindow),
                    new[] { typeof(bool) }),
                prefix: new HarmonyMethod(typeof(HideoutEntry), nameof(BeforePicker)));
            resumeEnabled = true;
        }
        catch (Exception e)
        {
            Plugin.Warn("hideout-resume-disabled", e);
        }
    }

    private static bool CanEdit(HideoutPlayerOwner owner, HideoutArea area)
    {
        if (!area || !owner || owner.IsGuest || owner.InShootingRange)
        {
            return false;
        }

        var data = area.Data;
        return data != null && data.Template.Type == EAreaType.Workbench && data.CurrentLevel > 0
            && data.Enabled && owner.AvailableForInteractions;
    }

    private static string ResumeProfile(HideoutPlayerOwner owner)
    {
        var player = owner.HideoutPlayer;
        if (!player || !player.IsYourPlayer) return null;
        string id = player.ProfileId;
        return Preset.BelongsTo(id) ? id : null;
    }

    private static void Append(HideoutPlayerOwner __0, HideoutArea __1, AvailableInteractionState __result)
    {
        try
        {
            if (!Enabled) return;
            int menu = generation;
            var actions = __result?.Actions;
            if (actions == null || actions.Count == 0 || !CanEdit(__0, __1))
            {
                return;
            }

            bool hasResume = false, hasBrowser = false;
            for (int i = 0; i < actions.Count; i++)
            {
                string name = actions[i]?.Name;
                hasResume |= name is ResumeZh or ResumeEn;
                hasBrowser |= name == EditBuild;
            }

            // Keep the game's default action. One wheel step from it normally reaches the draft.
            if (resumeEnabled && !hasResume && Preset.Stored && ResumeProfile(__0) != null)
            {
                actions.Add(new InteractionAction
                {
                    Name = Language.Pick(ResumeZh, ResumeEn),
                    Action = (Action)(() => Open(__0, __1, menu, resume: true))
                });
            }
            if (!hasBrowser)
            {
                actions.Add(new InteractionAction
                {
                    Name = EditBuild,
                    Action = (Action)(() => Open(__0, __1, menu, resume: false))
                });
            }
        }
        catch (Exception e)
        {
            Plugin.Warn("hideout-actions", e);
        }
    }

    private static void Open(HideoutPlayerOwner owner, HideoutArea area, int menu, bool resume)
    {
        try
        {
            if (!Enabled || menu != generation || !CanEdit(owner, area) || EftScreenManager.Instance.CheckCurrentScreen(EEftScreenType.EditBuild))
            {
                return;
            }

            // Use the same main-menu handler as EditWeaponBuild. As in the taskbar command,
            // null opens the preset browser without cloning or equipping the held weapon.
            var ui = ItemUiContext.Instance;
            var show = ui ? ui.OnShowWeaponBuildsField : null;
            if (show == null)
            {
                Workbench.Notify(Language.Pick("预设编辑器尚未就绪，请稍后重试", "Preset editor not ready. Try again shortly."), warning: true);
                return;
            }
            if (resume)
            {
                string id = ResumeProfile(owner);
                if (id == null)
                {
                    Workbench.Notify(Language.Pick("当前存档没有暂存预设，请重新看向工作台",
                        "No stored build for this profile. Look at the workbench again."), warning: true);
                    return;
                }
                if (owner.HideoutPlayer.IsUpdateHideoutPlayerInventoryInProgress)
                {
                    Workbench.Notify(Language.Pick("藏身处库存更新中，请稍后再试",
                        "Hideout inventory updating. Try again shortly."), warning: true);
                    return;
                }

                string snapshot = Preset.StoredId;
                float now = UnityEngine.Time.unscaledTime;
                // Don't replace a queued request on a double click. Allow a retry if the
                // native menu ignored the event and never delivered a controller.
                if (pending.Item != null && pending.Snapshot == snapshot && now - pending.Started < 2f) return;
                var source = Preset.CopyStored(id);
                if (source == null || string.IsNullOrEmpty(source.Id))
                    throw new InvalidOperationException("Missing detached preset");
                pending = (source.Id, snapshot, now);
                show.Invoke(source);
            }
            else
            {
                show.Invoke(null);
            }
            Plugin.Logger.LogInfo($"[EG:entry] workbench -> EditBuild resume={resume}");
        }
        catch (Exception e)
        {
            Plugin.Warn("hideout-edit", e);
            Workbench.Notify(Language.Pick("无法打开预设编辑器，请查看 BepInEx 日志",
                "Could not open the preset editor. Check the BepInEx log."), warning: true);
        }
    }

    private static void BeforeShow(EditBuildScreen __instance, EditBuildScreen.EditBuildScreenController __0)
    {
        skipPickerId = null;
        if (pending.Item == null || __0?.Item?.Id != pending.Item) return;

        // The native controller has already cloned Item into BuildItem. Keep only the draft:
        // there is no physical weapon to assemble onto, even if this screen was reused.
        var request = pending;
        pending = default;
        __instance._itemBody = null;
        __0.Item = null;
        var build = __0.BuildItem;
        if (!Enabled || request.Snapshot == null || Preset.StoredId != request.Snapshot || !Preset.BelongsTo(__0.Profile?.Id)
            || build == null || build.CurrentAddress != null || string.IsNullOrEmpty(build.Id) || build.Id == request.Item)
        {
            __0.BuildItem = null;
            Workbench.Notify(Language.Pick("暂存预设已失效，已返回预设列表",
                "Stored build no longer available. Returned to the preset list."), warning: true);
            return;
        }
        skipPickerId = build.Id;
    }

    // UpdateItem normally asks for an owned base weapon. Skip this one automatic prompt
    // only; the manual button (force), other builds and subsequent selections are native.
    private static bool BeforePicker(EditBuildScreen __instance, bool __0)
    {
        if (!Enabled || __0 || skipPickerId == null || __instance.Item?.Id != skipPickerId) return true;
        skipPickerId = null;
        return false;
    }
}
