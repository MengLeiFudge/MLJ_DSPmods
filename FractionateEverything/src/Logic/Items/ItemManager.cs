using System;
using System.Collections.Generic;
using System.Linq;
using CommonAPI.Systems;
using FE.Compatibility.Mods;
using FE.Logic.Civilization.Monument;
using FE.Logic.Fractionation.Recipes;
using UnityEngine;
using static FE.FractionateEverything;
using static FE.Utils.Utils;

namespace FE.Logic.Items;

/// <summary>
/// FE 物品原型、翻译和物品价值注册入口。
/// </summary>
public static class ItemManager {
    #region 添加新物品

    /// <summary>
    /// 添加部分物品
    /// </summary>
    public static void AddCoreItemsAndPrototypes() {
        // EItemType
        // Unknown,
        // Resource,   原矿（铁矿、铜矿等）
        // Material,   原矿熔炼的材料（铁板、铜板、增产剂、钛合金等）
        // Component,  材料加工的产物（磁线圈、电路板等）
        // Product,    消耗品（弹药、燃料棒、无人机等）
        // Logistics,  运输相关（传送带、分拣器、储物仓、电线杆等）
        // Production, 实体机器（发电机、制作台等）
        // Decoration, 地基
        // Turret,     进攻建筑
        // Defense,    防御建筑
        // DarkFog,    黑雾掉落
        // Matrix,     矩阵

        // item.UnlockKey 未设置的话，为正数，表示物品解锁需要看配方是否解锁
        // item.UnlockKey = -1 表示物品直接解锁
        // item.UnlockKey = -2 表示黑雾物品
        // recipe.IconPath = "" 表示配方不需要独有图标，直接使用产物[0]的图标
        // recipe.Handcraft = false 表示配方禁止手动制造
        // recipe.NonProductive = true 表示增产剂仅能加速，不能增产
        // RecipeUnlocked Patch 用于调整配方解锁状态（Item直接用UnlockKey=-1，就不需要patch item的）

        RegisterFrag();
        RegisterInternalItem(IFE实体元数据, "FE.Metadata.Item", "FE.Metadata.ItemDescription", 111, 100,
            new Color(0.9f, 0.7f, 1f), new Color(0.16f, 0.05f, 0.24f), "metadata");
        RegisterInternalItem(IFE记忆源点, "记忆源点", "I记忆源点", 109, 100,
            new Color(0.55f, 0.82f, 1f), new Color(0.08f, 0.18f, 0.34f), "memory-core");
        RegisterTowerProto(IFE通用原胚, "通用原胚", "I通用原胚", 110,
            "Assets/fe/frac-proto-directional", Color.red, "common-proto");
    }

    /// <summary>
    /// 注册分馏塔原胚物品原型。
    /// </summary>
    /// <param name="itemId">物品原型 ID。</param>
    /// <param name="name">本地化名称键。</param>
    /// <param name="description">本地化描述键。</param>
    /// <param name="gridOffset">分馏页内网格偏移。</param>
    /// <param name="iconPath">图标资源路径。</param>
    /// <param name="color">默认图标主色。</param>
    /// <param name="iconTag">图标资源标签。</param>
    /// <returns>已注册的原胚物品原型。</returns>
    private static ItemProto RegisterTowerProto(int itemId, string name, string description, int gridOffset,
        string iconPath, Color color, string iconTag) {
        ItemProto item = ProtoRegistry.RegisterItem(itemId, name, description, iconPath,
            tab分馏 * 1000 + gridOffset, 30, EItemType.Material,
            ProtoRegistry.GetDefaultIconDesc(color, Color.gray));
        item.UnlockKey = -1;
        item.IconTag = iconTag;
        item.DescFields = [];
        return item;
    }

    private static void RegisterFrag() {
        ItemProto item = ProtoRegistry.RegisterItem(IFE残片, "残片", "I残片",
            "Assets/fe/fragment", tab分馏 * 1000 + 108, 100, EItemType.DarkFog,
            ProtoRegistry.GetDefaultIconDesc(Color.gray, Color.black));
        item.UnlockKey = -2;
        item.IconTag = "cpfragment";
        item.DescFields = [];
    }

