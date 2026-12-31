using System;
using System.Collections.Generic;
using EFT.Hideout;
using UnityEngine;
using UnityEngine.Rendering;

namespace EnhancedGunsmith;

internal sealed partial class WorkshopSet
{
    // Tabletop mode never displays these branches. Keep only the source and parent
    // until floating mode is actually requested (including a failed tabletop fit).
    private readonly List<(Transform Item, Transform Parent, Transform Frame)> deferred = new();
    private readonly List<GameObject> clutter = new();
    private bool deferClutter;
    private Transform source;
    private MeshRenderer desk;
    private int borrowed;
    internal int Tier { get; private set; }
    internal bool Native => Tier != 0;

    // Copy only render nodes. Use each original local transform (including the larger
    // tier 3 desk), not a decomposition of a potentially sheared world matrix.
    internal void BuildNative(Transform props, Transform lamp, Transform style, int tier, int weaponMask, bool tabletop)
    {
        deferClutter = tabletop;
        source = props;
        Tier = tier;
        root.SetActive(false);
        root.name = "EG / Hideout " + tier;
        root.layer = Layer;
        var room = Child("Bunker").transform;
        // In bunker_2, looking over the desk is +X, screen right is -Z.
        room.localRotation = Quaternion.Euler(0, -90f, 0);
        room.localPosition = -(room.localRotation * new Vector3(NativeFrame.X, NativeFrame.Y, NativeFrame.Z));
        var table = props.Find(tier switch { 1 => "metal_table2 (1)", 2 => "metal_table2", _ => "metal_table (2)" });
        if (!table)
        {
            throw new InvalidOperationException("Missing native desk");
        }

        // Children of highlight_transform are authored inactive until an area is shown.
        // Exclude the separate display weapon, foreground chair and duplicate broken states.
        int count = props.childCount;
        for (int i = 0; i < count; i++)
        {
            var item = props.GetChild(i);
            string name = item.name;
            if (name.StartsWith("GameObject", StringComparison.Ordinal) || name == "armchair") continue;
            var copy = Branch(item, room, props);
            if (item == table) desk = copy.GetComponent<MeshRenderer>();
        }

        if (!desk || !desk.sharedMaterial)
        {
            throw new InvalidOperationException("Native table has no usable renderer");
        }

        ShaderName = desk.sharedMaterial.shader.name;
        var fixture = Branch(lamp, room, props);
        if (!fixture.Find("lamp1") || !fixture.Find("lamp1").GetComponent<MeshRenderer>())
        {
            throw new InvalidOperationException("Native task lamp has no usable renderer");
        }

        if (style)
        {
            foreach (string surface in new[] { "Floor", "Wall" })
            {
                string name = "Hideout_" + surface + "_Default";
                var mesh = style.Find($"{surface}/{surface}_Default/{name}/{name}_LOD0");
                if (mesh) Branch(mesh, room, props);
            }
        }

        int mask = Mask | weaponMask;
        var spot = lamp.Find("Point light (2)");
        if (!spot) throw new InvalidOperationException("Missing lamp spot anchor");
        var bulb = room.localPosition + room.localRotation * props.InverseTransformPoint(spot.position);
        var glow = Lamp("Native bulb", mask, bulb, new Color(1f, 0.78f, 0.5f), 0.8f, 1.65f);
        glow.type = LightType.Spot;
        glow.transform.localRotation = room.localRotation * Quaternion.Inverse(props.rotation) * spot.rotation;
        glow.spotAngle = 44f;
        glow.innerSpotAngle = 22f;
        // The real bulb is only 35 cm above the desk. Keep the key on the same
        // side as the fixture but lift it clear of the gun in floating mode.
        var overhead = bulb + new Vector3(0, 0.36f, -0.18f);
        KeyLight(mask, overhead, new Vector3(0, TabletopFrame.FocusHeight, TabletopFrame.FocusX - NativeFrame.X), 4.6f);
        Lamp("Room fill", mask, new Vector3(0.65f, 0.51f, -0.22f), new Color(0.56f, 0.73f, 1f), 0.40f, 2.55f, LightGroup.Classic);
        workbenchArea = props.parent.parent.GetComponent<HideoutArea>();
        BuildRoomLights(mask, room, props.parent.Find("light_levels"));
        Plugin.Logger.LogInfo($"[EG:native] bunker_2 level={tier} desk={table.name} meshes={borrowed} deferred={deferred.Count} shader={ShaderName} room={style != null}");
    }

    internal void PrepareTable(bool rest)
    {
        if (!rest && deferClutter)
        {
            deferClutter = false;
            foreach (var (item, parent, frame) in deferred)
            {
                if (item && parent) Branch(item, parent, frame);
            }
            deferred.Clear();
        }
        foreach (var copy in clutter)
        {
            if (copy.activeSelf == rest) copy.SetActive(!rest);
        }
    }

    private Transform Branch(Transform item, Transform parent, Transform coordinates = null)
    {
        string name = item.name;
        bool stowed = TabletopFrame.Stowed.Contains(name);
        if (deferClutter && stowed)
        {
            deferred.Add((item, parent, coordinates));
            return null;
        }

        var go = Child(name, parent);
        if (stowed) clutter.Add(go);
        var node = go.transform;
        if (coordinates)
        {
            // The authored reference (highlight_transform) has unit scale in 48982.
            node.localPosition = coordinates.InverseTransformPoint(item.position);
            node.localRotation = Quaternion.Inverse(coordinates.rotation) * item.rotation;
            node.localScale = item.lossyScale;
        }
        else
        {
            node.localPosition = item.localPosition;
            node.localRotation = item.localRotation;
            node.localScale = item.localScale;
        }

        var renderer = item.GetComponent<MeshRenderer>();
        if (renderer && !renderer.isPartOfStaticBatch && renderer.shadowCastingMode != ShadowCastingMode.ShadowsOnly)
        {
            var filter = item.GetComponent<MeshFilter>();
            var mesh = filter ? filter.sharedMesh : null;
            var material = renderer.sharedMaterial;
            var shader = material ? material.shader : null;
            if (mesh && shader && shader.isSupported)
            {
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var view = go.AddComponent<MeshRenderer>();
                view.sharedMaterials = renderer.sharedMaterials;
                view.shadowCastingMode = renderer.shadowCastingMode;
                view.receiveShadows = true;
                view.lightProbeUsage = LightProbeUsage.Off;
                view.reflectionProbeUsage = ReflectionProbeUsage.Off;
                Track(view, mesh.bounds);
                borrowed++;
            }
        }

        int count = item.childCount;
        for (int i = 0; i < count; i++)
        {
            var child = item.GetChild(i);
            if (child.gameObject.activeSelf && NativeFrame.Visible(child.name)) Branch(child, node);
        }

        return node;
    }
}
