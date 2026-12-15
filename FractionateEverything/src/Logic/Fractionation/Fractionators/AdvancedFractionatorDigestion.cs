using System;
using FE.Compatibility.Nebula;
using FE.Logic.Civilization;
using FE.Logic.Civilization.Relics;
using FE.Logic.Fractionation.Recipes;
using FE.Logic.Items;

namespace FE.Logic.Fractionation.Fractionators;

/// <summary>高级塔逐件消化矩阵；备用库存、当前消化物与能量扣减共用实例锁。</summary>
public static partial class AdvancedFractionatorRuntime {
    /// <summary>每游戏秒的基础代谢能量，为单层满带30件/秒按8%成功率计算的主料能耗的二十分之一。</summary>
    internal const double BaseMetabolismEnergyPerSecond = 30d * 0.08d / 20d;

    /// <summary>计算计入增产点与遗物续航倍率的单件可用能量。</summary>
    public static double GetFoodEnergy(int itemId, int inc) => GetFoodEnergy(itemId, inc, true);

    internal static double GetFoodEnergy(int itemId, int inc, bool includeRelics) =>
        GetBaseFoodEnergy(itemId, inc) * (includeRelics ? RelicBonuses.FoodEnergyMultiplier : 1d);

    private static double GetBaseFoodEnergy(int itemId, int inc) => MatrixNutrition.GetEnergy(itemId)
        * (1d + Cargo.incTableMilli[Math.Max(0, Math.Min(10, inc))]);

    /// <summary>供进度条显示当前件的剩余比例；调用方须持有实例锁。</summary>
    public static float GetDigestionProgress(AdvancedFractionatorState state) {
        double capacity = GetBaseFoodEnergy(state.DigestingItemId, state.DigestingInc);
        return capacity <= 0d ? 0f : (float)Math.Max(0d, Math.Min(1d, state.DigestingEnergy / capacity));
    }

    /// <summary>读取当前矩阵的成功率倍率；供养增益不占用额外带速。</summary>
    /// <param name="state">调用方已持有实例锁的消化状态。</param>
    /// <returns>当前矩阵对应的成功率倍率；没有消化物时为1。</returns>
    public static float GetFoodSuccessMultiplier(AdvancedFractionatorState state) => state.DigestingEnergy > 0d
        ? MatrixNutrition.GetSpeed(state.DigestingItemId) : 1f;

    /// <summary>读取含基础代谢和成功主料耗能的实际食物速率，以及成功主料的单件耗能配比。</summary>
    /// <param name="state">调用方已持有实例锁的消化与运行状态。</param>
    /// <param name="recipe">当前配方，保留供既有调用使用。</param>
    /// <param name="buildingId">当前塔体物品ID，保留供既有调用使用。</param>
    /// <returns>食物件数/分钟，以及仅按每件成功主料耗能换算的食物件数占比。空消化槽均为0。</returns>
    public static (double ConsumptionPerMinute, double Share) GetFoodRates(AdvancedFractionatorState state,
        WorldviewRecipe recipe, int buildingId) {
        double energy = GetFoodEnergy(state.DigestingItemId, state.DigestingInc);
        if (state.DigestingEnergy <= 0d || energy <= 0d) { return (0d, 0d); }
        return (state.FoodConsumptionRate * 60d, 1d / (1d + energy));
    }

    /// <summary>只在空槽点燃一件备用矩阵。</summary>
    private static bool EnsureDigestingFood(AdvancedFractionatorState state, int[] consumeRegister, int preferredItemId = 0) {
        if (state.DigestingEnergy > 0d) {
            // 读档或换配方后，消化槽里的当前件会继续参与采样。
            if (state.LastSampledFoodItemId == 0) { state.LastSampledFoodItemId = state.DigestingItemId; }
            return true;
        }
        int itemId = GetCount(state.Foods, preferredItemId) > 0 && IsFoodItem(preferredItemId)
            ? preferredItemId : SelectReserveFood(state);
        if (itemId == 0) { return false; }
        int inc = TakeCount(state.Foods, state.FoodInc, itemId, 1);
        if (state.LastSampledFoodItemId != 0 && state.LastSampledFoodItemId != itemId) {
            ResetFoodSamples(state);
        }
        state.LastSampledFoodItemId = itemId;
        state.DigestingItemId = itemId;
        state.DigestingInc = Math.Max(0, Math.Min(10, inc));
        state.DigestingEnergy = GetBaseFoodEnergy(itemId, state.DigestingInc);
        state.DigestionVersion++;
        state.SnapshotDirty = true;
        lock (consumeRegister) { consumeRegister[itemId]++; }
        AbilityTasks.Record("Digestion", 1);
        return true;
    }