    /// <summary>
    /// 注册 Memory 内部资源；类型为 Material，UnlockKey=-1。
    /// </summary>
    private static void RegisterInternalItem(int itemId, string name, string description, int gridOffset,
        int stackSize, Color iconColor, Color iconBackgroundColor, string iconTag) {
        ItemProto item = ProtoRegistry.RegisterItem(itemId, name, description,
            $"Assets/fe/{iconTag}", tab分馏 * 1000 + gridOffset, stackSize, EItemType.Material,
            ProtoRegistry.GetDefaultIconDesc(iconColor, iconBackgroundColor));
        item.UnlockKey = -1;
        item.IconTag = iconTag;
        item.DescFields = [];
    }

    #endregion

    #region 计算物品价值与基础塔正面上传候选

    public const float maxValue = float.MaxValue;
    /// <summary>
    /// 物品总价值（原材料价值 + 制作价值）
    /// </summary>
    public static readonly float[] itemValue = new float[12000];
    /// <summary>
    /// 基础塔正面上传可接收的物品，按物品 ID 索引；热路径每帧查询，用数组代替线性查找。
    /// </summary>
    private static readonly bool[] uploadableItems = new bool[12000];

    /// <summary>判断物品能否上传：接受全部已注册实体物品。</summary>
    /// <param name="itemId">带上货物的物品 ID。</param>
    /// <returns>可上传时为 true；越界 ID 为 false。</returns>
    public static bool IsUploadableItem(int itemId) => itemId > 0 && itemId < 12000 && uploadableItems[itemId];

