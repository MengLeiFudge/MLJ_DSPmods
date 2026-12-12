using System.Reflection;
using BepInEx.Bootstrap;

namespace FE.Compatibility.Mods;

/// <summary>
/// 自定义母星系模组检测与兼容状态入口。
/// </summary>
public static class CustomCreateBirthStar {
    public const string GUID = "kumor.plugin.CustomCreateBirthStar";
    public static bool Enable;
    public static Assembly assembly;

    public static void Compatible() {
        Enable = Chainloader.PluginInfos.TryGetValue(GUID, out BepInEx.PluginInfo pluginInfo);
        if (!Enable || pluginInfo == null) {
            return;
        }
        assembly = pluginInfo.Instance.GetType().Assembly;
        CheckPlugins.LogInfo("CustomCreateBirthStar Compat finish.");
    }
}
