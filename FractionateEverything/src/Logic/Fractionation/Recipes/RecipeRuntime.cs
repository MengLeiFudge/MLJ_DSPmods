using System.Collections.Generic;
using System.Threading;

namespace FE.Logic.Fractionation.Recipes;

/// <summary>
/// 把研究中已解锁的内容整理成配方可用表，供基础塔逐帧快速查询。
/// </summary>
public static class RecipeAvailabilityStore {
    private sealed class AvailabilitySnapshot(
        int version,
        HashSet<RecipeKey> managedRecipes,
        HashSet<RecipeKey> availableRecipes) {
        public readonly int Version = version;
        public readonly HashSet<RecipeKey> ManagedRecipes = managedRecipes;
        public readonly HashSet<RecipeKey> AvailableRecipes = availableRecipes;
    }

    private static AvailabilitySnapshot snapshot = new(0, [], []);

    /// <summary>当前可用表的版本号；每当研究解锁变化或切档时递增。</summary>
    public static int Version => Volatile.Read(ref snapshot).Version;

    /// <summary>
    /// 切换存档时清空配方可用表。
    /// </summary>
    public static void Reset() {
        AvailabilitySnapshot current = Volatile.Read(ref snapshot);
        Volatile.Write(ref snapshot, new(unchecked(current.Version + 1), [], []));
    }

    /// <summary>
    /// 用研究系统给出的最新结果整体替换配方可用表；替换是原子的，逐帧查询不会读到一半的数据。
    /// </summary>
    public static void ReplaceManaged(IEnumerable<KeyValuePair<RecipeKey, bool>> recipes) {
        HashSet<RecipeKey> managedRecipes = [];
        HashSet<RecipeKey> availableRecipes = [];
        foreach (KeyValuePair<RecipeKey, bool> recipe in recipes) {
            managedRecipes.Add(recipe.Key);
            if (recipe.Value) {
                availableRecipes.Add(recipe.Key);
            }
        }
        AvailabilitySnapshot current = Volatile.Read(ref snapshot);
        Volatile.Write(ref snapshot, new(unchecked(current.Version + 1), managedRecipes, availableRecipes));
    }

    /// <summary>
    /// 判断配方是否可以运行；不受研究管理的基础设施配方默认可用。
    /// </summary>
    public static bool IsAvailable(BaseRecipe recipe) => recipe != null && IsAvailable(RecipeKey.FromRecipe(recipe));

    /// <summary>
    /// 判断稳定键是否可以运行。
    /// </summary>
    public static bool IsAvailable(RecipeKey recipeKey) {
        AvailabilitySnapshot current = Volatile.Read(ref snapshot);
        return !current.ManagedRecipes.Contains(recipeKey) || current.AvailableRecipes.Contains(recipeKey);
    }
}