    /// <summary>
    /// 在全部模组原型加载后计算统一价值；外部未解项最后取1，FE物品使用明确来源定价。
    /// </summary>
    public static void CalculateItemValues() {
        Array.Clear(itemValue, 0, itemValue.Length);
        MineralValues.Apply(itemValue);
        // 非矿脉采集物保持统一基础估值。
        itemValue[I木材] = 1.0f;
        itemValue[I植物燃料] = 1.0f;
        itemValue[I沙土] = 1.0f;
        //设置黑雾掉落价值
        itemValue[I能量碎片] = 2f;
        itemValue[I黑雾矩阵] = 2.5f;
        itemValue[I物质重组器] = 4.5f;
        itemValue[I硅基神经元] = 6.0f;
        itemValue[I负熵奇点] = 7.5f;
        itemValue[I核心素] = 30f;
        //设置临界光子价值
        itemValue[I临界光子] = 400.0f;
        //设置分馏塔、分馏塔原胚价值
        float modFractionatorValue = 400.0f;
        float commonProtoValue = 2000.0f;
        itemValue[IFE基础矿物塔] = modFractionatorValue;
        itemValue[IFE基础解析塔] = modFractionatorValue;
        itemValue[IFE高级矿物塔] = modFractionatorValue;
        itemValue[IFE高级交互塔] = modFractionatorValue;
        itemValue[IFE高级转化塔] = modFractionatorValue;
        itemValue[IFE通用原胚] = commonProtoValue;
        SetCivilizationResourceValues();
        itemValue[IFE实体元数据] = 2f;
        //不存在的物品价值都设为特定值，这样也会将上面某些物品重置为maxValue（某些Mod未开启的情况下会有）
        for (int i = 0; i < itemValue.Length; i++) {
            if (itemValue[i] == 0 || !LDB.items.Exist(i)) {
                itemValue[i] = maxValue;
            }
        }
        // 隐藏配方同样可以提供真实生产来源；FE高级展示原型不参与普通成本推导。
        var iEnumerable = LDB.recipes.dataArray.Where(r =>
            !AdvancedRecipeCatalog.IsAdvancedProto(r.ID)
            && !r.Items.Contains(IMS多功能集成组件)
            && !r.Results.Contains(IMS多功能集成组件)
            && !r.Items.Contains(IFE通用原胚)
            && !r.Results.Contains(IFE通用原胚)
            && !r.Items.Any(IsProgressionResource) && !r.Results.Any(IsProgressionResource)
            && r.Type != ERecipeType.None
            && r.Items.Length == r.ItemCounts.Length && r.Results.Length == r.ResultCounts.Length
            && r.Items.All(id => id > 0 && id < itemValue.Length && LDB.items.Exist(id))
            && r.Results.All(id => id > 0 && id < itemValue.Length && LDB.items.Exist(id)));
        RecipeProto[] recipes = iEnumerable.ToArray();
        NetRecipe[] netRecipes = BuildNetRecipes(recipes);

        // 按依赖传播至不再变化；最多按物品数遍历，避免循环配方让启动计算无法结束。
        bool changed;
        int iteration = 0;

        do {
            changed = false;
            iteration++;

            foreach (NetRecipe net in netRecipes) {
                int[] inputIds = net.InputIds;
                int[] inputCounts = net.InputCounts;
                int[] outputIds = net.OutputIds;
                int[] outputCounts = net.OutputCounts;
                // 检查输入物品是否都有已知价值
                bool canProcess = true;
                for (int i = 0; i < inputIds.Length; i++) {
                    int itemId = inputIds[i];
                    if (!(itemValue[itemId] > 0f && itemValue[itemId] < maxValue)) {
                        canProcess = false;
                        break;
                    }
                }
                if (!canProcess) continue;

                // 计算这种产物的单位价值
                float unitValue;
                if (net.Recipe.Type == ERecipeType.Fractionate) {
                    if (inputIds.Length != 1 || outputIds.Length != 1) {
                        // 无法处理非A=>B的分馏配方
                        LogWarning($"无法处理非A=>B的分馏配方：{net.Recipe.Name}({net.Recipe.ID})，"
                                   + $"inputIDs.Count={inputIds.Length}，outputIDs.Count={outputIds.Length}");
                        continue;
                    }
                    // 分馏配方的原料数目、产物数目表示比例，需要用其他方式计算价值
                    float produceProb = net.Recipe.ResultCounts[0] / (float)net.Recipe.ItemCounts[0];
                    // 假设1%概率对应的时间价值为1个原材料的1.5倍，p概率对应1.5/(p/0.01)，即0.015/p
                    unitValue = itemValue[inputIds[0]] * (1 + 0.015f / produceProb);
                } else {
                    int outputUnits = 0;
                    for (int i = 0; i < outputCounts.Length; i++) { outputUnits += outputCounts[i]; }
                    if (outputUnits <= 0) continue;
                    unitValue = GetManufacturingValue(net.Recipe.TimeSpend, inputIds, inputCounts, outputUnits);
                }

                if (!(unitValue > 0f && unitValue < maxValue)) { continue; }
                // 更新输出物品价值（取最小值）；首次可达项不受相对容差限制。
                for (int i = 0; i < outputIds.Length; i++) {
                    int itemId = outputIds[i];
                    if (MineralValues.HasNaturalValue(itemId)) { continue; }
                    float current = itemValue[itemId];
                    // 循环配方只接受相对 1e-5 以上的实质改进，避免无限收敛。
                    if (current > 0f && current < maxValue && !(current - unitValue > 1e-5f * current)) { continue; }
                    itemValue[itemId] = unitValue;
                    if (OrbitalRing.Enable) {
                        if (itemId == IOR蓄电器) {
                            itemValue[IOR蓄电器满] = unitValue * 2;
                        } else if (itemId == IOR蓄电器mk2) {
                            itemValue[IOR蓄电器mk2满] = unitValue * 2;
                        }
                    } else if (itemId == I蓄电器) {
                        itemValue[I蓄电器满] = unitValue * 2;
                    }
                    changed = true;
                }
            }
        } while (changed && iteration < LDB.items.dataArray.Length);

        //设置多功能集成组件的价值
        iEnumerable = LDB.recipes.dataArray.Where(r => r.Items.Length == 1
                                                       && r.Items[0] == IMS多功能集成组件
                                                       && r.Results.Length > 0
                                                       && !r.Results.Contains(IMS多功能集成组件));
        float maxCalculatedValue = 0f;
        // 为每个配方分别计算多功能集成组件的价值
        foreach (var recipe in iEnumerable) {
            // 计算产物总价值
            float outputValue = 0f;
            for (int i = 0; i < recipe.Results.Length; i++) {
                outputValue += recipe.ResultCounts[i] * itemValue[recipe.Results[i]];
            }
            float inputCount = recipe.ItemCounts[0];
            float timeSpend = recipe.TimeSpend / 60.0f;
            // 根据公式反向推算多功能集成组件的价值
            // 产物价值 = 原材料价值 + 制作时间价值
            // outputValue = inputCount * x + timeSpend * (0.03f * inputCount * x + 1.5f)
            // 其中 x 是 itemValue[IMS多功能集成组件]
            //
            // 展开得到：
            // outputValue = inputCount * x + timeSpend * 0.03f * inputCount * x + timeSpend * 1.5f
            // outputValue = x * inputCount * (1 + timeSpend * 0.03f) + timeSpend * 1.5f
            //
            // 解得：
            // x = (outputValue - timeSpend * 1.5f) / (inputCount * (1 + timeSpend * 0.03f))
            if (inputCount > 0 && (inputCount * (1 + timeSpend * 0.03f)) > 0) {
                float calculatedValue = (outputValue - timeSpend * 1.5f)
                                        / (inputCount * (1 + timeSpend * 0.03f));
                maxCalculatedValue = Math.Max(maxCalculatedValue, calculatedValue);
            }
        }
        // 使用所有配方计算结果的最大值
        if (maxCalculatedValue > 0) {
            itemValue[IMS多功能集成组件] = maxCalculatedValue;
        }

        HashSet<int> ownItems = [IFE基础矿物塔, IFE基础解析塔, IFE高级矿物塔, IFE高级交互塔, IFE高级转化塔,
            IFE行星内物流交互站, IFE星际物流交互站, IFE通用原胚, IFE残片, IFE记忆源点, IFE实体元数据];
        ownItems.UnionWith(LDB.items.dataArray.Where(item => MonumentCatalog.IsMonumentItem(item.ID)).Select(item => item.ID));
        // 推导全部结束后才对外部物品兜底，避免初始值1阻止配方成本更新。
        foreach (ItemProto item in LDB.items.dataArray) {
            if (item.ID <= 0 || item.ID >= itemValue.Length || ownItems.Contains(item.ID)) { continue; }
            float value = itemValue[item.ID];
            if (!(value > 0f && value < maxValue)) { itemValue[item.ID] = 1f; }
        }
        // 外部材料兜底后，仍未解出的FE普通建筑按实际制造投入补算，不能直接取1。
        foreach (int id in ownItems) {
            if (MonumentCatalog.IsMonumentItem(id) || itemValue[id] > 0f && itemValue[id] < maxValue) { continue; }
            RecipeProto recipe = LDB.items.Select(id)?.maincraft;
            if (recipe == null || recipe.Type == ERecipeType.Fractionate
                || recipe.Items.Any(input => input <= 0 || input >= itemValue.Length
                    || !(itemValue[input] > 0f && itemValue[input] < maxValue))) { continue; }
            itemValue[id] = GetManufacturingValue(recipe.TimeSpend, recipe.Items, recipe.ItemCounts, recipe.ResultCounts.Sum());
        }
        // 丰碑弹药按最终投入估值；FE物品缺少来源属于定义错误，不能混入外部兜底。
        MonumentCatalog.ApplyValues();
        foreach (int id in ownItems) {
            if (!(itemValue[id] > 1f && itemValue[id] < maxValue)) {
                throw new InvalidOperationException($"分馏物品{id}缺少独立估值，请补充基础来源或制造成本。");
            }
        }

        // 基础塔正面上传可接收全部已注册实体物品，上传路由负责容量。
        Array.Clear(uploadableItems, 0, uploadableItems.Length);
        foreach (ItemProto item in LDB.items.dataArray) {
            if (item != null && item.ID > 0 && item.ID < 12000) {
                uploadableItems[item.ID] = true;
            }
        }
    }

