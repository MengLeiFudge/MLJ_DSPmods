using System.Collections.Generic;
using System.Threading;
using static FE.Utils.Utils;

namespace FE.Logic.Civilization.Relics;

/// <summary>
/// 古文明遗物纪念品的无锁永久被动加成缓存；真源由 <c>RelicManager</c> 维护并在收集/读档/切档时同步投影。
/// </summary>
public static class RelicBonuses {
    public const string BirthHome = "relic:birth-home";
    public const string BirthRock2 = "relic:birth-rock-2";
    public const string BirthRock3 = "relic:birth-rock-3";
    public const string StarBlackHole = "relic:star-blackhole";
    public const string StarNeutron = "relic:star-neutron";
    public const string StarWhiteDwarf = "relic:star-whitedwarf";
    public const string StarRedGiant = "relic:star-redgiant";
    public const string StarBlueGiant = "relic:star-bluegiant";
    public const string StarOType = "relic:star-otype";
    public const string ThemeOcean = "relic:theme-ocean";
    public const string ThemeLava = "relic:theme-lava";
    public const string ThemeIce = "relic:theme-ice";

    private static float basicMineralSuccessBonus;
    private static float analysisProgressMultiplier = 1f;
    private static double stationPowerMultiplier = 1d;
    private static double subspaceCapacityMultiplier = 1d;
    private static double foodEnergyMultiplier = 1d;
    private static double memoryOfferingMultiplier = 1d;
    private static double monumentRateMultiplier = 1d;
    private static float conversionRecoveryBonus;
    private static double subspaceEnergyMultiplier = 1d;
    private static float fluidMineralOutputMultiplier = 1f;
    private static float advancedMineralOutputMultiplier = 1f;
    private static float embryoBreedingBonus;

    /// <summary>摇篮纪年碑：基础矿物塔复制成功率绝对加成（+0.5%）。</summary>
    public static float BasicMineralSuccessBonus => Volatile.Read(ref basicMineralSuccessBonus);

    /// <summary>星环勘探核心：基础解析塔样本解析推进效率倍率（×1.10）。</summary>
    public static float AnalysisProgressMultiplier => Volatile.Read(ref analysisProgressMultiplier);

    /// <summary>远航封存舱：物流交互站充电功率与储能上限倍率（×1.15）。</summary>
    public static double StationPowerMultiplier => Volatile.Read(ref stationPowerMultiplier);

    /// <summary>视界奇点匣：亚空间有限容量总倍率加成（×1.20）。</summary>
    public static double SubspaceCapacityMultiplier => Volatile.Read(ref subspaceCapacityMultiplier);

    /// <summary>脉冲磁芯：高级塔点燃矩阵供养续航倍率（×1.12）。</summary>
    public static double FoodEnergyMultiplier => Volatile.Read(ref foodEnergyMultiplier);

    /// <summary>简并态晶体：源点持续献祭折算效率倍率（×1.15）。</summary>
    public static double MemoryOfferingMultiplier => Volatile.Read(ref memoryOfferingMultiplier);

    /// <summary>暮红星冕仪：分馏丰碑结晶产出倍率（×1.12）。</summary>
    public static double MonumentRateMultiplier => Volatile.Read(ref monumentRateMultiplier);

    /// <summary>蔚蓝聚变炉心：高级转化塔材料回收比例额外加成（+0.05）。</summary>
    public static float ConversionRecoveryBonus => Volatile.Read(ref conversionRecoveryBonus);

    /// <summary>极光跃迁棱镜：物流交互站存取耗电倍率（×0.90）。</summary>
    public static double SubspaceEnergyMultiplier => Volatile.Read(ref subspaceEnergyMultiplier);

    /// <summary>深海压力胶囊：基础矿物塔流体资源（原油/水/硫酸）产量倍率（×1.20）。</summary>
    public static float FluidMineralOutputMultiplier => Volatile.Read(ref fluidMineralOutputMultiplier);

    /// <summary>地幔结晶炉：高级矿物塔珍奇矿物产量倍率（×1.12）。</summary>
    public static float AdvancedMineralOutputMultiplier => Volatile.Read(ref advancedMineralOutputMultiplier);

