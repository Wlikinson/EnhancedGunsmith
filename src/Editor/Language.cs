using System;

namespace EnhancedGunsmith;

// EFT uses "ch". Unknown or not-yet-loaded locales use English, never the OS
// culture or the presence of CJK glyphs in a shared font atlas.
internal static class Language
{
    internal static string Culture { get; private set; }
    internal static bool Chinese { get; private set; }
    internal static string Pick(string zh, string en) => Chinese ? zh : en;

    internal static bool Select(string culture)
    {
        if (string.Equals(Culture, culture, StringComparison.OrdinalIgnoreCase)) return false;
        // Even switching between two English-fallback locales can change the TMP font.
        Culture = culture;
        bool chinese = culture != null && (culture.Equals("ch", StringComparison.OrdinalIgnoreCase)
            || culture.Equals("zh", StringComparison.OrdinalIgnoreCase)
            || culture.StartsWith("zh-", StringComparison.OrdinalIgnoreCase)
            || culture.StartsWith("zh_", StringComparison.OrdinalIgnoreCase));
        if (Chinese == chinese) return false;
        Chinese = chinese;
        return true;
    }
}
