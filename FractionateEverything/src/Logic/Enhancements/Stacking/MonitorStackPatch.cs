using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using static FE.Utils.Utils;

namespace FE.Logic.Enhancements.Stacking;

/// <summary>
/// 流速监测器上限和货物容量扩展逻辑。
/// </summary>
public static partial class MonitorStackPatch {
    private const int VanillaMonitorMaxStack = 4;
    private const int VanillaMonitorMaxCargoPerSecond = 120;
    private const int VanillaMonitorMaxTargetCargoBytes = 72000;

    public static int GetMonitorMaxStack() => StackingManager.CachedCompatibleMaxStack4;

    public static int GetMonitorMaxCargoPerSecond() => VanillaMonitorMaxCargoPerSecond
                                                       / VanillaMonitorMaxStack
                                                       * StackingManager.CachedCompatibleMaxStack4;

    public static float GetMonitorMaxCargoPerSecondFloat() => GetMonitorMaxCargoPerSecond();

    public static int GetMonitorMaxTargetCargoBytes() => VanillaMonitorMaxTargetCargoBytes
                                                         / VanillaMonitorMaxStack
                                                         * StackingManager.CachedCompatibleMaxStack4;

    [HarmonyTranspiler]
    [HarmonyPatch(typeof(MonitorComponent), nameof(MonitorComponent.InternalUpdate))]
    public static IEnumerable<CodeInstruction> MonitorComponent_InternalUpdate_Transpiler(
        IEnumerable<CodeInstruction> instructions, ILGenerator generator) {
        IEnumerable<CodeInstruction> stackExpanded = ReplaceIntConstantWithCall(
            instructions,
            VanillaMonitorMaxStack,
            AccessTools.Method(typeof(MonitorStackPatch), nameof(GetMonitorMaxStack)),
            3,
            "MonitorComponent.InternalUpdate max stack");
        IEnumerable<CodeInstruction> widened = WidenMonitorInternalUpdateSamples(stackExpanded, generator, 6, 1, 2);
        return GuardSandboxSpawnCargoId(widened);
    }

    [HarmonyTranspiler]
    [HarmonyPatch(typeof(MonitorComponent), nameof(MonitorComponent.SetTargetCargoBytes))]
    public static IEnumerable<CodeInstruction> MonitorComponent_SetTargetCargoBytes_Transpiler(
        IEnumerable<CodeInstruction> instructions) {
        return ReplaceIntConstantWithCall(
            instructions,
            VanillaMonitorMaxTargetCargoBytes,
            AccessTools.Method(typeof(MonitorStackPatch), nameof(GetMonitorMaxTargetCargoBytes)),
            2,
            "MonitorComponent.SetTargetCargoBytes max target");
    }

    [HarmonyTranspiler]
    [HarmonyPatch(typeof(UIMonitorWindow), nameof(UIMonitorWindow.RefreshMonitorWindow))]
    public static IEnumerable<CodeInstruction> UIMonitorWindow_RefreshMonitorWindow_Transpiler(
        IEnumerable<CodeInstruction> instructions) {
        return ReplaceCargoFlowConstant(instructions, nameof(UIMonitorWindow.RefreshMonitorWindow));
    }

    [HarmonyTranspiler]
    [HarmonyPatch(typeof(UIMonitorWindow), nameof(UIMonitorWindow.OnPeriodValueChange))]
    public static IEnumerable<CodeInstruction> UIMonitorWindow_OnPeriodValueChange_Transpiler(
        IEnumerable<CodeInstruction> instructions) {
        return ReplaceCargoFlowConstant(instructions, nameof(UIMonitorWindow.OnPeriodValueChange));
    }

    [HarmonyTranspiler]
    [HarmonyPatch(typeof(UIMonitorWindow), nameof(UIMonitorWindow.OnCargoFlowValueChange))]
    public static IEnumerable<CodeInstruction> UIMonitorWindow_OnCargoFlowValueChange_Transpiler(
        IEnumerable<CodeInstruction> instructions) {
        return ReplaceCargoFlowConstant(instructions, nameof(UIMonitorWindow.OnCargoFlowValueChange));
    }

