using System;
using BepInEx.Configuration;
using EFT.UI;
using EFT.UI.WeaponModding;
using HarmonyLib;
using Mode = EnhancedGunsmith.BackgroundMode;

namespace EnhancedGunsmith;

internal static class Backdrop
{
    private static ConfigEntry<bool> preferNative;
    private static ConfigEntry<int> tier;
    private static ConfigEntry<bool> preload;
    private static ConfigEntry<bool> tabletop;
    private static ConfigEntry<bool> fade;
    private static NativeBench pending;
    private static int requestedTier;

    private static ConfigEntry<bool> startInWorkshop;
    private static bool installed;
    private static Mode mode;
    private static WorkshopSet set;
    private static PreviewBinding binding;
    private static IntPtr resetItem;

    private static void Bind(ConfigFile config)
    {
        const string section = MenuText.Workshop;
        startInWorkshop = MenuText.Bind(config, section, "01 默认开启", "01 Start in 3D", true,
            "登录后首次进入预设时使用三维工作台。当前会话可用工作台背景快捷键切换。",
            "Use the 3D workbench when you first open the editor after login. Use the background hotkey to switch during the session.");
        RoomLighting.Bind(config);

        preferNative = MenuText.Bind(config, section, "04 优先原生工作台", "04 Prefer Hideout Bench", true,
            "登录后首次进入三维模式使用藏身处工作台，否则使用 Bay 06。可用背景键切换。",
            "Start in the hideout instead of Bay 06. Use the background hotkey to switch.");
        tier = MenuText.Bind(config, section, "05 原生工作台等级", "05 Workbench Level", 0,
            "0 跟随角色（未建造时显示一级），1 至 3 仅更换预览布景，不改变存档。",
            "0 follows your profile (level 1 if unbuilt). Levels 1-3 override the preview only, not your save.",
            new AcceptableValueRange<int>(0, 3));
        preload = MenuText.Bind(config, section, "06 允许预载藏身处", "06 Preload Hideout", true,
            "未加载时请求游戏预载藏身处地图，增加内存占用。关闭后须先进入藏身处。",
            "Load the hideout map on demand. Uses more memory. If off, visit the hideout first.");
        tabletop = MenuText.Bind(config, section, "07 贴桌改装", "07 Tabletop Mode", true,
            "原生工作台中让武器侧放，随旋转和配件高度沿桌面法线上下移动。关闭恢复悬浮预览。实时生效。",
            "Rest the weapon on the hideout bench. Height adjusts as you rotate or change parts. Turn off to float the weapon.");
        fade = MenuText.Bind(config, section, "08 遮挡虚化", "08 Fade Obstructions", true,
            "预览区左拖转枪，右拖环视。挡住枪械的工作台、台灯等布景暂时半透明，移开后还原。关闭此项不影响环视。",
            "Left-drag to rotate the weapon, right-drag to orbit. Fade scenery blocking the weapon. Turning this off does not disable orbiting.");
    }

    internal static void Install(ConfigFile config, Harmony harmony)
    {
        Bind(config);
        // An async rebuild may return and reborrow the very same prefab between two frames.
        // Do not change pooled renderers unless we can release them before that happens.
        harmony.Patch(AccessTools.DeclaredMethod(typeof(WeaponPreview), nameof(WeaponPreview.DestroyOriginalObject)),
            prefix: new HarmonyMethod(typeof(Backdrop), nameof(BeforeReturn)));
        installed = true;
        try { PreviewOrbit.Install(harmony); }
        catch (Exception e) { Plugin.Warn("orbit-disabled", e); }
    }

    internal static void Reset()
    {
        Close();
        mode = BackgroundCycle.Start(installed, startInWorkshop?.Value == true, preferNative?.Value == true);
    }

    internal static void SelectStill()
    {
        Close();
        mode = Mode.Still;
    }

