using BepInEx.Configuration;

namespace EnhancedGunsmith;

// Configuration Manager copies these three public fields by name when F12 opens.
// Only the tag is localized. Changing ConfigDefinition would split one player's
// shortcuts and module state across multiple sections after a language change.
internal static class MenuText
{
    internal const string Modules = "模块开关", Keys = "快捷键", Workshop = "三维工作台";

    private sealed class ConfigurationManagerAttributes(string section, string key, string name, string zh, string en)
    {
        public string Category, DispName, Description;

        internal void Refresh()
        {
            Category = Language.Chinese ? section : section switch
            {
                Modules => "Modules", Keys => "Hotkeys", Workshop => "3D Workbench", _ => section
            };
            DispName = Language.Pick(key, name);
            Description = Language.Pick(zh, en);
        }
    }

    internal static ConfigEntry<T> Bind<T>(ConfigFile file, string section, string key, string name,
        T value, string zh, string en, AcceptableValueBase limits = null)
    {
        var tag = new ConfigurationManagerAttributes(section, key, name, zh, en);
        tag.Refresh();
        return file.Bind(section, key, value, new ConfigDescription(name + ": " + en + "\n" + zh, limits, tag));
    }

    internal static void Update(ConfigFile file, string culture)
    {
        if (!Language.Select(culture)) return;
        foreach (var pair in file)
            foreach (var tag in pair.Value.Description.Tags)
                if (tag is ConfigurationManagerAttributes text) text.Refresh();
    }
}