    [HarmonyTranspiler]
    [HarmonyPatch(typeof(UIMonitorWindow), nameof(UIMonitorWindow.OnCargoFlowInputFieldChange))]
    public static IEnumerable<CodeInstruction> UIMonitorWindow_OnCargoFlowInputFieldChange_Transpiler(
        IEnumerable<CodeInstruction> instructions) {
        return ReplaceCargoFlowConstant(instructions, nameof(UIMonitorWindow.OnCargoFlowInputFieldChange));
    }

    [HarmonyTranspiler]
    [HarmonyPatch(typeof(UIMonitorWindow), nameof(UIMonitorWindow.OnCargoFlowInputFieldEndEdit))]
    public static IEnumerable<CodeInstruction> UIMonitorWindow_OnCargoFlowInputFieldEndEdit_Transpiler(
        IEnumerable<CodeInstruction> instructions) {
        return ReplaceCargoFlowConstant(instructions, nameof(UIMonitorWindow.OnCargoFlowInputFieldEndEdit));
    }

    private static IEnumerable<CodeInstruction> ReplaceCargoFlowConstant(
        IEnumerable<CodeInstruction> instructions,
        string methodName) {
        return ReplaceFloatConstantWithCall(
            instructions,
            VanillaMonitorMaxCargoPerSecond,
            AccessTools.Method(typeof(MonitorStackPatch), nameof(GetMonitorMaxCargoPerSecondFloat)),
            1,
            $"UIMonitorWindow.{methodName} cargo flow max");
    }

    [HarmonyTranspiler]
    [HarmonyPatch(typeof(UIMonitorWindow), nameof(UIMonitorWindow._OnUpdate))]
    public static IEnumerable<CodeInstruction> UIMonitorWindow_OnUpdate_Transpiler(
        IEnumerable<CodeInstruction> instructions) {
        return WidenSamples(ReplaceIntConstantWithCall(
            instructions,
            VanillaMonitorMaxStack,
            AccessTools.Method(typeof(MonitorStackPatch), nameof(GetMonitorMaxStack)),
            2,
            "UIMonitorWindow graph max stack"), 2, 2, 0);
    }

    private static IEnumerable<CodeInstruction> ReplaceIntConstantWithCall(
        IEnumerable<CodeInstruction> instructions,
        int constant,
        MethodInfo replacement,
        int expectedCount,
        string context) {
        var result = new List<CodeInstruction>();
        int replaced = 0;
        foreach (CodeInstruction instruction in instructions) {
            if (IsIntConstant(instruction, constant)) {
                instruction.opcode = OpCodes.Call;
                instruction.operand = replacement;
                replaced++;
            }
            result.Add(instruction);
        }

        if (replaced != expectedCount) {
            LogWarning($"{context}: expected {expectedCount} replacements, actual {replaced}.");
        }
        return result;
    }

    private static IEnumerable<CodeInstruction> ReplaceFloatConstantWithCall(
        IEnumerable<CodeInstruction> instructions,
        int constant,
        MethodInfo replacement,
        int expectedCount,
        string context) {
        var result = new List<CodeInstruction>();
        int replaced = 0;
        foreach (CodeInstruction instruction in instructions) {
            if (instruction.opcode == OpCodes.Ldc_R4
                && instruction.operand is float value
                && Math.Abs(value - constant) < 0.001f) {
                instruction.opcode = OpCodes.Call;
                instruction.operand = replacement;
                replaced++;
            }
            result.Add(instruction);
        }

        if (replaced != expectedCount) {
            LogWarning($"{context}: expected {expectedCount} replacements, actual {replaced}.");
        }
        return result;
    }

    private static bool IsIntConstant(CodeInstruction instruction, int value) {
        if (value == 4 && instruction.opcode == OpCodes.Ldc_I4_4) return true;
        if (value == 72000 && instruction.opcode == OpCodes.Ldc_I4 && instruction.operand is int operand) {
            return operand == value;
        }
        return false;
    }
}
