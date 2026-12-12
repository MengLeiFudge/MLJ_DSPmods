using System.Reflection;
using BepInEx.Bootstrap;

namespace FE.Compatibility.Mods;

/// <summary>
/// BuildToolOpt 模组检测与兼容状态入口。
/// </summary>
public static class BuildToolOpt {
    public const string GUID = "starfi5h.plugin.BuildToolOpt";
    public static bool Enable;
    public static Assembly assembly;

    public static void Compatible() {
        Enable = Chainloader.PluginInfos.TryGetValue(GUID, out BepInEx.PluginInfo pluginInfo);
        if (!Enable || pluginInfo == null) {
            return;
        }
        assembly = pluginInfo.Instance.GetType().Assembly;
        CheckPlugins.LogInfo("BuildToolOpt Compat finish.");
    }
}
