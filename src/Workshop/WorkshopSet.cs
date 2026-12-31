using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace EnhancedGunsmith;

// The root, render nodes and lights belong to the plugin. Only Bay 06 owns assets;
// native meshes/materials are borrowed and must never be destroyed or edited here.
internal sealed partial class WorkshopSet : IDisposable
{
    // Unnamed layer in 48982. Layer 31 is Grass, not a spare layer in this build.
    internal const int Layer = 7;
    internal const int Mask = 1 << Layer;
    private readonly List<Object> assets = new();
    private readonly List<(Light light, float range, float energy, LightGroup group)> lights = new();
    private readonly GameObject root = new("EG / Bay 06");
    private Light key;
    private float lastScale;
    private LightingPlan lastLighting;

    internal bool Alive => root && key && (!Native || (source && desk && desk.sharedMaterial));
    internal string ShaderName { get; private set; }

    internal void Build(int weaponMask)
    {
        root.SetActive(false);
        root.layer = Layer;
        var shader = LitShader();
        ShaderName = shader.name;
        var stream = typeof(WorkshopSet).Assembly.GetManifestResourceStream(SceneBatch.Resource);
        // Separate renderers can fade independently without decoding the same texture twice.
        var materials = new Dictionary<string, Material>();
        foreach (var batch in SceneBatch.Read(stream))
        {
            var part = Child(batch.Name);
            var mesh = BuildMesh(batch);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.AddComponent<MeshRenderer>();
            var key = batch.MaterialKey;
            if (!materials.TryGetValue(key, out var material)) materials[key] = material = BuildMaterial(batch, shader);
            renderer.sharedMaterial = material;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.receiveShadows = true;
            renderer.shadowCastingMode = batch.Emission > 0 ? ShadowCastingMode.Off : ShadowCastingMode.On;
            Track(renderer, mesh.bounds, batch);
        }

        // Let the shadow-casting spot light the work area. The small glow at the
        // shade should not act as a second, shadowless key on the entire weapon.
        int mask = Mask | weaponMask;
        var source = new Vector3(-0.54f, 0.82f, -0.42f);
        KeyLight(mask, source, new Vector3(-0.08f, 0, -0.08f), 5.2f);
        Lamp("Window fill", mask, new Vector3(0.84f, 0.79f, -0.33f), new Color(0.55f, 0.72f, 1f), 0.48f, 2.55f, LightGroup.Classic);
        BuildRoomLights(mask);
        Lamp("Bulb", mask, new Vector3(-0.69f, 0.60f, -0.085f), new Color(1f, 0.67f, 0.36f), 0.42f, 0.72f);
    }

    private void KeyLight(int mask, Vector3 at, Vector3 target, float energy)
    {
        key = Lamp("Desk key", mask, at, new Color(1f, 0.82f, 0.59f), energy, 2.85f);
        key.type = LightType.Spot;
        key.transform.localRotation = Quaternion.LookRotation(target - at);
        key.spotAngle = 66f;
        key.innerSpotAngle = 28f;
        key.shadowResolution = LightShadowResolution.High;
        key.shadowStrength = 0.94f;
        key.shadowBias = 0.024f;
        key.shadowNormalBias = 0.18f;
    }

    internal void Place(Vector3 origin, Quaternion rotation, float scale, LightingPlan lighting)
    {
        var anchor = root.transform;
        anchor.SetPositionAndRotation(origin, rotation);
        if (scale != lastScale)
        {
            anchor.localScale = Vector3.one * scale;
            foreach (var (light, range, _, _) in lights) light.range = range * scale;
            key.shadowNearPlane = Mathf.Max(0.01f, 0.045f * scale);
        }

        if (lastScale == 0 || lighting != lastLighting)
        {
            foreach (var (light, _, energy, group) in lights)
            {
                float intensity = lighting.Intensity(group, energy);
                light.intensity = intensity;
                light.enabled = intensity > 0;
            }
            key.shadows = lighting.Shadows && key.enabled ? LightShadows.Soft : LightShadows.None;
            lastLighting = lighting;
        }
        lastScale = scale;

        if (!root.activeSelf)
        {
            root.SetActive(true);
        }
    }

    internal void Hide()
    {
        ClearObstructions();
        if (root && root.activeSelf)
        {
            root.SetActive(false);
        }
    }

    private GameObject Child(string name, Transform parent = null)
    {
        var child = new GameObject(name);
        child.transform.SetParent(parent ? parent : root.transform, false);
        child.layer = Layer;
        return child;
    }

    private Light Lamp(string name, int mask, Vector3 at, Color tint, float energy, float range,
        LightGroup group = LightGroup.Task)
    {
        var light = Child(name).AddComponent<Light>();
        light.type = LightType.Point;
        light.transform.localPosition = at;
        light.color = tint;
        light.renderMode = LightRenderMode.ForcePixel;
        light.cullingMask = mask;
        light.shadows = LightShadows.None;
        lights.Add((light, range, energy, group));
        return light;
    }

    private static Shader LitShader()
    {
        foreach (string name in new[] { "Standard", "Standard (Specular setup)", "Legacy Shaders/Diffuse" })
        {
            var shader = Shader.Find(name);
            if (shader && shader.isSupported)
            {
                return shader;
            }
        }

        throw new InvalidOperationException("No supported lit workbench shader");
    }

    private Material BuildMaterial(SceneBatch batch, Shader shader)
    {
        var material = new Material(shader);
        assets.Add(material);
        material.name = "EG / " + batch.MaterialKey;
        var tint = new Color(batch.R / 255f, batch.G / 255f, batch.B / 255f, 1f);
        material.SetColor("_Color", tint);
        if (material.HasProperty("_Metallic"))
        {
            material.SetFloat("_Metallic", batch.Metallic);
        }

        if (material.HasProperty("_Glossiness"))
        {
            material.SetFloat("_Glossiness", batch.Smoothness);
        }

        if (batch.Emission > 0 && material.HasProperty("_EmissionColor"))
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", tint * batch.Emission);
        }

        if (batch.Image.Length != 0)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            assets.Add(texture);
            if (!ImageConversion.LoadImage(texture, batch.Image, true))
            {
                throw new InvalidDataException("Cannot decode " + batch.Name);
            }

            texture.name = material.name;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Trilinear;
            texture.anisoLevel = 4;
            material.SetTexture("_MainTex", texture);
        }

        return material;
    }

    private Mesh BuildMesh(SceneBatch batch)
    {
        var raw = batch.Vertices;
        int count = raw.Length / 8;
        var positions = new Vector3[count];
        var normals = new Vector3[count];
        var uv = new Vector2[count];
        for (int i = 0, j = 0; i < count; i++, j += 8)
        {
            positions[i] = new Vector3(raw[j], raw[j + 1], raw[j + 2]);
            normals[i] = new Vector3(raw[j + 3], raw[j + 4], raw[j + 5]);
            uv[i] = new Vector2(raw[j + 6], raw[j + 7]);
        }

        var mesh = new Mesh();
        assets.Add(mesh);
        mesh.name = "EG / " + batch.Name;
        mesh.vertices = positions;
        mesh.normals = normals;
        mesh.uv = uv;
        mesh.triangles = batch.Indices;
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        mesh.UploadMeshData(true);
        return mesh;
    }

    public void Dispose()
    {
        Hide();
        if (root)
        {
            Object.Destroy(root);
        }

        foreach (var asset in assets)
        {
            if (asset)
            {
                Object.Destroy(asset);
            }
        }

        assets.Clear();
        lights.Clear();
    }
}
