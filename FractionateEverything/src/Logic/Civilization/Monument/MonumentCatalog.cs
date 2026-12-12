using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using BepInEx.Configuration;
using BepInEx.Bootstrap;
using CommonAPI.Systems;
using FE.Compatibility.Mods;
using FE.Logic.Fractionation.Recipes;
using FE.Logic.Items;
using HarmonyLib;
using UnityEngine;
using xiaoye97;
using static FE.FractionateEverything;
using static FE.Utils.Utils;

namespace FE.Logic.Civilization.Monument;

/// <summary>按矩阵来源注册独立弹药；身份表保存到FE配置，增删矩阵不会重排已有弹药。</summary>
internal static class MonumentCatalog {
    private static ConfigEntry<string> identityConfig;
    private static readonly Dictionary<int, int> SailSources = [];
    private static readonly List<WorldviewRecipe> Recipes = [];
    private static readonly Dictionary<int, int> RecipeSources = [];
    internal static IReadOnlyList<int> MatrixIds => SailSources.Values.OrderBy(id => id).ToArray();
    internal static void Bind(ConfigFile config) => identityConfig = config.Bind("Monument", "SailIdentities", "",
        "Stable source-matrix:item identities. Keep this mapping with saves; multiplayer peers must use the same mapping.");

    /// <summary>固定物品随预注册添加，来源帆等最终外部矩阵进入LDB后再添加。</summary>
    internal static void PreAdd() {
        ItemProto rocket = ProtoRegistry.RegisterItem(IFE丰碑火箭, "FE.Monument.Rocket", "FE.Monument.RocketDescription",
            "Assets/fe/monument-rocket", tab分馏 * 1000 + 112, 100, EItemType.Product,
            ProtoRegistry.GetDefaultIconDesc(new Color(0.8f, 0.65f, 1f), Color.gray));
        rocket.UnlockKey = -1;
        ItemProto material = ProtoRegistry.RegisterItem(IFE丰碑结晶, "FE.Monument.Crystal", "FE.Monument.CrystalDescription",
            "Assets/fe/monument-crystal", tab分馏 * 1000 + 113, 100, EItemType.Material,
            ProtoRegistry.GetDefaultIconDesc(new Color(1f, 0.8f, 0.3f), Color.black));
        material.UnlockKey = -1;
        material.DescFields = [];
        ItemAvailability.RegisterExternalSource(IFE丰碑结晶);
    }

