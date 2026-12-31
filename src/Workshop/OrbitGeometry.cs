using System;
using System.Collections.Generic;
using System.Numerics;

namespace EnhancedGunsmith;

// Offsets from the native optical axis, not from the last rendered camera.
internal readonly record struct OrbitAngles(float Yaw, float Pitch)
{
    private const float Rad = MathF.PI / 180;

    internal OrbitAngles Drag(float dx, float dy, float pixels, bool desk)
    {
        if (!float.IsFinite(dx + dy + pixels) || pixels <= 0) return this;
        float scale = 180f / pixels;
        float yaw = MathF.IEEERemainder(Yaw - dx * scale, 360);
        float pitch = Math.Clamp(Pitch + dy * scale, desk ? -38 - NativeFrame.Pitch : -84,
            desk ? 86 - NativeFrame.Pitch : 84);
        return new(yaw, pitch);
    }

    // Yaw around the desk normal (not around the inclined screen-up axis).
    internal Quaternion Rotation(bool desk)
    {
        float home = desk ? NativeFrame.Pitch * Rad : 0;
        return Quaternion.CreateFromAxisAngle(Vector3.UnitX, -home)
            * Quaternion.CreateFromYawPitchRoll(Yaw * Rad, home + Pitch * Rad, 0);
    }
}

// Near-clipped, finite segments. A wall behind the target and an object between
// the eye and the near plane must both be ignored. Positions use set-local metres.
internal readonly struct SightLine
{
    private readonly Vector3 start, delta;

    internal SightLine(Vector3 eye, Vector3 target, float nearFraction)
    {
        start = Vector3.Lerp(eye, target, Math.Clamp(nearFraction, 0, 1));
        delta = target - start;
    }

    internal bool Hits(Vector3 min, Vector3 max)
    {
        float enter = 0, leave = .99999f;
        return Clip(start.X, delta.X, min.X, max.X, ref enter, ref leave)
            && Clip(start.Y, delta.Y, min.Y, max.Y, ref enter, ref leave)
            && Clip(start.Z, delta.Z, min.Z, max.Z, ref enter, ref leave);
    }

    private static bool Clip(float origin, float step, float low, float high, ref float enter, ref float leave)
    {
        if (MathF.Abs(step) < 1e-7f) return origin >= low && origin <= high;
        float a = (low - origin) / step, b = (high - origin) / step;
        enter = MathF.Max(enter, MathF.Min(a, b));
        leave = MathF.Min(leave, MathF.Max(a, b));
        return enter <= leave;
    }
}

// Native copies can use their mesh bounds. Bay 06 batches can span distant
// objects, e.g. one tray on each side. Group nearby faces by centroid so the
// empty space between the two is not treated as a solid sheet of metal.
internal readonly record struct SightBounds(Vector3 Min, Vector3 Max)
{
    // 48982: one renderer covers the foot, slender stem and shade at all three
    // tiers. Leave the space beside the stem open when looking across the desk.
    internal static readonly SightBounds[] NativeLamp =
    {
        new(new(-.585f, -.006f, .405f), new(-.385f, .050f, .605f)),
        new(new(-.553f, .018f, .545f), new(-.530f, .204f, .568f)),
        new(new(-.553f, .197f, .309f), new(-.284f, .453f, .568f))
    };

    internal static SightBounds[] Cluster(SceneBatch batch)
    {
        var cells = new Dictionary<(int, int, int), SightBounds>();
        Vector3 At(int i)
        {
            int j = batch.Indices[i] * 8;
            return new(batch.Vertices[j], batch.Vertices[j + 1], batch.Vertices[j + 2]);
        }
        for (int i = 0; i < batch.Indices.Length; i += 3)
        {
            var a = At(i);
            var b = At(i + 1);
            var c = At(i + 2);
            var p = (a + b + c) / (3 * .12f);
            var key = ((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y), (int)MathF.Floor(p.Z));
            var low = Vector3.Min(a, Vector3.Min(b, c));
            var high = Vector3.Max(a, Vector3.Max(b, c));
            if (cells.TryGetValue(key, out var cell))
            {
                low = Vector3.Min(cell.Min, low);
                high = Vector3.Max(cell.Max, high);
            }
            cells[key] = new(low, high);
        }
        var result = new SightBounds[cells.Count];
        cells.Values.CopyTo(result, 0);
        return result;
    }

    internal bool Blocks(List<SightLine> lines, Vector3 low, Vector3 high, bool active, bool table,
        SightBounds[] cells = null)
    {
        // The desk's exit margin must stay below the 1.5 mm tabletop gap.
        var pad = new Vector3(active ? table ? .0004f : .006f : 0);
        var a = Min - pad;
        var b = Max + pad;
        if (high.X < a.X || low.X > b.X || high.Y < a.Y || low.Y > b.Y || high.Z < a.Z || low.Z > b.Z)
            return false;
        foreach (var line in lines)
        {
            if (!line.Hits(a, b)) continue;
            if (cells == null) return true;
            foreach (var cell in cells)
                if (line.Hits(cell.Min - pad, cell.Max + pad)) return true;
        }
        return false;
    }
}

internal static class OrbitFrame
{
    // EditBuildScreen.UpdateItem calls WeaponPreview.ResetRotator(-1f) in 48982.
    internal const float InitialDistance = 1f;

    // Zero means automatic framing. Start from the actual view on the first step,
    // accumulate fast inward steps, and never lose an outward step behind a safety stop.
    internal static float Scroll(float requested, float visible, float wheel)
    {
        if (wheel == 0 || !float.IsFinite(wheel) || !float.IsFinite(visible)) return requested;
        float from = requested > 0 ? requested : visible;
        if (wheel < 0) from = MathF.Max(from, visible);
        return Math.Clamp(from - .10f * Math.Clamp(wheel, -4f, 4f), .45f, 2.7f);
    }

    // A deliberate close-up may crop the edges of the subject, but must not slice
    // through its nearest part. Compute both limits in the same projection pass.
    internal static float Project(List<PartBox> parts, Vector3 centre, Vector3 pivot, Quaternion turn,
        Quaternion view, float fov, float aspect, float near, List<Vector3> samples, out float close)
    {
        samples.Clear();
        float slope = MathF.Tan(fov * MathF.PI / 360);
        var inverse = Quaternion.Conjugate(view);
        float minimum = close = MathF.Max(.45f, near + .015f);
        foreach (var part in parts)
        {
            for (int i = 0; i < PartBox.Samples; i++)
            {
                var p = pivot + Vector3.Transform(part.Sample(i) - centre, turn);
                samples.Add(p);
                if (i >= 8) continue;
                var v = Vector3.Transform(p, inverse);
                close = MathF.Max(close, near + .015f - v.Z);
                minimum = MathF.Max(minimum, NativeFrame.Retreat(v.X, v.Y, v.Z, slope, aspect, near));
            }
        }
        return minimum;
    }

    internal static float Distance(float desired, float minimum, float previous, float seconds)
    {
        float safe = MathF.Max(desired, minimum);
        return previous <= safe || previous - safe < .0001f ? safe
            : safe + (previous - safe) * MathF.Exp(-12 * MathF.Max(0, seconds));
    }
}
