using System;
using BepInEx.Configuration;
using EFT;
using EFT.Hideout;
using UnityEngine;

namespace EnhancedGunsmith;

internal static class RoomLighting
{
    // F12 calls ToString for the current value and every dropdown item. BepInEx
    // serializes separately so switching languages never changes the stored choice.
    private readonly record struct Option(LightGroup Group, string Chinese, string English)
    {
        public override string ToString() => Language.Pick(Chinese, English);
    }

    private static readonly Option[] Choices =
    {
        new(LightGroup.Auto, "跟随藏身处", "Follow Hideout"),
        new(LightGroup.Off, "关闭", "Off"),
        new(LightGroup.Candles, "一级 · 烛光", "1 - Candles"),
        new(LightGroup.Bulbs, "二级 · 白炽灯", "2 - Incandescent"),
        new(LightGroup.Fluorescent, "三级 · 荧光灯", "3 - Fluorescent"),
        new(LightGroup.Classic, "旧版冷补光", "Legacy Cool Fill")
    };
    private static ConfigEntry<Option> mode;
    private static ConfigEntry<float> desk, ambient;
    private static ConfigEntry<bool> shadows;

    private static Option Parse(string value)
    {
        foreach (var choice in Choices)
            if (choice.Chinese == value || choice.English == value) return choice;
        return Choices[0];
    }

    internal static void Bind(ConfigFile config)
    {
        const string section = MenuText.Workshop;
        if (!TomlTypeConverter.CanConvert(typeof(Option)))
            TomlTypeConverter.AddConverter(typeof(Option), new TypeConverter
            {
                ConvertToString = (value, _) => ((Option)value).English,
                ConvertToObject = (text, _) => Parse(text)
            });
        desk = MenuText.Bind(config, section, "02 灯光亮度", "02 Desk Lamp Brightness", 1f,
            "台灯聚光和灯泡的亮度，与环境光分开。设为 0 可单独观察环境光。",
            "Adjust the desk lamp independently. Set to 0 to see ambient light alone.",
            new AcceptableValueRange<float>(0f, LightingPlan.MaxDesk));
        shadows = MenuText.Bind(config, section, "03 实时投影", "03 Real-Time Shadows", true,
            "为台灯主光申请实时阴影。受客户端画质和模型材质限制，不修改全局画质。",
            "Request real-time shadows for the desk lamp. Depends on graphics settings and materials. Does not change global quality.");
        mode = MenuText.Bind(config, section, "09 环境光档位", "09 Ambient Lighting", Choices[0],
            "跟随藏身处选中的照明和供电状态，或固定预览一组灯。与工作台等级独立，不改存档。",
            "Follow hideout lighting and power, or preview a fixed light set. Independent of workbench level. Does not change your save.",
            new AcceptableValueList<Option>(Choices));
        ambient = MenuText.Bind(config, section, "10 环境光亮度", "10 Ambient Brightness", 1f,
            "只调节当前环境灯组。1 为标定亮度，0 为关闭。若藏身处关灯或停电，可先手动选档。",
            "Adjust only the selected ambient lights. 1 is calibrated brightness, 0 is off. If the hideout is dark, choose a light set first.",
            new AcceptableValueRange<float>(0f, LightingPlan.MaxAmbient));
    }

    internal static LightGroup Selection => mode.Value.Group;

    internal static LightingPlan Plan(LightGroup resolved) => new(resolved, desk.Value, ambient.Value, shadows.Value);
}

internal sealed partial class WorkshopSet
{
    private HideoutArea workbenchArea;
    private float nextLightRead;
    private LightGroup lastSelection = LightGroup.Task, resolvedGroup;

    // The map can be resident without an initialized hideout. In that case consult
    // the profile, not the inactive scene roots or a prefab's default enabled bit.
    private LightGroup ReadRoomLevel()
    {
        int selected = -1;
        int? unlocked = null;
        bool outOfFuel = false;
        try
        {
            if (workbenchArea && workbenchArea.Data != null && workbenchArea.CurrentLevel)
                selected = (int)workbenchArea._lightingLevel;
            else if (!string.IsNullOrEmpty(PrefsUtils._profileId))
                selected = (int)HideoutLocalData.GlobalLightingLevel;
        }
        catch (Exception e) { Plugin.Warn("lighting-selection", e); }

        try
        {
            TarkovApplication.Exist(out var app);
            var areas = app ? app._hideout?._areaDataIndex : null;
            if (areas != null && areas.TryGetValue(EAreaType.Illumination, out var data) && data != null)
            {
                unlocked = data.CurrentLevel;
                outOfFuel = data.LightStatus == ELightStatus.OutOfFuel;
            }
        }
        catch (Exception e) { Plugin.Warn("lighting-profile", e); }
        return LightingPlan.Follow(selected, unlocked, outOfFuel);
    }

    internal LightingPlan Lighting()
    {
        var selection = RoomLighting.Selection;
        if (selection != lastSelection || (selection == LightGroup.Auto && Time.realtimeSinceStartup >= nextLightRead))
        {
            var current = selection == LightGroup.Auto ? ReadRoomLevel() : selection;
            if (selection != lastSelection || current != resolvedGroup)
                Plugin.Logger.LogInfo($"[EG:lighting] set={(Native ? $"L{Tier}" : "Bay06")} selection={selection} room={current}");
            resolvedGroup = current;
            lastSelection = selection;
            nextLightRead = Time.realtimeSinceStartup + .5f;
        }
        return RoomLighting.Plan(resolvedGroup);
    }

    private void BuildRoomLights(int mask, Transform room = null, Transform levels = null)
    {
        int live = 0;
        foreach (var emitter in RoomEmitter.Layout(Native ? Tier : 2))
        {
            var p = emitter.Position;
            var c = emitter.Tint;
            var at = new Vector3(p.X, p.Y, p.Z);
            var tint = new Color(c.X, c.Y, c.Z);
            var rotation = Quaternion.Euler(90f, 0f, 0f);
            float range = emitter.Range, outer = emitter.Outer, inner = emitter.Inner;
            if (levels)
            {
                // Look up disabled branches as well, but never enable or clone the source.
                try
                {
                    var anchor = levels.Find(emitter.Path);
                    var original = anchor ? anchor.GetComponent<Light>() : null;
                    if (original && original.type == (outer > 0 ? LightType.Spot : LightType.Point))
                    {
                        at = room.localPosition + room.localRotation * source.InverseTransformPoint(anchor.position);
                        rotation = room.localRotation * Quaternion.Inverse(source.rotation) * anchor.rotation;
                        if (original.range > 0f) range = original.range;
                        var color = original.color;
                        if (color.maxColorComponent > 0f) tint = color;
                        if (outer > 0 && original.spotAngle > 0)
                        {
                            outer = original.spotAngle;
                            inner = original.innerSpotAngle;
                        }
                        live++;
                    }
                }
                catch (Exception e) { Plugin.Warn("lighting-anchor", e); }
            }

            var lamp = Lamp("Room / " + emitter.Path, mask, at, tint, emitter.Energy, range, emitter.Group);
            if (outer <= 0) continue;
            lamp.type = LightType.Spot;
            lamp.transform.localRotation = rotation;
            lamp.spotAngle = outer;
            lamp.innerSpotAngle = Mathf.Clamp(inner, 0f, outer);
        }
        if (Native) Plugin.Logger.LogInfo($"[EG:lighting] L{Tier} native anchors={live}/7");
    }
}
