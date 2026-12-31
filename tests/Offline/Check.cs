using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using EnhancedGunsmith;

// Standalone check. No game launch, DLL injection or writes to the database.
static class Check
{
    static void Require(bool ok, string why)
    {
        if (!ok)
        {
            throw new InvalidDataException(why);
        }
    }

    static float[] Values(JsonElement props)
    {
        var values = new float[Rules.Stats.Length];
        for (int i = 0; i < Rules.RecoilStatCount; i++)
        {
            values[i] = props.GetProperty(Rules.Stats[i].ToString()).GetSingle();
        }

        float weight = props.TryGetProperty("Weight", out var w) ? w.GetSingle() : 0f;
        float ergo = props.TryGetProperty("Ergonomics", out var e) ? e.GetSingle() : 0f;
        values[(int)Stat.ErgonomicWeight] = Rules.ComputeErgonomicWeight(weight, ergo);
        values[(int)Stat.AimingSpeed] = 1f;
        values[(int)Stat.DrawSpeed] = 1f;
        values[(int)Stat.RecoilStableIndexShot] = props.GetProperty("RecoilStableIndexShot").GetInt32();
        return values;
    }

    static float RecoilBase(JsonElement props) => props.GetProperty("RecoilForceUp").GetSingle()
        + props.GetProperty("RecoilForceBack").GetSingle();

    static void Reject(string json)
    {
        try { Rules.Parse(json); }
        catch (InvalidDataException) { return; }
        catch (JsonException) { return; }
        throw new InvalidDataException("Accepted invalid configuration: " + json);
    }

    static void CheckModifiers(float[] baseline)
    {
        const string first = "111111111111111111111111", second = "222222222222222222222222";
        const string third = "333333333333333333333333", off = "444444444444444444444444";
        var rules = Rules.Parse("""
        {"RecoilBias":{},"Profiles":{
          "Group":{"Changes":{"RecolDispersion":{"Multiply":0.9},"RecoilDampingHandRotation":{"Add":0.02},
            "ErgonomicWeight":{"Multiply":0.95},"AimingSpeed":{"Multiply":1.1},"DrawSpeed":{"Multiply":1.2},
            "RecoilCamera":{"Multiply":0.9,"Bias":0.5},"RecoilReturnSpeedHandRotation":{"Multiply":1.1,"Bias":0}},
            "Items":{"111111111111111111111111":"a","222222222222222222222222":"b","444444444444444444444444":"c"}},
          "Manual":{"Changes":{},"Items":{"333333333333333333333333":"d"}}},
          "Attachments":{"222222222222222222222222":{"RecolDispersion":{"Add":-1}},"444444444444444444444444":{}}}
        """);
        // At 6 kg, 50 paper ergo produces exactly 3 kg of ADS sway input.
        float crossing = Rules.ComputeErgonomicWeight(6f, 50f);
        Require(rules.OverswingMarker(3f, 3f, Array.Empty<string>(), 461) == null
            && rules.OverswingMarker(6f, 3f, Array.Empty<string>(), 461) == crossing
            && rules.OverswingMarker(6f, 3f, new[] { first }, 461) == crossing * .95f,
            "Overswing threshold and attachment projection");
        var curve = rules.RecoilBias;
        Require(curve.Factor(float.NaN) == 1 && curve.Factor(-1) == 1 && curve.Factor(360) == 1
            && curve.Factor(800) > curve.Factor(600) && curve.Factor(1000) - curve.Factor(800) < curve.Factor(800) - curve.Factor(600)
            && curve.Factor(5000) == 1.65, "Curve floor, monotonicity, diminishing returns and cap");
        var ids = new[] { first, second, third, off };
        var low = rules.Evaluate(baseline, ids, 200);
        var high = rules.Evaluate(baseline, ids, 1000);
        double f = Math.Log10(26);
        static bool Near(float a, double b) => Math.Abs(a - b) < 1e-5;
        Require(rules.Count == 2 && high.Matches == 2 && low.Factor == 1 && Near(high.Factor, f)
            && Near(low[Stat.RecolDispersion], (baseline[0] - 1) * .9)
            && Near(high[Stat.RecolDispersion], (baseline[0] - f) * (1 - .1 * f))
            && Near(high[Stat.RecoilDampingHandRotation], baseline[2] + .02 * f)
            && Near(high[Stat.RecoilCamera], baseline[5] * (1 - .10 * (1 + (f - 1) * .5)))
            && Near(high[Stat.RecoilReturnSpeedHandRotation], baseline[3] * 1.1)
            && Near(high[Stat.ErgonomicWeight], baseline[6] * .95) && high[Stat.AimingSpeed] == 1.1f && high[Stat.DrawSpeed] == 1.2f,
            "Bias must scale deltas only; manual items, overrides, opt-out and fixed handling");
        foreach (var stat in Rules.Stats)
        {
            bool touched = rules.TryEvaluateSingle(stat, baseline[(int)stat], ids.Reverse(), out float value, out _, 1000);
            Require(touched == high.Has(stat) && value == high[stat], "Stacked single/batch parity: " + stat);
        }

        const string stable = """
        {"EnableStableIndexShot":true,"RecoilBias":{},"Attachments":{
          "111111111111111111111111":{"RecoilStableIndexShot":{"Add":-1}},
          "222222222222222222222222":{"RecoilStableIndexShot":{"Add":1}}}}
        """;
        var enabled = Rules.Parse(stable);
        Require(Rules.Parse(stable.Replace("true", "false")).Count == 0, "Opt-in only");
        foreach (var (original, expected, mounted) in new[] {
            (4, 3, new[]{ first, first }), (4, 4, new[]{ first, second }), (4, 5, new[]{ second, second }),
            (1, 1, new[]{ first }), (1, 1, new[]{ second }), (2, 2, new[]{ first }), (2, 2, new[]{ second }),
            (3, 2, new[]{ first }), (3, 4, new[]{ second }), (8, 8, new[]{ second }), (10, 10, new[]{ first }) })
        {
            var input = (float[])baseline.Clone();
            input[(int)Stat.RecoilStableIndexShot] = original;
            Require(enabled.TryEvaluateSingle(Stat.RecoilStableIndexShot, original, mounted, out float actual, out _)
                && actual == expected && enabled.Evaluate(input, mounted, 3000)[Stat.RecoilStableIndexShot] == expected,
                "Stable shot bounds, cancellation and parity");
        }
        foreach (string change in new[] { "\"Add\":2", "\"Add\":0.5", "\"Multiply\":0.95", "\"Bias\":1" })
            Reject(stable.Replace("\"Add\":-1", change));
        Reject("""{"RecoilBias":{"Base":1}}""");
        Reject("""{"RecoilBias":{"K":-1}}""");
        Reject("""{"RecoilBias":{"Max":0.99}}""");
        Reject("""{"SoftCap":null}""");
        Reject("""{"SoftCap":{"Start":-0.01}}""");
        Reject("""{"SoftCap":{"Start":0.4,"Max":0.4}}""");
        Reject("""{"SoftCap":{"Start":0.6,"Max":0.4}}""");
        Reject("""{"SoftCap":{"Start":0.55}}""");
        Reject("""{"SoftCap":{"Max":1.01}}""");
        Reject("""{"SoftCap":{"Start":30,"Max":55}}""");
        Reject("""{"Attachments":{"111111111111111111111111":{"RecoilCamera":{"Bias":1.1}}}}""");
        Reject("""{"Profiles":{"A":{"Items":{"111111111111111111111111":"a"}},"B":{"Items":{"111111111111111111111111":"b"}}}}""");
        Reject("""{"ApplyInGame":false,"ApplyInGame":true}""");
        Console.WriteLine("PASS: curve and field weighting, manual/overrides, stable index opt-in and validation");
    }

