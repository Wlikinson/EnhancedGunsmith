using BepInEx.Configuration;

namespace EnhancedGunsmith;

internal static class ModuleSettings
{
    internal static ConfigFile File { get; private set; }
    internal static ConfigEntry<bool> Background, Stats, Presets;

    internal static void Bind(ConfigFile config)
    {
        File = config;
        const string section = MenuText.Modules;
        Background = MenuText.Bind(config, section, "01 背景更改", "01 Background", true,
            "三维工作台、取景、照明、相机环视、缩放和复位。关闭即还原原版预览，停止请求预载。",
            "3D workbench, snapshots, lighting, orbit, zoom and reset. Disable to restore the original preview and stop preload requests.");
        Stats = MenuText.Bind(config, section, "02 隐藏数值编辑", "02 Hidden Stats", true,
            "隐藏属性面板、配件规则和本机数值修正。关闭后恢复原版；仅想预览请在配件配置中关闭 ApplyInGame。",
            "Show hidden stats and apply attachment rules locally. Disable to restore vanilla values. For preview only, set ApplyInGame to false.");
        Presets = MenuText.Bind(config, section, "03 预设暂存", "03 Temporary Presets", true,
            "暂存、工作台展示和编辑入口、续编及靶场试用。关闭收回展示并取消加载；当前草稿保留到登出。已持枪时用原武器键切回。",
            "Store, display, resume and test builds. Disabling removes the display and cancels pending loads. Your draft lasts until logout. Use a weapon key to switch back.");
    }
}
