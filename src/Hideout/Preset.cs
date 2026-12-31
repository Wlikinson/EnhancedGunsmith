using System;
using System.Collections.Generic;
using System.Linq;
using EFT;
using EFT.Hideout;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.WeaponModding;
using UnityEngine;
using Items = EFT.InventoryLogic.ItemExtensions;
using Object = UnityEngine.Object;

namespace EnhancedGunsmith;

internal static class Preset
{
    private static Weapon snapshot;
    private static string profile;
    private static WeaponPreviewPool pool;
    private static WeaponPreview preview;
    private static HideoutPlayerOwner owner;
    private static HideoutArea bench;
    private static bool placed;
    private static float deadline;
    private static readonly List<(GameObject obj, int layer)> layers = new();

    internal static bool Stored => snapshot != null;
    internal static string StoredId => snapshot?.Id;
    internal static bool Showing => !ReferenceEquals(preview, null);

    internal static bool BelongsTo(string id) => Stored && !string.IsNullOrEmpty(id) && profile == id;

    // Both the editor and the range get a fresh, detached tree. Never hand out the saved item.
    internal static Weapon CopyStored(string id) => BelongsTo(id) ? Copy(snapshot, out _) : null;

    // Compare slot paths, templates and stack counts, not the new instance IDs.
    private static string[] Shape(Weapon weapon, HashSet<string> ids)
    {
        var rows = new List<string>();
        IEnumerable<Item> items = Items.GetAllItems(weapon);
        foreach (var item in items)
        {
            if (!ids.Add(item.Id))
            {
                throw new InvalidOperationException("Shared or duplicate item id");
            }

            var step = item;
            string path = item.StringTemplateId + ":" + item.StackObjectsCount;
            int depth = 0;
            while (step.Pointer != weapon.Pointer)
            {
                var slot = step.CurrentAddress?.Container;
                if (slot?.ParentItem == null || ++depth > 64)
                {
                    throw new InvalidOperationException("Detached or cyclic item tree");
                }

                path = slot.ID + "/" + path;
                step = slot.ParentItem;
            }

            rows.Add(path);
        }

        rows.Sort(StringComparer.Ordinal);
        return rows.ToArray();
    }