    static void Main(string[] args)
    {
        BuildLimitCheck.Run();
        KeybindCheck.Run(Path.GetDirectoryName(args[2]), args[3]);
        WorkshopCheck.Run(args[3], args[4]);
        Require(Rules.Specs.Length == Rules.Stats.Length, "Spec count mismatch");
        for (int i = 0; i < Rules.Stats.Length; i++)
        {
            var spec = Rules.Specs[i];
            float anchored = spec.Normalize(spec.BarAnchor);
            Require(Math.Abs(anchored - Rules.AnchorFraction) < 1e-5f, $"Anchor not at 2/5 for {Rules.Stats[i]}: {anchored}");
        }

        // Verify Evo Ergo formula against known EFT cases (0 ergo, 100 ergo, and Image 3 PKP hover case).
        Require(Math.Abs(Rules.ComputeErgonomicWeight(4f, 0f) - 4f) < 1e-5f, "0 ergo");
        Require(Math.Abs(Rules.ComputeErgonomicWeight(4f, 100f) - 2.4f) < 1e-5f, "100 ergo");
        float pkpBase = Rules.ComputeErgonomicWeight(10.258f, 31f);
        float pkpHover = Rules.ComputeErgonomicWeight(10.198f, 33f);
        Require(pkpHover < pkpBase && Math.Abs((pkpHover - pkpBase) - (-0.118f)) < 0.002f, "PKP Evo Ergo hover delta");
        Console.WriteLine($"PASS: {Rules.Stats.Length} stat bar anchors verified at 2/5 (40%); Evo Ergo formula checked (PKP {pkpBase:0.###} -> {pkpHover:0.###})");

        var rules = Rules.Read(args[0]);
        using var stream = File.OpenRead(args[1]);
        using var document = JsonDocument.Parse(stream);
        var items = document.RootElement;

        var configured = rules.Profiles.Values.SelectMany(p => p.Items.Keys).Union(rules.Attachments.Keys).ToArray();
        foreach (string id in configured)
        {
            Require(items.TryGetProperty(id, out var mod) && mod.GetProperty("_type").GetString() == "Item", "Not an SPT item: " + id);
        }
        Console.WriteLine($"PASS: {configured.Length} SPT ids, {rules.Count} active, {rules.Profiles.Count} profiles");

        int count = 0;
        foreach (var pair in items.EnumerateObject())
        {
            var item = pair.Value;
            var props = item.GetProperty("_props");
            if (item.GetProperty("_type").GetString() != "Item" || !props.TryGetProperty("RecolDispersion", out _))
            {
                continue;
            }

            count++;
            var raw = Values(props);
            var baseline = (float[])raw.Clone();
            float recoil = RecoilBase(props);
            foreach (string mod in rules.Ids)
            {
                var mounted = new[] { mod };
                var result = rules.Evaluate(raw, mounted, recoil);
                Require(result.Matches == 1 && result.Effective.All(float.IsFinite), "Rule calculation: " + pair.Name);

                // Single-stat runtime path (Handling.cs) must match full Evaluate() bit-for-bit.
                foreach (var stat in Rules.Stats)
                {
                    bool touched = rules.TryEvaluateSingle(stat, raw[(int)stat], mounted, out float single, out _, recoil);
                    Require(touched == result.Has(stat) && single == result[stat], $"Single/batch parity: {pair.Name}/{stat}");
                }
            }

            Require(
                raw.SequenceEqual(baseline) && rules.Evaluate(raw, Array.Empty<string>(), recoil).Effective.SequenceEqual(baseline),
                "Baseline drift");
        }

        Require(count > 0, "No weapon templates");
        Console.WriteLine($"PASS: {count} item templates x {rules.Count} rules; single/batch parity, unmodified inputs and detach");
        ServerCheck.Run(args[2], items, count);

        var propsM4 = items.GetProperty("5447a9cd4bdc2dbd208b4567").GetProperty("_props");
        var m4 = Values(propsM4);
        CheckModifiers(m4);
        foreach (var (name, profile) in rules.Profiles)
        {
            string tpl = profile.Items.Keys.FirstOrDefault(id => !rules.Attachments.ContainsKey(id));
            if (tpl == null) continue;
            var result = rules.Evaluate(m4, new[] { tpl }, RecoilBase(propsM4));
            var delta = Rules.Stats.Where(result.Has).Select(s => $"{s}={result[s]:0.#####}");
            Console.WriteLine($"M4 baseline / {name} ({profile.Items.Count}) x{result.Factor:0.####}: {string.Join(", ", delta)}");
        }

        // Backward-compatibility check: v0.1.1 JSON without EnableAnimSpeed must still parse cleanly.
        var legacy = Rules.Parse("""
        {"ApplyInGame":true,"Diagnostics":false,"Attachments":{
          "111111111111111111111111":{"RecolDispersion":{"Multiply":0.5}}
        }}
        """);
        Require(!legacy.EnableAnimSpeed && legacy.Attachments.Count == 1, "v0.1.1 JSON compatibility");

        // Synthetic inputs test aggregation independently of balance changes to the mod's JSON.
        var test = Rules.Parse("""
        {"EnableAnimSpeed":true,"Attachments":{
          "111111111111111111111111":{"RecolDispersion":{"Multiply":0.5},"RecoilCamera":{"Add":-4},"ErgonomicWeight":{"Multiply":0.8},"DrawSpeed":{"Multiply":1.2}},
          "222222222222222222222222":{"RecolDispersion":{"Add":-1},"RecoilDampingHandRotation":{"Add":1},"ErgonomicWeight":{"Add":-0.25},"AimingSpeed":{"Multiply":1.15}}
        }}
        """);
        var mods = test.Attachments.Keys.ToArray();
        var a = test.Evaluate(m4, mods);
        var b = test.Evaluate(m4, mods.Reverse());
        Require(
            a.Effective.SequenceEqual(b.Effective)
            // 10 -> 4.5 raw (-55%); the soft curve yields -42.5%.
            && Math.Abs(a[Stat.RecolDispersion] - 5.75f) < 1e-5f
            && a[Stat.RecoilDampingHandRotation] == 1
            && Math.Abs(a[Stat.RecoilCamera] - 0.018025013f) < 1e-7f
            && Math.Abs(a[Stat.ErgonomicWeight] - (m4[(int)Stat.ErgonomicWeight] - 0.25f) * 0.8f) < 1e-5f
            && Math.Abs(a[Stat.AimingSpeed] - 1.15f) < 1e-5f
            && Math.Abs(a[Stat.DrawSpeed] - 1.2f) < 1e-5f
            && a.Matches == 2,
            "Stacking/clamp");
        Require(
            Math.Abs(test.Evaluate(m4, new[] { mods[0], mods[0], "unknown" })[Stat.DrawSpeed] - 1.3897436f) < 1e-6f,
            "Duplicates");
        Console.WriteLine("PASS: v0.1.1 compatibility, Evo Ergo + AnimSpeed stacking, order, duplicates and bounds");
    }
}