    /// <summary>将普通制造的原料与时间成本按净产物件数均摊；时间成本沿用统一经验系数。</summary>
    /// <param name="timeSpend">配方加工时间。</param>
    /// <param name="inputIds">已抵消同物料回流后的原料身份。</param>
    /// <param name="inputCounts">与原料身份一一对应的数量。</param>
    /// <param name="outputUnits">净产物总件数。</param>
    /// <returns>每件平均价值；没有净产物时保留未解标记。</returns>
    private static float GetManufacturingValue(float timeSpend, int[] inputIds, int[] inputCounts, int outputUnits) {
        if (outputUnits <= 0) { return maxValue; }
        float inputValue = 0f;
        for (int i = 0; i < inputIds.Length; i++) { inputValue += inputCounts[i] * itemValue[inputIds[i]]; }
        float timeValue = timeSpend / 60f * (0.03f * inputValue + 1.5f);
        return (inputValue + timeValue) / outputUnits;
    }

    /// <summary>一次性抵消配方中的同物料回流，得到净投入与净产出；传播阶段只读这些数组。</summary>
    /// <param name="recipes">已通过估值资格筛选的配方。</param>
    /// <returns>与配方一一对应的净配方。</returns>
    private static NetRecipe[] BuildNetRecipes(RecipeProto[] recipes) {
        int maxInputs = 0;
        int maxOutputs = 0;
        foreach (RecipeProto recipe in recipes) {
            maxInputs = Math.Max(maxInputs, recipe.Items.Length);
            maxOutputs = Math.Max(maxOutputs, recipe.Results.Length);
        }
        int[] inputIds = new int[maxInputs];
        int[] inputCounts = new int[maxInputs];
        int[] outputIds = new int[maxOutputs];
        int[] outputCounts = new int[maxOutputs];
        NetRecipe[] result = new NetRecipe[recipes.Length];
        for (int r = 0; r < recipes.Length; r++) {
            RecipeProto recipe = recipes[r];
            int inputLength = recipe.Items.Length;
            int outputLength = recipe.Results.Length;
            Array.Copy(recipe.Items, inputIds, inputLength);
            Array.Copy(recipe.ItemCounts, inputCounts, inputLength);
            Array.Copy(recipe.Results, outputIds, outputLength);
            Array.Copy(recipe.ResultCounts, outputCounts, outputLength);
            // 抵消输入输出中的相同物品，余料保留在原位置
            bool haveSameItem;
            do {
                haveSameItem = false;
                for (int i = 0; i < inputLength && !haveSameItem; i++) {
                    for (int j = 0; j < outputLength; j++) {
                        if (inputIds[i] != outputIds[j]) { continue; }
                        // 比较数量大小并抵消
                        if (inputCounts[i] > outputCounts[j]) {
                            inputCounts[i] -= outputCounts[j];
                            outputLength = RemoveEntry(outputIds, outputCounts, outputLength, j);
                        } else if (inputCounts[i] < outputCounts[j]) {
                            outputCounts[j] -= inputCounts[i];
                            inputLength = RemoveEntry(inputIds, inputCounts, inputLength, i);
                        } else {
                            // 数量相等，完全抵消
                            inputLength = RemoveEntry(inputIds, inputCounts, inputLength, i);
                            outputLength = RemoveEntry(outputIds, outputCounts, outputLength, j);
                        }
                        haveSameItem = true;
                        break;
                    }
                }
            } while (haveSameItem);
            result[r] = new NetRecipe(recipe, inputIds, inputCounts, inputLength, outputIds, outputCounts, outputLength);
        }
        return result;
    }

