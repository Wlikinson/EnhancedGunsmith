using System;
using System.Collections.Generic;
using System.Linq;
using Cinemachine;
using EFT;
using EFT.Hideout;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.WeaponModding;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace EnhancedGunsmith;

internal static class HideoutView
{
    private const int BgLayer = WorkshopSet.Layer;

    private static RenderTexture still;
    private static Camera destination;
    private static CameraClearFlags savedClearFlags;
    private static bool savedClear;
    private static GameObject bgHost;
    private static Camera bgCamera;
    private static GameObject bgCanvasObj;
    private static RawImage bgImage;

    internal static bool Available => still && still.IsCreated();
    internal static bool Bound => destination && bgCamera && bgImage;

    internal static HideoutArea Bench()
    {
        foreach (var area in Object.FindObjectsByType<HideoutArea>(FindObjectsSortMode.None))
        {
            if (area && area.AreaTemplate != null && area.AreaTemplate.Type == EAreaType.Workbench && area.AreaCamera)
            {
                return area;
            }
        }

        return null;
    }

    private static Camera Output()
    {
        foreach (var brain in Object.FindObjectsByType<CinemachineBrain>(FindObjectsSortMode.None))
        {
            if (brain
                && brain.isActiveAndEnabled
                && brain.OutputCamera
                && brain.OutputCamera.isActiveAndEnabled
                && !brain.OutputCamera.targetTexture)
            {
                return brain.OutputCamera;
            }
        }

        return Camera.main;
    }

    internal static void Pose(HideoutArea bench, out Vector3 position, out Quaternion rotation)
    {
        var anchor = bench.AreaCamera;
        var state = anchor.State;
        position = state.FinalPosition;
        rotation = state.FinalOrientation;
        if (position.sqrMagnitude < 0.0001f || Quaternion.Dot(rotation, rotation) < 0.9f)
        {
            position = anchor.transform.position;
            rotation = anchor.transform.rotation;
        }
    }

    // A frame survives unloading the hideout. Neither the scene nor its virtual camera is retained.
    internal static bool Capture()
    {
        var bench = Bench();
        var source = Output();
        if (!bench || !source)
        {
            string hint = $"{Hotkeys.Background.Label}: 请先进入藏身处（工作台）再取景";
            Workbench.Notify(hint, warning: true);
            return false;
        }

        var go = new GameObject("EG / workbench camera");
        RenderTexture frame = null;
        Camera camera = null;
        var oldTarget = RenderTexture.active;
        try
        {
            go.transform.SetParent(bench.AreaCamera.transform, false);
            Pose(bench, out var position, out var rotation);
            if (position.sqrMagnitude < 0.0001f)
            {
                position = source.transform.position;
                rotation = source.transform.rotation;
            }

            go.transform.SetPositionAndRotation(position, rotation);

            camera = go.AddComponent<Camera>();
            camera.CopyFrom(source);
            camera.enabled = false;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.rect = new Rect(0, 0, 1, 1);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.07f, 0.07f, 0.06f, 1);
            camera.cullingMask &= ~((1 << 5) | (1 << BgLayer) | (1 << LayersMaskController.WeaponPreview));
            camera.useOcclusionCulling = false;
            camera.orthographic = false;
            camera.nearClipPlane = 0.035f;
            float fov = bench.AreaCamera.m_Lens.FieldOfView;
            camera.fieldOfView = Mathf.Clamp(fov > 5f ? fov : source.fieldOfView, 30f, 85f);
            camera.aspect = 16f / 9f;
            camera.ResetWorldToCameraMatrix();
            camera.ResetProjectionMatrix();
            camera.ResetCullingMatrix();

            frame = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32) { name = "EG / bench frame" };
            if (!frame.Create())
            {
                throw new InvalidOperationException("RenderTexture creation failed");
            }

            camera.targetTexture = frame;
            camera.Render();
            SampleLuma(frame, out float avgLuma, out float maxLuma);
            if (maxLuma < 0.01f && camera.actualRenderingPath == RenderingPath.DeferredShading)
            {
                camera.renderingPath = RenderingPath.Forward;
                camera.Render();
                SampleLuma(frame, out avgLuma, out maxLuma);
            }

