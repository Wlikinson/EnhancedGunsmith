using System;
using System.Collections.Generic;
using EFT.UI;
using EFT.UI.WeaponModding;
using UnityEngine;
using UnityEngine.Rendering;

namespace EnhancedGunsmith;

// One lease on the existing preview. Inventory objects are never moved or reparented.
// The slot lines and raycasts use the same camera as both sets.
internal sealed partial class PreviewBinding : IDisposable
{
    private const float StudioFill = 0.07f;
    private readonly List<(Renderer renderer, ShadowCastingMode cast, bool receive)> renderers = new();
    private readonly List<(Light light, float intensity)> studio = new();
    private readonly List<(Light light, int mask)> mounted = new();
    private readonly List<PartBox> parts = new();
    internal List<PartBox> Parts => parts;
    internal System.Numerics.Vector3 CentreOffset => carriage ? frame.Centre : default;
    private readonly Camera camera;
    private readonly GameObject model;
    private readonly Transform pivot;
    private readonly float oldFar;
    private readonly bool addedLayer;
    private float appliedFar;
    private bool logged, tableRejected;
    private EditBuildScreen owner;
    private Transform icon;
    private Vector3 oldIconScale;
    private Il2CppSystem.Nullable<Bounds> oldBounds;
    private float oldFov, appliedFov, oldCameraZ, appliedCameraZ;

    internal readonly WeaponPreview Preview;

    internal PreviewBinding(WeaponPreview preview, bool tabletop)
    {
        this.tabletop = tabletop;
        Preview = preview;
        camera = preview.WeaponPreviewCamera;
        model = preview._originalObject;
        pivot = preview.Rotator;
        oldFar = appliedFar = camera.farClipPlane;
        addedLayer = (camera.cullingMask & WorkshopSet.Mask) == 0;
    }

    internal bool Matches(WeaponPreview preview, bool rest) => tabletop == rest
        && Preview == preview && camera == preview.WeaponPreviewCamera
        && model == preview._originalObject && pivot == preview.Rotator;

    internal void Bind(int layer, EditBuildScreen nativeEditor)
    {
        if (nativeEditor)
        {
            var axis = Preview._previewPivot;
            if (!axis || !model.transform.IsChildOf(axis) || camera.orthographic)
            {
                throw new InvalidOperationException("Unexpected native preview hierarchy or projection");
            }

            // PositionGameObject applies PreviewPivot.scale for icon fitting, e.g. 0.6856
            // for the AK-74N. Cancel only this UI scale, not authored mesh transforms.
            oldIconScale = axis.localScale;
            oldBounds = Preview._originalBounds;
            oldFov = appliedFov = camera.fieldOfView;
            owner = nativeEditor;
            icon = axis;
            icon.localScale = Vector3.one;
            if ((model.transform.lossyScale - Vector3.one).sqrMagnitude > 0.000001f)
            {
                throw new InvalidOperationException($"Unexpected weapon world scale: {model.transform.lossyScale}");
            }

            oldCameraZ = appliedCameraZ = camera.transform.localPosition.z;
            if (!tabletop) FrameInitialPose();
        }

        if ((camera.cullingMask & (1 << layer)) == 0)
        {
            throw new InvalidOperationException("Preview camera does not see the weapon layer");
        }

        CaptureParts(model, pivot, layer, parts, renderers);
        if (parts.Count == 0)
        {
            throw new InvalidOperationException("No opaque preview meshes on the weapon layer");
        }

        foreach (var (renderer, cast, _) in renderers)
        {
            if (cast == ShadowCastingMode.Off) renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
        }

        BindLights(layer);
        camera.cullingMask |= WorkshopSet.Mask;
    }

    // Plain and snapshot backgrounds may need the same fit, but never lease lighting.
    internal static void CaptureParts(GameObject model, Transform pivot, int layer, List<PartBox> parts,
        List<(Renderer, ShadowCastingMode, bool)> targets = null)
    {
        var toPivot = pivot.worldToLocalMatrix;
        foreach (var renderer in model.GetComponentsInChildren<Renderer>(false))
        {
            if (!renderer || !renderer.enabled || renderer.gameObject.layer != layer
                || (!renderer.TryCast<MeshRenderer>() && !renderer.TryCast<SkinnedMeshRenderer>()))
            {
                continue;
            }

            var material = renderer.sharedMaterial;
            if (!material || material.renderQueue > 2500 || renderer.name.Contains("linza", StringComparison.OrdinalIgnoreCase)
                || renderer.name == "MuzzleJetCombinedMesh" || renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly)
            {
                continue;
            }

            var bounds = renderer.localBounds;
            if (bounds.extents.sqrMagnitude <= 0)
            {
                continue;
            }

            var matrix = toPivot * renderer.localToWorldMatrix;
            var size = bounds.extents;
            parts.Add(new PartBox(Numeric(matrix.MultiplyPoint3x4(bounds.center)),
                Numeric(matrix.MultiplyVector(new Vector3(size.x, 0, 0))),
                Numeric(matrix.MultiplyVector(new Vector3(0, size.y, 0))),
                Numeric(matrix.MultiplyVector(new Vector3(0, 0, size.z)))));
            targets?.Add((renderer, renderer.shadowCastingMode, renderer.receiveShadows));
        }
    }

