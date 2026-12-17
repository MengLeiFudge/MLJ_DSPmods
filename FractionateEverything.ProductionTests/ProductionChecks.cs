using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DSPCore;
using FE.Compatibility.Mods;
using FE.Lifecycle;
using FE.Logic.Enhancements.Stacking;
using FE.Logic.Civilization;
using FE.Logic.Civilization.Relics;
using FE.Logic.Fractionation.Fractionators;
using FE.Logic.Fractionation.Recipes;

internal static partial class Program {
    private static int checks;

    private static void Check(bool ok, string message) {
        if (!ok) { throw new InvalidOperationException(message); }
        checks++;
    }

    private static void Near(double actual, double expected, string name) =>
        Check(Math.Abs(actual - expected) <= 1e-6 * Math.Max(1, Math.Abs(expected)), $"{name} {actual:R} != {expected:R}");

    private static void Changed(Action action, string name) {
        long old = Production.Version;
        action();
        Check(Production.Version > old, name);
    }

    private static void VerifyCatalog(Dictionary<string, IProductionProcess> processes, bool orbital) {
        var expected = RecipeManager.WorldviewRecipes.Select(r => r.StableId).Append("monument-receiver").ToHashSet();
        Check(expected.SetEquals(processes.Keys) && expected.Count == RecipeManager.AllRecipes.Count + 1, "目录不完整");
        Check(processes.Count == (orbital ? 126 : 120), "原型样本数量");
        Check(processes.ContainsKey("conversion:input:6242") == orbital, "星环铀燃料棒");
        Check(processes.ContainsKey("monument-sail:6278") == orbital, "星环矩阵帆");
        Check(Production.GetProcesses(false).Count == processes.Count, "排除 LDB 后目录变化");
        long version = Production.Version;
        int inactive = 0;
        foreach (var recipe in RecipeManager.WorldviewRecipes) {
            var p = processes[recipe.StableId];
            int machine = p.MachineItemIds.Single();
            Check(FractionatorTowerCatalog.GetRecipeType(machine) == recipe.RecipeType, p.ProcessId);
            Check(!string.IsNullOrWhiteSpace(p.DisplayNameKey) && !string.IsNullOrWhiteSpace(p.IconPath)
                && !string.IsNullOrWhiteSpace(p.Category) && p.Mechanisms.HasFlag(ProductionMechanisms.BeltThroughput), p.ProcessId);
            Check(!p.Evaluate(0, new()).IsAvailable && !p.Evaluate(machine, new(BeltItemsPerMinute: -1)).IsAvailable, p.ProcessId);
            Check(p.Parameters.Select(s => s.Key).Distinct().Count() == p.Parameters.Count, "参数重复");
            foreach (var spec in p.Parameters) { Check(spec.Resolve(new()) == spec.DefaultValue, spec.Key); }
            var rate = p.Evaluate(machine, new());
            if (!rate.IsAvailable) {
                Check(recipe.Kind == WorldviewRecipeKind.BasicAnalysis && recipe.Products.Count == 0, p.ProcessId);
                inactive++;
            }
            var all = rate.Inputs.Concat(rate.Outputs).ToArray();
            Check(all.All(r => r.ItemId > 0 && double.IsFinite(r.PerMinute) && r.PerMinute > 0)
                && all.Select(r => r.ItemId).Distinct().Count() == all.Length, p.ProcessId);
            Check(rate.Inputs.SequenceEqual(Production.EvaluateSafe(p, machine, new()).Inputs), p.ProcessId);
        }
        Console.WriteLine($"Inactive analysis directions without sample research: {inactive}");
        Check(Production.Version == version, "求值修改了版本");
    }

    private static double Rate(IEnumerable<ItemRate> rates, int id) => rates.Single(r => r.ItemId == id).PerMinute;

