using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using V3 = System.Numerics.Vector3;
using Q = System.Numerics.Quaternion;

namespace EnhancedGunsmith;

internal sealed partial class WorkshopSet
{
    private readonly List<Obstacle> obstacles = new();
    private readonly List<SightLine> lines = new();
    private bool faded, shaderChecked, occlusionFailed;
    private Material ghost;

    // Store bounds in set space. Deferred props may arrive after Place has moved the root.
    // Never add physics components or read back non-readable native mesh buffers.
    private void Track(MeshRenderer view, Bounds b, SceneBatch batch = null)
    {
        var matrix = view.transform.localToWorldMatrix;
        if (lastScale != 0) matrix = root.transform.worldToLocalMatrix * matrix;
        var centre = matrix.MultiplyPoint3x4(b.center);
        var size = b.extents;
        var span = Abs(matrix.MultiplyVector(Vector3.right * size.x))
            + Abs(matrix.MultiplyVector(Vector3.up * size.y)) + Abs(matrix.MultiplyVector(Vector3.forward * size.z));
        var min = Point(centre - span);
        var max = Point(centre + span);
        var name = view.name;
        bool table = name.StartsWith("metal_table", StringComparison.Ordinal) || name.StartsWith("desk/", StringComparison.Ordinal);
        if (name == "Hideout_Wall_Default_LOD0")
        {
            // The single bunker wall mesh spans the entire map. Only this panel
            // borders the workbench (level161, shared by all three desk tiers).
            min = new V3(-3.552f, -.894f, .608f);
            max = new V3(5.844f, 2.217f, .609f);
        }
        if (table && Native) max.Y = MathF.Min(max.Y, 0);
        SightBounds[] cells = batch == null ? null : SightBounds.Cluster(batch);
        if (Native && name == "lamp1" && V3.DistanceSquared(Point(centre), new V3(-.445f, .224f, .468f)) < .0001f)
            cells = SightBounds.NativeLamp;
        obstacles.Add(new Obstacle(view, new SightBounds(min, max), table, cells));
    }

    private static Vector3 Abs(Vector3 v) => new(MathF.Abs(v.x), MathF.Abs(v.y), MathF.Abs(v.z));
    private static V3 Point(Vector3 v) => new(v.x, v.y, v.z);

    internal void ResolveObstructions(Camera camera, Vector3 focus, List<V3> samples)
    {
        if (occlusionFailed) return;
        try { UpdateVisibility(camera, focus, samples); }
        catch (Exception e)
        {
            occlusionFailed = true;
            Plugin.Warn("occlusion-disabled", e);
            ClearObstructions();
        }
    }

    private void UpdateVisibility(Camera camera, Vector3 focus, List<V3> samples)
    {
        var anchor = root.transform;
        var rot = Quaternion.Inverse(anchor.rotation);
        var inverse = new Q(rot.x, rot.y, rot.z, rot.w);
        var eye = camera.transform;
        var start = Point(anchor.InverseTransformPoint(eye.position));
        var offset = Point(anchor.InverseTransformPoint(focus));
        var focusVector = Point(focus - eye.position);
        var forward = Point(eye.forward);
        float near = camera.nearClipPlane;
        lines.Clear();
        V3 low = start, high = start;
        foreach (var sample in samples)
        {
            float depth = V3.Dot(sample + focusVector, forward);
            if (!(depth > near)) continue;
            var point = offset + V3.Transform(sample, inverse) / lastScale;
            low = V3.Min(low, point);
            high = V3.Max(high, point);
            lines.Add(new SightLine(start, point, near / depth));
        }

        bool any = false;
        foreach (var obstacle in obstacles)
        {
            bool blocked = obstacle.Intersects(lines, low, high);
            if (blocked && !shaderChecked) CreateGhost();
            faded |= blocked; // keep partial work restorable if a later swap fails
            obstacle.ShowThrough(blocked, ghost);
            any |= blocked;
        }
        faded = any;
    }

    internal void ClearObstructions()
    {
        if (!faded) return;
        foreach (var obstacle in obstacles) obstacle.ShowThrough(false, ghost);
        faded = false;
    }

    private void CreateGhost()
    {
        shaderChecked = true;
        // A dedicated transparent pass avoids writing to borrowed EFT materials.
        // If transparent shaders are stripped, hide only the obstructing copy.
        foreach (var name in new[] { "Sprites/Default", "Legacy Shaders/Transparent/Diffuse", "Standard" })
        {
            var shader = Shader.Find(name);
            if (!shader || !shader.isSupported) continue;
            var material = new Material(shader);
            assets.Add(material);
            if (!material.HasProperty("_Color")) continue;
            if (name == "Standard")
            {
                material.SetFloat("_Mode", 2);
                material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0);
                material.EnableKeyword("_ALPHABLEND_ON");
            }
            material.name = "EG / foreground veil";
            material.SetColor("_Color", new Color(.52f, .56f, .58f, .10f));
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            ghost = material;
            break;
        }
        if (Plugin.Configured.Diagnostics)
            Plugin.Logger.LogInfo($"[EG:occlusion] {(ghost ? ghost.shader.name : "hide")} / {obstacles.Count} render nodes");
    }

    private sealed class Obstacle(MeshRenderer view, SightBounds bounds, bool table, SightBounds[] cells)
    {
        private Il2CppReferenceArray<Material> original, transparent;
        private bool active;

        internal bool Intersects(List<SightLine> rays, V3 low, V3 high) =>
            bounds.Blocks(rays, low, high, active, table, cells) && view && view.gameObject.activeInHierarchy;

        internal void ShowThrough(bool value, Material veil)
        {
            if (active == value || !view) return;
            if (!veil) view.forceRenderingOff = value;
            else
            {
                if (original == null)
                {
                    original = view.sharedMaterials;
                    transparent = new Il2CppReferenceArray<Material>(original.Length);
                    for (int i = 0; i < original.Length; i++) transparent[i] = veil;
                }
                view.sharedMaterials = value ? transparent : original;
            }
            active = value;
        }
    }
}