    private static Weapon Copy(Weapon original, out int count)
    {
        var copy = Items.CloneItem<Item>(original, null)?.TryCast<Weapon>();
        if (copy == null
            || copy.Pointer == original.Pointer
            || copy.Id == original.Id
            || copy.CurrentAddress != null
            || copy.StringTemplateId != original.StringTemplateId)
        {
            throw new InvalidOperationException("Invalid clone root");
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var before = Shape(original, ids);
        if (!before.SequenceEqual(Shape(copy, ids)))
        {
            throw new InvalidOperationException("Item tree did not round-trip");
        }

        count = before.Length;
        return copy;
    }

    internal static void Save(EditBuildScreen editor, Weapon weapon)
    {
        string id = editor._profile?.Id;
        if (weapon == null || string.IsNullOrEmpty(id))
        {
            Workbench.Notify(Language.Pick($"{Hotkeys.Store.Label}: 当前无武器可暂存",
                $"{Hotkeys.Store.Label}: No weapon to store."), warning: true);
            return;
        }

        var copy = Copy(weapon, out int count);
        RangeTrial.Clear();
        snapshot = copy;
        profile = id;
        Plugin.Logger.LogInfo($"[EG:ram] STORED / {count} ITEMS / tpl={weapon.StringTemplateId}");
        Workbench.Notify(Language.Pick($"已暂存预设 ({count} 件) — 靶场按 {Hotkeys.Store.Label} 试用，工作台可继续编辑或按 {Hotkeys.Recall.Label} 展示",
            $"Stored {count} parts. Range: {Hotkeys.Store.Label} to test. Bench: resume editing or {Hotkeys.Recall.Label} to display."));
    }

    internal static void Toggle()
    {
        if (Showing)
        {
            Release();
            Workbench.Notify(Language.Pick("已收回工作台展示模型", "Removed the model from the workbench."));
            return;
        }

        if (!Stored)
        {
            Workbench.Notify(Language.Pick($"尚未暂存武器 — 请先在预设界面按 {Hotkeys.Store.Label} 暂存",
                $"No stored build. Press {Hotkeys.Store.Label} in the preset editor first."), warning: true);
            return;
        }

        var local = Object.FindFirstObjectByType<HideoutPlayerOwner>();
        var area = BenchAnchor.Find();
        if (!local || !local.HideoutPlayer || !area)
        {
            Workbench.Notify(Language.Pick($"请先进入藏身处工作台再按 {Hotkeys.Recall.Label}",
                $"Visit the hideout workbench before pressing {Hotkeys.Recall.Label}."), warning: true);
            return;
        }

        if (profile != local.HideoutPlayer.ProfileId)
        {
            Clear();
            Workbench.Notify(Language.Pick("存档已切换，已清空暂存预设", "Profile changed. Stored preset cleared."), warning: true);
            return;
        }

        if (local.HideoutPlayer.IsUpdateHideoutPlayerInventoryInProgress)
        {
            Workbench.Notify(Language.Pick("藏身处库存更新中，请稍后再试", "Hideout inventory updating. Try again shortly."), warning: true);
            return;
        }

        try
        {
            var model = Copy(snapshot, out int count);
            owner = local;
            bench = area;
            pool = Object.FindFirstObjectByType<WeaponPreviewPool>();
            if (!pool || !(preview = pool.GetWeaponPreview()))
            {
                throw new InvalidOperationException("Preview pool unavailable");
            }

            deadline = Time.unscaledTime + 20;
            preview.WeaponPreviewCamera.enabled = false;
            preview.SetupItemPreview(model, setAsClosest: false, enableWeaponLights: false);
            Plugin.Logger.LogInfo(
                $"[EG:recall] cloned={count} tpl={model.StringTemplateId} range={local.InShootingRange}");
            Workbench.Notify(Language.Pick($"正在工作台加载暂存模型 ({count} 件) — 再按 {Hotkeys.Recall.Label} 收回",
                $"Loading {count} parts on the bench. Press {Hotkeys.Recall.Label} again to remove."));
        }
        catch (Exception e)
        {
            Release();
            Plugin.Warn("recall", e);
            Workbench.Notify(Language.Pick("召回模型失败，请查看 BepInEx 日志",
                "Could not display the model. Check the BepInEx log."), warning: true);
        }
    }

    internal static void Tick()
    {
        if (!Showing)
        {
            return;
        }

        try
        {
            if (!preview
                || !owner
                || !owner.isActiveAndEnabled
                || !owner.HideoutPlayer
                || !bench
                || !bench.gameObject.activeInHierarchy
                || profile != owner.HideoutPlayer.ProfileId)
            {
                Release();
                return;
            }

            if (placed)
            {
                return;
            }

            if (Time.unscaledTime > deadline)
            {
                Release();
                Workbench.Notify(Language.Pick("暂存模型加载超时，已自动回收", "Model loading timed out. Preview removed."), warning: true);
                return;
            }

            var go = preview._originalObject;
            if (!go || !preview._positionedObject || !go.activeInHierarchy)
            {
                return;
            }

            // Keep ownership with WeaponPreview so Hide() can cancel bundle loads and return its prefab.
            // Move only our borrowed rotator. No inventory registration, hands controller or loot interaction.
            var pivot = preview.Rotator;
            BenchAnchor.Pose(bench, out var pos, out var rot);
            var target = pos + rot * new Vector3(0, -0.08f, 1.15f);
            pivot.SetPositionAndRotation(target, rot);

            var bounds = WeaponPreview.GetBounds(go);
            if (bounds.size.sqrMagnitude < 0.00001f)
            {
                return;
            }

            pivot.position += target - bounds.center;
            foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
            {
                var obj = renderer.gameObject;
                if (obj.layer == 0)
                {
                    continue;
                }

                layers.Add((obj, obj.layer));
                obj.layer = 0;
            }

            placed = true;
            Plugin.Logger.LogInfo($"[EG:placed] workbench={target} bounds={bounds.size} renderers={layers.Count}");
            Workbench.Notify(Language.Pick($"已在工作台展示暂存枪械 — 再按 {Hotkeys.Recall.Label} 收回",
                $"Stored build on display. Press {Hotkeys.Recall.Label} again to remove."));
        }
        catch (Exception e)
        {
            Release();
            Plugin.Warn("placement", e);
        }
    }

    internal static void Release()
    {
        var old = preview;
        var host = pool;
        preview = null;
        pool = null;
        owner = null;
        bench = null;
        placed = false;

        try
        {
            foreach (var (obj, layer) in layers)
            {
                if (obj)
                {
                    obj.layer = layer;
                }
            }

            if (old)
            {
                old.Hide();
                if (host)
                {
                    host.ReturnToPool(old);
                }
            }
        }
        catch (Exception e)
        {
            Plugin.Warn("release", e);
        }
        finally
        {
            layers.Clear();
        }
    }

    internal static void Clear()
    {
        RangeTrial.Clear();
        snapshot = null;
        profile = null;
        Release();
    }
}
