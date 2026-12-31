using BepInEx.Configuration;

namespace EnhancedGunsmith;

// Configuration Manager copies these three public fields by name when F12 opens.
// The underlying IDs are always English, including in managers which ignore tags.
// Only the labels change with the client language.
internal static class MenuText
{
    internal const string Modules = "模块开关", Keys = "快捷键", Workshop = "三维工作台";

    private sealed class ConfigurationManagerAttributes(string section, string key, string name, string zh, string en)
    {
        public string Category, DispName, Description;

        internal string SectionId => section switch
        {
            Modules => "Modules", Keys => "Hotkeys", Workshop => "3D Workbench", _ => section
        };

        internal void Refresh()
        {
            Category = Language.Pick(section, SectionId);
            DispName = Language.Pick(key, name);
            Description = Language.Pick(zh, en);
        }
    }

    internal static ConfigEntry<T> Bind<T>(ConfigFile file, string section, string key, string name,
        T value, string zh, string en, AcceptableValueBase limits = null)
    {
        var tag = new ConfigurationManagerAttributes(section, key, name, zh, en);
        tag.Refresh();
        var id = new ConfigDefinition(tag.SectionId, name);
        if (file.TryGetEntry<T>(id, out var existing)) return existing;
        var description = new ConfigDescription(en, limits, tag);

        // BepInEx exposes unbound values only through Bind. Consume the legacy key
        // without saving temporary entries. A canonical value (even an explicit
        // default or an empty shortcut) always wins if both keys are present.
        bool save = file.SaveOnConfigSet;
        ConfigEntry<T> entry;
        try
        {
            file.SaveOnConfigSet = false;
            string legacy = TakeRaw(file, new ConfigDefinition(section, key));
            string stored = legacy == null ? null : TakeRaw(file, id) ?? legacy;
            entry = file.Bind(id, value, description);
            if (stored != null) entry.SetSerializedValue(stored);
        }
        finally { file.SaveOnConfigSet = save; }
        if (save)
        {
            // Match Bind's best-effort save on a read-only installation.
            try { file.Save(); }
            catch (System.Exception e) when (e is System.IO.IOException or System.UnauthorizedAccessException)
            {
                Plugin.Warn("settings-save", e);
            }
        }
        return entry;
    }

    private static string TakeRaw(ConfigFile file, ConfigDefinition id)
    {
        const string missing = "__EG_UNBOUND__";
        string raw = file.Bind(id, missing, ConfigDescription.Empty).Value;
        file.Remove(id);
        return raw == missing ? null : raw;
    }

    internal static void Update(ConfigFile file, string culture)
    {
        if (!Language.Select(culture)) return;
        foreach (var pair in file)
            foreach (var tag in pair.Value.Description.Tags)
                if (tag is ConfigurationManagerAttributes text) text.Refresh();
    }
}
