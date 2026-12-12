using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using FE.Compatibility.Nebula;
using FE.Logic.DataCenter;
using FE.Logic.Civilization.Monument;
using static FE.Utils.Utils;

namespace FE.Logic.Civilization;

/// <summary>一次性能力的任务事实与条件；完成状态只归原版科技，不另存奖励开关。</summary>
public static partial class AbilityTasks {
    private const int CounterRecovery = 0;
    private const int CounterAnalysis = 1;
    private const int CounterDigestion = 2;
    private const int CounterCultivation = 3;
    private const int CounterConversion = 4;
    private const int CounterBreeding = 5;
    private const int CounterUpload = 6;
    private const int CounterDownload = 7;
    private const int CounterLogisticsUse = 8;
    private static readonly string[] KnownCounterKeys = [
        "Recovery", "Analysis", "Digestion", "Cultivation", "Conversion", "Breeding",
        "Upload", "Download", "LogisticsUse"
    ];
    private static readonly long[] KnownCounterMaxRequirements = [
        2L, 512L, 256L, 256L, 512L, 256L, 20000L, 20000L, 20000L
    ];

    private static readonly object Sync = new();
    private static readonly long[] FastCounters = new long[KnownCounterKeys.Length];
    private static readonly Dictionary<string, long> ExtraCounters = [];
    private static int dirtyFlag;
    public static readonly int[] TechnologyIds = [TFE遗迹测绘, TFE定向解析, TFE休眠保护, TFE终极仓储, TFE丰碑通关];

    public static int GetStage(int id) => id switch {
        TFE遗迹测绘 => 3, TFE定向解析 => 4, TFE休眠保护 => 5, _ => 6,
    };

    private static int GetCounterIndex(string key) => key switch {
        "Recovery" => CounterRecovery,
        "Analysis" => CounterAnalysis,
        "Digestion" => CounterDigestion,
        "Cultivation" => CounterCultivation,
        "Conversion" => CounterConversion,
        "Breeding" => CounterBreeding,
        "Upload" => CounterUpload,
        "Download" => CounterDownload,
        "LogisticsUse" => CounterLogisticsUse,
        _ => -1,
    };

    private static long AddSaturating(ref long target, long delta) {
        long current, next;
        do {
            current = Interlocked.Read(ref target);
            next = delta >= long.MaxValue - current ? long.MaxValue : current + delta;
            if (next == current) { return current; }
        } while (Interlocked.CompareExchange(ref target, next, current) != current);
        return current;
    }

    /// <summary>调用方登记已经发生的真实结果；已知键走无锁原子累加，且超过任务上限后不反复标脏引发联机广播。</summary>
    internal static void Record(string key, long count) {
        if (count <= 0 || NebulaMultiplayerModAPI.IsClient || string.IsNullOrEmpty(key)) { return; }
        int index = GetCounterIndex(key);
        if (index >= 0) {
            // 仅探索挑战依赖 Analysis/Digestion 持续增量；其余任务计数超过需求上限后直接短路避免无效标脏。
            long maxReq = KnownCounterMaxRequirements[index];
            bool neededByChallenge = index is CounterAnalysis or CounterDigestion;
            long current = Interlocked.Read(ref FastCounters[index]);
            if (!neededByChallenge && current >= maxReq) {
                return;
            }
            long previous = AddSaturating(ref FastCounters[index], count);
            if (previous < maxReq || neededByChallenge && ExplorationManager.HasActiveChallenges) {
                Volatile.Write(ref dirtyFlag, 1);
            }
            return;
        }
        lock (Sync) {
            ExtraCounters.TryGetValue(key, out long previous);
            ExtraCounters[key] = previous + Math.Min(count, long.MaxValue - previous);
            Volatile.Write(ref dirtyFlag, 1);
        }
    }

    internal static long Count(string key) {
        int index = GetCounterIndex(key);
        if (index >= 0) {
            return Interlocked.Read(ref FastCounters[index]);
        }
        lock (Sync) { return ExtraCounters.TryGetValue(key, out long value) ? value : 0; }
    }

    private static long CountFast(int index) => Interlocked.Read(ref FastCounters[index]);

    public static (string Label, double Current, double Required)[] GetRequirements(int id) => id switch {
        TFE遗迹测绘 => [
            ("FE.Task.Recover".Translate(), CountFast(CounterRecovery), 2),
            ("FE.Task.Analysis".Translate(), CountFast(CounterAnalysis), 128),
            ("FE.Task.Cultivation".Translate(), CountFast(CounterCultivation), 64),
        ],
        TFE定向解析 => [
            ("FE.Task.Analysis".Translate(), CountFast(CounterAnalysis), 512),
            ("FE.Task.Conversion".Translate(), CountFast(CounterConversion), 512),
            ("FE.Task.Breeding".Translate(), CountFast(CounterBreeding), 64),
        ],
        TFE休眠保护 => [
            ("FE.Task.Cultivation".Translate(), CountFast(CounterCultivation), 256),
            ("FE.Task.Digestion".Translate(), CountFast(CounterDigestion), 256),
            ("FE.Task.Breeding".Translate(), CountFast(CounterBreeding), 256),
        ],
        TFE终极仓储 => [
            ("FE.Task.Capacity".Translate(), SubspaceExpansion.CapacityScale, SubspaceExpansion.UltimateRequiredScale),
            ("FE.Task.Upload".Translate(), CountFast(CounterUpload), 20000),
            ("FE.Task.Download".Translate(), CountFast(CounterDownload), 20000),
            ("FE.Task.Production".Translate(), CountFast(CounterLogisticsUse), 20000),
        ],
        TFE丰碑通关 => [("FE.Task.Processing".Translate(), MonumentManager.ProcessingLevel, 14)],
        _ => [],
    };