    private static void VerifyRates(Dictionary<string, IProductionProcess> processes) {
        var basic = processes["mineral-basic:1001"];
        var normal = basic.Evaluate(8123, new());
        Check(normal.Inputs.Count == 0, "复制回流未抵消");
        Near(Rate(normal.Outputs, 1001), 144, "复制净产出");
        Near(normal.WorkEnergyWatts, 12001 * 60, "未喷涂功率");
        var fast = new ProductionEvalContext(4, ProliferatorMode.ExtraProducts, 9000, 1.5,
            Parameters: new Dictionary<string, int> { ["stack"] = 4 });
        var mineral = basic.Evaluate(8123, fast);
        Near(mineral.MaxThroughputPerMinute.Value, 7200, "四层带速上限");
        Near(Rate(mineral.Outputs, 1001), 7200 * 0.08 * (3 * 1.5 - 1), "复制喷涂及矿物利用");
        var pc = new PowerConsumerComponent { workEnergyPerTick = 12001 };
        pc.SetRequiredEnergy(true, 13750);
        Near(mineral.WorkEnergyWatts, pc.requiredEnergy * 60, "满带整刻功率");
        Near(mineral.IdleEnergyWatts, 18000, "待机功率");
        uint seed = 123;
        int inc = 400;
        var buffer = new ProductOutputBuffer();
        var batch = RecipeManager.GetRecipe(basic.ProcessId).GetOutputsBatchFast(ref seed, 1, 0, 100, 400, ref inc, buffer);
        var slow = basic.Evaluate(8123, new(4, BeltItemsPerMinute: 100));
        Near(Rate(slow.Outputs, 1001), buffer[0].count - batch.ConsumedRegisterCount, "基础塔运行批次");
        Check(batch.PassThroughCount == 92, "未变回流");

        var extreme = new ProductionEvalContext(100, BeltItemsPerMinute: double.PositiveInfinity,
            Parameters: new Dictionary<string, int> { ["stack"] = 20 });
        Near(basic.Evaluate(8123, extreme).MaxThroughputPerMinute.Value, 36000, "堆叠上限");
        Check(!basic.Evaluate(8123, new(BeltItemsPerMinute: double.NaN)).IsAvailable, "非法带速");
        Check(basic.Evaluate(8123, default).Outputs.Count == 0, "零带速");
        var conversion = processes["conversion:input:2002"];
        var options = new Dictionary<string, int> { ["trait"] = 6, ["offering"] = 5, ["food"] = 6002, ["foodPoints"] = 4 };
        var context = new ProductionEvalContext(4, ProliferatorMode.Accelerate, 1200, Parameters: options);
        var converted = conversion.Evaluate(8124, context);
        var state = new AdvancedFractionatorState { DigestingItemId = 6002, DigestingEnergy = 1 };
        state.Inputs[2002] = 4;
        state.InputInc[2002] = 16;
        double successes = 300 * (double)AdvancedFractionatorRuntime.GetSuccessProbability(
            RecipeManager.GetRecipe(conversion.ProcessId), 0.25f, state);
        Near(successes, 300 * 0.08 * 1.25 * 2 * Math.Pow(4, 0.15), "主料与供养倍率");
        Near(Rate(converted.Inputs, 2002), successes * (4 - 4 * 0.1 / 2.1), "同物候选回收");
        Near(Rate(converted.Outputs, 2001), successes * 16 * 1.25 / 2.1, "低档候选");
        Near(Rate(converted.Outputs, 2003), successes / 2.1, "高档候选");
        Near(Rate(converted.Inputs, 6002), (successes * 4 + 7.2) / (10.5 * 1.25), "食物及代谢");
        Check(converted.WorkEnergyWatts == 0 && converted.IdleEnergyWatts == 0, "生命塔功耗");
        options["trait"] = 0;
        Near(Rate(conversion.Evaluate(8124, context).Outputs, 2001), successes * 16 * 0.5 / 2.1, "特质覆盖");
        VerifyCatalysisBatch(processes["mineral-rare:1013"]);
        var rare = processes["mineral-rare:1013"].Evaluate(8125, new(MiningSpeedMultiplier: 2,
            Parameters: new Dictionary<string, int> { ["trait"] = 4 }));
        Near(Rate(rare.Inputs, 1003), 36, "硅石份额");
        Near(Rate(rare.Inputs, 1005), 36, "石矿份额");
        Near(Rate(rare.Outputs, 1013), 12 * (6 * 2 * 2 - 0.05), "催化净产出");
        Near(Rate(rare.Inputs, 6001), (72 + 7.2) / 5.25, "催化剂不扣营养");
        var breed = processes["interaction-breed:8121"].Evaluate(8121, new(Parameters: new Dictionary<string, int> { ["trait"] = 10 }));
        Near(Rate(breed.Outputs, 8115), 144 * (3 - 0.05), "繁育等级封顶");
        var sail = processes["monument-sail:6001"].Evaluate(8124, new());
        Near(Rate(sail.Inputs, 6001), 144d / (OrbitalRing.Enable ? 10 : 8) + (144 + 7.2) / 5.25, "同种反应物与食物合并");
        var convergence = processes["interaction-convergence:memory"].Evaluate(8121, new());
        Near(Rate(convergence.Outputs, 8142), 288, "三塔归源");
        Near(Rate(processes["analysis:8141"].Evaluate(8122, new()).Inputs, 8141), 144, "残片广播");
        Near(Rate(processes["analysis:8145"].Evaluate(8122, new()).Inputs, 8145), 1800, "丰碑结晶");
        var sample = processes["analysis:1013"].Evaluate(8122, new(4));
        Near(Rate(sample.Inputs, 1013), 108, "解析仅损毁计耗");
        Check(sample.Outputs.Count == 0, "解析成功返还");
        var matrix = processes["analysis:6001"].Evaluate(8122, new());
        Near(Rate(matrix.Inputs, 6001), 144, "矩阵处理");
        Near(Rate(matrix.Outputs, 8142), 0.84, "扩容后凝结");
        var preparation = processes["analysis:1301"].Evaluate(8122, new());
        Near(Rate(preparation.Inputs, 1301), 72, "制样与损毁");
        Near(preparation.Outputs.Sum(r => r.PerMinute), 18, "等概率制样");
    }

