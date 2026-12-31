using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace EnhancedGunsmith;

// EGS1 is a little-endian, per-material triangle stream. Keep the reader Unity-free so
// the build can exercise the actual embedded data without starting the IL2CPP player.
internal sealed class SceneBatch
{
    internal const string Resource = "EnhancedGunsmith.Bay06.egscene";
    internal string Name;
    internal string MaterialKey => Name[(Name.IndexOf('/') + 1)..];
    internal byte R, G, B;
    internal float Metallic, Smoothness, Emission;
    internal float[] Vertices; // position.xyz, normal.xyz, uv.xy
    internal int[] Indices;
    internal byte[] Image;

    internal static IEnumerable<SceneBatch> Read(Stream stream)
    {
        using var input = new BinaryReader(stream ?? throw new InvalidDataException("Missing " + Resource));
        if (input.ReadUInt32() != 0x31534745)
        {
            throw new InvalidDataException("Invalid EGS1 header");
        }

        int count = Bounded(input.ReadInt32(), 1, 64);
        for (int i = 0; i < count; i++)
        {
            var batch = new SceneBatch
            {
                Name = Encoding.ASCII.GetString(input.ReadBytes(Bounded(input.ReadByte(), 1, 64))),
                R = input.ReadByte(), G = input.ReadByte(), B = input.ReadByte(),
                Metallic = input.ReadSingle(), Smoothness = input.ReadSingle(), Emission = input.ReadSingle()
            };
            int vertices = Bounded(input.ReadInt32(), 3, 65534);
            int faces = Bounded(input.ReadInt32(), 1, 131072);
            int bytes = Bounded(input.ReadInt32(), 0, 8 * 1024 * 1024);
            batch.Vertices = new float[vertices * 8];
            batch.Indices = new int[faces * 3];
            batch.Image = new byte[bytes];
            stream.ReadExactly(MemoryMarshal.AsBytes(batch.Vertices.AsSpan()));
            stream.ReadExactly(MemoryMarshal.AsBytes(batch.Indices.AsSpan()));
            stream.ReadExactly(batch.Image);
            foreach (int index in batch.Indices)
            {
                Bounded(index, 0, vertices - 1);
            }

            yield return batch;
        }

        if (stream.Position != stream.Length)
        {
            throw new InvalidDataException("Trailing EGS1 data");
        }
    }

    private static int Bounded(int value, int min, int max) => value >= min && value <= max
        ? value : throw new InvalidDataException($"EGS1 value {value} outside [{min}, {max}]");
}

internal enum BackgroundMode { Original, Native, Workshop, Still }

internal static class BackgroundCycle
{
    internal static BackgroundMode Start(bool installed, bool enabled, bool preferNative) => !installed || !enabled
        ? BackgroundMode.Original : preferNative ? BackgroundMode.Native : BackgroundMode.Workshop;

    internal static BackgroundMode Next(BackgroundMode mode, bool installed, bool snapshot) => mode switch
    {
        BackgroundMode.Native when installed => BackgroundMode.Workshop,
        BackgroundMode.Workshop => BackgroundMode.Original,
        BackgroundMode.Original when snapshot => BackgroundMode.Still,
        _ when installed => BackgroundMode.Native,
        _ => BackgroundMode.Original
    };
}

// Coordinates in the shipped bunker_2 highlight_transform, in metres. The forward
// direction of the preview maps to (+cos pitch, -sin pitch, 0) in bunker space.
internal static class NativeFrame
{
    internal const float X = 0.665f, Y = 0.894f, Z = 5.86f;
    internal const float Height = 0.305f;
    internal const float Pitch = 46f;
    private static readonly float Cos = MathF.Cos(Pitch * MathF.PI / 180);
    private static readonly float Sin = MathF.Sin(Pitch * MathF.PI / 180);

    // Same framing for every item. At 1 m a 16:9 screen spans 1.36 m horizontally.
    internal static float FieldOfView(float aspect)
    {
        if (!float.IsFinite(aspect) || aspect <= 0) throw new InvalidDataException("Invalid preview aspect");
        return 360f / MathF.PI * MathF.Atan(MathF.Max(0.3825f, 0.68f / aspect));
    }

    // Fit on entry only, without scaling either object or changing the lens per item.
    // x/y/z are a corner of the model bounds in camera space, in metres.
    internal static float Retreat(float x, float y, float z, float halfSlope, float aspect, float near)
    {
        float distance = MathF.Max(MathF.Abs(x) / aspect, MathF.Abs(y)) / (halfSlope * 0.94f);
        float move = MathF.Max(0, MathF.Max(near + 0.015f, distance) - z);
        if (!float.IsFinite(move)) throw new InvalidDataException("Invalid preview bounds");
        return move;
    }