    /// <summary>已抵消同物料回流的配方净投入与净产出。</summary>
    private sealed class NetRecipe {
        public readonly RecipeProto Recipe;
        public readonly int[] InputIds;
        public readonly int[] InputCounts;
        public readonly int[] OutputIds;
        public readonly int[] OutputCounts;

        public NetRecipe(RecipeProto recipe, int[] inputIds, int[] inputCounts, int inputLength,
            int[] outputIds, int[] outputCounts, int outputLength) {
            Recipe = recipe;
            InputIds = Trim(inputIds, inputLength);
            InputCounts = Trim(inputCounts, inputLength);
            OutputIds = Trim(outputIds, outputLength);
            OutputCounts = Trim(outputCounts, outputLength);
        }

        /// <summary>复制有效部分，避免后续配方覆盖共享缓冲。</summary>
        private static int[] Trim(int[] source, int length) {
            if (length <= 0) { return []; }
            int[] result = new int[length];
            Array.Copy(source, result, length);
            return result;
        }
    }

    /// <summary>就地删除一项并保持其余原料或产物的先后次序；返回新的有效长度。</summary>
    /// <param name="ids">待压缩的物品 ID 缓冲。</param>
    /// <param name="counts">与物品 ID 一一对应的数量缓冲。</param>
    /// <param name="length">当前有效长度。</param>
    /// <param name="index">要删除的位置。</param>
    /// <returns>删除后的有效长度。</returns>
    private static int RemoveEntry(int[] ids, int[] counts, int length, int index) {
        int moveCount = length - index - 1;
        if (moveCount > 0) {
            Array.Copy(ids, index + 1, ids, index, moveCount);
            Array.Copy(counts, index + 1, counts, index, moveCount);
        }
        return length - 1;
    }