    private static bool AreRequirementsMet(int id) => id switch {
        TFE遗迹测绘 => CountFast(CounterRecovery) >= 2 && CountFast(CounterAnalysis) >= 128 && CountFast(CounterCultivation) >= 64,
        TFE定向解析 => CountFast(CounterAnalysis) >= 512 && CountFast(CounterConversion) >= 512 && CountFast(CounterBreeding) >= 64,
        TFE休眠保护 => CountFast(CounterCultivation) >= 256 && CountFast(CounterDigestion) >= 256 && CountFast(CounterBreeding) >= 256,
        TFE终极仓储 => SubspaceExpansion.CapacityScale >= SubspaceExpansion.UltimateRequiredScale
            && CountFast(CounterUpload) >= 20000 && CountFast(CounterDownload) >= 20000 && CountFast(CounterLogisticsUse) >= 20000,
        TFE丰碑通关 => MonumentManager.ProcessingLevel >= 14,
        _ => false,
    };

    public static string GetDescription(int id) {
        string progress = string.Join("\n", GetRequirements(id).Select(requirement =>
            $"{requirement.Label}：{Math.Min(requirement.Current, requirement.Required):0.##}/{requirement.Required:0.##}"));
        string effect = GrowthTechnologyManager.TryGetTechnologyUnlockText(LDB.techs.Select(id), out string text) ? text : "";
        return "FE.Ability.Description".Translate() + "\n\n" + progress + "\n\n" + effect;
    }

    internal static void Tick() {
        if (NebulaMultiplayerModAPI.IsClient || GameMain.history == null) { return; }
        foreach (int id in TechnologyIds) {
            if (GameMain.history.TechUnlocked(id)
                || id != TFE丰碑通关 && ResearchManager.CurrentMatrixStage < GetStage(id)) { continue; }
            if (!AreRequirementsMet(id)) { continue; }
            GameMain.history.UnlockTechUnlimited(id, true);
            GrowthTechnologyManager.SyncRuntimeEffects();
            Volatile.Write(ref dirtyFlag, 1);
            CivilizationModule.QueueNotification(string.Format("FE.Task.Completed".Translate(), LDB.techs.Select(id).name));
        }
        if (GrowthTechnologyManager.MonumentCompleted) { PermanentProfileStore.RecordCompletion(); }
    }

    internal static bool TakeDirty() => Interlocked.Exchange(ref dirtyFlag, 0) != 0;

    internal static void Clear() {
        lock (Sync) {
            for (int i = 0; i < FastCounters.Length; i++) { Interlocked.Exchange(ref FastCounters[i], 0L); }
            ExtraCounters.Clear();
            ClearLogisticsUnlocked();
            Volatile.Write(ref dirtyFlag, 0);
        }
    }

    internal static void Export(BinaryWriter writer) {
        lock (Sync) {
            List<(string Key, long Value)> entries = new(KnownCounterKeys.Length + ExtraCounters.Count);
            for (int i = 0; i < KnownCounterKeys.Length; i++) {
                long value = Interlocked.Read(ref FastCounters[i]);
                if (value > 0) { entries.Add((KnownCounterKeys[i], value)); }
            }
            foreach (var pair in ExtraCounters) { entries.Add((pair.Key, pair.Value)); }
            entries.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            writer.WriteBlocks(
                ("UploadedMaterials", ExportUploadedMaterials),
                ("DownloadedMaterials", ExportDownloadedMaterials),
                ("Counters", w => w.WriteList(entries, (entry, pair) => {
                    entry.Write(pair.Key); entry.Write(pair.Value);
                })),
                ("CompletedTechnologies", w => w.WriteList(TechnologyIds.Where(id => GameMain.history?.TechUnlocked(id) == true).ToArray(),
                    (entry, id) => entry.Write(id)))
            );
        }
    }

    internal static void Import(BinaryReader reader) {
        Clear();
        reader.ReadBlocks(
            ("UploadedMaterials", ImportUploadedMaterials),
            ("DownloadedMaterials", ImportDownloadedMaterials),
            ("Counters", r => r.ReadList(entry => {
                string key = entry.ReadString(); long count = entry.ReadInt64();
                if (key.Length > 64 || count < 0) { throw new InvalidDataException("能力任务进度无效。"); }
                int index = GetCounterIndex(key);
                if (index >= 0) {
                    Interlocked.Exchange(ref FastCounters[index], count);
                } else {
                    lock (Sync) { ExtraCounters[key] = count; }
                }
            }, 64)),
            ("CompletedTechnologies", r => {
                r.ReadList(entry => {
                    int id = entry.ReadInt32();
                    if (NebulaMultiplayerModAPI.IsClient && TechnologyIds.Contains(id)
                        && GameMain.history?.TechUnlocked(id) == false) { GameMain.history.UnlockTechUnlimited(id, true); }
                }, TechnologyIds.Length);
                if (NebulaMultiplayerModAPI.IsClient) {
                    GrowthTechnologyManager.SyncRuntimeEffects();
                }
            })
        );
    }
}