    // 500 轮恰好成功 20 轮、扣 1 件催化剂，把概率期望与真实批次的整件结果直接对照。
    private static void VerifyCatalysisBatch(IProductionProcess process) {
        var state = new AdvancedFractionatorState { DigestingItemId = 6001, DigestingEnergy = 1000 };
        state.Inputs[1003] = state.Inputs[1005] = 1500;
        state.Inputs[1013] = 5;
        int[] products = new int[12000], consumed = new int[12000];
        var settle = typeof(AdvancedFractionatorRuntime).GetMethod("SettleRounds", Static);
        int successes = (int)settle.Invoke(null, [123u, state, RecipeManager.GetRecipe(process.ProcessId), 500,
            8125, 0f, products, consumed]);
        var rate = process.Evaluate(8125, new(BeltItemsPerMinute: 3000, Parameters: new Dictionary<string, int> { ["stack"] = 2 }));
        Check(successes == 20 && state.FlowOutputs[1003] == 1440 && state.FlowOutputs[1005] == 1440, "催化运行回流");
        Near(Rate(rate.Inputs, 1003), consumed[1003], "运行硅石消耗");
        Near(Rate(rate.Inputs, 1005), consumed[1005], "运行石矿消耗");
        Near(Rate(rate.Outputs, 1013), products[1013] - consumed[1013], "运行催化净产量");
        Near(Rate(rate.Inputs, 6001), (1000 - state.DigestingEnergy + 7.2) / 5.25, "运行营养消耗");
    }

