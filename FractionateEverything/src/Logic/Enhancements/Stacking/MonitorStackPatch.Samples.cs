using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using static FE.Utils.Utils;

namespace FE.Logic.Enhancements.Stacking;

public static partial class MonitorStackPatch {
    private sealed class WideSampleEntry(sbyte[] key, int[] wide) {
        public readonly sbyte[] Key = key;
        public readonly int[] Wide = wide;
    }

    private sealed class PlanetMonitorWideCache {
        public readonly object Sync = new();
        public volatile WideSampleEntry[] Entries = [];
    }

    // 原版样本以十分之一件为单位，可包含回退修正；高堆叠必须保留完整有符号整数。
    // 数组身份区分工厂和监测器，原版数组被替换或释放后，关联缓存自动回收。
    private static readonly ConditionalWeakTable<sbyte[], int[]> wideSamples = new();
    private static readonly object PlanetCacheSync = new();
    private static volatile PlanetMonitorWideCache[] planetCaches = [];
    private static int displayedMaxStack = -1;

    private static int[] GetWideSamples(sbyte[] samples) =>
        samples == null ? null : wideSamples.GetValue(samples, CreateWideSamples);

    /// <summary>
    /// 并行监测器热路径的无锁 O(1) 宽样本读取；未命中时回退至 ConditionalWeakTable 并回填缓存。
    /// </summary>
    private static int[] GetWideSamplesForMonitor(CargoTraffic traffic, int monitorId, sbyte[] samples) {
        if (samples == null) {
            return null;
        }
        int planetIndex = traffic?.factory != null ? traffic.factory.index : -1;
        if (planetIndex < 0 || monitorId <= 0) {
            return GetWideSamples(samples);
        }

        PlanetMonitorWideCache[] caches = planetCaches;
        PlanetMonitorWideCache cache = (uint)planetIndex < (uint)caches.Length ? caches[planetIndex] : null;
        if (cache != null) {
            WideSampleEntry[] entries = cache.Entries;
            if ((uint)monitorId < (uint)entries.Length) {
                WideSampleEntry entry = Volatile.Read(ref entries[monitorId]);
                if (entry != null && ReferenceEquals(entry.Key, samples)) {
                    return entry.Wide;
                }
            }
        }

        int[] wide = GetWideSamples(samples);
        cache = EnsurePlanetCache(planetIndex);
        lock (cache.Sync) {
            WideSampleEntry[] entries = cache.Entries;
            if (monitorId >= entries.Length) {
                int newLength = Math.Max(monitorId + 1, Math.Max(64, entries.Length * 2));
                WideSampleEntry[] grown = new WideSampleEntry[newLength];
                Array.Copy(entries, grown, entries.Length);
                entries = grown;
                cache.Entries = entries;
            }
            Volatile.Write(ref entries[monitorId], new WideSampleEntry(samples, wide));
        }
        return wide;
    }

    private static PlanetMonitorWideCache EnsurePlanetCache(int planetIndex) {
        PlanetMonitorWideCache[] caches = planetCaches;
        if ((uint)planetIndex < (uint)caches.Length && caches[planetIndex] != null) {
            return caches[planetIndex];
        }
        lock (PlanetCacheSync) {
            caches = planetCaches;
            if (planetIndex >= caches.Length) {
                int newLength = Math.Max(planetIndex + 1, Math.Max(16, caches.Length * 2));
                PlanetMonitorWideCache[] grown = new PlanetMonitorWideCache[newLength];
                Array.Copy(caches, grown, caches.Length);
                caches = grown;
                planetCaches = caches;
            }
            PlanetMonitorWideCache cache = caches[planetIndex];
            if (cache == null) {
                cache = new PlanetMonitorWideCache();
                caches[planetIndex] = cache;
            }
            return cache;
        }
    }

    internal static void ClearWideSampleCaches() {
        lock (PlanetCacheSync) {
            PlanetMonitorWideCache[] caches = planetCaches;
            for (int i = 0; i < caches.Length; i++) {
                if (caches[i] != null) {
                    caches[i].Entries = [];
                }
            }
            planetCaches = [];
        }
    }

    private static int[] CreateWideSamples(sbyte[] samples) {
        int[] values = new int[samples.Length];
        for (int i = 0; i < samples.Length; i++) { values[i] = samples[i]; }
        return values;
    }

