using System;
using System.Numerics;

namespace EnhancedGunsmith;

// 0..3 match EFT.Hideout.ELightingLevel, NOT EAreaType.Workbench.CurrentLevel.
internal enum LightGroup { Task = -2, Auto = -1, Off, Candles, Bulbs, Fluorescent, Classic }

internal readonly record struct LightingPlan(LightGroup Room, float Desk, float Ambient, bool Shadows)
{
    internal const float MaxDesk = 2.5f, MaxAmbient = 3f;

    // An unavailable selection falls back to the highest ordinary unlocked level.
    // The workbench has no local lamp bank for either seasonal scene override.
    internal static LightGroup Follow(int selected, int? unlocked, bool outOfFuel)
    {
        if (selected is 10 or 20) return LightGroup.Off;
        int maximum = Math.Clamp(unlocked ?? 3, 0, 3);
        int level = selected >= 0 && selected <= maximum ? selected : unlocked.HasValue ? maximum : 2;
        return outOfFuel && level >= 2 ? LightGroup.Off : (LightGroup)level;
    }

    internal float Intensity(LightGroup group, float nominal)
    {
        if (group == LightGroup.Task) return nominal * Gain(Desk, MaxDesk);
        return group == Room && group > LightGroup.Off ? nominal * Gain(Ambient, MaxAmbient) : 0;
    }

    private static float Gain(float value, float max) => float.IsFinite(value) ? Math.Clamp(value, 0f, max) : 1f;
}

// Desk-local calibration of bunker_2 (48982). Native previews use live anchors;
// the nominal energy must not come from a switched-off or flickering component.
// Bay 06 has no map dependency and uses the level 2 measurements.
internal readonly record struct RoomEmitter(LightGroup Group, string Path, Vector3 Position, Vector3 Tint,
    float Energy, float Range, float Outer = 0, float Inner = 0)
{
    internal static RoomEmitter[] Layout(int tier)
    {
        bool first = tier == 1, last = tier == 3;
        var wax = new Vector3(.257f, .182f, .070f);
        float x = first ? .579f : .401f;
        const string tube = "3light/Lum_lamp_hideout (3)/Point light";
        return new RoomEmitter[]
        {
            new(LightGroup.Candles, "1light/candle_withfire (7)/!candle_fire",
                first ? new(-.501f,.201f,.077f) : new(-.456f,.201f,.468f), wax, 8f, 1.3f),
            new(LightGroup.Candles, "1light/candle_withfire (8)/!candle_fire",
                first || last ? new(-.070f,.141f,.515f) : new(.295f,1.279f,.354f), wax, 8f, 1.3f),
            new(LightGroup.Candles, "1light/candle_withfire (9)/!candle_fire",
                first ? new(-1.542f,-.043f,.142f) : last ? new(-1.287f,-.148f,.455f) : new(-1.806f,.419f,.410f), wax, 8f, 1.3f),
            new(LightGroup.Candles, "1light/candle6_withfire (4)/!candle_fire",
                first ? new(1.039f,-.230f,-.206f) : last ? new(1.167f,.277f,.179f) : new(1.183f,-.610f,.292f),
                new(.206f,.153f,.073f), 5.98f, last ? 1.54f : 2.59f),
            // table_lamp1 is already represented by the independently controlled task light.
            new(LightGroup.Bulbs, "2light/patron_lamp_hideout (4)/Point light",
                last ? new(1.188f,1.045f,-1.685f) : new(1.188f,.677f,-1.758f),
                new(.250f,.218f,.149f), 7.28f, first ? 4.47f : last ? 3.5f : 4f),
            // Downlight and bounce. The upward cone faces a ceiling absent from the preview.
            new(LightGroup.Fluorescent, tube + " (1)", new(x, first || last ? 2.071f : 2.144f, -.994f),
                new(.875f,.946f,1f), last ? 6f : 5f, 4.784f, 100.88f, 82.05f),
            new(LightGroup.Fluorescent, tube + " (2)", new(x, last ? -1.276f : -1.279f, first || last ? -.994f : -1.227f),
                new(.897f,.974f,1f), first ? 2f : .6f, 4.74f)
        };
    }
}
