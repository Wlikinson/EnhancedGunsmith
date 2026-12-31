using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EnhancedGunsmith;

internal sealed class Rules
{
    public bool ApplyInGame { get; init; } = true;
    public bool EnableAnimSpeed { get; init; } = false;
    public bool Diagnostics { get; init; } = true;
    public bool EnableStableIndexShot { get; init; }
    public RecoilCurve RecoilBias { get; init; }
    public SoftCapCurve SoftCap { get; init; } = new();
    public Dictionary<string, AttachmentProfile> Profiles { get; init; } = new();
    public Dictionary<string, Dictionary<string, Change>> Attachments { get; init; } = new();

    private readonly Dictionary<string, (Stat stat, Change change)[]> index = new(StringComparer.Ordinal);
    internal IEnumerable<string> Ids => index.Keys;
    internal int Count => index.Count;
    internal const int RecoilStatCount = 6;
    // Stable index is sampled separately at the start of a burst.
    internal const int RecoilMask = (1 << RecoilStatCount) - 1;
    internal const float AnchorFraction = 0.40f;
    internal static readonly Stat[] Stats = Enum.GetValues<Stat>();

    // Every BarAnchor is placed at exact 2/5 (40%) of [BarMin, BarMax], derived from 5.0 weapon medians.
    internal static readonly StatSpec[] Specs =
    {
        new(0f, 90f, 0f, 10f, 25f, LessIsGood: true, "°"),                 // RecolDispersion
        new(0f, 3f, 0f, 0.19f, 0.475f, LessIsGood: true, ""),              // RecoilCategoryMultiplierHandRotation
        new(0f, 1f, 0.75f, 0.85f, 1.00f, LessIsGood: true, ""),            // RecoilDampingHandRotation
        new(0.05f, 20f, 0f, 2.5f, 6.25f, LessIsGood: false, ""),           // RecoilReturnSpeedHandRotation
        new(0f, 1f, 0.16f, 0.48f, 0.96f, LessIsGood: true, ""),            // RecoilReturnPathDampingHandRotation
        new(-1f, 1f, 0f, 0.04f, 0.10f, LessIsGood: true, ""),              // RecoilCamera
        new(0.05f, 30f, 0f, 3.6f, 9.0f, LessIsGood: true, ""),             // ErgonomicWeight ("evo ergo")
        new(0.25f, 3f, 0f, 1.0f, 2.5f, LessIsGood: false, "x"),            // AimingSpeed (procedural ADS mult)
        new(0.5f, 2.5f, 0f, 1.0f, 2.5f, LessIsGood: false, "x"),           // DrawSpeed (animator SpeedDraw mult)
        new(1f, 8f, 0f, 4f, 10f, LessIsGood: true, "")                     // RecoilStableIndexShot (opt-in, integer only)
    };

    internal static float ComputeErgonomicWeight(float totalWeight, float totalErgonomics)
    {
        float ergo = Math.Max(0f, totalErgonomics);
        float weight = Math.Max(0f, totalWeight);
        return Math.Max(0f, weight * (1f - (float)Math.Sqrt(ergo) / 25f));
    }

    // Native ADS sway starts at weight * (1 - clamp01(ergo / 100)) > start.
    // Hold mass fixed and project the crossing onto the same modified Evo Ergo axis.
    internal float? OverswingMarker(float weight, float start, IEnumerable<string> mounted, float recoilBase)
    {
        if (!(weight > start && start > 0f) || !float.IsFinite(weight)) return null;
        float thresholdErgo = 100f * (1f - start / weight);
        float raw = ComputeErgonomicWeight(weight, thresholdErgo);
        TryEvaluateSingle(Stat.ErgonomicWeight, raw, mounted, out float marker, out _, recoilBase);
        return marker;
    }

    internal static Rules Read(string file) => Parse(File.ReadAllText(file));

    internal static Rules Parse(string json)
    {
        var options = new JsonSerializerOptions
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            AllowDuplicateProperties = false
        };
        var data = JsonSerializer.Deserialize<Rules>(json, options)
            ?? throw new InvalidDataException("Empty rules document");

        data.RecoilBias?.Validate();
        if (data.SoftCap == null) throw new InvalidDataException("SoftCap must be an object");
        data.SoftCap.Validate();
        if (data.Profiles == null || data.Attachments == null)
        {
            throw new InvalidDataException("Profiles and Attachments must be objects");
        }