    internal static void Cycle()
    {
        Close();
        mode = BackgroundCycle.Next(mode, installed, HideoutView.Available);
        if (!installed && !HideoutView.Available)
        {
            Workbench.Notify(Language.Pick("三维工作台不可用，可在藏身处取景后使用快照",
                "3D workbench unavailable. You can take a snapshot in the hideout instead."), warning: true);
            return;
        }

        Workbench.Notify(mode switch
        {
            Mode.Native => Language.Pick("工作台背景：原生藏身处 · 1:1", "Background: Hideout (1:1)"),
            Mode.Workshop => Language.Pick("工作台背景：Bay 06", "Background: Bay 06"),
            Mode.Still => Language.Pick("工作台背景：藏身处快照", "Background: Hideout snapshot"),
            _ => Language.Pick("工作台背景：原版", "Background: Original")
        });
    }

    // Consume once, after EFT's drag/scroll handlers. Never carry an input over a
    // rebuild to a different gun or treat Home in the preset name as a hotkey.
    internal static void RequestReset(EditBuildScreen editor)
    {
        var selected = UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;
        if (selected && selected.GetComponent<TMPro.TMP_InputField>()) return;
        resetItem = editor.Item?.Pointer ?? IntPtr.Zero;
    }

    private static void NotifyReset() => Workbench.Notify(Language.Pick(
        "已复位武器姿态、相机方位和视距", "Weapon pose, camera angle and zoom reset."));

    private static bool Ready(WeaponPreview preview)
    {
        var camera = preview ? preview.WeaponPreviewCamera : null;
        var model = preview ? preview._originalObject : null;
        return camera && camera.isActiveAndEnabled && model && model.activeInHierarchy
            && preview.Rotator && preview._positionedObject;
    }

    private static bool ResetPose(EditBuildScreen editor, WeaponPreview preview)
    {
        try
        {
            // This resets the native input accumulators as well as the transforms.
            // Never call SetupItemPreview / UpdateItem or change the selected build.
            PreviewOrbit.Reset();
            set?.ClearObstructions();
            preview.ResetRotator(-OrbitFrame.InitialDistance);
            if (set?.Native != true) editor.UpdatePositions();
            return true;
        }
        catch (Exception e)
        {
            Plugin.Warn("pose-reset", e);
            Workbench.Notify(Language.Pick("姿态复位失败，请查看 BepInEx 日志",
                "Could not reset the view. Check the BepInEx log."), warning: true);
            return false;
        }
    }

