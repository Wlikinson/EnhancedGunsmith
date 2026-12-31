using System;
using EFT;
using EFT.Hideout;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace EnhancedGunsmith;

// Observe EFT's own map preload. No additive scene, player creation, screen transitions,
// callbacks into a closed editor or manual unloading of a shared map/token.
internal sealed class NativeBench
{
    private const string SceneName = "bunker_2";
    private readonly NativeLoadWindow window = new(Time.realtimeSinceStartup);
    private readonly System.Diagnostics.Stopwatch elapsed = System.Diagnostics.Stopwatch.StartNew();
    private bool started;
    private string origin = "resident";
    private long mapMs, copyMs;

    internal void ReportReady(long bindMs)
    {
        Plugin.Logger.LogInfo($"[EG:startup] source={origin} mapMs={mapMs} copyMs={copyMs} "
            + $"bindMs={bindMs} totalMs={elapsed.ElapsedMilliseconds}");
    }

    internal WorkshopSet Poll(int weaponMask, int requestedLevel, bool preload, bool tabletop)
    {
        float now = Time.realtimeSinceStartup;
        if (!window.ProbeScene(now)) return null;

        var scene = SceneManager.GetSceneByName(SceneName);
        TarkovApplication.Exist(out var app);
        if (scene.IsValid() && scene.isLoaded)
        {
            return Assemble(scene, app, requestedLevel, weaponMask, tabletop);
        }

        var controller = app ? app.HideoutControllerAccess : null;
        var loader = controller?._hideoutGameLoader;
        var task = loader?._loadHideoutMapTask;
        if (loader != null && (loader.IsLoaded || loader._hideoutSceneToken != null || task?.IsCompletedSuccessfully == true)
            && window.SearchMerged(now))
        {
            // A completed map preload need not have created a HideoutGame. Look for the
            // inactive workbench even if the loader merged the roots into another scene.
            foreach (var area in Object.FindObjectsByType<HideoutArea>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (area && area.name == "10_workbench")
                {
                    return Assemble(area.gameObject.scene, app, requestedLevel, weaponMask, tabletop, area.transform);
                }
            }
        }

        if (task != null && (task.IsFaulted || task.IsCanceled))
        {
            throw new InvalidOperationException("Hideout map preload failed or cancelled");
        }

        if (!started)
        {
            origin = "in-flight";
            if (!scene.IsValid() && task == null && loader != null && !loader.IsLoaded
                && loader._loadHideoutTask == null && loader._hideoutSceneToken == null)
            {
                if (!preload)
                {
                    throw new InvalidOperationException("Bunker not resident and map preload disabled");
                }

                origin = "requested";
                controller.StartLoadHideoutMap();
                Plugin.Logger.LogInfo("[EG:native] Requested EFT hideout map preload");
            }
            else if (!scene.IsValid() && loader == null)
            {
                throw new InvalidOperationException("No hideout map loader");
            }

            started = true;
            Workbench.Notify(Language.Pick("正在载入藏身处工作台，可继续编辑", "Loading the hideout workbench. You can keep editing."));
        }

        if (window.Expired(now))
        {
            throw new TimeoutException("Bunker not resident after 45 seconds");
        }

        return null;
    }

    private static int Tier(TarkovApplication app, int requested)
    {
        if (requested is >= 1 and <= 3)
        {
            return requested;
        }

        var areas = app ? app._hideout?.AreaDatas : null;
        if (areas != null)
        {
            for (int i = 0; i < areas.Count; i++)
            {
                var data = areas[i];
                if (data?.Template?.Type == EAreaType.Workbench)
                {
                    // Level zero is the pile of debris, not a working desk.
                    return Math.Clamp(data.CurrentLevel, 1, 3);
                }
            }
        }

        return 2;
    }

    private WorkshopSet Assemble(Scene scene, TarkovApplication app, int requested, int mask, bool tabletop, Transform bench = null)
    {
        mapMs = elapsed.ElapsedMilliseconds;
        Transform style = null;
        foreach (var root in scene.GetRootGameObjects())
        {
            string name = root.name;
            if (name == "10_workbench") bench = root.transform;
            else if (name == "STYLE") style = root.transform;
            if (bench && style) break;
        }

        int tier = Tier(app, requested);
        var level = bench ? bench.Find("level" + tier) : null;
        var props = level ? level.Find("highlight_transform") : null;
        var lamp = level ? level.Find("light_levels/2light/table_lamp1 (4)") : null;
        if (!props || !lamp)
        {
            throw new InvalidOperationException($"Missing bunker workbench level {tier} or lamp in {scene.name}");
        }

        var set = new WorkshopSet();
        try
        {
            set.BuildNative(props, lamp, style, tier, mask, tabletop);
            copyMs = elapsed.ElapsedMilliseconds - mapMs;
            return set;
        }
        catch
        {
            set.Dispose();
            throw;
        }
    }
}