    private static void VerifyHistory(Dictionary<string, IProductionProcess> processes) {
        var history = Empty<GameHistoryData>();
        history.recipeUnlocked = [];
        history.techStates = [];
        var live = new ProductionEvalContext(History: history);
        var basic = processes["mineral-basic:1001"];
        var rare = processes["mineral-rare:1013"];
        Changed(ResearchManager.IntoOtherSave, "切档");
        Check(!basic.Evaluate(8123, live).IsAvailable && !rare.Evaluate(8125, live).IsAvailable, "未解锁");
        history.recipeUnlocked.Add(1121);
        Check(!basic.Evaluate(8123, live).IsAvailable, "只解锁建筑");
        void Unlock(string id) => typeof(ResearchManager).GetMethod("UnlockWithoutReward", Static).Invoke(null, [id]);
        Changed(() => Unlock(basic.ProcessId), "基础研究");
        Changed(() => Unlock(rare.ProcessId), "高级研究");
        Check(basic.Evaluate(8123, live).IsAvailable && rare.Evaluate(8125, live).IsAvailable, "解锁后仍不可用");
        Changed(() => RelicBonuses.ApplyCollected([RelicBonuses.BirthHome]), "遗物");
        Near(Rate(basic.Evaluate(8123, live).Outputs, 1001), 162, "遗物加成");
        Near(Rate(basic.Evaluate(8123, new()).Outputs, 1001), 144, "离线隔离");
        RelicBonuses.Reset();
        using var data = new MemoryStream();
        ResearchManager.Export(new BinaryWriter(data));
        data.Position = 0;
        ResearchManager.IntoOtherSave();
        Check(!rare.Evaluate(8125, live).IsAvailable, "切档保留研究");
        Changed(() => ResearchManager.Import(new BinaryReader(data)), "导入");
        Check(rare.Evaluate(8125, live).IsAvailable, "未恢复研究");
        GameMain.data = Empty<GameData>();
        GameMain.data.history = history;
        history.techStates[7003] = new TechState { unlocked = true };
        history.techStates[7032] = new TechState { unlocked = true };
        history.miningSpeedScale = 1.5f;
        Changed(GrowthTechnologyManager.SyncRuntimeEffects, "科技同步");
        Check(rare.Parameters.Single(s => s.Key == "trait").Resolve(live) == 3, "当前特质等级");
        Check(rare.Parameters.Single(s => s.Key == "stack").Resolve(live) == 8, "当前堆叠");
        Near(Rate(rare.Evaluate(8125, live).Outputs, 1013), 12 * (6 * 1.5 * 1.75 - 0.05), "当前科技产量");
        long stable = Production.Version;
        GrowthTechnologyManager.SyncRuntimeEffects();
        Check(Production.Version == stable, "重复科技同步导致缓存失效");
        Changed(() => StackingManager.ConfiguredMaxStack = 6, "堆叠配置");
        Near(rare.Evaluate(8125, live with { BeltItemsPerMinute = 50000 }).MaxThroughputPerMinute.Value, 10800, "当前配置");
        var offerings = (long[])typeof(ResearchManager).GetField("RecentMinuteOfferings", Static).GetValue(null);
        offerings[0] = 75;
        Changed(() => typeof(ResearchManager).GetMethod("UpdateMemoryOfferingUnsafe", Static).Invoke(null, null), "献祭更新");
        Check(rare.Parameters.Single(s => s.Key == "offering").Resolve(live) == 5, "当前献祭");
        Near(Rate(rare.Evaluate(8125, live).Inputs, 1003), 45, "献祭主料");
        Near(Rate(rare.Evaluate(8125, new()).Inputs, 1003), 36, "离线不继承献祭");
        history.recipeUnlocked.Add(1122);
        LDB.items.Select(6001).UnlockKey = -1;
        Near(Rate(processes["analysis:8142"].Evaluate(8122, live).Inputs, 8142), 36, "阶段恢复");
        Changed(() => Unlock("stage:1"), "阶段恢复完成");
        Check(!processes["analysis:8142"].Evaluate(8122, live).IsAvailable, "待机时消耗源点");
        Changed(ResearchManager.UnlockSacrifice, "献祭解锁");
        Near(Rate(processes["analysis:8142"].Evaluate(8122, live).Inputs, 8142), 144, "持续献祭");
        using var before = new MemoryStream();
        using var after = new MemoryStream();
        ResearchManager.Export(new BinaryWriter(before));
        long version = Production.Version;
        foreach (var p in processes.Values) { p.Evaluate(p.MachineItemIds.Single(), live); }
        ResearchManager.Export(new BinaryWriter(after));
        Check(version == Production.Version && before.ToArray().SequenceEqual(after.ToArray()), "求值改写研究状态");
        var receiver = processes["monument-receiver"];
        Check(!receiver.Evaluate(2208, new()).IsAvailable && !receiver.Evaluate(2208, live).IsAvailable, "无供帆预算");
        var receivers = TypeOf("Civilization.Monument.MonumentReceivers");
        var active = (HashSet<(int, int)>)receivers.GetField("valid", Static).GetValue(null);
        active.Add((101, 1));
        receivers.GetField("share", Static).SetValue(null, 0.125d);
        Near(Rate(receiver.Evaluate(2208, live).Outputs, 8145), 450, "接收站份额");
        Changed(() => receivers.GetMethod("IntoOtherSave", Static).Invoke(null, null), "接收站切档");
        GameMain.data = null;
        StackingManager.IntoOtherSave();
        GrowthTechnologyManager.ResetRuntimeCache();
        ResearchManager.IntoOtherSave();
    }

