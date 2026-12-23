using System;
using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using DSPCore;
using HarmonyLib;

namespace FE.Compatibility.Mods;

/// <summary>
/// CheatEnabler 模组检测与建筑师模式兼容入口。
/// </summary>
public static class CheatEnabler {
    public const string GUID = "org.soardev.cheatenabler";
    public static bool Enable;
    public static Assembly assembly;

    public static ConfigEntry<bool> ArchitectModeEnabledEntry;
    public static bool ArchitectMode => ArchitectModeEnabledEntry?.Value == true;

    public static void Compatible(ModContext mod) {
        mod.Patch("compat.cheatenabler", () => {
            if (!Chainloader.PluginInfos.TryGetValue(GUID, out BepInEx.PluginInfo pluginInfo) || pluginInfo == null) {
                return;
            }
            Enable = true;
            assembly = pluginInfo.Instance.GetType().Assembly;
            mod.DataPostLoad(_ => AfterCoreDataLoaded());
            CheckPlugins.LogInfo("CheatEnabler Compat finish.");
        }, o => o.RequirePlugin(GUID));
    }

    private static bool _finished;

    private static void AfterCoreDataLoaded() {
        if (_finished) return;
        try {
            Type classType = assembly.GetType("CheatEnabler.Patches.FactoryPatch");
            ArchitectModeEnabledEntry =
                (ConfigEntry<bool>)AccessTools.Field(classType, "ArchitectModeEnabled").GetValue(null);
        }
        catch (Exception ex) {
            CheckPlugins.LogWarning($"Failed to compat CheatEnabler: {ex}");
        }
        _finished = true;
    }
}
