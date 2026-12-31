using System;
using System.Collections.Generic;
using EFT.UI;
using EFT.UI.WeaponModding;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using V3 = System.Numerics.Vector3;
using Q = System.Numerics.Quaternion;

namespace EnhancedGunsmith;

// One camera in EditBuildScreen. Never intercept a slot, another inventory view,
// a right-click without drag, or the native left-drag/keyboard rotation path.
internal static class PreviewOrbit
{
    private static bool installed, desk;
    private static DragTrigger drag;
    private static WeaponPreview preview;
    private static IntPtr item;
    private static OrbitAngles angles;
    private static readonly List<PartBox> plainParts = new();
    private static readonly List<V3> samples = new();
    private static GameObject model;
    private static Transform applied;
    private static Vector3 savedPosition;
    private static Quaternion savedRotation;
    private static float distance, requested;
    private static int wheelFrame = -1;
    private static bool refresh;
    private static Projection previous;
    private static float minimum, close;
    private static bool Adjusted => angles != default || requested > 0;
    private readonly record struct Projection(V3 Pivot, Q Turn, Q View, float Zoom, float Fov, float Aspect, float Near, bool Fade);

    internal static bool Installed => installed;
    internal static bool Orbiting => distance > 0;

    internal static void Install(Harmony harmony)
    {
        void Before(Type target, string method, string handler) => harmony.Patch(
            AccessTools.DeclaredMethod(target, method), prefix: new HarmonyMethod(typeof(PreviewOrbit), handler));
        Before(typeof(WeaponPreview), nameof(WeaponPreview.Zoom), nameof(BeforeZoom));
        Before(typeof(WeaponPreview), nameof(WeaponPreview.ResetRotator), nameof(BeforeCameraWrite));
        Before(typeof(DragTrigger), nameof(DragTrigger.OnDrag), nameof(Drag));
        Before(typeof(DragTrigger), nameof(DragTrigger.OnEndDrag), nameof(End));
        Before(typeof(DragTrigger), nameof(DragTrigger.OnBeginDrag), nameof(Begin));
        installed = true;
    }

    private static bool Eligible(EditBuildScreen editor) => editor && editor.isActiveAndEnabled
        && !editor.RefreshingWeapon && !editor._isRotating && Application.isFocused && !Hotkeys.MenuOpen()
        && preview && model && editor._weaponPreview == preview && item != IntPtr.Zero && editor.Item?.Pointer == item
        && preview._currentItem?.Pointer == item && preview._originalObject == model;

    private static bool Viewport(EditBuildScreen editor, DragTrigger trigger) => editor && editor._viewporter
        && editor._viewporter.gameObject == trigger.gameObject;

    private static bool Begin(DragTrigger __instance, PointerEventData __0)
    {
        try
        {
            if (!BackgroundModule.Enabled || !installed || __0?.button != PointerEventData.InputButton.Right) return true;
            var editor = Workbench.Editor;
            if (!Viewport(editor, __instance)) return true;
            drag = Eligible(editor) ? __instance : null;
            __0.eligibleForClick = false;
            // Do not let the viewport enter native cursor lock / weapon rotation on RMB.
            return false;
        }
        catch (Exception e) { Plugin.Warn("orbit-start", e); return true; }
    }

    private static bool Drag(DragTrigger __instance, PointerEventData __0)
    {
        if (!BackgroundModule.Enabled || !installed || __0?.button != PointerEventData.InputButton.Right) return true;
        try
        {
            // Ignore the rest of a cancelled drag, even if focus returns or the
            // same pooled model is rebound before the mouse button is released.
            if (!drag || drag != __instance) return !Viewport(Workbench.Editor, __instance);
            if (!Input.GetMouseButton(1) || !Eligible(Workbench.Editor)) drag = null;
            else
            {
                var delta = __0.delta;
                angles = angles.Drag(delta.x, delta.y, Screen.height, desk);
                refresh = true;
            }
        }
        catch (Exception e) { drag = null; Plugin.Warn("orbit-drag", e); }
        return false;
    }

    private static bool End(DragTrigger __instance, PointerEventData __0)
    {
        if (!BackgroundModule.Enabled || !installed || __0?.button != PointerEventData.InputButton.Right) return true;
        // A cancelled right drag must not cause EFT to end a concurrent left drag.
        if (!drag || drag != __instance) return !Viewport(Workbench.Editor, __instance);
        drag = null;
        return false;
    }

