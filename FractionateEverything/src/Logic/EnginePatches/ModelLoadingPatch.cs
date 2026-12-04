using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using FE.Compatibility.Mods;
using HarmonyLib;
using static FE.Utils.Utils;

namespace FE.Logic.EnginePatches;

/// <summary>
/// 模型加载阶段的原型数组容量修正补丁。
/// </summary>
public static class ModelLoadingPatch {
    private static readonly MethodInfo EnsureMinPrefabArraySizeMethod =
        AccessTools.Method(typeof(ModelLoadingPatch), nameof(EnsureMinPrefabArraySize));

    public static int EnsureMinPrefabArraySize(int currentSize) => Math.Max(currentSize, 1024);

    [HarmonyTranspiler]
    [HarmonyPatch(typeof(SpaceSector), nameof(SpaceSector.InitPrefabDescArray))]
    public static IEnumerable<CodeInstruction> SpaceSector_InitPrefabDescArray_Transpiler(
        IEnumerable<CodeInstruction> instructions) {
        return ResizePrefabDescArray(instructions, nameof(SpaceSector.InitPrefabDescArray));
    }

    [HarmonyTranspiler]
    [HarmonyPatch(typeof(PlanetFactory), nameof(PlanetFactory.InitPrefabDescArray))]
    public static IEnumerable<CodeInstruction> PlanetFactory_InitPrefabDescArray_Transpiler(
        IEnumerable<CodeInstruction> instructions) {
        return ResizePrefabDescArray(instructions, nameof(PlanetFactory.InitPrefabDescArray));
    }

    [HarmonyTranspiler]
    [HarmonyPatch(typeof(ModelProtoSet), nameof(ModelProtoSet.OnAfterDeserialize))]
    public static IEnumerable<CodeInstruction> ModelProtoSet_OnAfterDeserialize_Transpiler(
        IEnumerable<CodeInstruction> instructions) {
        return ResizePrefabDescArray(instructions, nameof(ModelProtoSet.OnAfterDeserialize));
    }

    private static IEnumerable<CodeInstruction> ResizePrefabDescArray(
        IEnumerable<CodeInstruction> instructions, string methodName) {
        if (GenesisBook.Enable || TheyComeFromVoid.Enable) {
            return instructions;
        }
        var matcher = new CodeMatcher(instructions);
        matcher.MatchForward(false, new CodeMatch(OpCodes.Newarr));
        if (!matcher.IsValid) {
            LogWarning($"ModelLoadingPatch: Newarr not found in {methodName}");
            return instructions;
        }
        matcher.InsertAndAdvance(new CodeInstruction(OpCodes.Call, EnsureMinPrefabArraySizeMethod));
        return matcher.InstructionEnumeration();
    }

    [HarmonyPatch(typeof(SkillSystem), MethodType.Constructor, typeof(SpaceSector))]
    [HarmonyTranspiler]
    public static IEnumerable<CodeInstruction> SkillSystem_Constructor_Transpiler(
        IEnumerable<CodeInstruction> instructions) {
        if (GenesisBook.Enable || TheyComeFromVoid.Enable) {
            return instructions;
        }
        int matched = 0;
        var matcher = new CodeMatcher(instructions)
            .MatchForward(false, new CodeMatch(OpCodes.Newarr))
            .Repeat(m => {
                matched++;
                m.InsertAndAdvance(new CodeInstruction(OpCodes.Call, EnsureMinPrefabArraySizeMethod));
                m.Advance(1);
            });
        if (matched == 0) {
            LogWarning("ModelLoadingPatch: Newarr not found in SkillSystem..ctor");
        }
        return matcher.InstructionEnumeration();
    }

    /// <summary>
    /// 不是用dataArray最后一项的ID，而是整个dataArray中最大的ID作为maxModelIndex
    /// </summary>
    [HarmonyPatch(typeof(ModelProto), nameof(ModelProto.InitMaxModelIndex))]
    [HarmonyPostfix]
    public static void InitMaxModelIndex() {
        ModelProto.maxModelIndex = LDB.models.dataArray.Max(model => model?.ID).GetValueOrDefault();
    }
}
