using System;
using System.Collections.Generic;
using System.IO;

namespace EnhancedGunsmith;

internal sealed class Change
{
    public float Add { get; init; }
    public float Multiply { get; init; } = 1;
    // Optional participation in the weapon curve: 0 = fixed, 1 = full. See Accumulator.Include.
    public float? Bias { get; init; }
}

internal sealed class AttachmentProfile
{
    public Dictionary<string, Change> Changes { get; init; } = new();
    // Display hints only. Matching never depends on a localized item name.
    public Dictionary<string, string> Items { get; init; } = new();
}

internal sealed class RecoilCurve
{
    public double Base { get; init; } = 10;
    public double K { get; init; } = 0.025;
    public double Max { get; init; } = 1.65;

    internal void Validate()
    {
        if (!(Base > 1 && double.IsFinite(Base) && K >= 0 && double.IsFinite(K) && Max >= 1 && Max <= 3))
        {
            throw new InvalidDataException("RecoilBias requires Base > 1, K >= 0 and 1 <= Max <= 3");
        }
    }

    internal double Factor(float recoilBase) => recoilBase > 0 && float.IsFinite(recoilBase)
        ? Math.Clamp(Math.Log(1 + K * recoilBase, Base), 1, Max)
        : 1;
}