    // The editor has a DragTrigger but no scroll subscription in 48982. Test the
    // current top UI hit only when the wheel moves, not last frame's pointerEnter.
    private static float Wheel(EditBuildScreen editor)
    {
        try
        {
            float delta = Input.mouseScrollDelta.y;
            if (delta == 0 || !float.IsFinite(delta) || wheelFrame == Time.frameCount) return 0;
            wheelFrame = Time.frameCount;
            if (!Eligible(editor) || Input.GetMouseButton(0)) return 0;
            var events = EventSystem.current;
            var viewport = editor._viewporter;
            if (!events || !viewport) return 0;
            var data = new PointerEventData(events) { position = Input.mousePosition, pointerId = -1 };
            var hits = new Il2CppSystem.Collections.Generic.List<RaycastResult>();
            events.RaycastAll(data, hits);
            var hit = hits.Count > 0 ? hits[0].gameObject : null;
            if (!hit) return 0;
            if (hit == viewport.gameObject) return delta;
            // A graphic child can bubble drags to the viewport. Never look through
            // interactive children or use screen rectangles behind an overlay.
            if (ExecuteEvents.GetEventHandler<IDragHandler>(hit) != viewport.gameObject) return 0;
            var scroll = ExecuteEvents.GetEventHandler<IScrollHandler>(hit);
            var click = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit);
            if (scroll && scroll != viewport.gameObject || click && click != viewport.gameObject) return 0;
            return delta;
        }
        catch (Exception e) { Plugin.Warn("wheel", e); return 0; }
    }

    private static void BeforeZoom(WeaponPreview __instance)
    {
        if (!BackgroundModule.Enabled || !installed || preview != __instance) return;
        BeforeCameraWrite(__instance);
        requested = 0;
        wheelFrame = Time.frameCount;
    }

    // EFT zoom translates along camera forward, clamps local Z and may repeatedly
    // back out until its AABB is visible. Always give it the unorbited camera.
    private static void BeforeCameraWrite(WeaponPreview __instance)
    {
        if (BackgroundModule.Enabled && applied && preview == __instance)
        {
            Restore();
            refresh = true;
        }
    }

    internal static void Restore()
    {
        if (applied) applied.SetLocalPositionAndRotation(savedPosition, savedRotation);
        applied = null;
    }

    internal static void Release(WeaponPreview returning = null)
    {
        if (returning && preview != returning) return;
        Restore();
        drag = null;
        model = null;
        plainParts.Clear();
        distance = 0;
        refresh = true;
    }

    internal static void Reset()
    {
        Release();
        preview = null;
        item = IntPtr.Zero;
        angles = default;
        requested = 0;
    }

    // The table solver can move the weapon without changing the final eye at all.
    // Defer its slot update until the camera has been reapplied, even at zero yaw.
    internal static void RefreshSlots(EditBuildScreen editor)
    {
        if (Adjusted && preview == editor._weaponPreview && editor.Item?.Pointer == item) refresh = true;
        else editor.UpdatePositions();
    }

    internal static void Sync(EditBuildScreen editor, WeaponPreview current, PreviewBinding binding,
        WorkshopSet set, bool fade)
    {
        if (!installed) return;
        try { Apply(editor, current, binding, set, fade); }
        catch (Exception e)
        {
            // Never take down the native workbench or its input path with an orbit fault.
            installed = false;
            Reset();
            Plugin.Warn("orbit-disabled", e);
            set?.ClearObstructions();
            if (!editor.RefreshingWeapon) editor.UpdatePositions();
        }
    }

    private static void Apply(EditBuildScreen editor, WeaponPreview current, PreviewBinding binding,
        WorkshopSet set, bool fade)
    {
        var camera = current.WeaponPreviewCamera;
        var key = current._currentItem?.Pointer ?? IntPtr.Zero;
        if (current != preview || key != item || desk != (set != null))
        {
            Reset();
            preview = current;
            item = key;
            desk = set != null;
        }
        if (model != current._originalObject)
        {
            Release();
            model = current._originalObject;
            // Do not apply the tick that selected a new item or coincided with Home.
            wheelFrame = Time.frameCount;
        }
        if (drag && (!Input.GetMouseButton(1) || !Eligible(editor))) drag = null;
        if (camera.orthographic || editor.RefreshingWeapon || editor.Item?.Pointer != key)
        {
            refresh = true;
            set?.ClearObstructions();
            return;
        }

        var eye = camera.transform;
        float zoom = -eye.localPosition.z;
        float delta = Wheel(editor);
        float visible = distance > 0 ? distance : zoom;
        requested = OrbitFrame.Scroll(requested, visible, delta);
        bool controlled = Adjusted;
        if (!controlled && (!desk || !fade))
        {
            set?.ClearObstructions();
            if (distance > 0) editor.UpdatePositions();
            distance = 0;
            refresh = true;
            return;
        }

        var pivot = current.Rotator;
        if (binding == null && plainParts.Count == 0)
            PreviewBinding.CaptureParts(model, pivot, LayersMaskController.WeaponPreview, plainParts);
        var focus = eye.position + eye.forward * zoom;
        var view = Numeric(eye.rotation);
        if (angles != default) view *= angles.Rotation(desk);
        var rotation = new Quaternion(view.X, view.Y, view.Z, view.W);
        var frame = new Projection(Numeric(pivot.position - focus), Numeric(pivot.rotation), view,
            zoom, camera.fieldOfView, camera.aspect, camera.nearClipPlane, fade);
        bool changed = refresh || previous != frame;
        if (changed)
        {
            minimum = OrbitFrame.Project(binding?.Parts ?? plainParts, binding?.CentreOffset ?? default,
                frame.Pivot, frame.Turn, frame.View, frame.Fov, frame.Aspect, frame.Near, samples, out close);
            previous = frame;
        }
        float before = distance;
        if (controlled)
        {
            savedPosition = eye.localPosition;
            savedRotation = eye.localRotation;
            applied = eye;
            distance = requested > 0
                ? OrbitFrame.Distance(requested, close, delta == 0 ? distance : visible, Time.unscaledDeltaTime)
                : OrbitFrame.Distance(zoom, minimum, distance, Time.unscaledDeltaTime);
            eye.SetPositionAndRotation(focus - rotation * Vector3.forward * distance, rotation);
        }
        else distance = 0;

        if (!changed && before == distance) return;
        if (controlled || before > 0) editor.UpdatePositions();
        refresh = false;
        if (fade) set?.ResolveObstructions(camera, focus, samples);
        else set?.ClearObstructions();
    }

    private static V3 Numeric(Vector3 v) => new(v.x, v.y, v.z);
    private static Q Numeric(Quaternion q) => new(q.x, q.y, q.z, q.w);
}
