using System;
using FE.Logic.DataCenter.Patches;
using FE.Compatibility.Nebula;
using FE.Configuration;
using static FE.Utils.Utils;
using static FE.Logic.DataCenter.DataCenterInventory;

namespace FE.Logic.DataCenter;

/// <summary>
/// 玩家背包、物流背包和数据中心的统一物品访问逻辑。
/// </summary>
public static class PlayerInventoryAccess {
    #region 向背包添加物品

    //配送器与玩家交互：GameMain.mainPlayer.packageUtility.AddItemToAllPackages
    //此方法有三种模式，分别为：
    //priorityMode<0: 先物流背包，再背包
    //priorityMode>0: 先背包，再物流背包
    //priorityMode=0: 背包中属于这个物品的格子（有物品或者是筛选格）填满，再物流背包，最后背包

    //除了配送器都用这个：GameMain.mainPlayer.TryAddItemToPackage
    //此方法顺序固定为：先背包，再物流背包，最后扔出去或者手上

    /// <summary>
    /// 将指定物品添加到背包，并在左侧显示物品变动。
    /// 放入物品顺序为：背包 -> 物流背包 -> 手上/Mod背包
    /// </summary>
    /// <param name="itemId">物品ID</param>
    /// <param name="count">数量</param>
    /// <param name="inc">增产点数总量</param>
    /// <param name="throwTrash">背包已满的情况下，true表示将物品放入Mod背包，false表示将手中的物品放入Mod背包，将物品拿到手中</param>
    public static void AddItemToPackage(int itemId, int count, int inc = 0, bool throwTrash = true) {
        if (DSPGame.IsMenuDemo || GameMain.mainPlayer == null) {
            return;
        }
        int package = GameMain.mainPlayer.TryAddItemToPackage(itemId, count, inc, throwTrash);
        if (package > 0) {
            UIItemup.Up(itemId, package);
        }
    }

    #endregion

    #region 获取背包中物品的数目

    /// <summary>
    /// 获取背包中指定物品的数量。
    /// </summary>
    public static int GetPackageItemCount(int itemId, out int inc) {
        inc = 0;
        if (DSPGame.IsMenuDemo || GameMain.mainPlayer == null) {
            return 0;
        }
        StorageComponent package = GameMain.mainPlayer.package;
        int count = 0;
        for (int index = 0; index < package.size; index++) {
            if (package.grids[index].itemId == itemId) {
                count += package.grids[index].count;
                inc += package.grids[index].inc;
            }
        }
        return count;
    }

    /// <summary>
    /// 获取物流背包中指定物品的数量。
    /// </summary>
    public static int GetDeliveryPackageItemCount(int itemId, out int inc) {
        inc = 0;
        Player player = GameMain.mainPlayer;
        if (DSPGame.IsMenuDemo || player?.deliveryPackage is not { unlocked: true, grids: { } grids }) {
            return 0;
        }
        int count = 0;
        for (int i = 0; i < grids.Length; i++) {
            if (grids[i].itemId == itemId) {
                count += grids[i].count;
                inc += grids[i].inc;
            }
        }
        return count;
    }

    /// <summary>
    /// 非负 long 饱和加法：任一项为负按 0 处理；和超过 long.MaxValue 时夹到上界，避免 unchecked 回绕。
    /// 用于汇总多个容器里的数量和增产点，不影响各容器自身的扫描方式。
    /// </summary>
    private static long AddNonNegativeSaturated(long a, long b) {
        if (a < 0) {
            a = 0;
        }
        if (b < 0) {
            b = 0;
        }
        // a, b ∈ [0, Max]；若 a > Max - b 则 a + b 会溢出
        if (a > long.MaxValue - b) {
            return long.MaxValue;
        }
        return a + b;
    }

    /// <summary>
    /// 获取所有背包中指定物品的总数。
    /// </summary>
    public static long GetItemTotalCount(int itemId) {
        long dataCenterCount = PackageAccessRules.TechItemInteractionUnlocked
            ? NebulaMultiplayerModAPI.IsClient ? MaterialLeases.Count(itemId, out _) : GetModDataItemCountFast(itemId)
            : 0;
        long total = AddNonNegativeSaturated(dataCenterCount, GetPackageItemCount(itemId, out _));
        return AddNonNegativeSaturated(total, GetDeliveryPackageItemCount(itemId, out _));
    }