    // A part's oriented box projected onto each desk axis. Translate the set away
    // along the optical axis only for contact; never resize the desk or the item.
    internal static float Separation(int tier, float left, float right, float bottom, float back)
    {
        // Ramp up before each obstacle instead of snapping the background on contact.
        // Clearance against the cabinet must also hold after *other* parts lift the set
        // relative to the gun. Use its full depth over the corresponding horizontal span.
        float floor = 0.085f;
        float limit = 1.18f - 0.27f * Ramp(-left, 0.245f);
        if (tier >= 2)
        {
            float side = MathF.Max(Ramp(-left, 0.245f), Ramp(right, 0.32f));
            limit = 0.92f - 0.10f * side;
            floor += 0.145f * Ramp(right, tier == 2 ? 0.32f : 0.515f);
            if (tier == 3) floor += 0.12f * Ramp(right, 0.665f); // vise on the return desk
        }

        float offset = MathF.Max(0, MathF.Max((floor - Height - bottom) / Sin, (X + back - limit) / Cos));
        if (!float.IsFinite(offset)) throw new InvalidDataException("Invalid native workbench bounds");
        return offset;
    }

    private static float Ramp(float value, float edge) => Math.Clamp(1 + (value - edge) / 0.12f, 0, 1);

    internal static bool Visible(string name)
    {
        int lod = name.LastIndexOf("_lod", StringComparison.OrdinalIgnoreCase);
        return (lod < 0 || name.AsSpan(lod + 4).SequenceEqual("0"))
            && !name.Contains("shadow", StringComparison.OrdinalIgnoreCase)
            && !name.Contains("crush", StringComparison.OrdinalIgnoreCase);
    }
}

// The renderer box transformed into Rotator space, with three oriented half-edges.
// Keep the projection math in managed code, shared with the offline geometry tests.
internal readonly struct PartBox(Vector3 center, Vector3 x, Vector3 y, Vector3 z)
{
    internal float Support(Vector3 axis) => Vector3.Dot(center, axis)
        + MathF.Abs(Vector3.Dot(x, axis)) + MathF.Abs(Vector3.Dot(y, axis)) + MathF.Abs(Vector3.Dot(z, axis));

    // The eight extremes are needed for projection. A centre and six face centres
    // additionally catch thin obstacles passing between the corner sight lines.
    internal const int Samples = 15;
    internal Vector3 Sample(int i) => i switch
    {
        < 8 => center + ((i & 1) == 0 ? -x : x) + ((i & 2) == 0 ? -y : y) + ((i & 4) == 0 ? -z : z),
        8 => center, 9 => center - x, 10 => center + x, 11 => center - y, 12 => center + y,
        13 => center - z, _ => center + z
    };

    internal float Radius(Vector3 origin)
    {
        float max = 0;
        for (int i = 0; i < 8; i++)
        {
            var p = Sample(i) - origin;
            max = MathF.Max(max, p.Y * p.Y + p.Z * p.Z);
        }
        return MathF.Sqrt(max);
    }
}