    /// <summary>PostAdd阶段已包含其他模组预注册的矩阵；通过LDBTool正式后注册入口加入原型。</summary>
    private static void PostAdd(ItemProto[] allItems, HashSet<int> recipeIds) {
        Dictionary<int, int> saved = [];
        foreach (string part in identityConfig.Value.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)) {
            string[] pair = part.Split(':');
            if (pair.Length != 2 || !int.TryParse(pair[0], out int source) || !int.TryParse(pair[1], out int item)
                || source <= 0 || source >= 12000 || item < 10000 || item >= 11800 || saved.ContainsKey(source) || saved.ContainsValue(item)) {
                throw new InvalidOperationException("丰碑帆稳定身份配置无效。");
            }
            saved.Add(source, item);
        }
        Dictionary<int, int> known = new() {
            [5201] = 10000, [6001] = 10001, [6002] = 10002, [6003] = 10003,
            [6004] = 10004, [6005] = 10005, [6006] = 10006,
        };
        if (OrbitalRing.Enable) { known[6278] = 10008; known[6279] = 10009; }
        if (Chainloader.PluginInfos.ContainsKey("com.wangyu.projecteden")) {
            var find = AccessTools.Method(AccessTools.TypeByName("ProjectEden.OreRegistry"), "FindItemIdByRef");
            int bio = find?.Invoke(null, ["bio-matrix"]) is int value ? value : 0;
            if (bio <= 0) { throw new InvalidOperationException("无法读取伊甸生物矩阵的实际身份。"); }
            known[bio] = 10007;
        }
        // 已知身份由目录决定；仅未知来源继续沿用独立区间内的保存映射。
        foreach (int source in saved.Keys.ToArray()) {
            if (known.ContainsKey(source) || saved[source] < 10020 || GenesisBook.Enable && source is 6278 or 6279 or 6280) {
                saved.Remove(source);
            }
        }
        HashSet<int> used = new(saved.Values);
        used.UnionWith(known.Values);
        used.UnionWith(recipeIds);
        foreach (ItemProto existing in allItems) { if (existing != null) { used.Add(existing.ID); } }
        ItemProto[] matrices = allItems.Where(item => item != null && (item.Type == EItemType.Matrix || item.ID == 5201)
                && !(GenesisBook.Enable && item.ID is 6278 or 6279 or 6280))
            .GroupBy(item => item.ID).Select(group => group.First()).OrderBy(item => item.ID).ToArray();
        int column = 0;
        foreach (ItemProto source in matrices) {
            if (known.TryGetValue(source.ID, out int id)) {
                saved[source.ID] = id;
            } else if (!saved.TryGetValue(source.ID, out id)) {
                id = Enumerable.Range(10020, 1780).FirstOrDefault(candidate => !used.Contains(candidate));
                if (id == 0) { throw new InvalidOperationException("丰碑帆物品身份空间已用尽。"); }
                saved.Add(source.ID, id); used.Add(id);
            }
            int recipeId = id switch { 10000 => 1177, >= 10001 and <= 10006 => 1170 + id - 10000,
                >= 10007 and <= 10009 => 1171 + id - 10000, _ => id };
            if (recipeIds.Contains(recipeId) || allItems.Any(existing => existing != null && existing.ID == id)) {
                throw new InvalidOperationException($"丰碑帆物品或配方身份冲突：{id}/{recipeId}。");
            }
            var item = new ItemProto {
                ID = id, Name = $"FE.Monument.Sail.{source.ID}", Description = "FE.Monument.SailDescription",
                Type = EItemType.Product, StackSize = 100, UnlockKey = -1, IconPath = "Assets/fe/monument-sail",
                GridIndex = 0, DescFields = [],
            };
            LDBTool.PostAddProto(item);
            if (item.ID != id) { throw new InvalidOperationException($"丰碑帆LDBTool重映射与FE身份表不一致：{id}→{item.ID}。"); }
            SailSources.Add(id, source.ID);
            var recipe = new WorldviewRecipe($"monument-sail:{source.ID}", 400000 + source.ID, item.Name,
                ERecipe.AdvancedConversion, WorldviewRecipeKind.Monument, 0.08f,
                [new(source.ID, 1), new(I太阳帆, matrices.Length)], [new(id, matrices.Length)]) { ResearchStage = 6, AnalysisItemId = source.ID };
            Recipes.Add(recipe);
            RecipeSources.Add(recipeId, source.ID);
            AdvancedRecipeCatalog.RegisterPostProto(recipe, recipeId,
                tab分馏 * 1000 + (8 + column / 14) * 100 + column % 14 + 1);
            column++;
        }
        identityConfig.Value = string.Join(";", saved.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}:{pair.Value}"));
        identityConfig.ConfigFile.Save();
        cachedIdentityHash = null;
        var rocketRecipe = new WorldviewRecipe("monument-rocket", 399999, "FE.Monument.Rocket",
            ERecipe.AdvancedConversion, WorldviewRecipeKind.Monument, 0.08f,
            [new(IFE实体元数据, 1), new(I小型运载火箭, 1)], [new(IFE丰碑火箭, 1)]) { ResearchStage = 6, AnalysisItemId = IFE实体元数据 };
        Recipes.Add(rocketRecipe);
        if (recipeIds.Contains(1170)) { throw new InvalidOperationException("丰碑火箭配方身份冲突：1170。"); }
        AdvancedRecipeCatalog.RegisterPostProto(rocketRecipe, 1170, tab分馏 * 1000 + 714);
    }

    private static bool registered;

    [HarmonyPrefix]
    [HarmonyPatch(typeof(LDBTool), "AddProtos")]
    private static void LDBTool_AddProtos_Prefix(List<List<Proto>> datas) {
        if (registered || !ReferenceEquals(datas, AccessTools.Field(typeof(LDBTool), "PostToAdd").GetValue(null))) { return; }
        registered = true;
        ItemProto[] all = LDB.items.dataArray.Concat(datas.SelectMany(list => list).OfType<ItemProto>()).ToArray();
        var recipes = new HashSet<int>(LDB.recipes.dataArray.Select(recipe => recipe.ID));
        recipes.UnionWith(datas.SelectMany(list => list).OfType<RecipeProto>().Select(recipe => recipe.ID));
        PostAdd(all, recipes);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(LDBTool), "AddProtos")]
    private static void LDBTool_AddProtos_Postfix(List<List<Proto>> datas) {
        if (!registered || !ReferenceEquals(datas, AccessTools.Field(typeof(LDBTool), "PostToAdd").GetValue(null))) { return; }
        foreach (var pair in SailSources) {
            ItemProto item = LDB.items.Select(pair.Key);
            item.Preload(item.index);
            item._iconSprite = MonumentIcons.GetSailIcon(LDB.items.Select(pair.Value));
        }
        foreach (WorldviewRecipe recipe in Recipes) {
            RecipeProto proto = LDB.recipes.Select(AdvancedRecipeCatalog.GetProtoId(recipe.PersistentId));
            proto.Preload(Array.IndexOf(LDB.recipes.dataArray, proto));
        }
        RefreshNames();
    }

    private static string cachedIdentityHash;

    /// <summary>握手与存档共用稳定身份签名，不允许同一物品编号被双方解释成不同矩阵。</summary>
    internal static string IdentityHash {
        get {
            if (cachedIdentityHash != null) { return cachedIdentityHash; }
            using var hash = SHA256.Create();
            string mapping = string.Join(";", SailSources.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}:{pair.Value}"));
            return cachedIdentityHash = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(mapping))).Replace("-", "");
        }
    }

    internal static void ExportIdentities(BinaryWriter writer) {
        writer.Write(SailSources.Count);
        foreach (var pair in SailSources.OrderBy(pair => pair.Key)) { writer.Write(pair.Key); writer.Write(pair.Value); }
    }

    internal static void ValidateIdentities(BinaryReader reader) {
        int count = reader.ReadInt32();
        if (count < 0 || count > 1800) { throw new InvalidDataException("丰碑弹药身份数量无效。"); }
        HashSet<int> seen = [];
        for (int i = 0; i < count; i++) {
            int item = reader.ReadInt32(), matrix = reader.ReadInt32();
            if (!seen.Add(item) || !SailSources.TryGetValue(item, out int expected) || expected != matrix) {
                throw new InvalidDataException($"丰碑弹药身份与存档不一致：{item}/{matrix}。请恢复存档对应的SailIdentities配置。");
            }
        }
    }

    internal static bool TryGetSource(int itemId, out int matrixId) {
        if ((uint)(itemId - 10000) >= 1800U) { matrixId = 0; return false; }
        return SailSources.TryGetValue(itemId, out matrixId);
    }
    internal static int GetRecipeProtoId(int persistentId) => persistentId == 399999 ? 1170
        : RecipeSources.FirstOrDefault(pair => pair.Value == persistentId - 400000).Key;
    internal static bool IsSail(int itemId) => (uint)(itemId - 10000) < 1800U && SailSources.ContainsKey(itemId);
    internal static bool IsMonumentItem(int itemId) => itemId is IFE丰碑火箭 or IFE丰碑结晶 || IsSail(itemId);
    internal static void AddRecipes() { foreach (WorldviewRecipe recipe in Recipes) { RecipeManager.AddRecipe(recipe); } }

    /// <summary>唯一价值表按制造投入分摊，不另建容量价格；结晶按一份火箭投入估值。</summary>
    internal static void ApplyValues() {
        float[] values = ItemManager.itemValue;
        foreach (var pair in SailSources) { values[pair.Key] = values[pair.Value] / SailSources.Count + values[I太阳帆]; }
        values[IFE丰碑火箭] = values[IFE实体元数据] + values[I小型运载火箭];
        values[IFE丰碑结晶] = values[IFE丰碑火箭];
        RefreshNames();
    }

    /// <summary>动态名称由来源物品及通用五语模板生成，不把语言文本用作持久身份。</summary>
    internal static void RefreshNames() {
        foreach (var pair in SailSources) {
            string name = string.Format("FE.Monument.SailName".Translate(), LDB.items.Select(pair.Value)?.name ?? pair.Value.ToString());
            ItemProto item = LDB.items.Select(pair.Key);
            if (item != null) { item.name = name; }
            RecipeProto recipe = LDB.recipes.Select(GetRecipeProtoId(400000 + pair.Value));
            if (recipe != null) { recipe.name = name; }
            WorldviewRecipe runtime = Recipes.Find(value => value.PersistentId == 400000 + pair.Value);
            if (runtime != null) { runtime.DisplayName = name; }
        }
        WorldviewRecipe rocket = Recipes.Find(value => value.PersistentId == 399999);
        if (rocket != null) { rocket.DisplayName = "FE.Monument.Rocket".Translate(); }
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(RecipeProto), nameof(RecipeProto.RefreshTranslation))]
    private static void RecipeProto_RefreshTranslation_Postfix(RecipeProto __instance) {
        if (RecipeSources.TryGetValue(__instance.ID, out int matrix)) {
            __instance.name = string.Format("FE.Monument.SailName".Translate(), LDB.items.Select(matrix)?.Name.Translate() ?? matrix.ToString());
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(ItemProto), nameof(ItemProto.RefreshTranslation))]
    private static void ItemProto_RefreshTranslation_Postfix(ItemProto __instance) {
        if (TryGetSource(__instance.ID, out int matrix)) {
            __instance.name = string.Format("FE.Monument.SailName".Translate(), LDB.items.Select(matrix)?.Name.Translate() ?? matrix.ToString());
            WorldviewRecipe runtime = Recipes.Find(value => value.PersistentId == 400000 + matrix);
            if (runtime != null) { runtime.DisplayName = __instance.name; }
        }
    }
}