    /// <summary>
    /// 短路判断玩家背包、物流背包或亚空间中是否至少持有 1 件指定物品，优先 O(1) 检查亚空间库存避免整包扫描。
    /// </summary>
    public static bool HasAnyItem(int itemId) {
        if (itemId <= 0) {
            return false;
        }
        if (PackageAccessRules.TechItemInteractionUnlocked) {
            long dataCenterCount = NebulaMultiplayerModAPI.IsClient
                ? MaterialLeases.Count(itemId, out _)
                : GetModDataItemCountFast(itemId);
            if (dataCenterCount > 0) {
                return true;
            }
        }
        if (DSPGame.IsMenuDemo || GameMain.mainPlayer == null) {
            return false;
        }
        StorageComponent package = GameMain.mainPlayer.package;
        if (package?.grids != null) {
            for (int i = 0; i < package.size; i++) {
                if (package.grids[i].itemId == itemId && package.grids[i].count > 0) {
                    return true;
                }
            }
        }
        DeliveryPackage deliveryPackage = GameMain.mainPlayer.deliveryPackage;
        if (deliveryPackage is { unlocked: true, grids: { } grids }) {
            for (int i = grids.Length - 1; i >= 0; i--) {
                if (grids[i].itemId == itemId && grids[i].count > 0) {
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// 获取所有背包中指定物品的总数。
    /// </summary>
    public static long GetItemTotalCountAndInc(int itemId, out long inc) {
        long dataCenterCount = 0;
        long inc1 = 0;
        if (PackageAccessRules.TechItemInteractionUnlocked) {
            dataCenterCount = NebulaMultiplayerModAPI.IsClient ? MaterialLeases.Count(itemId, out inc1) : GetAvailableItemCount(itemId, out inc1);
        }
        long packageCount = GetPackageItemCount(itemId, out int inc2);
        long deliveryCount = GetDeliveryPackageItemCount(itemId, out int inc3);
        long ret = AddNonNegativeSaturated(dataCenterCount, packageCount);
        ret = AddNonNegativeSaturated(ret, deliveryCount);
        inc = AddNonNegativeSaturated(inc1, inc2);
        inc = AddNonNegativeSaturated(inc, inc3);
        return ret;
    }

    #endregion

    #region 从背包拿取物品

    /// <summary>
    /// 按照玩家设定的顺序，从各个背包拿取物品。
    /// 使用前需要检测是不是目标背包。
    /// </summary>
    public static void TakeItemInternal(this StorageComponent storage, int itemId, int needCount, out int realCount,
        out int inc, bool useBan = false) {
        realCount = 0;
        inc = 0;
        if (itemId <= 0) {
            return;
        }
        //如果是沙土，直接拿取
        if (itemId == I沙土) {
            if (GameMain.mainPlayer.sandCount >= needCount) {
                realCount = needCount;
                GameMain.mainPlayer.sandCount -= needCount;
            } else {
                realCount = (int)GameMain.mainPlayer.sandCount;
                GameMain.mainPlayer.sandCount = 0;
            }
            return;
        }
        ItemProto item = LDB.items.Select(itemId);
        if (item == null) {
            return;
        }
        //如果是建筑师模式并且为建筑，不消耗物品
        if (PackageAccessRules.ArchitectMode && item.BuildMode != 0) {
            realCount = needCount;
            return;
        }
        TakeItemFromInventories(storage, GameMain.mainPlayer.deliveryPackage, ModSettings.TakeItemPriority,
            itemId, needCount, out realCount, out inc, useBan: useBan);
    }

    /// <summary>统一执行取物顺序；联机交付以库存快照和已核销额度重放同一规则，不访问主机玩家的背包。</summary>
    internal static void TakeItemFromInventories(StorageComponent storage, DeliveryPackage delivery, int[] priority,
        int itemId, int needCount, out int realCount, out int inc,
        Func<int, (int Count, int Inc)> takeSubspace = null, bool useBan = false) {
        realCount = inc = 0;
        if (needCount <= 0) { return; }
        for (int i = 0; i < priority.Length; i++) {
            int itemIdTmp = itemId;
            int realCountTemp = needCount;
            int incTemp;
            if (priority[i] == 0) {
                storage.TakeTailItems(ref itemIdTmp, ref realCountTemp, out incTemp, useBan);
            } else if (priority[i] == 1) {
                realCountTemp = TakeFromDeliveryPackage(delivery, itemIdTmp, needCount, out incTemp);
            } else if (takeSubspace != null) {
                (realCountTemp, incTemp) = takeSubspace(needCount);
            } else if (PackageAccessRules.TechItemInteractionUnlocked) {
                realCountTemp = TakeItemFromModData(itemIdTmp, realCountTemp, out incTemp, true);
            } else {
                continue;
            }
            needCount -= realCountTemp;
            realCount += realCountTemp;
            inc += incTemp;
            if (needCount == 0) {
                return;
            }
        }
    }

    private static int TakeFromDeliveryPackage(DeliveryPackage delivery, int itemId, int needCount, out int inc) {
        inc = 0;
        if (delivery is not { unlocked: true, grids: { } grids }) { return 0; }

        // 按原版从后往前的顺序取物，允许从多个同物品槽凑齐本次需求。
        int remaining = needCount;
        for (int i = grids.Length - 1; i >= 0 && remaining > 0; i--) {
            if (grids[i].itemId != itemId || grids[i].count <= 0) { continue; }
            int takenItemId = itemId;
            int takenCount = remaining;
            delivery.TakeItemFromGrid(i, ref takenItemId, ref takenCount, out int takenInc);
            remaining -= takenCount;
            inc += takenInc;
        }
        return needCount - remaining;
    }

    /// <summary>
    /// 整笔拿取指定物品。实际扣除不足时，返还已取出的数量和增产点，并按设置提示。
    /// </summary>
    /// <param name="itemId">物品ID</param>
    /// <param name="count">期望拿取数量</param>
    /// <param name="inc">返回实际扣除物品携带的增产点数总量</param>
    /// <param name="showTakeFailMessage">数量不足时是否弹出提示</param>
    /// <returns>是否足额拿取。需求为0时直接成功，负数请求失败。</returns>
    public static bool TakeItemWithTip(int itemId, int count, out int inc, bool showTakeFailMessage = true) {
        inc = 0;
        if (count <= 0) { return count == 0; }
        Player player = GameMain.mainPlayer;
        if (DSPGame.IsMenuDemo || player == null) {
            return false;
        }
        int needCount = count;
        ItemProto takeProto = LDB.items.Select(itemId);
        if (takeProto == null) {
            return false;
        }
        if (PackageAccessRules.ArchitectMode && takeProto.BuildMode != 0) {
            return true;
        }
        if (itemId == I沙土) {
            if (GameMain.sandboxToolsEnabled && GameMain.history?.HasFeatureKey(1100001) == true) {
                return true;
            }
            long sandCount = player.sandCount;
            if (sandCount >= needCount) {
                player.sandCount = sandCount - needCount;
                return true;
            }
        } else {
            MaterialLeases.Ensure(itemId, needCount);
            if (GetItemTotalCount(itemId) >= needCount) {
                int takeItemId = itemId;
                int takenCount = needCount;
                PlayerInventoryItemAccessPatches.TakeTailItems(player.package, ref takeItemId, ref takenCount, out int takenInc);
                if (takenCount == needCount) {
                    inc = takenInc;
                    return true;
                }
                if (takenCount > 0) {
                    // 已核销的额度作为实物返还，走背包与物流背包的接收流程，溢出时保留为掉落物。
                    player.TryAddItemToPackage(itemId, takenCount, takenInc, throwTrash: true);
                }
            }
        }
        if (showTakeFailMessage) {
            UIMessageBox.Show("提示".Translate(),
                string.Format("{0} 不足 {1}！".Translate(), takeProto.name, needCount),
                "确定".Translate(), UIMessageBox.WARNING,
                null);
        }
        return false;
    }

    #endregion
}
