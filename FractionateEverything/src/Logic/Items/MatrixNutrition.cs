using System;
using static FE.Utils.Utils;

namespace FE.Logic.Items;

/// <summary>所有生命塔共享的矩阵营养目录，资格来自原型，能量与品质倍率来自唯一物品价值。</summary>
internal static class MatrixNutrition {
    private const int ItemSlotCount = 12000;
    private static readonly bool[] IsFoodTable = new bool[ItemSlotCount];
    private static readonly double[] EnergyTable = new double[ItemSlotCount];
    private static readonly float[] SpeedTable = new float[ItemSlotCount];
    /// <summary>当前目录中最大的速度倍率，供网络输入边界校验。</summary>
    public static float MaximumSpeed { get; private set; } = 1f;

    /// <summary>在最终估值完成后建立只读营养目录，热路径使用定长数组 O(1) 访问，不再哈希查找。</summary>
    public static void Initialize() {
        Array.Clear(IsFoodTable, 0, IsFoodTable.Length);
        Array.Clear(EnergyTable, 0, EnergyTable.Length);
        for (int i = 0; i < SpeedTable.Length; i++) {
            SpeedTable[i] = 1f;
        }
        MaximumSpeed = 1f;
        double baseline = ItemManager.itemValue[I电磁矩阵];
        if (!ValidValue(baseline)) { throw new InvalidOperationException("电磁矩阵缺少有效营养估值。"); }
        foreach (ItemProto item in LDB.items.dataArray) {
            if (item == null || item.Type != EItemType.Matrix && item.ID != I黑雾矩阵) { continue; }
            if ((uint)item.ID >= ItemSlotCount) { continue; }
            double value = item.ID < ItemManager.itemValue.Length ? ItemManager.itemValue[item.ID] : 0d;
            if (!ValidValue(value)) {
                LogWarning($"矩阵{item.ID}缺少有限正估值，不能用于生命塔供养。");
                continue;
            }
            double ratio = value / baseline;
            double energy = 5.25d * Math.Sqrt(ratio);
            float speed = (float)Math.Pow(ratio, 0.15d);
            IsFoodTable[item.ID] = true;
            EnergyTable[item.ID] = energy;
            SpeedTable[item.ID] = speed;
            MaximumSpeed = Math.Max(MaximumSpeed, speed);
        }
    }

    /// <summary>当前原型与估值是否共同允许作为食物。</summary>
    public static bool IsFood(int itemId) => (uint)itemId < ItemSlotCount && IsFoodTable[itemId];

    /// <summary>返回单件未增产矩阵的能量，无效物品为零。</summary>
    public static double GetEnergy(int itemId) => (uint)itemId < ItemSlotCount ? EnergyTable[itemId] : 0d;

    /// <summary>返回矩阵品质倍率，用于高级塔成功率；无有效矩阵时为1。</summary>
    public static float GetSpeed(int itemId) => (uint)itemId < ItemSlotCount ? SpeedTable[itemId] : 1f;

    private static bool ValidValue(double value) => value > 0d && value < ItemManager.maxValue
        && !double.IsNaN(value) && !double.IsInfinity(value);
}