    #endregion

    #region 将物品根据前置科技分类到不同矩阵层级

    public static readonly int[] MainProgressMatrixIds = [
        I电磁矩阵,
        I能量矩阵,
        I结构矩阵,
        I信息矩阵,
        I引力矩阵,
        I宇宙矩阵,
    ];

    public static readonly int[] itemToMatrix = new int[12000];

    /// <summary>
    /// 获取主线矩阵阶段索引。黑雾矩阵不是主线矩阵，返回 -1 供调用方显式分支处理。
    /// </summary>
    public static int GetMatrixStageIndex(int matrixId) {
        int currentId = matrixId;
        for (int depth = 0; depth < 16; depth++) {
            int stage = currentId switch {
                I电磁矩阵 => 0,
                I能量矩阵 => 1,
                I结构矩阵 => 2,
                I信息矩阵 => 3,
                I引力矩阵 => 4,
                I宇宙矩阵 => 5,
                I黑雾矩阵 => -1,
                _ => int.MinValue,
            };
            if (stage != int.MinValue) {
                return stage;
            }
            if (currentId <= 0 || currentId >= itemToMatrix.Length) {
                return 0;
            }
            int nextId = itemToMatrix[currentId];
            if (nextId <= 0 || nextId == currentId) {
                return 0;
            }
            currentId = nextId;
        }
        return 0;
    }

    public static int GetCurrentProgressMatrixId() {
        if (GameMain.history == null) {
            return I电磁矩阵;
        }

        for (int i = MainProgressMatrixIds.Length - 1; i >= 0; i--) {
            int matrixId = MainProgressMatrixIds[i];
            if (GameMain.history.ItemUnlocked(matrixId)) {
                return matrixId;
            }
        }

        return I电磁矩阵;
    }

    public static int GetCurrentProgressStageIndex() {
        return GetMatrixStageIndex(GetCurrentProgressMatrixId());
    }

    public static float GetStageDecayFactor(int sourceMatrixId) {
        int sourceStage = GetMatrixStageIndex(sourceMatrixId);
        if (sourceStage < 0) {
            return 1.0f;
        }
        int stageDelta = GetCurrentProgressStageIndex() - sourceStage;
        return stageDelta switch {
            <= 0 => 1.0f,
            1 => 0.70f,
            2 => 0.45f,
            _ => 0.25f,
        };
    }

    public static void ClassifyItemsToMatrix() {
        //       物品状态                         missingTech    preTech
        //         正常                              false        tech
        //黑雾特有材料（UnlockKey=-2），或资源        false        null
        // 找不到主制作配方的对应科技                 true         null
        // 预建“物品→含该物品的配方的最低前置矩阵”映射，避免逐物品扫描全部配方。
        int[] recipeTopMatrix = new int[itemToMatrix.Length];
        foreach (RecipeProto recipe in LDB.recipes.dataArray) {
            if (recipe == null || recipe.preTech == null || recipe.Items == null) { continue; }
            int recipeMatrix = GetTechTopMatrixID(recipe.preTech);
            if (recipeMatrix <= 0) { continue; }
            foreach (int itemId in recipe.Items) {
                if (itemId <= 0 || itemId >= recipeTopMatrix.Length) { continue; }
                if (recipeTopMatrix[itemId] == 0 || recipeMatrix < recipeTopMatrix[itemId]) {
                    recipeTopMatrix[itemId] = recipeMatrix;
                }
            }
        }
        foreach (var item in LDB.items.dataArray) {
            if (item == null || item.ID <= 0 || item.ID >= itemToMatrix.Length) {
                continue;
            }
            int topMatrixID;
            if (item.Type == EItemType.Matrix) {
                //矩阵归到自己的层级，而非上一层级
                topMatrixID = item.ID switch {
                    IGB玻色矩阵 => I能量矩阵,
                    IGB耗散矩阵 => I信息矩阵,
                    IGB奇点矩阵 => I引力矩阵,
                    _ => item.ID
                };
            } else if (item.UnlockKey == -1 || item.Type == EItemType.Resource || item.ID == I沙土) {
                //原矿归到电磁矩阵
                topMatrixID = I电磁矩阵;
            } else if (item.UnlockKey == -2) {
                //黑雾特有掉落归到黑雾矩阵
                topMatrixID = I黑雾矩阵;
            } else if (item.preTech != null) {
                //大部分物品归到前置科技所属的矩阵层级。如果找不到前置科技所属的矩阵层级，归到电磁矩阵
                int id = GetTechTopMatrixID(item.preTech);
                topMatrixID = id > 0 ? id : I电磁矩阵;
            } else if (!item.missingTech) {
                //黑雾特有材料或资源
                topMatrixID = item.UnlockKey == -2 ? I黑雾矩阵 : I电磁矩阵;
            } else {
                //主制作配方无前置科技（铁块），或没有主制作配方
                //此时用预建的配方映射确认该物品可能的层级。如果仍未找到，归到黑雾矩阵
                int recipeMatrix = recipeTopMatrix[item.ID];
                topMatrixID = recipeMatrix > 0 ? recipeMatrix : I黑雾矩阵;
            }
            itemToMatrix[item.ID] = topMatrixID;
        }
        SetCivilizationResourceMatrixStages();
    }

