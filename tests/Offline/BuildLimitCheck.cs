using System;
using System.IO;
using System.Linq;
using EnhancedGunsmith;
using static EnhancedGunsmith.Stat;

// Extreme synthetic rules exercise the same two paths as the panel and runtime.
internal static class BuildLimitCheck
{
    private static void CheckSoftCurve()
    {
        var spec = Rules.Specs[(int)RecoilCamera];
        foreach (float start in new[] { -.04f, .04f })
        foreach (int direction in new[] { -1, 1 })
        {
            double Change(double raw) => direction * (spec.Limit(RecoilCamera, start,
                start + direction * Math.Abs((double)start) * raw) - start) / Math.Abs((double)start);
            foreach (var (raw, expected) in new[] {
                (0d, 0d), (.20, .20), (.30, .30), (.35, .341666667), (.40, .371428571),
                (.50, .411111111), (.55, .425), (.60, .436363636), (1d, .484210526) })
            {
                if (Math.Abs(Change(raw) - expected) > 1e-6)
                    throw new InvalidDataException($"Soft curve: {start}, {direction}, {raw} -> {Change(raw)}");
            }
            double last = Change(.30), lastGain = .01;
            for (int percent = 31; percent <= 200; percent++)
            {
                double next = Change(percent / 100d);
                double gain = next - last;
                if (!(next < .55 && gain > 0 && gain < lastGain))
                    throw new InvalidDataException($"Marginal benefit at {percent}%: {gain} after {lastGain}");
                last = next;
                lastGain = gain;
            }
        }
    }

    internal static void Run()
    {
        CheckSoftCurve();
        const string up = "111111111111111111111111", down = "222222222222222222222222";
        var rules = Rules.Parse("""
        {"RecoilBias":{},"Attachments":{
          "111111111111111111111111":{
            "RecolDispersion":{"Add":9},"RecoilCategoryMultiplierHandRotation":{"Multiply":1.25},
            "RecoilDampingHandRotation":{"Multiply":1.25},"RecoilReturnSpeedHandRotation":{"Multiply":1.25},
            "RecoilReturnPathDampingHandRotation":{"Multiply":1.25},"RecoilCamera":{"Add":1},
            "ErgonomicWeight":{"Multiply":1.25},"AimingSpeed":{"Multiply":1.25},"DrawSpeed":{"Multiply":1.25}},
          "222222222222222222222222":{
            "RecolDispersion":{"Add":-9},"RecoilCategoryMultiplierHandRotation":{"Multiply":0.75},
            "RecoilDampingHandRotation":{"Multiply":0.75},"RecoilReturnSpeedHandRotation":{"Multiply":0.75},
            "RecoilReturnPathDampingHandRotation":{"Multiply":0.75},"RecoilCamera":{"Add":-1},
            "ErgonomicWeight":{"Multiply":0.75},"AimingSpeed":{"Multiply":0.75},"DrawSpeed":{"Multiply":0.75}}}}
        """);
        var baseline = Rules.Specs.Select(s => s.BarAnchor).ToArray();
        foreach (float camera in new[] { -.04f, 0f, .04f })
        foreach (int direction in new[] { -1, 1 })
        foreach (float recoil in new[] { 191f, 461f, 1818f })
        {
            baseline[(int)RecoilCamera] = camera;
            string id = direction > 0 ? up : down;
            string[] ids = { id, id };
            var result = rules.Evaluate(baseline, ids, recoil);
            foreach (Stat stat in Rules.Stats)
            {
                int i = (int)stat;
                float original = baseline[i];
                var spec = Rules.Specs[i];
                // The fixture stacks two equal modifiers. Compute the raw relative
                // change independently and check the distance left to the asymptote.
                double factor = i < Rules.RecoilStatCount ? result.Factor : 1;
                double raw = stat switch
                {
                    RecolDispersion => 18 * factor / original,
                    RecoilCamera when original != 0 => 2 * factor / Math.Abs(original),
                    RecoilCamera or RecoilStableIndexShot => 0,
                    _ => Math.Abs(Math.Pow(1 + direction * .25 * factor, 2) - 1)
                };
                double applied = stat == ErgonomicWeight || raw <= .30 ? raw : .55 - .0625 / (raw - .05);
                float expected = (float)Math.Clamp(original + direction * applied * Math.Abs(original), spec.Min, spec.Max);
                rules.TryEvaluateSingle(stat, original, ids, out float single, out _, recoil);
                if (Math.Abs(result[stat] - expected) > 1e-6f || single != result[stat])
                    throw new InvalidDataException($"Build limit: {stat} {original} -> {single} expected {expected}");
            }
        }

        // Offsetting contributions must cancel before the final clamp, in either order.
        foreach (string[] ids in new[] { new[] { up, down }, new[] { down, up } })
        {
            var result = rules.Evaluate(baseline, ids, 1818);
            if (result[RecolDispersion] != baseline[(int)RecolDispersion] || result[RecoilCamera] != .04f)
                throw new InvalidDataException("Premature per-item clamp");
        }
        foreach (Stat stat in new[] { RecoilDampingHandRotation, RecoilReturnPathDampingHandRotation, RecoilCamera })
        {
            var spec = Rules.Specs[(int)stat];
            if (!spec.Improves(stat, .5f, .4f) || spec.Improves(stat, .4f, .5f))
                throw new InvalidDataException("Panel direction: " + stat);
        }
        if (!Rules.Specs[(int)RecoilCamera].Improves(RecoilCamera, -.3f, -.2f))
            throw new InvalidDataException("Negative camera recoil magnitude");
        Console.WriteLine("PASS: 30% linear / 55% soft limit, diminishing gains, signed/zero baselines, cancellation, Evo Ergo exception and panel direction");
    }
}
