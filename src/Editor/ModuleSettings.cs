using BepInEx.Configuration;

namespace EnhancedGunsmith;

internal static class ModuleSettings
{
    internal static ConfigEntry<bool> Background, Stats, Presets;

    internal static void Bind(ConfigFile config)
    {
        const string section = "模块开关";
        Background = config.Bind(section, "01 背景更改", true,
            "三维工作台、取景、照明、相机环视、缩放和复位。关闭即还原原版预览，停止请求预载。");
        Stats = config.Bind(section, "02 隐藏数值编辑", true,
            "隐藏属性面板、配件规则和本机数值修正。关闭后恢复原版；仅想预览请在配件配置中关闭 ApplyInGame。");
        Presets = config.Bind(section, "03 预设暂存", true,
            "暂存、工作台展示和编辑入口、续编及靶场试用。关闭收回展示并取消加载；当前草稿保留到登出。已持枪时用原武器键切回。");
    }
}