    /// <summary>永冻休眠仓：高级交互塔原胚繁育平均产出加成（+0.10）。</summary>
    public static float EmbryoBreedingBonus => Volatile.Read(ref embryoBreedingBonus);

    /// <summary>判断物品是否为深海压力胶囊可增幅的流体自然资源。</summary>
    public static bool IsFluidMineral(int itemId) => itemId is I原油 or I水 or I硫酸;

    /// <summary>切档或未收集任何遗物时恢复无加成基准。</summary>
    public static void Reset() {
        Volatile.Write(ref basicMineralSuccessBonus, 0f);
        Volatile.Write(ref analysisProgressMultiplier, 1f);
        Volatile.Write(ref stationPowerMultiplier, 1d);
        Volatile.Write(ref subspaceCapacityMultiplier, 1d);
        Volatile.Write(ref foodEnergyMultiplier, 1d);
        Volatile.Write(ref memoryOfferingMultiplier, 1d);
        Volatile.Write(ref monumentRateMultiplier, 1d);
        Volatile.Write(ref conversionRecoveryBonus, 0f);
        Volatile.Write(ref subspaceEnergyMultiplier, 1d);
        Volatile.Write(ref fluidMineralOutputMultiplier, 1f);
        Volatile.Write(ref advancedMineralOutputMultiplier, 1f);
        Volatile.Write(ref embryoBreedingBonus, 0f);
        FE.Lifecycle.FeatureBootstrap.NotifyProductionChanged();
    }

    /// <summary>根据已收集遗物集合一次性刷新全部无锁缓存。</summary>
    public static void ApplyCollected(IReadOnlyCollection<string> collectedIds) {
        if (collectedIds == null || collectedIds.Count == 0) {
            Reset();
            return;
        }
        bool hasBirthHome = false, hasBirthRock2 = false, hasBirthRock3 = false;
        bool hasBlackHole = false, hasNeutron = false, hasWhiteDwarf = false;
        bool hasRedGiant = false, hasBlueGiant = false, hasOType = false;
        bool hasOcean = false, hasLava = false, hasIce = false;
        foreach (string id in collectedIds) {
            switch (id) {
                case BirthHome: hasBirthHome = true; break;
                case BirthRock2: hasBirthRock2 = true; break;
                case BirthRock3: hasBirthRock3 = true; break;
                case StarBlackHole: hasBlackHole = true; break;
                case StarNeutron: hasNeutron = true; break;
                case StarWhiteDwarf: hasWhiteDwarf = true; break;
                case StarRedGiant: hasRedGiant = true; break;
                case StarBlueGiant: hasBlueGiant = true; break;
                case StarOType: hasOType = true; break;
                case ThemeOcean: hasOcean = true; break;
                case ThemeLava: hasLava = true; break;
                case ThemeIce: hasIce = true; break;
            }
        }
        Volatile.Write(ref basicMineralSuccessBonus, hasBirthHome ? 0.005f : 0f);
        Volatile.Write(ref analysisProgressMultiplier, hasBirthRock2 ? 1.10f : 1f);
        Volatile.Write(ref stationPowerMultiplier, hasBirthRock3 ? 1.15d : 1d);
        Volatile.Write(ref subspaceCapacityMultiplier, hasBlackHole ? 1.20d : 1d);
        Volatile.Write(ref foodEnergyMultiplier, hasNeutron ? 1.12d : 1d);
        Volatile.Write(ref memoryOfferingMultiplier, hasWhiteDwarf ? 1.15d : 1d);
        Volatile.Write(ref monumentRateMultiplier, hasRedGiant ? 1.12d : 1d);
        Volatile.Write(ref conversionRecoveryBonus, hasBlueGiant ? 0.05f : 0f);
        Volatile.Write(ref subspaceEnergyMultiplier, hasOType ? 0.90d : 1d);
        Volatile.Write(ref fluidMineralOutputMultiplier, hasOcean ? 1.20f : 1f);
        Volatile.Write(ref advancedMineralOutputMultiplier, hasLava ? 1.12f : 1f);
        Volatile.Write(ref embryoBreedingBonus, hasIce ? 0.10f : 0f);
        FE.Lifecycle.FeatureBootstrap.NotifyProductionChanged();
    }
}
