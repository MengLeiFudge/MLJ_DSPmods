using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using DSPCore;
using FE.Compatibility.Mods;
using FE.Logic.Fractionation.Recipes;
using FE.Logic.Items;

internal static partial class Program {
    private const string Owner = "com.menglei.dsp.fe";
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Assembly Mod = typeof(RecipeManager).Assembly;
    private static Type TypeOf(string name) => Mod.GetType("FE.Logic." + name, true);
    private static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    // LDB 使用 Unity 的对象存活判断。仅建立托管表，测试不调用引擎加载资源。
    private static T Table<T, TProto>(TProto[] data) where T : ProtoSet<TProto> where TProto : Proto {
        T set = Empty<T>();
        typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.NonPublic | BindingFlags.Instance)
            .SetValue(set, new IntPtr(1));
        set.dataArray = data;
        set.dataIndices = data.Select((item, index) => (item.ID, index)).ToDictionary(x => x.ID, x => x.index);
        return set;
    }

    private static void PrepareCatalog(bool orbital) {
        OrbitalRing.Enable = orbital;
        var matrices = new List<int> { 5201, 6001, 6002, 6003, 6004, 6005, 6006 };
        if (orbital) { matrices.AddRange([6278, 6279]); }
        var ids = typeof(FE.Utils.Utils).GetFields(Static).Where(field => field.IsLiteral && field.FieldType == typeof(int)
            && field.Name.StartsWith("I", StringComparison.Ordinal)).Select(field => (int)field.GetRawConstantValue())
            .Concat(matrices).Where(id => id > 0 && id < 10000).Distinct().ToList();
        // 动态帆在游戏中由 DataFinalFixes 按矩阵建立。这里直接提供该阶段的结果，避免写配置。
        var monument = (List<WorldviewRecipe>)TypeOf("Civilization.Monument.MonumentCatalog").GetField("Recipes", Static).GetValue(null);
        monument.Clear();
        foreach (int matrix in matrices) {
            int sail = 10000 + monument.Count;
            ids.Add(sail);
            monument.Add(new WorldviewRecipe($"monument-sail:{matrix}", 400000 + matrix, $"FE.Monument.Sail.{matrix}",
                ERecipe.AdvancedConversion, WorldviewRecipeKind.Monument, 0.08f,
                [new(matrix, 1), new(1501, matrices.Count)], [new(sail, matrices.Count)]));
        }
        monument.Add(new WorldviewRecipe("monument-rocket", 399999, "FE.Monument.Rocket", ERecipe.AdvancedConversion,
            WorldviewRecipeKind.Monument, 0.08f, [new(8143, 1), new(1503, 1)], [new(8144, 1)]));
        var items = ids.Select(id => {
            ItemAvailability.RegisterExternalSource(id);
            ItemManager.itemValue[id] = id == 6002 ? 4 : 1;
            var item = Empty<ItemProto>();
            item.ID = id;
            item.name = item.Name = "item." + id;
            item.IconPath = "icon/" + id;
            item.Type = matrices.Contains(id) ? EItemType.Matrix : EItemType.Material;
            if (id is >= 8121 and <= 8125) {
                item.prefabDesc = Empty<PrefabDesc>();
                item.prefabDesc.isFractionator = true;
                item.prefabDesc.workEnergyPerTick = 12001;
                item.prefabDesc.idleEnergyPerTick = 300;
            }
            return item;
        }).ToArray();
        LDB._items = Table<ItemProtoSet, ItemProto>(items);
        LDB._recipes = Table<RecipeProtoSet, RecipeProto>([new RecipeProto {
            ID = 115, Name = "氢分馏", Type = ERecipeType.Fractionate, Items = [1120], ItemCounts = [100],
            Results = [1121], ResultCounts = [1], TimeSpend = 60,
        }]);
        LDB._veins = Table<VeinProtoSet, VeinProto>([]);
        LDB._themes = Table<ThemeProtoSet, ThemeProto>([]);
        LDB._models = Table<ModelProtoSet, ModelProto>([]);
        LDB._techs = Table<TechProtoSet, TechProto>([]);
        TypeOf("Items.MatrixNutrition").GetMethod("Initialize", Static).Invoke(null, null);
        RecipeManager.AddFracRecipes();
    }

    private static int Main() {
        try {
            FE.Utils.Utils.InitLogger(new ManualLogSource("FE.ProductionTests"));
            var provider = TypeOf("Fractionation.FractionationProduction");
            IDisposable Register() => (IDisposable)provider.GetMethod("Register", Static).Invoke(null, null);
            long version = Production.Version;
            using var old = Register();
            Check(Production.Version > version && Production.GetProcesses(false).Count == 0, "预注册");
            using var handle = Register();
            version = Production.Version;
            old.Dispose();
            Check(Production.Version == version, "旧句柄误删新注册");
            foreach (bool orbital in new[] { false, true }) {
                Changed(() => PrepareCatalog(orbital), "重建目录");
                var snapshot = Production.GetProcesses();
                var vanilla = snapshot.Single(p => p.OwnerModGuid == DSPCorePlugin.PluginGuid && p.ProcessId == "recipe:115");
                Console.WriteLine($"LDB fractionation candidates in FE fixture [{string.Join(", ", vanilla.MachineItemIds)}]");
                Check(vanilla.MachineItemIds.Count == 0, "FE 自定义塔已从原版分馏排除");
                var processes = snapshot.Where(p => p.OwnerModGuid == Owner).ToDictionary(p => p.ProcessId);
                Console.WriteLine($"OrbitalRing={orbital} {processes.Count} " + string.Join(", ", processes.Values.GroupBy(p => p.Category).Select(g => $"{g.Key}={g.Count()}")));
                VerifyCatalog(processes, orbital);
                VerifyRates(processes);
                VerifyHistory(processes);
            }
            VerifyCompatibility();
            Changed(handle.Dispose, "卸载");
            version = Production.Version;
            handle.Dispose();
            Check(version == Production.Version && !Production.GetProcesses().Any(p => p.OwnerModGuid == Owner), "重复注销");
            Console.WriteLine($"PASS {checks} checks");
            return 0;
        } catch (Exception ex) {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