    private void BindLights(int layer)
    {
        // Only reduce the studio rig belonging to this preview, never menu or hideout lights.
        var rig = Preview._weaponPreviewLights;
        if (rig)
        {
            foreach (var light in rig.GetComponentsInChildren<Light>(false))
            {
                if (light && light.enabled && (light.cullingMask & (1 << layer)) != 0)
                {
                    studio.Add((light, light.intensity));
                    light.intensity *= StudioFill;
                }
            }
        }

        // Native previews narrow mounted lights to the weapon layer. Let their beams reach
        // the set too, without turning on a device or touching its inventory state.
        foreach (var light in model.GetComponentsInChildren<Light>(true))
        {
            if (light && light.cullingMask == (1 << layer))
            {
                mounted.Add((light, light.cullingMask));
                light.cullingMask |= WorkshopSet.Mask;
            }
        }
    }

    private void FrameInitialPose()
    {
        var bounds = WeaponPreview.GetBounds(Preview._positionedObject.gameObject);
        Preview._originalBounds = new Il2CppSystem.Nullable<Bounds>(true, bounds);
        FrameNative(bounds);
    }

    private void FrameNative(Bounds bounds)
    {
        var eye = camera.transform;
        float aspect = camera.aspect;
        appliedFov = NativeFrame.FieldOfView(aspect);
        camera.fieldOfView = appliedFov;
        float slope = MathF.Tan(appliedFov * MathF.PI / 360);
        float near = camera.nearClipPlane;
        float retreat = 0;
        var matrix = eye.worldToLocalMatrix;
        var min = bounds.min;
        var max = bounds.max;
        for (int corner = 0; corner < 8; corner++)
        {
            var point = matrix.MultiplyPoint3x4(new Vector3((corner & 1) == 0 ? min.x : max.x,
                (corner & 2) == 0 ? min.y : max.y, (corner & 4) == 0 ? min.z : max.z));
            retreat = MathF.Max(retreat, NativeFrame.Retreat(point.x, point.y, point.z, slope, aspect, near));
        }

        // Respect EFT's zoom stop and any zoom applied by the player. Do not re-fit on drag.
        var pos = eye.localPosition;
        if (retreat > 0.0001f && pos.z > -2.7f)
        {
            if (!Mathf.Approximately(pos.z, appliedCameraZ)) oldCameraZ = pos.z;
            appliedCameraZ = pos.z = MathF.Max(-2.7f, pos.z - retreat);
            eye.localPosition = pos;
        }

        PreviewOrbit.RefreshSlots(owner);
    }

    private float Clearance(int tier, Quaternion rotation)
    {
        var axes = pivot.localToWorldMatrix.transpose;
        var right = Numeric(axes.MultiplyVector(rotation * Vector3.right));
        var up = Numeric(axes.MultiplyVector(rotation * Vector3.up));
        var forward = Numeric(axes.MultiplyVector(rotation * Vector3.forward));
        var left = -right;
        var down = -up;
        float offset = 0;
        foreach (var part in parts)
        {
            offset = MathF.Max(offset, NativeFrame.Separation(tier, -part.Support(left), part.Support(right),
                -part.Support(down), part.Support(forward)));
        }

        return offset;
    }