    /// <summary>读取备用槽内有库存的有效矩阵。</summary>
    private static int SelectReserveFood(AdvancedFractionatorState state) {
        foreach (var pair in state.Foods) {
            if (pair.Value > 0 && IsFoodItem(pair.Key)) { return pair.Key; }
        }
        return 0;
    }

    /// <summary>按实际消费逐件扣能量；耗尽后才换件，最后一件的余量不丢失，也不保存断粮欠账。</summary>
    private static void ConsumeFoodEnergy(AdvancedFractionatorState state, double amount, int[] consumeRegister) {
        // 余额使用基础能量单位，遗物激活或晚于建筑读档时仍保持当前件的剩余比例。
        amount /= RelicBonuses.FoodEnergyMultiplier;
        while (amount > 0d && EnsureDigestingFood(state, consumeRegister)) {
            double capacity = GetBaseFoodEnergy(state.DigestingItemId, state.DigestingInc);
            int beforePercent = (int)Math.Floor(state.DigestingEnergy / capacity * 100d);
            double consumed = Math.Min(amount, state.DigestingEnergy);
            amount -= consumed;
            state.DigestingEnergy -= consumed;
            state.FlowSampleFoodItems += consumed / capacity;
            if (state.DigestingEnergy <= 0d) {
                int itemId = state.DigestingItemId;
                ClearDigestion(state);
                EnsureDigestingFood(state, consumeRegister, itemId);
            } else {
                state.SnapshotDirty |= beforePercent != (int)Math.Floor(state.DigestingEnergy / capacity * 100d);
            }
        }
    }

    /// <summary>销毁当前件，不返还已点燃的矩阵。</summary>
    private static void ClearDigestion(AdvancedFractionatorState state) {
        state.DigestingItemId = 0;
        state.DigestingEnergy = 0d;
        state.DigestingInc = 0;
        state.DigestionVersion++;
        state.SnapshotDirty = true;
    }

    /// <summary>从备用槽取出指定矩阵并保留对应增产点；客户端不修改主机库存。</summary>
    public static int TakeFood(PlanetFactory factory, int fractionatorId, int itemId, out int takenInc) {
        takenInc = 0;
        if (NebulaMultiplayerModAPI.IsClient || !IsFoodItem(itemId)) { return 0; }
        AdvancedFractionatorState state = GetState(factory, fractionatorId);
        if (state == null) { return 0; }
        lock (state) {
            int count = GetCount(state.Foods, itemId);
            if (count <= 0) { return 0; }
            takenInc = TakeCount(state.Foods, state.FoodInc, itemId, count);
            state.SnapshotDirty = true;
            return count;
        }
    }

    /// <summary>空备用时只销毁按下时的同一件；补入备用、换件、切档或重建实例使长按失效。</summary>
    public static bool DiscardDigestion(PlanetFactory factory, int fractionatorId,
        AdvancedFractionatorState expectedState, long expectedVersion) {
        if (NebulaMultiplayerModAPI.IsClient) { return false; }
        AdvancedFractionatorState state = GetState(factory, fractionatorId);
        if (state == null || !ReferenceEquals(state, expectedState)) { return false; }
        lock (state) {
            if (state.DigestingEnergy <= 0d || state.DigestionVersion != expectedVersion
                || SumCounts(state.Foods) > 0) { return false; }
            ClearDigestion(state);
            return true;
        }
    }
}