            Clear();
            still = frame;
            frame = null;
            Plugin.Logger.LogInfo(
                $"[EG:capture] WORKBENCH 1600x900 / {source.name} / {position} / path={camera.actualRenderingPath} "
                + $"luma=(avg:{avgLuma:0.###},max:{maxLuma:0.###})");
            Workbench.Notify($"已选用工作台快照 — 在预设界面按 {Hotkeys.Background.Label} 切换背景");
            return true;
        }
        finally
        {
            if (camera)
            {
                camera.targetTexture = null;
            }

            RenderTexture.active = oldTarget;
            Object.Destroy(go);
            if (frame)
            {
                frame.Release();
                Object.Destroy(frame);
            }
        }
    }

    private static void SampleLuma(RenderTexture source, out float avg, out float max)
    {
        avg = 0f;
        max = 0f;
        RenderTexture small = RenderTexture.GetTemporary(4, 4, 0, RenderTextureFormat.ARGB32);
        var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
        var prev = RenderTexture.active;
        try
        {
            Graphics.Blit(source, small);
            RenderTexture.active = small;
            tex.ReadPixels(new Rect(0, 0, 4, 4), 0, 0, false);
            tex.Apply(false, false);
            float sum = 0f;
            for (int y = 0; y < 4; y++)
            {
                for (int x = 0; x < 4; x++)
                {
                    var c = tex.GetPixel(x, y);
                    float l = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
                    sum += l;
                    if (l > max)
                    {
                        max = l;
                    }
                }
            }

            avg = sum / 16f;
        }
        finally
        {
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(small);
            Object.Destroy(tex);
        }
    }

    // Render the captured RenderTexture via a dedicated ScreenSpaceCamera Canvas + RawImage on BgLayer,
    // ordered strictly below WeaponPreviewCamera. Avoids Deferred GBuffer wipe and HDR CommandBuffer pitfalls.
    internal static void Bind(EditBuildScreen editor)
    {
        var preview = editor._weaponPreview;
        var camera = preview ? preview.WeaponPreviewCamera : null;
        if (!camera || !Available)
        {
            Detach();
            return;
        }

        if (Bound && camera == destination)
        {
            SyncViewport();
            return;
        }

        Detach();
        try
        {
            // Keep the restore target even if canvas creation fails after changing clearFlags.
            destination = camera;
            savedClearFlags = camera.clearFlags;
            savedClear = true;
            camera.clearFlags = CameraClearFlags.Depth;

            bgHost = new GameObject("EG / bench background camera");
            bgCamera = bgHost.AddComponent<Camera>();
            bgCamera.cullingMask = 1 << BgLayer;
            bgCamera.clearFlags = CameraClearFlags.Depth;
            bgCamera.renderingPath = RenderingPath.Forward;
            bgCamera.allowHDR = false;
            bgCamera.allowMSAA = false;
            bgCamera.useOcclusionCulling = false;
            bgCamera.orthographic = true;
            bgCamera.nearClipPlane = 0.1f;
            bgCamera.farClipPlane = 10f;
            bgCamera.depth = camera.depth - 0.05f;
            bgCamera.rect = camera.rect;
            bgCamera.targetTexture = camera.targetTexture;

            bgCanvasObj = new GameObject("EG / bench background canvas", new[] { Il2CppType.Of<RectTransform>() });
            bgCanvasObj.layer = BgLayer;
            var canvas = bgCanvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = bgCamera;
            canvas.planeDistance = 1f;
            canvas.sortingOrder = -1000;

            var imgObj = new GameObject("EG / bench still", new[] { Il2CppType.Of<RectTransform>() });
            imgObj.layer = BgLayer;
            var imgRect = imgObj.transform.Cast<RectTransform>();
            imgRect.SetParent(bgCanvasObj.transform, false);
            imgRect.anchorMin = Vector2.zero;
            imgRect.anchorMax = Vector2.one;
            imgRect.offsetMin = Vector2.zero;
            imgRect.offsetMax = Vector2.zero;

            bgImage = imgObj.AddComponent<RawImage>();
            bgImage.raycastTarget = false;
            bgImage.texture = still;
            bgImage.color = Color.white;

            if (Plugin.Configured.Diagnostics)
            {
                var cams = new List<string>();
                foreach (var c in Camera.allCameras)
                {
                    if (c && c.isActiveAndEnabled)
                    {
                        cams.Add($"{c.name}(d={c.depth:0.##},cf={c.clearFlags},m=0x{c.cullingMask:X})");
                    }
                }

                Plugin.Logger.LogInfo(
                    $"[EG:bind] preview={camera.name} depth={camera.depth:0.##}->{bgCamera.depth:0.##} "
                    + $"clear={savedClearFlags}->Depth rect={camera.rect} cams=[{string.Join(", ", cams)}]");
            }
        }
        catch
        {
            Detach();
            throw;
        }
    }

    internal static void SyncViewport()
    {
        if (!Bound)
        {
            return;
        }

        bgCamera.enabled = destination.isActiveAndEnabled;
        bgCamera.depth = destination.depth - 0.05f;
        bgCamera.rect = destination.rect;
        bgCamera.targetTexture = destination.targetTexture;
        if (bgImage.texture != still)
        {
            bgImage.texture = still;
        }

        if (destination.clearFlags != CameraClearFlags.Depth)
        {
            destination.clearFlags = CameraClearFlags.Depth;
        }
    }

    internal static void Detach()
    {
        if (bgCanvasObj)
        {
            Object.Destroy(bgCanvasObj);
        }

        bgCanvasObj = null;
        bgImage = null;

        if (bgHost)
        {
            Object.Destroy(bgHost);
        }

        bgHost = null;
        bgCamera = null;

        if (savedClear && destination)
        {
            destination.clearFlags = savedClearFlags;
        }

        savedClear = false;
        destination = null;
    }

    internal static void Clear()
    {
        Detach();
        if (still)
        {
            still.Release();
            Object.Destroy(still);
        }

        still = null;
    }
}
