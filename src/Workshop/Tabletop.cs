using System;
using System.IO;
using UnityEngine;

namespace EnhancedGunsmith;

// Lease only the editor's two UI transforms. The actual preview camera still
// handles both raycasts and wheel input. The weapon prefab is never reparented.
internal sealed partial class PreviewBinding
{
    private readonly bool tabletop;
    private TabletopFrame frame;
    private Transform carriage;
    private Vector3 home, oldCarriage;
    private Quaternion appliedRotation;
    private float lastYaw, lastTilt, lastAspect, lastNear, requiredZoom, baseZoom;
    private bool posed, refreshSlots;

    private void BeginTable(WorkshopSet set)
    {
        var holder = Preview._positionedObject;
        var eye = camera.transform;
        if (!holder || holder.parent != pivot || !pivot.parent || pivot.parent != eye.parent
            || (pivot.lossyScale - Vector3.one).sqrMagnitude > .000001f
            || (eye.parent.lossyScale - Vector3.one).sqrMagnitude > .000001f
            || (eye.localRotation * Vector3.forward - Vector3.forward).sqrMagnitude > .000001f)
            throw new InvalidDataException("Unexpected tabletop axes");

        // Centre once in Rotator space. After this only the pivot moves, along +Y
        // of the table. Never feed the previous frame's translation into the fit.
        frame = new TabletopFrame(set.Tier, parts);
        baseZoom = Math.Clamp(-oldCameraZ, .45f, 2.7f);
        home = pivot.localPosition;
        oldCarriage = holder.localPosition;
        carriage = holder;
        var c = frame.Centre;
        holder.localPosition = oldCarriage - new Vector3(c.X, c.Y, c.Z);

        // EFT checks a static world AABB when zooming in. Use the focus as its
        // reference; the part-by-part frustum test enforces the moving limits.
        Preview._originalBounds = new Il2CppSystem.Nullable<Bounds>(true,
            new Bounds(eye.position - eye.forward * eye.localPosition.z, Vector3.one * .001f));
    }

    // Solve the native full-object pose first. PreviewOrbit applies manual distance
    // only to the final eye, never to the contact point or the lighting rig.
    private Vector3 SyncTable(WorkshopSet set, Quaternion desk, bool reset)
    {
        var eye = camera.transform;
        var pos = eye.localPosition;
        var focus = eye.parent.TransformPoint(new Vector3(pos.x, pos.y, 0));
        var origin = focus - desk * new Vector3(0, TabletopFrame.FocusHeight, TabletopFrame.FocusX - NativeFrame.X);
        float yaw = Preview._currentYaw, tilt = Preview._currentTilt;
        float aspect = camera.aspect, near = camera.nearClipPlane;
        float fov = NativeFrame.FieldOfView(aspect);
        bool poseChanged = reset || !posed || yaw != lastYaw || tilt != lastTilt || aspect != lastAspect
            || near != lastNear || !Mathf.Approximately(camera.fieldOfView, fov)
            || MathF.Abs(Quaternion.Dot(pivot.localRotation, appliedRotation)) < .999999f;
        bool external = !Mathf.Approximately(pos.z, appliedCameraZ);
        if (reset || external) baseZoom = Math.Clamp(-pos.z, .45f, 2.7f);

        if (poseChanged)
        {
            var (roll, swing, height, zoom) = frame.Solve(yaw, tilt, aspect, near);
            requiredZoom = zoom;
            appliedFov = camera.fieldOfView = fov;
            var point = origin + desk * new Vector3(0, height, frame.CentreX - NativeFrame.X);
            pivot.SetPositionAndRotation(point, desk * Quaternion.Euler(roll, swing, 0));
            appliedRotation = pivot.localRotation;
            lastYaw = yaw;
            lastTilt = tilt;
            lastAspect = aspect;
            lastNear = near;
            if (!posed && Plugin.Configured.Diagnostics)
                Plugin.Logger.LogInfo($"[EG:table] level={set.Tier} axis={frame.CentreX:0.###}m height={height:0.####}m "
                    + $"swing=±{frame.Swing:0.#}° roll={roll:0.#}° minZoom={zoom:0.###}m");
            posed = true;
        }

        float z = -TabletopFrame.Zoom(baseZoom, requiredZoom, -pos.z, Time.unscaledDeltaTime);
        bool move = MathF.Abs(z - pos.z) > .00001f;
        if (move)
        {
            pos.z = z;
            eye.localPosition = pos;
        }
        appliedCameraZ = pos.z;
        refreshSlots |= poseChanged || move || external;
        if (refreshSlots && !owner.RefreshingWeapon)
        {
            PreviewOrbit.RefreshSlots(owner);
            refreshSlots = false;
        }
        return origin;
    }

    private void RestoreTable()
    {
        if (!carriage || !pivot || !Preview || Preview.Rotator != pivot || carriage.parent != pivot) return;
        carriage.localPosition = oldCarriage;
        pivot.localPosition = home;
        // ResetRotator may already have run for the next item. Honour current input.
        pivot.localRotation = Quaternion.Euler(Preview._currentTilt, Preview._currentYaw, 0);
        carriage = null;
    }
}
