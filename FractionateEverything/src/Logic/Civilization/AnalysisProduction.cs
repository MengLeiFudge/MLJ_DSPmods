using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using FE.Logic.DataCenter;
using FE.Logic.Fractionation.Fractionators;
using FE.Logic.Fractionation.Recipes;
using static FE.Utils.Utils;

namespace FE.Logic.Civilization;

public static partial class ResearchManager {
    /// <summary>只计算当前方向的实体净变化。离线按全部线索可用、已开放献祭、单塔独占本档扩容额度规划。</summary>
    internal static bool TryGetAnalysisRates(WorldviewRecipe recipe, GameHistoryData history, double throughput,
        Dictionary<int, double> net) {
        int id = recipe.PrimaryInputId;
        bool live = history != null;
        if (id == IFE丰碑结晶) {
            net[id] = -throughput;
            return true;
        }
        if (Array.IndexOf(StageMatrices, id) >= 0) {
            if (live && !ExplorationManager.FirstRelicClaimed) { return false; }
            double processed = throughput * AnalysisProcessingRatio;
            // 每档每秒消耗一件。稳态只扣该速率，不把某一刻缓存的空位当成长期额度。
            double supply = !live || SubspaceExpansion.CanExpand ? Math.Min(60d, processed) : 0d;
            net[id] = -processed;
            net[IFE记忆源点] = (processed - supply) * GetMatrixMemoryRatio(id);
            return true;
        }
        if (id == IFE残片) {
            if (live && !ExplorationManager.PlanetDetectorUnlocked) { return false; }
            net[id] = -throughput * AnalysisProcessingRatio;
            return true;
        }
        if (id == IFE记忆源点) {
            bool restoring = live && GetPendingMemoryStage(GetMatrixStage(history)) > 0;
            if (live && !restoring && !SacrificeUnlocked) { return false; }
            net[id] = -throughput * (restoring ? MemoryAnalysisSuccessRatio : AnalysisProcessingRatio);
            return true;
        }
        var snapshot = Volatile.Read(ref analysisRuntimeSnapshot);
        if (id == I电路板) {
            int stage = live ? GetMatrixStage(history) : StageMatrices.Length;
            var candidates = preparationRecipes.Where(candidate => stage >= 2 && candidate.ResearchStage <= stage
                && (!live || !snapshot.UnlockedContents.Contains(candidate.StableId))).ToArray();
            if (candidates.Length > 0) {
                net[id] = -throughput * (PreparationSuccessRatio + PreparationDestroyRatio);
                foreach (var candidate in candidates) {
                    net.TryGetValue(candidate.AnalysisItemId, out double previous);
                    net[candidate.AnalysisItemId] = previous + throughput * PreparationSuccessRatio / candidates.Length;
                }
                return true;
            }
        }
        // 普通样本成功后返还同一件，只有损毁形成净耗。普通恢复配方没有实物解析阶段。
        if (live ? !CanResearchSample(id, snapshot)
            : !SampleRecipes.ContainsKey(id) && !FractionatorTowerCatalog.IsAdvancedTower(id)) { return false; }
        GetSampleProbabilities(id, out _, out float loss);
        net[id] = -throughput * loss;
        return true;
    }
}
