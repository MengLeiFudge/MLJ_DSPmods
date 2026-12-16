global using static DSPCore.SaveBlockFormat;

using System.IO;
using DSPCore;
using FE.Logic.Civilization;
using FE.Logic.DataCenter;
using FE.Logic.Enhancements.Stacking;
using FE.Logic.Enhancements.VanillaRecipes;
using FE.Logic.Fractionation.Recipes;
using FE.Logic.Fractionation.Fractionators;
using FE.Logic.Station;
using FE.UI.MainPanel;
using static FE.Utils.Utils;

namespace FE.Lifecycle;

/// <summary>
/// FE 功能域存档块注册表，集中维护保存、读取和切档清理顺序。
/// </summary>
public static class FeatureSaveRegistry {
    /// <summary>标签化存档的固定顶层版本；业务块增删不升级，2.2 由独立兼容入口处理。</summary>
    public const int CurrentVersion = 10;

    public static void Import(BinaryReader r) {
        var status = r.ReadBlocks(
            SaveField.Read("Stacking", StackingManager.Import),
            SaveField.Read("Building", FractionatorManager.Import),
            SaveField.Read("Item", DataCenterInventory.Import),
            SaveField.Read("Civilization3", CivilizationModule.Import),
            SaveField.Read("UI", MainWindow.Import),
            SaveField.Read("Station", StationManager.Import)
        );
        if (status != SaveRecoveryStatus.Complete) {
            LogWarning($"FE 顶层存档块未能完整恢复（{status}），继续同步可用数据。");
        }
        CivilizationModule.AfterImport();
        VanillaRecipeManager.SyncRuntimeStateAfterImport();
    }

    public static void Export(BinaryWriter w) {
        w.WriteBlocks(
            ("Stacking", StackingManager.Export),
            ("Building", FractionatorManager.Export),
            ("Item", DataCenterInventory.Export),
            ("Civilization3", CivilizationModule.Export),
            ("UI", MainWindow.Export),
            ("Station", StationManager.Export)
        );
    }

    public static void IntoOtherSave(bool forImport = false) {
        RecipeManager.IntoOtherSave();
        StackingManager.IntoOtherSave();
        FractionatorManager.IntoOtherSave();
        DataCenterInventory.IntoOtherSave();
        CivilizationModule.IntoOtherSave();
        VanillaRecipeManager.IntoOtherSave(refreshExecuteData: !forImport);
        MainWindow.IntoOtherSave();
        StationManager.IntoOtherSave();
    }
}