    /// <summary>切换周期时，保留最近的完整采样，避免重新使用原版窄样本。</summary>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(MonitorComponent), nameof(MonitorComponent.SetPeriodTickCount))]
    private static void MonitorComponent_SetPeriodTickCount_Prefix(ref MonitorComponent __instance, out int[] __state) {
        __state = __instance.cargoBytesArray == null ? null : GetWideSamples(__instance.cargoBytesArray);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(MonitorComponent), nameof(MonitorComponent.SetPeriodTickCount))]
    private static void MonitorComponent_SetPeriodTickCount_Postfix(ref MonitorComponent __instance, int[] __state) {
        int[] samples = GetWideSamples(__instance.cargoBytesArray);
        if (ReferenceEquals(samples, __state)) { return; }
        if (__state != null) {
            int count = Math.Min(__state.Length, samples.Length);
            Array.Copy(__state, __state.Length - count, samples, samples.Length - count, count);
        }
        __instance.cargoFlow = 0;
        foreach (int sample in samples) { __instance.cargoFlow += sample; }
    }

    /// <summary>原版存档无法容纳宽样本；读档后重建短时窗口，保留设置与累计货物计数。</summary>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(MonitorComponent), nameof(MonitorComponent.Import))]
    private static void MonitorComponent_Import_Postfix(ref MonitorComponent __instance) {
        Array.Clear(__instance.cargoBytesArray, 0, __instance.cargoBytesArray.Length);
        Array.Clear(__instance.periodCargoBytesArray, 0, __instance.periodCargoBytesArray.Length);
        __instance.cargoFlow = 0;
        __instance.prewarmSampleTick = 0;
    }

    /// <summary>
    /// 将 MonitorComponent.InternalUpdate 的 6 处宽样本读取提升为方法级局部变量与无锁行星数组访问，
    /// 仅在入口与 SetPeriodTickCount 替换数组后刷新局部变量。
    /// </summary>
    private static IEnumerable<CodeInstruction> WidenMonitorInternalUpdateSamples(
        IEnumerable<CodeInstruction> instructions, ILGenerator generator,
        int expectedArrayLoads, int expectedReads, int expectedWrites) {
        var cargoField = AccessTools.Field(typeof(MonitorComponent), nameof(MonitorComponent.cargoBytesArray));
        var idField = AccessTools.Field(typeof(MonitorComponent), nameof(MonitorComponent.id));
        var setPeriodMethod = AccessTools.Method(typeof(MonitorComponent), nameof(MonitorComponent.SetPeriodTickCount));
        var getter = AccessTools.Method(typeof(MonitorStackPatch), nameof(GetWideSamplesForMonitor));
        LocalBuilder wideLocal = generator.DeclareLocal(typeof(int[]));

        List<CodeInstruction> source = new(instructions);
        List<CodeInstruction> result = new(source.Count + 32);

        void EmitLoadWideLocal(List<Label> entryLabels = null) {
            CodeInstruction first = new(OpCodes.Ldarg_1);
            if (entryLabels != null && entryLabels.Count > 0) {
                first.labels.AddRange(entryLabels);
            }
            result.Add(first);
            result.Add(new CodeInstruction(OpCodes.Ldarg_0));
            result.Add(new CodeInstruction(OpCodes.Ldfld, idField));
            result.Add(new CodeInstruction(OpCodes.Ldarg_0));
            result.Add(new CodeInstruction(OpCodes.Ldfld, cargoField));
            result.Add(new CodeInstruction(OpCodes.Call, getter));
            result.Add(new CodeInstruction(OpCodes.Stloc, wideLocal));
        }

        int arrays = 0;
        int reads = 0;
        int writes = 0;
        int conversions = 0;
        int periodRefreshes = 0;

        for (int i = 0; i < source.Count; i++) {
            CodeInstruction instruction = new(source[i]);
            if (i == 0) {
                List<Label> firstLabels = new(instruction.labels);
                instruction.labels.Clear();
                EmitLoadWideLocal(firstLabels);
            }

            if (instruction.opcode == OpCodes.Ldfld && Equals(instruction.operand, cargoField)) {
                // 保留前置 ldarg.0 及可能挂在其上的跳转标签，用 pop + ldloc 替换为缓存的宽样本数组。
                instruction.opcode = OpCodes.Pop;
                instruction.operand = null;
                result.Add(instruction);
                result.Add(new CodeInstruction(OpCodes.Ldloc, wideLocal));
                arrays++;
                continue;
            }
            if (instruction.opcode == OpCodes.Ldelem_I1) {
                instruction.opcode = OpCodes.Ldelem_I4;
                reads++;
            } else if (instruction.opcode == OpCodes.Stelem_I1) {
                instruction.opcode = OpCodes.Stelem_I4;
                writes++;
            } else if (instruction.opcode == OpCodes.Conv_I1) {
                // 保留标签和异常块边界，只移除写入样本前的截断。
                instruction.opcode = OpCodes.Nop;
                conversions++;
            }

            result.Add(instruction);

            if ((instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt)
                && Equals(instruction.operand, setPeriodMethod)) {
                EmitLoadWideLocal();
                periodRefreshes++;
            }
        }

        int expectedConversions = expectedWrites > 0 ? 1 : 0;
        if (arrays != expectedArrayLoads || reads != expectedReads || writes != expectedWrites
            || conversions != expectedConversions || periodRefreshes != 2) {
            throw new InvalidOperationException($"流速监测器热路径采样指令不匹配：数组 {arrays}/{expectedArrayLoads}，"
                + $"读取 {reads}/{expectedReads}，写入 {writes}/{expectedWrites}，转换 {conversions}/{expectedConversions}，"
                + $"周期刷新 {periodRefreshes}/2。");
        }
        return result;
    }

    private static bool IsValidCargoId(CargoPath path, int cargoId) =>
        path?.cargoContainer?.cargoPool != null && (uint)cargoId < (uint)path.cargoContainer.cargoPool.Length;

    /// <summary>
    /// 在沙盒生成分支直接校验 GetCargoIdAtIndex 返回值，替代覆盖全部正常监测器的 Finalizer try/catch。
    /// </summary>
    private static IEnumerable<CodeInstruction> GuardSandboxSpawnCargoId(IEnumerable<CodeInstruction> instructions) {
        var getCargoIdMethod = AccessTools.Method(typeof(CargoPath), nameof(CargoPath.GetCargoIdAtIndex),
            [typeof(int), typeof(int)]);
        var isValidMethod = AccessTools.Method(typeof(MonitorStackPatch), nameof(IsValidCargoId));

        var matcher = new CodeMatcher(instructions);
        matcher.MatchForward(false,
            new CodeMatch(ci => ci.IsLdloc()),
            new CodeMatch(ci => ci.IsLdloc()),
            new CodeMatch(ci => ci.LoadsConstant(10L)),
            new CodeMatch(OpCodes.Callvirt, getCargoIdMethod),
            new CodeMatch(ci => ci.IsStloc()),
            new CodeMatch(ci => ci.IsLdloc()),
            new CodeMatch(ci => ci.IsLdloc()),
            new CodeMatch(OpCodes.Sub),
            new CodeMatch(ci => ci.IsStloc()),
            new CodeMatch(ci => ci.IsLdloc()),
            new CodeMatch(OpCodes.Ldc_I4_0),
            new CodeMatch(ci => ci.opcode == OpCodes.Ble || ci.opcode == OpCodes.Ble_S)
        );
        if (matcher.IsInvalid) {
            LogWarning("MonitorStackPatch: 未找到沙盒生成 cargoIdAtIndex 校验锚点，保留原指令。");
            return matcher.InstructionEnumeration();
        }

        CodeInstruction loadCargoPath = matcher.InstructionAt(0).Clone();
        CodeInstruction storeCargoId = matcher.InstructionAt(4);
        CodeInstruction loadCargoId = ToLdloc(storeCargoId);
        object skipLabel = matcher.InstructionAt(11).operand;

        matcher.Advance(12).Insert(
            loadCargoPath,
            loadCargoId,
            new CodeInstruction(OpCodes.Call, isValidMethod),
            new CodeInstruction(OpCodes.Brfalse, skipLabel)
        );
        return matcher.InstructionEnumeration();
    }

    private static CodeInstruction ToLdloc(CodeInstruction stloc) {
        if (stloc.opcode == OpCodes.Stloc_0) { return new CodeInstruction(OpCodes.Ldloc_0); }
        if (stloc.opcode == OpCodes.Stloc_1) { return new CodeInstruction(OpCodes.Ldloc_1); }
        if (stloc.opcode == OpCodes.Stloc_2) { return new CodeInstruction(OpCodes.Ldloc_2); }
        if (stloc.opcode == OpCodes.Stloc_3) { return new CodeInstruction(OpCodes.Ldloc_3); }
        if (stloc.opcode == OpCodes.Stloc_S) { return new CodeInstruction(OpCodes.Ldloc_S, stloc.operand); }
        return new CodeInstruction(OpCodes.Ldloc, stloc.operand);
    }

    /// <summary>替换采样数组及元素指令；累计流量、警报与数字信号继续执行原版算法。</summary>
    private static IEnumerable<CodeInstruction> WidenSamples(IEnumerable<CodeInstruction> instructions,
        int expectedArrayLoads, int expectedReads, int expectedWrites) {
        var field = AccessTools.Field(typeof(MonitorComponent), nameof(MonitorComponent.cargoBytesArray));
        var getter = AccessTools.Method(typeof(MonitorStackPatch), nameof(GetWideSamples));
        List<CodeInstruction> result = [];
        int arrays = 0;
        int reads = 0;
        int writes = 0;
        int conversions = 0;
        foreach (CodeInstruction original in instructions) {
            CodeInstruction instruction = new(original);
            if (instruction.opcode == OpCodes.Ldfld && Equals(instruction.operand, field)) {
                result.Add(instruction);
                result.Add(new CodeInstruction(OpCodes.Call, getter));
                arrays++;
                continue;
            }
            if (instruction.opcode == OpCodes.Ldelem_I1) {
                instruction.opcode = OpCodes.Ldelem_I4;
                reads++;
            } else if (instruction.opcode == OpCodes.Stelem_I1) {
                instruction.opcode = OpCodes.Stelem_I4;
                writes++;
            } else if (instruction.opcode == OpCodes.Conv_I1) {
                // 保留标签和异常块边界，只移除写入样本前的截断。
                instruction.opcode = OpCodes.Nop;
                conversions++;
            }
            result.Add(instruction);
        }
        int expectedConversions = expectedWrites > 0 ? 1 : 0;
        if (arrays != expectedArrayLoads || reads != expectedReads || writes != expectedWrites
            || conversions != expectedConversions) {
            throw new InvalidOperationException($"流速监测器采样指令不匹配：数组 {arrays}/{expectedArrayLoads}，"
                + $"读取 {reads}/{expectedReads}，写入 {writes}/{expectedWrites}，转换 {conversions}/{expectedConversions}。");
        }
        return result;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(UIMonitorWindow), nameof(UIMonitorWindow.RefreshMonitorWindow))]
    private static void UIMonitorWindow_RefreshMonitorWindow_Postfix() {
        displayedMaxStack = GetMonitorMaxStack();
    }

    /// <summary>窗口打开期间修改堆叠上限时，同步滑块映射、输入范围及目标值。</summary>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(UIMonitorWindow), nameof(UIMonitorWindow._OnUpdate))]
    private static void UIMonitorWindow_OnUpdate_Prefix(UIMonitorWindow __instance) {
        if (!__instance.monitorAvailable || __instance.monitorId == 0 || __instance.factory == null
            || __instance.event_lock || displayedMaxStack == GetMonitorMaxStack()) { return; }
        __instance.OnPeriodValueChange(__instance.periodSlider.value);
    }

    [HarmonyTranspiler]
    [HarmonyPatch(typeof(SingleMonitorStatPlan), nameof(SingleMonitorStatPlan.GetRawImageData))]
    private static IEnumerable<CodeInstruction> SingleMonitorStatPlan_GetRawImageData_Transpiler(
        IEnumerable<CodeInstruction> instructions) => ReplaceIntConstantWithCall(instructions, VanillaMonitorMaxStack,
        AccessTools.Method(typeof(MonitorStackPatch), nameof(GetMonitorMaxStack)), 2, "SingleMonitorStatPlan graph max stack");

    /// <summary>统计面板仍使用原版接口返回数组身份，复制到图表时读取同一份完整采样。</summary>
    [HarmonyTranspiler]
    [HarmonyPatch(typeof(UIChartSingleMonitor), nameof(UIChartSingleMonitor.Refresh))]
    private static IEnumerable<CodeInstruction> UIChartSingleMonitor_Refresh_Transpiler(
        IEnumerable<CodeInstruction> instructions) {
        Type[] intParameters = [typeof(Array), typeof(int), typeof(Array), typeof(int), typeof(int)];
        Type[] longParameters = [typeof(Array), typeof(long), typeof(Array), typeof(long), typeof(long)];
        var intCopy = AccessTools.Method(typeof(Array), nameof(Array.Copy), intParameters);
        var longCopy = AccessTools.Method(typeof(Array), nameof(Array.Copy), longParameters);
        List<CodeInstruction> result = [];
        int replaced = 0;
        foreach (CodeInstruction original in instructions) {
            CodeInstruction instruction = new(original);
            if (instruction.opcode == OpCodes.Call && Equals(instruction.operand, intCopy)) {
                instruction.operand = AccessTools.Method(typeof(MonitorStackPatch), nameof(CopyMonitorSamples), intParameters);
                replaced++;
            } else if (instruction.opcode == OpCodes.Call && Equals(instruction.operand, longCopy)) {
                instruction.operand = AccessTools.Method(typeof(MonitorStackPatch), nameof(CopyMonitorSamples), longParameters);
                replaced++;
            }
            result.Add(instruction);
        }
        if (replaced != 3) { throw new InvalidOperationException($"流速监测图表复制指令不匹配：{replaced}/3。"); }
        return result;
    }

    private static void CopyMonitorSamples(Array source, int sourceIndex, Array destination, int destinationIndex, int count) =>
        Array.Copy(source is sbyte[] samples ? GetWideSamples(samples) : source, sourceIndex, destination, destinationIndex, count);

    private static void CopyMonitorSamples(Array source, long sourceIndex, Array destination, long destinationIndex, long count) =>
        Array.Copy(source is sbyte[] samples ? GetWideSamples(samples) : source, sourceIndex, destination, destinationIndex, count);
}
