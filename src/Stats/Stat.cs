using System;

namespace EnhancedGunsmith;

// These names are also the external JSON contract. Do not 'correct' RecolDispersion.
internal enum Stat
{
    RecolDispersion,
    RecoilCategoryMultiplierHandRotation,
    RecoilDampingHandRotation,
    RecoilReturnSpeedHandRotation,
    RecoilReturnPathDampingHandRotation,
    RecoilCamera,
    ErgonomicWeight,
    AimingSpeed,
    DrawSpeed,
    RecoilStableIndexShot
}

internal readonly record struct StatSpec(
    float Min,
    float Max,
    float BarMin,
    float BarAnchor,
    float BarMax,
    bool LessIsGood,
    string Suffix)
{
    // Apply once to the final net change, never to individual attachments.
    private const double FullEffect = 0.30;
    private const double SoftLimit = 0.55;
    private const double StableShotLimit = 0.40;

    internal float Limit(Stat stat, float original, double candidate)
    {
        if (stat == Stat.ErgonomicWeight)
        {
            return (float)Math.Clamp(candidate, Min, Max);
        }

        // Don't normalize a nonstandard third-party template just because a mod matched.
        if (original == 0 || original < Min || original > Max) return original;

        double baseline = Math.Abs((double)original);
        double delta = candidate - original;
        if (stat == Stat.RecoilStableIndexShot)
        {
            // Whole shots cannot be tapered. Keep the existing one-shot budget.
            if (Math.Abs(delta) > baseline * StableShotLimit) return original;
        }
        else
        {
            double knee = baseline * FullEffect;
            double excess = Math.Abs(delta) - knee;
            if (excess > 0)
            {
                // Slope is 1 at the knee and stays positive as the remaining
                // headroom shrinks. Work in stat units, including for signed kick.
                double headroom = baseline * (SoftLimit - FullEffect);
                double tail = headroom * (excess / (headroom + excess));
                candidate = original + Math.CopySign(knee + tail, delta);
            }
        }
        return (float)Math.Clamp(candidate, Min, Max);
    }

    // Negative camera coefficients reverse the direction, not the magnitude of kick.
    internal bool Improves(Stat stat, float before, float after) => stat == Stat.RecoilCamera
        ? Math.Abs(after) < Math.Abs(before)
        : LessIsGood ? after < before : after > before;

    // Anchor always maps to 2/5 (0.40) on the linear bar track.
    internal float Normalize(float value)
    {
        if (BarMax <= BarMin)
        {
            return 0f;
        }

        return Math.Clamp((value - BarMin) / (BarMax - BarMin), 0f, 1f);
    }
}

internal readonly record struct Result(float[] Base, float[] Effective, int Mask, int Matches, float Factor)
{
    internal float this[Stat key] => Effective[(int)key];
    internal bool Has(Stat key) => (Mask & (1 << (int)key)) != 0;
}