    /// <summary>研究资源的业务身份独立于价值，不参与普通复制；亚空间存取不受此分类限制。</summary>
    public static bool IsProgressionResource(int itemId) => itemId is IFE残片 or IFE记忆源点 or IFE实体元数据;

    /// <summary>整理与丢弃回收接受全部可上传实体物品，不排除研究资源。</summary>
    public static bool CanAutoStoreItem(int itemId) => IsUploadableItem(itemId);

    /// <summary>按源点重构的最高净产出定价；残片以原胚掉落价值比计价。</summary>
    private static void SetCivilizationResourceValues() {
        double highestNetValue = 0d;
        foreach (WorldviewRecipe recipe in RecipeManager.WorldviewRecipes) {
            if (!recipe.StableId.StartsWith("mineral-memory:", StringComparison.Ordinal)) { continue; }
            if (recipe.Products.Any(output => output.ItemId <= 0 || output.ItemId >= itemValue.Length
                || itemValue[output.ItemId] <= 0 || itemValue[output.ItemId] >= maxValue)) { continue; }
            double produced = recipe.Products.Sum(output => output.Count * (double)itemValue[output.ItemId]);
            double catalysts = recipe.Inputs.Where(input => input.ItemId != IFE记忆源点)
                .Sum(input => input.Count * (double)input.ConsumeProbability * itemValue[input.ItemId]);
            highestNetValue = Math.Max(highestNetValue, produced - catalysts);
        }
        if (highestNetValue <= 0d) { throw new InvalidOperationException("源点缺少可用于估值的重构产物。"); }
        itemValue[IFE记忆源点] = (float)(Math.Ceiling(highestNetValue / 100d) * 100d);
        itemValue[IFE残片] = itemValue[IFE通用原胚] * (0.01f / 0.1f);
    }

    /// <summary>
    /// 为 Frag 与 Memory 指定基础矩阵阶段。
    /// </summary>
    private static void SetCivilizationResourceMatrixStages() {
        itemToMatrix[IFE残片] = I电磁矩阵;
        itemToMatrix[IFE记忆源点] = I电磁矩阵;
    }

    /// <summary>按科技所需矩阵求最高层级；缺失或不存在的属性按无矩阵处理。</summary>
    /// <param name="tech">待分类的科技原型。</param>
    /// <returns>最高矩阵 ID；无矩阵或科技为空时为 0。</returns>
    public static int GetTechTopMatrixID(TechProto tech) {
        if (tech == null) { return 0; }
        if (tech.IsHiddenTech || tech.Items != null && tech.Items.Contains(I黑雾矩阵)) {
            return I黑雾矩阵;
        }
        int topMatrixID = 0;
        for (int j = 0; j < (tech.Items?.Length ?? 0); j++) {
            int matrixID = tech.Items[j];
            ItemProto matrix = LDB.items.Select(matrixID);
            if (matrix != null && matrix.Type == EItemType.Matrix) {
                matrixID = matrixID switch {
                    IGB玻色矩阵 => I能量矩阵,
                    IGB耗散矩阵 => I信息矩阵,
                    IGB奇点矩阵 => I引力矩阵,
                    _ => matrixID
                };
                topMatrixID = Math.Max(topMatrixID, matrixID);
            }
        }
        return topMatrixID;
    }

    #endregion
}
