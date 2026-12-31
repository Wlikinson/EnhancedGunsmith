using System;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using BepInEx.Unity.IL2CPP.Configuration;
using UnityEngine;

namespace EnhancedGunsmith;

internal sealed class Hotkey
{
    private readonly ConfigEntry<KeyboardShortcut> entry;
    private readonly KeyboardShortcut defaultKey;
    private readonly KeyboardShortcut rightCtrl;
    private bool useDefaultCtrl;

    internal string Label { get; private set; }

    internal Hotkey(ConfigFile config, string key, string name, KeyCode main, string zh, string en, bool ctrl = true)
    {
        defaultKey = ctrl ? new KeyboardShortcut(main, KeyCode.LeftControl) : new KeyboardShortcut(main);
        rightCtrl = ctrl ? new KeyboardShortcut(main, KeyCode.RightControl) : default;
        entry = MenuText.Bind(config, MenuText.Keys, key, name, defaultKey, zh, en);
        entry.SettingChanged += (_, _) => Refresh();
        Refresh();
    }

    // Preserve either Ctrl for the original four combinations. Custom chords use BepInEx semantics.
    internal bool Down() => entry.Value.IsDown() || (useDefaultCtrl && rightCtrl.IsDown());

    private void Refresh()
    {
        var key = entry.Value;
        useDefaultCtrl = rightCtrl.MainKey != KeyCode.None && key.Equals(defaultKey);
        if (key.MainKey == KeyCode.None)
        {
            Label = "--";
            return;
        }

        Label = string.Join("+", key.Modifiers.Append(key.MainKey).Select(k => k switch
        {
            KeyCode.LeftControl => useDefaultCtrl ? "Ctrl" : "LCtrl",
            KeyCode.RightControl => "RCtrl",
            KeyCode.LeftShift => "LShift",
            KeyCode.RightShift => "RShift",
            KeyCode.LeftAlt => "LAlt",
            KeyCode.RightAlt => "RAlt",
            KeyCode.Insert => "Ins",
            KeyCode.PageUp => "PgUp",
            KeyCode.PageDown => "PgDn",
            >= KeyCode.Alpha0 and <= KeyCode.Alpha9 => ((int)(k - KeyCode.Alpha0)).ToString(),
            _ => k.ToString()
        }));
    }
}

internal static class Hotkeys
{
    internal static Hotkey Panel;
    internal static Hotkey Store;
    internal static Hotkey Background;
    internal static Hotkey Recall;
    internal static Hotkey ResetPose;
    internal static Func<bool> MenuOpen = () => false;

    // Optional Configuration Manager; cache its public getter, not the current window state.
    internal static void ConnectMenu()
    {
        if (!IL2CPPChainloader.Instance.Plugins.TryGetValue("com.bepis.bepinex.configurationmanager", out var plugin))
        {
            return;
        }

        var manager = plugin.Instance;
        var getter = manager?.GetType().GetProperty("DisplayingWindow")?.GetMethod;
        if (getter != null && !getter.IsStatic && getter.ReturnType == typeof(bool))
        {
            MenuOpen = getter.CreateDelegate<Func<bool>>(manager);
        }
    }

    internal static void Bind(ConfigFile config)
    {
        Panel = new(config, "01 属性面板", "01 Stats Panel", KeyCode.Home,
            "在预设编辑器中显示或隐藏枪械隐藏属性面板。",
            "Show or hide the hidden stats panel in the preset editor.");
        Store = new(config, "02 暂存预设", "02 Store Preset", KeyCode.Insert,
            "编辑器：暂存或更新当前方案。自家靶场：取出或收起试用枪。回到工作台可用滚轮选「继续编辑暂存预设」。",
            "Store or update the current build. Press again at your range to draw or stow it. Select Resume Stored Preset at the workbench to continue editing.");
        Background = new(config, "03 工作台背景", "03 Workbench Background", KeyCode.PageUp,
            "在预设中循环切换原生工作台 1:1、Bay 06、原版和已有快照；在藏身处工作台取景。",
            "Cycle through the 1:1 hideout bench, Bay 06, the original background and your snapshot. At the hideout workbench, take a snapshot.");
        Recall = new(config, "04 召回预设", "04 Display Preset", KeyCode.PageDown,
            "在藏身处工作台展示或收回暂存的枪械模型。",
            "Show or remove the stored model at your hideout workbench.");
        ResetPose = new(config, "05 复位姿态", "05 Reset View", KeyCode.Home,
            "在预设编辑器中恢复初始枪械姿态、相机方位、视距和基点，不改变配件。",
            "Reset the weapon pose, camera angle, zoom and pivot without changing any parts.", ctrl: false);
    }
}