    private static void VerifyTechPages() {
        int[] references = [1, 1604, 1605, 4101, 2601, 2602, 2603, 2604, 2605, 2606];
        LDB._techs = Table<TechProtoSet, TechProto>(references.Select(id => new TechProto {
            ID = id, Items = [6001], ItemPoints = [1], PropertyOverrideItems = [6001], PropertyItemCounts = [1],
        }).ToArray());
        var registry = new ProtoRegistryFacade();
        var context = Activator.CreateInstance(typeof(ProtoPhaseContext), BindingFlags.NonPublic | BindingFlags.Instance,
            null, [Owner, CoreDataPhase.Data, registry], null);
        var content = typeof(FeatureBootstrap).GetProperty("Content", Static);
        content.SetValue(null, context);
        try { GrowthTechnologyManager.AddTechs(); } finally { content.SetValue(null, null); }
        var techs = registry.GetByPhase(CoreDataPhase.Data).Select(entry => (TechProto)entry.Proto).ToArray();
        Check(techs.Select(t => t.ID).Distinct().Count() == 39, "FE 科技目录");
        var page = typeof(TechPage).Assembly.GetType("DSPCore.TechPageRuntime", true).GetMethod("PageForProto", Static);
        foreach (var tech in techs) {
            var expected = tech.ID is 1621 or 1622 ? TechPage.Technology : TechPage.Upgrade;
            Check((int)page.Invoke(null, [tech]) == (int)expected, $"科技页 {tech.ID}");
        }
    }

    private static void VerifyCompatibility() {
        VerifyTechPages();
        FE.Utils.Utils.LoadTranslationsFromJson();
        Check(LocalizationTable.RegisterLanguage("ru-RU", new Dictionary<string, string> { ["fixture"] = "Тест" }, Owner) == 1,
            "俄语批量注册");
        Check(DspCore.Resources.TryTranslate("fixture", out string ru, "ruRU") && ru == "Тест", "俄语别名");
        Check(DspCore.Resources.TryTranslate("FE.Production.Food", out string food, "en-US") && food == "Food matrix", "参数翻译");
        foreach (string lang in LocalizationTable.OfficialLanguages) {
            Check(DspCore.Resources.TryTranslate("FE.ModTitle", out string title, lang) && !string.IsNullOrWhiteSpace(title), "8 语标题 " + lang);
            Check(DspCore.Resources.TryTranslate("FE.Production.Food", out string localizedFood, lang) && !string.IsNullOrWhiteSpace(localizedFood), "8 语参数翻译 " + lang);
        }
        var sync = Mod.GetType("FE.Compatibility.Nebula.DspCoreSync", true);
        sync.GetMethod("Register", Static).Invoke(null, null);
        foreach (string id in new[] { "civilization-state", "advanced-tower-state" }) {
            Check(DspCore.Multiplayer.TryGetPacket(Owner + "/" + id, out var packet) && packet.OwnerModGuid == Owner,
                "联机快照 " + id);
        }
        VerifySoftMultiplayer();
        VerifyNebulaAdapter();
    }

    private static void VerifyNebulaAdapter() {
        string folder = Path.Combine(AppContext.BaseDirectory, "Adapter");
        string path = Path.Combine(folder, "DSPCore.NebulaAdapter.dll");
        if (!File.Exists(path)) {
            Console.WriteLine("未安装联机组件，跳过真实 Nebula 适配器检查。");
            return;
        }
        var adapter = Assembly.LoadFrom(path).GetType("DSPCore.NebulaAdapter.NebulaMultiplayerTransport", true);
        var transport = (IMultiplayerSessionTransport)Activator.CreateInstance(adapter, new BepInEx.Logging.ManualLogSource("FE.Tests"));
        Check(transport is IMultiplayerPlayerInventoryProvider && transport is IMultiplayerPlayerStateProvider,
            "真实适配器提供玩家位置和背包快照");
        Multiplayer.RegisterTransport(transport);
        Check(Multiplayer.HasTransport && !Multiplayer.Session.IsActive, "Nebula 离线会话");
        Multiplayer.UnregisterTransport(transport);
        Check(!Multiplayer.HasTransport, "Nebula 注销");
    }
}
