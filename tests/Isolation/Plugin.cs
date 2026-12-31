using System;
using BepInEx.Logging;

namespace EnhancedGunsmith;

// Compile-only replacement for the composition root. No feature names or objects
// are exposed, even indirectly. Each isolated build must supply its own sources.
internal static class Plugin
{
    internal const string Id = "isolation";
    internal static ManualLogSource Logger => throw new NotSupportedException();
    internal static void Warn(string source, Exception e) => throw new NotSupportedException();
}