    // Called after native rotation/zoom. The scene survives asynchronous item changes,
    // but the camera, rig and renderers are leased for only one instance of a model.
    internal static void LateTick(EditBuildScreen editor)
    {
        var item = resetItem;
        resetItem = IntPtr.Zero;
        try
        {
            // Fit and place the desk in the original frame, then orbit only the eye.
            PreviewOrbit.Restore();
            if (!editor || !editor.isActiveAndEnabled)
            {
                if (pending != null || set != null || HideoutView.Bound) Close();
                else PreviewOrbit.Reset();
                return;
            }

            bool workshop = mode is Mode.Native or Mode.Workshop;
            bool requested = item != IntPtr.Zero && editor.Item?.Pointer == item;
            var preview = editor._weaponPreview;
            bool readyToBind = Ready(preview);
            if (requested && (!readyToBind || editor.RefreshingWeapon || preview._currentItem?.Pointer != item))
            {
                Workbench.Notify(Language.Pick("请等待武器预览加载完成后再复位",
                    "Wait for the weapon preview to load before resetting the view."), warning: true);
                requested = false;
            }

            if (!workshop)
            {
                if (requested && ResetPose(editor, preview)) NotifyReset();
                if (mode == Mode.Still)
                {
                    if (HideoutView.Available) HideoutView.Bind(editor);
                    else
                    {
                        Close();
                        mode = Mode.Original;
                    }
                }
                if (readyToBind) PreviewOrbit.Sync(editor, preview, null, null, false);
                else PreviewOrbit.Release();
                return;
            }

            if (set != null && (!set.Alive || (set.Native && requestedTier != tier.Value))) Close();

            int layer = LayersMaskController.WeaponPreview;
            // The EFT map and the editor's weapon prefab are independent. Start observing
            // as soon as the editor opens, not after every bundle on the weapon is ready.
            if (mode == Mode.Native && set == null)
            {
                pending ??= new NativeBench();
                requestedTier = tier.Value;
                set = pending.Poll(1 << layer, requestedTier, preload.Value, tabletop.Value);
            }

            if (!readyToBind)
            {
                if (binding != null) ReleaseModel();
                else PreviewOrbit.Release();
                return;
            }

            // Keep the native preview interactive. Bay 06 is expensive to decode and
            // would be destroyed again the moment the map arrives.
            if (mode == Mode.Native && set == null)
            {
                if (requested && ResetPose(editor, preview)) NotifyReset();
                PreviewOrbit.Sync(editor, preview, null, null, false);
                return;
            }

            var timer = pending != null ? System.Diagnostics.Stopwatch.StartNew() : null;
            bool rest = set?.Native == true && tabletop.Value;
            if (binding == null || !binding.Matches(preview, rest))
            {
                ReleaseModel();
                if (set == null)
                {
                    set = new WorkshopSet();
                    set.Build(1 << layer);
                }

                if (set.Native) set.PrepareTable(rest);
                binding = new PreviewBinding(preview, rest);
                binding.Bind(layer, set.Native ? editor : null);
            }

            // A rebind can restore the old camera Z. Reset only after that lease has ended.
            bool reset = requested && ResetPose(editor, preview);
            binding.Sync(set, set.Lighting(), reset);
            PreviewOrbit.Sync(editor, preview, binding, set, fade.Value);
            if (pending != null)
            {
                pending.ReportReady(timer.ElapsedMilliseconds);
                pending = null;
            }
            if (reset) NotifyReset();
        }
        catch (Exception e)
        {
            if (mode == Mode.Native)
            {
                mode = Mode.Workshop;
                Close();
                Plugin.Warn("native-fallback", e);
                Workbench.Notify(Language.Pick("原生工作台暂不可用，已切回 Bay 06。可进入藏身处后重试",
                    "Hideout bench unavailable. Switched to Bay 06. Visit the hideout and try again."), warning: true);
                return;
            }

            mode = Mode.Original;
            Close();
            Plugin.Warn("workshop-fallback", e);
            Workbench.Notify(Language.Pick("工作台加载失败，已恢复原版背景。请查看 BepInEx 日志",
                "Workbench failed to load. Restored the original background. Check the BepInEx log."), warning: true);
        }
    }

    private static void BeforeReturn(WeaponPreview __instance)
    {
        if (!BackgroundModule.Enabled) return;
        if (binding != null && binding.Preview == __instance) ReleaseModel();
        else PreviewOrbit.Release(__instance);
    }

    private static void ReleaseModel()
    {
        PreviewOrbit.Release();
        var old = binding;
        binding = null;
        try
        {
            old?.Dispose();
        }
        catch (Exception e)
        {
            Plugin.Warn("workshop-restore", e);
        }

        try
        {
            set?.Hide();
        }
        catch (Exception e)
        {
            Plugin.Warn("workshop-hide", e);
        }
    }

    internal static void Close()
    {
        resetItem = IntPtr.Zero;
        pending = null;
        // Native binding restores slots on Dispose. Other modes have no owner.
        bool restoreSlots = PreviewOrbit.Orbiting && set?.Native != true;
        PreviewOrbit.Reset();
        ReleaseModel();
        var old = set;
        set = null;
        try
        {
            old?.Dispose();
        }
        catch (Exception e)
        {
            Plugin.Warn("workshop-dispose", e);
        }

        HideoutView.Detach();
        var editor = Workbench.Editor;
        if (restoreSlots && editor && editor.isActiveAndEnabled && !editor.RefreshingWeapon && Ready(editor._weaponPreview))
            editor.UpdatePositions();
    }
}