// The origin on the desk stays fixed for the lifetime of a preview. In desk space
// +X is the long axis of the gun, +Y the table normal and +Z points at the cabinet.
internal readonly struct TabletopFrame
{
    internal const float Gap = .0015f; // above the highest lip, not the recessed sheet
    internal const float FocusHeight = .075f, FocusX = .72f;

    // Only render copies intersecting the work strip are put away. Keep the back
    // row, lamp, cabinet body and the vise on L3's separate return table.
    internal static readonly HashSet<string> Stowed = new(StringComparer.Ordinal)
    {
        "Toolbox_DoorL", "Toolbox_DoorR", "Vise (1)", "garb_metal_circle 1", "item_insulation_tape", "item_screw_bolts",
        "item_tools_screwdriver (3)", "item_tools_toolset", "handguard_ak_caa_quad_rail_polymer",
        "laptop_open", "PC_computer_mouse", "cable", "item_equipment_headset_comtacII",
        "drawing_03 (1)", "drawing_06 (1)", "paper_table1", "paper_wall2_P (23)", "paper_wall2_P (27)",
        "glass", "glass (1)", "glass (2)", "screw_bolts_nuts_half (3)", "screw_bolts_nuts_half (4)",
        "screw_bolts_nuts_half (8)", "patron_12x70", "patron_12x70 (2)", "patron_12x70 (3)",
        "patron_12x70 (4)", "patron_12x70 (5)", "patron_12x70 (6)", "patron_12x70 (7)", "patron_12x70 (9)",
        "item_tools_pliers", "item_tools_pliers (1)", "item_tools_pliers (3)", "patron_9x39_sp6",
        "patron_9x39_sp6 (1)", "patron_9x39_sp6 (2)", "patron_9x39_sp6 (3)", "patron_9x39_sp6 (4)",
        "patron_9x39_sp6 (5)", "patron_9x39_sp6 (6)", "patron_9x39_sp6 (7)", "patron_9x39_sp6 (8)", "patron_9x39_sp6 (9)"
    };
    internal const float RearLimit = .94f;
    internal readonly float CentreX, Swing;
    internal readonly Vector3 Centre;
    private readonly List<PartBox> parts;

    private static float Support(List<PartBox> boxes, Vector3 axis)
    {
        float farthest = float.NegativeInfinity;
        foreach (var part in boxes) farthest = MathF.Max(farthest, part.Support(axis));
        return farthest;
    }

    internal TabletopFrame(int tier, List<PartBox> boxes)
    {
        parts = boxes;
        var max = new Vector3(Support(boxes, Vector3.UnitX), Support(boxes, Vector3.UnitY), Support(boxes, Vector3.UnitZ));
        var min = -new Vector3(Support(boxes, -Vector3.UnitX), Support(boxes, -Vector3.UnitY), Support(boxes, -Vector3.UnitZ));
        Centre = (max + min) * .5f;
        float halfLength = (max.X - min.X) * .5f, radius = 0;
        foreach (var part in boxes) radius = MathF.Max(radius, part.Radius(Centre));
        if (!(halfLength > 0 && radius > 0) || !float.IsFinite(halfLength + radius))
            throw new InvalidDataException("Invalid tabletop dimensions");

        // Maximum rear projection through a complete roll is bounded by the swept
        // radius plus halfLength * |sin(swing)|. Reserve room once, not on every drag.
        // The first two desks have a shallower top. Keep the axis on the desk even
        // for a deep magazine; trade some in-plane travel for the extra thickness.
        float front = tier == 3 ? .48f : .685f;
        float room = RearLimit - radius - front;
        if (room <= 0) throw new InvalidDataException("Model exceeds the tabletop work area");
        CentreX = Math.Clamp(RearLimit - radius - (tier == 3 ? .085f : .04f), front, tier == 3 ? .685f : .795f);
        Swing = MathF.Min(15, MathF.Asin(MathF.Min(1, (RearLimit - CentreX - radius) / halfLength)) * 180 / MathF.PI);
    }

    // All inputs are metres and degrees. Unity Euler(x,y,0) applies X, then Y.
    internal (float roll, float swing, float height, float zoom) Solve(float yaw, float tilt, float aspect, float near)
    {
        const float rad = MathF.PI / 180;
        float roll = 90 + yaw, swing = Swing * Math.Clamp(tilt / 30, -1, 1);
        var turn = Quaternion.CreateFromYawPitchRoll(swing * rad, roll * rad, 0);
        var down = Vector3.Transform(-Vector3.UnitY, Quaternion.Conjugate(turn));
        float height = Support(parts, down) - Vector3.Dot(Centre, down) + Gap;
        var desk = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -NativeFrame.Pitch * rad);
        var point = Vector3.Transform(new Vector3(0, height - FocusHeight, CentreX - FocusX), desk);
        var inverse = Quaternion.Conjugate(desk * turn);
        var boxes = parts;
        var centre = Centre;

        // x / slope <= z + distance: project onto each side and the near plane.
        float Plane(float x, float y)
        {
            var normal = new Vector3(x, y, -1);
            var axis = Vector3.Transform(normal, inverse);
            return Support(boxes, axis) - Vector3.Dot(centre, axis) + Vector3.Dot(point, normal);
        }
        float v = 1 / (.94f * MathF.Tan(NativeFrame.FieldOfView(aspect) * rad / 2));
        float h = v / aspect;
        float fit = MathF.Max(Plane(0, 0) + near + .015f,
            MathF.Max(MathF.Max(Plane(-h, 0), Plane(h, 0)), MathF.Max(Plane(0, -v), Plane(0, v))));
        if (!float.IsFinite(fit + height) || fit > 2.7f) throw new InvalidDataException("Invalid tabletop framing");
        return (roll, swing, height, MathF.Max(fit, .45f));
    }

    internal static float Zoom(float requested, float minimum, float previous, float seconds)
    {
        float target = Math.Clamp(requested, minimum, 2.7f);
        // Back out before a clip; ease back in without accumulating automatic travel.
        return target >= previous ? target : target + (previous - target) * MathF.Exp(-12 * seconds);
    }
}

// The desk is framed in camera space, not attached to the rotating model. In perspective
// both depth and scale change by the same factor, so all desk pixels stay fixed at zoom.
internal static class WorkshopFrame
{
    internal const float Pitch = 46f;
    internal const float TargetZ = 0.075f;
    internal const float HalfHeight = 0.71f;
    internal const float Clearance = 0.075f; // also clears the 64 mm parts trays, in set metres
    internal static readonly float SinPitch = MathF.Sin(Pitch * MathF.PI / 180f);

    // support = farthest extent of the model measured against the table normal from camera.
    internal static (float depth, float scale) Fit(float support, float fov, float orthoSize)
    {
        float slope = orthoSize > 0 ? 0 : MathF.Tan(fov * MathF.PI / 360f) / HalfHeight;
        float fixedScale = orthoSize / HalfHeight;
        float depth = (support + Clearance * fixedScale) / (SinPitch - Clearance * slope);
        float scale = fixedScale + slope * depth;
        if (!float.IsFinite(depth) || !float.IsFinite(scale) || depth <= 0 || scale <= 0)
        {
            throw new InvalidDataException("Invalid workbench projection");
        }

        return (depth, scale);
    }
}