    internal void Sync(WorkshopSet set, LightingPlan lighting, bool reset)
    {
        var eye = camera.transform;
        if (reset && set.Native)
        {
            // A later mode switch must not resurrect the zoom from before Home.
            oldCameraZ = appliedCameraZ = eye.localPosition.z;
        }
        var position = eye.position;
        float ortho = camera.orthographic ? camera.orthographicSize : 0;
        float depth, scale, far;
        Vector3 origin;
        var rotation = eye.rotation * Quaternion.Euler(set.Native ? -NativeFrame.Pitch : -WorkshopFrame.Pitch, 0, 0);
        if (set.Native)
        {
            float offset = 0;
            origin = default;
            if (tabletop && !tableRejected)
            {
                try
                {
                    if (!carriage) BeginTable(set);
                    origin = SyncTable(set, rotation, reset);
                }
                catch (System.IO.InvalidDataException e)
                {
                    // One unusually large model must not disable the native scene
                    // for the next weapon. Retry on rebind, not on every frame.
                    tableRejected = true;
                    RestoreTable();
                    set.PrepareTable(false);
                    FrameInitialPose();
                    reset = false; // already re-framed in floating mode
                    Plugin.Warn("table-fallback", e);
                }
            }
            if (!tabletop || tableRejected)
            {
                if (reset) FrameInitialPose();
                else if (!Mathf.Approximately(camera.fieldOfView, NativeFrame.FieldOfView(camera.aspect)))
                {
                    FrameNative(WeaponPreview.GetBounds(model));
                }
                offset = Clearance(set.Tier, rotation);
                origin = pivot.position + eye.forward * offset - rotation * Vector3.up * NativeFrame.Height;
            }
            depth = Vector3.Dot(origin - eye.position, eye.forward);
            scale = 1f;
            far = depth + 4f;
            if (!logged && Plugin.Configured.Diagnostics)
            {
                Plugin.Logger.LogInfo($"[EG:metric] tier={set.Tier} iconScale={oldIconScale} weaponScale={model.transform.lossyScale} "
                    + $"setScale=1 zoom={-eye.localPosition.z:0.###}m offset={offset:0.###}m bounds={WeaponPreview.GetBounds(model).size}m");
            }
        }
        else
        {
            var down = rotation * Vector3.down;
            var direction = Numeric(pivot.localToWorldMatrix.transpose.MultiplyVector(down));
            float extent = float.NegativeInfinity;
            foreach (var part in parts)
            {
                extent = MathF.Max(extent, part.Support(direction));
            }

            float support = Vector3.Dot(pivot.position - position, down) + extent;
            (depth, scale) = WorkshopFrame.Fit(support, camera.fieldOfView, ortho);
            origin = position + eye.forward * depth - rotation * new Vector3(0, 0, WorkshopFrame.TargetZ * scale);
            far = depth + scale * 1.1f;
        }

        // Extend only if the back wall would otherwise be clipped by the weapon's short frustum.
        if (far > camera.farClipPlane)
        {
            camera.farClipPlane = far + 0.25f;
            appliedFar = camera.farClipPlane;
        }

        set.Place(origin, rotation, scale, lighting);
        if (!logged && Plugin.Configured.Diagnostics)
        {
            logged = true;
            Plugin.Logger.LogInfo($"[EG:workshop] camera={camera.name} mask=0x{camera.cullingMask:X8} "
                + $"path={camera.actualRenderingPath} fov={camera.fieldOfView:0.#} ortho={ortho:0.##} "
                + $"depth={depth:0.###} scale={scale:0.###} shader={set.ShaderName} meshes={parts.Count} "
                + $"studio={studio.Count} mounted={mounted.Count} shadows={lighting.Shadows}/{QualitySettings.shadows} "
                + $"distance={QualitySettings.shadowDistance:0.#}");
        }
    }

    public void Dispose()
    {
        RestoreTable();
        bool restoreSlots = icon && Preview && Preview._originalObject == model && Preview._previewPivot == icon;
        if (restoreSlots)
        {
            icon.localScale = oldIconScale;
            Preview._originalBounds = oldBounds;
        }

        if (camera)
        {
            if (appliedCameraZ != oldCameraZ && Mathf.Approximately(camera.transform.localPosition.z, appliedCameraZ))
            {
                var pos = camera.transform.localPosition;
                pos.z = oldCameraZ;
                camera.transform.localPosition = pos;
            }

            if (appliedFov > 0 && Mathf.Approximately(camera.fieldOfView, appliedFov))
            {
                camera.fieldOfView = oldFov;
            }

            if (addedLayer)
            {
                camera.cullingMask &= ~WorkshopSet.Mask;
            }

            if (appliedFar != oldFar && camera.farClipPlane == appliedFar)
            {
                camera.farClipPlane = oldFar;
            }
        }

        // SetupItemPreview may already have restored the original prefab masks.
        foreach (var (light, mask) in mounted)
        {
            if (light && light.cullingMask == (mask | WorkshopSet.Mask))
            {
                light.cullingMask = mask;
            }
        }

        foreach (var (light, intensity) in studio)
        {
            if (light && Mathf.Approximately(light.intensity, intensity * StudioFill))
            {
                light.intensity = intensity;
            }
        }

        foreach (var (renderer, cast, receive) in renderers)
        {
            if (renderer)
            {
                renderer.shadowCastingMode = cast;
                renderer.receiveShadows = receive;
            }
        }

        if (restoreSlots && owner && owner.isActiveAndEnabled && owner._weaponPreview == Preview && !owner.RefreshingWeapon)
        {
            owner.UpdatePositions();
        }
    }

    private static System.Numerics.Vector3 Numeric(Vector3 value) => new(value.x, value.y, value.z);
}
