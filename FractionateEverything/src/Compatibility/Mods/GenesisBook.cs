using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Bootstrap;
using FE.Logic.Civilization;
using HarmonyLib;
using ProjectGenesis.Patches;

namespace FE.Compatibility.Mods;

/// <summary>
/// 创世之书模组检测与原型页签兼容入口。
/// </summary>
public static class GenesisBook {
    public const string GUID = "org.LoShin.GenesisBook";
    public static bool Enable;
    public static Assembly assembly;

    // public static int tab化工;
    // public static int tab防御;

    #region 创世ERecipeType拓展

    public const ERecipeType 基础制造 = ERecipeType.Assemble;
    public const ERecipeType 标准制造 = (ERecipeType)9;
    public const ERecipeType 高精度加工 = (ERecipeType)10;

    #endregion

    public static void Compatible() {
        Enable = Chainloader.PluginInfos.TryGetValue(GUID, out BepInEx.PluginInfo pluginInfo);
        if (!Enable || pluginInfo == null) {
            return;
        }
        assembly = pluginInfo.Instance.GetType().Assembly;
        // tab化工 = TabSystem.GetTabId($"{GUID}:{GUID}Tab2");
        // tab防御 = TabSystem.GetTabId($"{GUID}:{GUID}Tab3");
        var harmony = new Harmony(PluginInfo.PLUGIN_GUID + ".Compatibility.GenesisBook");
        harmony.PatchAll(typeof(GenesisBook));
        CheckPlugins.LogInfo("GenesisBook Compat finish.");
    }

    [HarmonyTranspiler]
    [HarmonyPatch(typeof(FastStartOptionPatches), nameof(FastStartOptionPatches.SetForNewGame))]
    private static IEnumerable<CodeInstruction> FastStartOptionPatches_SetForNewGame_Transpiler(
        IEnumerable<CodeInstruction> instructions, ILGenerator generator) {
        // 创世之书只对非 FE 科技执行快速解锁；FE 发现科技由自身流程管理。
        var matcher = new CodeMatcher(instructions);
        // 寻找: GameMain.data.history.TechUnlocked(proto.ID)
        var dataField = AccessTools.Field(typeof(GameMain), nameof(GameMain.data));
        var historyField = AccessTools.Field(typeof(GameData), nameof(GameData.history));
        var idField = AccessTools.Field(typeof(TechProto), nameof(TechProto.ID));
        var techUnlockedMethod = AccessTools.Method(typeof(GameHistoryData), nameof(GameHistoryData.TechUnlocked), [typeof(int)]);
        matcher.MatchForward(false,
            new CodeMatch(OpCodes.Ldsfld, dataField),
            new CodeMatch(OpCodes.Ldfld, historyField),
            new CodeMatch(ci => ci.IsLdloc()),
            new CodeMatch(OpCodes.Ldfld, idField),
            new CodeMatch(OpCodes.Callvirt, techUnlockedMethod)
        );
        if (matcher.IsInvalid) {
            CheckPlugins.LogError("Failed to find TechUnlocked call pattern");
            return instructions;
        }
        CodeInstruction loadProtoInstruction = matcher.InstructionAt(2).Clone();
        // 找到要跳转的标签（兼容长短跳转）
        var matcher2 = matcher.Clone();
        matcher2.MatchForward(false,
            new CodeMatch(ci => ci.opcode == OpCodes.Brtrue || ci.opcode == OpCodes.Brtrue_S));
        if (matcher2.IsInvalid) {
            CheckPlugins.LogError("Failed to find Brtrue opcode");
            return instructions;
        }
        // 在 GameMain.data.history.TechUnlocked 调用之前插入我们的检查，并保留原入口跳转标签。
        List<Label> entryLabels = matcher.Labels;
        matcher.Labels = [];
        matcher.Insert(
            loadProtoInstruction.WithLabels(entryLabels),// proto
            new CodeInstruction(OpCodes.Ldfld, idField),// proto.ID
            new CodeInstruction(OpCodes.Call,
                AccessTools.Method(typeof(GenesisBook), nameof(IsFracTech))),// IsFracTech(proto.ID)
            new CodeInstruction(matcher2.Opcode, matcher2.Operand)// 如果是分馏科技，直接跳过
        );
        return matcher.InstructionEnumeration();
    }

    private static bool IsFracTech(int id) {
        return GrowthTechnologyManager.TryGetTechnologyContentId(id, out _);
    }
}
