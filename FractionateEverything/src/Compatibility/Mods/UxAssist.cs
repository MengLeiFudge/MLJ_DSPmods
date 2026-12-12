using System.Reflection;
using BepInEx.Bootstrap;

namespace FE.Compatibility.Mods;

/// <summary>
/// UXAssist 模组检测与兼容状态入口。
/// </summary>
public static class UxAssist {
    public const string GUID = "org.soardev.uxassist";
    public static bool Enable;
    public static Assembly assembly;

    public static void Compatible() {
        Enable = Chainloader.PluginInfos.TryGetValue(GUID, out BepInEx.PluginInfo pluginInfo);
        if (!Enable || pluginInfo == null) {
            return;
        }
        assembly = pluginInfo.Instance.GetType().Assembly;
        CheckPlugins.LogInfo("UxAssist Compat finish.");
    }
}