        var assigned = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, profile) in data.Profiles)
        {
            if (string.IsNullOrWhiteSpace(name) || profile?.Items == null)
            {
                throw new InvalidDataException($"Invalid profile: {name}");
            }

            var changes = data.Compile(name, profile.Changes);
            foreach (string id in profile.Items.Keys)
            {
                ValidateId(id);
                if (!assigned.Add(id))
                {
                    throw new InvalidDataException($"Multiple profiles for {id}: {name}");
                }
                if (changes.Length > 0)
                {
                    data.index.Add(id, changes);
                }
            }
        }

        // Per-item overrides replace, never stack with, the shared profile. {} opts the item out.
        foreach (var (id, entries) in data.Attachments)
        {
            ValidateId(id);
            var changes = data.Compile(id, entries);
            if (changes.Length == 0)
            {
                data.index.Remove(id);
            }
            else
            {
                data.index[id] = changes;
            }
        }
        return data;
    }

    private static void ValidateId(string id)
    {
        if (id.Length != 24 || !Array.TrueForAll(id.ToCharArray(), char.IsAsciiHexDigitLower))
        {
            throw new InvalidDataException($"Invalid attachment tpl: {id}");
        }
    }

    private (Stat, Change)[] Compile(string source, Dictionary<string, Change> entries)
    {
        if (entries == null)
        {
            throw new InvalidDataException($"Missing changes: {source}");
        }

        var changes = new List<(Stat, Change)>();
        foreach (var (key, change) in entries)
        {
            if (!Enum.TryParse<Stat>(key, out var stat) || !Enum.IsDefined(stat) || stat.ToString() != key
                || change == null || !float.IsFinite(change.Add) || Math.Abs(change.Add) > 90
                || !float.IsFinite(change.Multiply) || change.Multiply < 0 || change.Multiply > 4
                || (change.Bias is float bias && !(bias >= 0 && bias <= 1)))
            {
                throw new InvalidDataException($"Invalid change: {source} / {key}");
            }
            if (stat == Stat.RecoilStableIndexShot)
            {
                if (change.Add is not (-1f or 0f or 1f) || change.Multiply != 1 || change.Bias.GetValueOrDefault() != 0)
                {
                    throw new InvalidDataException($"{source} / {key}: only integer Add -1, 0, +1 without bias");
                }
                if (!EnableStableIndexShot || change.Add == 0)
                {
                    continue;
                }
            }
            changes.Add((stat, change));
        }
        return changes.ToArray();
    }

    // One implementation for editor comparisons, recoil processes and single-stat handling hooks.
    private struct Accumulator
    {
        private double add, multiply;
        internal int Hits { get; private set; }

        internal void Include(Stat stat, Change change, double factor)
        {
            // Amplify only the change relative to neutral. Non-recoil stats opt in explicitly.
            double weight = change.Bias ?? ((int)stat < RecoilStatCount ? 1f : 0f);
            double gain = 1 + weight * (factor - 1);
            add += change.Add * gain;
            double scale = Math.Max(0, 1 + (change.Multiply - 1d) * gain);
            multiply = Hits == 0 ? scale : multiply * scale;
            Hits++;
        }

        internal float Resolve(Stat stat, float original, SoftCapCurve cap)
        {
            if (Hits == 0)
            {
                return original;
            }

            var spec = Specs[(int)stat];
            if (stat == Stat.RecoilStableIndexShot)
            {
                // Do not normalize unconventional third-party thresholds or stack past one shot.
                if (original < spec.Min || original > spec.Max || original != MathF.Truncate(original))
                {
                    return original;
                }
                return spec.Limit(stat, original, original + Math.Sign(add), cap);
            }

            double value = (original + add) * multiply;
            if (!double.IsFinite(value))
            {
                throw new InvalidDataException("Non-finite modifier result");
            }
            return spec.Limit(stat, original, value, cap);
        }
    }

    internal Result Evaluate(float[] original, IEnumerable<string> mounted, float recoilBase = 0)
    {
        if (original == null || original.Length != Stats.Length)
        {
            throw new ArgumentException($"Expected {Stats.Length} baseline values", nameof(original));
        }

        double factor = RecoilBias?.Factor(recoilBase) ?? 1;
        Span<Accumulator> totals = stackalloc Accumulator[Stats.Length];
        totals.Clear();
        int hits = 0;
        foreach (string id in mounted)
        {
            if (!index.TryGetValue(id, out var changes))
            {
                continue;
            }
            hits++;
            foreach (var (stat, change) in changes)
            {
                totals[(int)stat].Include(stat, change, factor);
            }
        }

        var output = new float[Stats.Length];
        int fields = 0;
        for (int i = 0; i < output.Length; i++)
        {
            output[i] = totals[i].Resolve(Stats[i], original[i], SoftCap);
            if (totals[i].Hits > 0)
            {
                fields |= 1 << i;
            }
        }
        return new Result(original, output, fields, hits, (float)factor);
    }

    internal bool TryEvaluateSingle(Stat stat, float original, IEnumerable<string> mounted, out float effective,
        out int hits, float recoilBase = 0)
    {
        double factor = RecoilBias?.Factor(recoilBase) ?? 1;
        Accumulator total = default;
        foreach (string id in mounted)
        {
            if (!index.TryGetValue(id, out var changes))
            {
                continue;
            }
            foreach (var (entryStat, change) in changes)
            {
                if (entryStat == stat)
                {
                    total.Include(stat, change, factor);
                }
            }
        }
        hits = total.Hits;
        effective = total.Resolve(stat, original, SoftCap);
        return hits > 0;
    }
}
