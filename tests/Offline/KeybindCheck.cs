using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP.Configuration;
using UnityEngine;

// Exercise the actual BepInEx shortcut serializer and Bind method in a private cfg.
// Do not initialize the Unity player, call IsDown or touch the installed config.
internal static class KeybindCheck
{
    internal static void Run(string game, string plugin)
    {
        AssemblyLoadContext.Default.Resolving += (ctx, name) =>
        {
            foreach (string sub in new[] { "core", "interop" })
            {
                string file = Path.Combine(game, "BepInEx", sub, name.Name + ".dll");
                if (File.Exists(file)) return ctx.LoadFromAssemblyPath(file);
            }
            return null;
        };
        string menu = Path.Combine(game, "BepInEx", "plugins", "sptushonka", "ConfigurationManager", "ConfigurationManager.dll");
        Verify(Assembly.LoadFrom(plugin), File.Exists(menu) ? Assembly.LoadFrom(menu).GetType("ConfigurationManager.ConfigSettingEntry", true) : null);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Verify(Assembly plugin, Type menuEntry)
    {
        var meta = plugin.GetType("EnhancedGunsmith.Plugin", true).GetCustomAttribute<BepInPlugin>();
        var keys = plugin.GetType("EnhancedGunsmith.Hotkeys", true);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        string path = Path.Combine(AppContext.BaseDirectory, $"{Guid.NewGuid():N}.cfg");
        ConfigFile Load()
        {
            var config = new ConfigFile(path, false, meta);
            keys.GetMethod("Bind", flags).Invoke(null, new object[] { config });
            return config;
        }
        string Label(string field)
        {
            var obj = keys.GetField(field, flags).GetValue(null);
            return (string)obj.GetType().GetProperty("Label", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(obj);
        }
        string[] fields = { "Panel", "Store", "Background", "Recall", "ResetPose" };
        string[] defaults = { "Ctrl+Home", "Ctrl+Ins", "Ctrl+PgUp", "Ctrl+PgDn", "Home" };
        try
        {
            var config = Load();
            if (config.Count != fields.Length || config.Any(p => p.Value.SettingType != typeof(KeyboardShortcut))
                || !fields.Select(Label).SequenceEqual(defaults)) throw new InvalidDataException("Default shortcuts");
            config["快捷键", "02 暂存预设"].BoxedValue = new KeyboardShortcut(KeyCode.F6, KeyCode.LeftShift);
            if (Label("Store") != "LShift+F6") throw new InvalidDataException("Trial/store shared shortcut");
            config["快捷键", "05 复位姿态"].BoxedValue = new KeyboardShortcut(KeyCode.F4, KeyCode.LeftAlt);
            config["快捷键", "04 召回预设"].BoxedValue = KeyboardShortcut.Empty;
            if (Label("ResetPose") != "LAlt+F4" || Label("Recall") != "--") throw new InvalidDataException("Live shortcut labels");
            config = Load();
            if (Label("ResetPose") != "LAlt+F4" || Label("Recall") != "--" || Label("Store") != "LShift+F6")
                throw new InvalidDataException("Shortcut persistence");
            foreach (var item in config) item.Value.BoxedValue = item.Value.DefaultValue;
            Load();
            if (!fields.Select(Label).SequenceEqual(defaults)) throw new InvalidDataException("Reset shortcuts");
            Console.WriteLine($"PASS: {meta.Name}; 5 IL2CPP shortcuts, live labels, unbind, reload and reset");

            // Start with the 0.7.0 names; the installer must preserve both old controls.
            const string section = "三维工作台";
            config.Bind(section, "02 灯光亮度", 1f).Value = .75f;
            config.Bind(section, "03 实时投影", true).Value = false;
            config.Bind(section, "09 环境光档位", "跟随藏身处").Value = "二级 · 白炽灯";
            var lighting = plugin.GetType("EnhancedGunsmith.RoomLighting", true);
            var backdrop = plugin.GetType("EnhancedGunsmith.Backdrop", true);
            ConfigFile WithLights()
            {
                var file = Load();
                backdrop.GetMethod("Bind", flags).Invoke(null, new object[] { file });
                return file;
            }
            string Selection() => lighting.GetProperty("Selection", flags).GetValue(null).ToString();
            config = WithLights();
            var mode = config[section, "09 环境光档位"];
            var room = config[section, "10 环境光亮度"];
            var desk = config[section, "02 灯光亮度"];
            if (Selection() != "Bulbs" || (float)room.BoxedValue != 1f || (float)desk.BoxedValue != .75f
                || (bool)config[section, "03 实时投影"].BoxedValue) throw new InvalidDataException("Lighting defaults or upgrade");
            if (mode.DefaultValue.ToString() != "Follow Hideout") throw new InvalidDataException("Default lighting label");
            var list = mode.Description.AcceptableValues;
            var choices = ((System.Collections.IEnumerable)list.GetType().GetProperty("AcceptableValues").GetValue(list)).Cast<object>().ToArray();
            string[] groups = { "Auto", "Off", "Candles", "Bulbs", "Fluorescent", "Classic" };
            if (choices.Length != groups.Length) throw new InvalidDataException("Lighting choices");
            for (int i = 0; i < choices.Length; i++)
            {
                mode.BoxedValue = choices[i];
                if (Selection() != groups[i]) throw new InvalidDataException("Lighting mode " + choices[i]);
            }
            room.BoxedValue = 9f;
            desk.BoxedValue = -1f;
            if ((float)room.BoxedValue != 3f || (float)desk.BoxedValue != 0f) throw new InvalidDataException("Lighting slider limits");
            mode.BoxedValue = choices[4];
            room.BoxedValue = 1.25f;
            config = WithLights();
            if (Selection() != "Fluorescent" || (float)config[section, "10 环境光亮度"].BoxedValue != 1.25f
                || (float)config[section, "02 灯光亮度"].BoxedValue != 0f) throw new InvalidDataException("Lighting persistence");
            Console.WriteLine("PASS: BepInEx 0.7.0 upgrade, six lighting choices, independent sliders and reload");

            var pluginType = plugin.GetType("EnhancedGunsmith.Plugin", true);
            var core = pluginType.GetCustomAttributes<BepInDependency>()
                .Single(d => d.DependencyGUID == "com.sptushonka.core");
            // BaseChainloader skips IsSatisfied entirely when VersionRange is null.
            var range = typeof(BepInDependency).GetProperty("VersionRange")
                ?? throw new MissingMemberException("BepInDependency.VersionRange");
            if (core.Flags != BepInDependency.DependencyFlags.HardDependency || range.GetValue(core) != null)
                throw new InvalidDataException("SPT Core must be required without a version constraint");
            Console.WriteLine("PASS: required SPT Core with no version check (including 5.0.0 and 5.0.1)");
            var registration = pluginType.CustomAttributes
                .Single(a => a.AttributeType == typeof(BepInPlugin));
            if ((string)registration.ConstructorArguments[2].Value != "1.0.0"
                || plugin.GetName().Version != new Version(1, 0, 0, 0)
                || plugin.GetCustomAttribute<AssemblyFileVersionAttribute>().Version != "1.0.0.0"
                || plugin.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion != "1.0.0")
                throw new InvalidDataException("Release metadata");
            var switches = plugin.GetType("EnhancedGunsmith.ModuleSettings", true);
            string[] names = { "01 背景更改", "02 隐藏数值编辑", "03 预设暂存" };
            ConfigEntryBase[] WithModules()
            {
                var file = WithLights();
                switches.GetMethod("Bind", flags).Invoke(null, new object[] { file });
                if ((float)file[section, "10 环境光亮度"].BoxedValue != 1.25f || !fields.Select(Label).SequenceEqual(defaults))
                    throw new InvalidDataException("Module settings overwrote previous profile");
                return names.Select(name => file["模块开关", name]).ToArray();
            }
            var options = WithModules();
            if (options.Any(o => o.SettingType != typeof(bool) || !(bool)o.DefaultValue || !(bool)o.BoxedValue))
                throw new InvalidDataException("Upgrade must enable all three modules");
            for (int mask = 0; mask < 8; mask++)
            {
                for (int i = 0; i < names.Length; i++) options[i].BoxedValue = (mask & (1 << i)) != 0;
                options = WithModules();
                for (int i = 0; i < names.Length; i++)
                    if ((bool)options[i].BoxedValue != ((mask & (1 << i)) != 0))
                        throw new InvalidDataException($"Module persistence: {mask}/{names[i]}");
            }
            CheckLanguage(plugin, menuEntry, options[0].ConfigFile, choices);
            Console.WriteLine("PASS: 1.0.0 metadata, real BepInEx module defaults, 8 switch combinations and preserved key/light settings");
        }
        finally
        {
            File.Delete(path); // Only the unique test file created above, inside obj/.
        }
    }

    private static void CheckLanguage(Assembly plugin, Type menuEntry, ConfigFile file, object[] choices)
    {
        const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic;
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var update = plugin.GetType("EnhancedGunsmith.MenuText", true).GetMethod("Update", statics);
        var panel = plugin.GetType("EnhancedGunsmith.Panel", true);
        var overlay = RuntimeHelpers.GetUninitializedObject(panel);
        var title = panel.GetMethod("StatTitle", instance);
        foreach (object stat in Enum.GetValues(plugin.GetType("EnhancedGunsmith.Stat", true)))
            if ((string)title.Invoke(overlay, new[] { stat }) != stat.ToString()) throw new InvalidDataException("Field ID: " + stat);

        if (file.Count != 18) throw new InvalidDataException("Missing menu entries");
        var saved = file.ToDictionary(p => p.Key, p => p.Value.GetSerializedValue());
        string[] cultures = { null, "ch", "cz", "en", "es-mx", "es", "fr", "ge", "hu", "in", "it", "jp", "kr",
            "pl", "po", "ro", "ru", "sk", "th", "tu", "vi", "ZH-cn", "zh_TW", "unknown" };
        foreach (string culture in cultures)
        {
            bool chinese = culture is "ch" or "ZH-cn" or "zh_TW";
            update.Invoke(null, new object[] { file, culture });
            void Check(string text)
            {
                if (string.IsNullOrWhiteSpace(text) || text.Any(c => c >= 0x4e00 && c <= 0x9fff) != chinese)
                    throw new InvalidDataException($"Menu language {culture}: {text}");
            }
            foreach (var pair in file)
            {
                var entry = pair.Value;
                if (entry.GetSerializedValue() != saved[pair.Key]) throw new InvalidDataException("Language changed a setting");
                var view = menuEntry == null ? entry.Description.Tags.Single() :
                    Activator.CreateInstance(menuEntry, instance, null, new object[] { entry, null }, null);
                foreach (var field in new[] { "Category", "DispName", "Description" })
                    Check((string)(menuEntry == null ? view.GetType().GetField(field).GetValue(view)
                        : menuEntry.GetProperty(field, instance).GetValue(view)));
                if (pair.Key.Key == "09 环境光档位")
                {
                    Check(entry.BoxedValue.ToString());
                    if (menuEntry != null && !((object[])menuEntry.GetProperty("AcceptableValues", instance).GetValue(view)).SequenceEqual(choices))
                        throw new InvalidDataException("F12 lighting dropdown");
                }
            }
            foreach (var choice in choices) Check(choice.ToString());
        }
        Console.WriteLine($"PASS: {menuEntry?.FullName ?? "menu tags"}: 18 settings, {cultures.Length} locale cases, 6 light options, 10 field IDs, stable config");
    }
}
