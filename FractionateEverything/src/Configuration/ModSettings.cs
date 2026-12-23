using System;
using System.Globalization;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using DSPCore;
using FE.Compatibility.Nebula;
using FE.Lifecycle;
using UnityEngine;

namespace FE.Configuration;

/// <summary>共享玩家偏好与物流阈值；业务和界面读取同一份配置，不依赖页面生命周期。</summary>
public static class ModSettings {
    internal static readonly int[] ClickTakeCounts = [1, 3, 5, 10, 30, 50, 100];
    internal static OptionEntry<string> LeftClickTakeCountEntry;
    internal static OptionEntry<string> RightClickTakeCountEntry;
    internal static OptionEntry<string> ExtractTargetEntry;

    private static readonly int[][] TakeItemPriorityArr = [
        [0, 1, 2],
        [0, 2, 1],
        [1, 0, 2],
        [1, 2, 0],
        [2, 0, 1],
        [2, 1, 0],
    ];
    internal static OptionEntry<string> TakeItemPriorityEntry;

    internal const int ThresholdStepCount = 20;
    private const float ThresholdStep = 1f / ThresholdStepCount;
    private const float DefaultDownloadThreshold = 0.2f;
    private const float DefaultUploadThreshold = 0.8f;
    private static bool updatingThresholds;

    internal const string LeftClickTakeCountTitle = "左键单击时提取几组物品";
    internal const string RightClickTakeCountTitle = "右键单击时提取几组物品";
    internal const string ExtractTargetTitle = "物品提取目标";
    internal const string TakeItemPriorityTitle = "物品消耗顺序";
    internal const string TakeItemPriorityTooltip = "物品消耗顺序说明";
    internal const string DownloadThresholdTitle = "物流交互站开始下载阈值";
    internal const string DownloadThresholdTooltip = "物流交互站开始下载阈值说明";
    internal const string UploadThresholdTitle = "物流交互站开始上传阈值";
    internal const string UploadThresholdTooltip = "物流交互站开始上传阈值说明";

    // 保留原 cfg 的整数类型。下拉框用同一配置项的序列化索引，取物直接读取整数。
    private static ConfigEntry<int> leftClickTakeCount, rightClickTakeCount, extractTarget, takeItemPriority;
    internal static OptionEntry<float> DownloadThresholdEntry;
    internal static OptionEntry<float> UploadThresholdEntry;
    internal static OptionEntry<bool> EnableConfirmationDialogEntry;
    internal static OptionEntry<bool> EnablePackageLogisticEntry;
    internal static OptionEntry<bool> ShowNotStoredItemEntry;
    internal static bool CanEditThresholds => !NebulaMultiplayerModAPI.IsMultiplayerActive;

    public static int LeftClickTakeCount => ClickTakeCounts[Mathf.Clamp(leftClickTakeCount.Value, 0, ClickTakeCounts.Length - 1)];
    public static int RightClickTakeCount => ClickTakeCounts[Mathf.Clamp(rightClickTakeCount.Value, 0, ClickTakeCounts.Length - 1)];
    public static bool ExtractToHand => extractTarget.Value == 0;
    public static int[] TakeItemPriority => TakeItemPriorityArr[Mathf.Clamp(takeItemPriority.Value, 0, TakeItemPriorityArr.Length - 1)];
    public static float DownloadThreshold => DownloadThresholdEntry.Value;
    public static float UploadThreshold => UploadThresholdEntry.Value;
    public static bool EnableConfirmationDialog => EnableConfirmationDialogEntry.Value;
    public static bool EnablePackageLogistic => EnablePackageLogisticEntry.Value;

    /// <summary>绑定既有 Miscellaneous 配置键，并校正默认值与物流阈值；不重复暴露到 DSPCore 设置页。</summary>
    /// <param name="configFile">插件配置文件。</param>
    public static void LoadConfig(ConfigFile configFile) {
        var mod = FeatureBootstrap.Mod;
        var settings = mod.OptionsSection("Miscellaneous", "FE.ModTitle");
        OptionEntry<string> Choice(string key, int initial, string label, int order, string[] labels,
            out ConfigEntry<int> index, string tooltip = null) {
            index = configFile.Bind(settings.SectionName, key, initial, label);
            if ((uint)index.Value >= (uint)labels.Length) { index.Value = initial; }
            var choices = labels.Select((text, i) => new OptionChoice(i.ToString(CultureInfo.InvariantCulture), text)).ToArray();
            var entry = settings.BindChoice(key, initial.ToString(CultureInfo.InvariantCulture), choices, label)
                .DisplayName(label)
                .Order(order);
            if (!string.IsNullOrEmpty(tooltip)) { entry.Tooltip(tooltip); }
            return entry;
        }

        var counts = ClickTakeCounts.Select(count => count.ToString(CultureInfo.InvariantCulture)).ToArray();
        LeftClickTakeCountEntry = Choice("LeftClickTakeCount", 0, LeftClickTakeCountTitle, 1, counts, out leftClickTakeCount);
        RightClickTakeCountEntry = Choice("RightClickTakeCount", 3, RightClickTakeCountTitle, 2, counts, out rightClickTakeCount);
        ExtractTargetEntry = Choice("ExtractTarget", 0, ExtractTargetTitle, 3, ["提取到手上", "提取到背包"], out extractTarget);
        TakeItemPriorityEntry = Choice("TakeItemPriority", 1, TakeItemPriorityTitle, 4, [
            "背包 -> 物流背包 -> 分馏亚空间", "背包 -> 分馏亚空间 -> 物流背包",
            "物流背包 -> 背包 -> 分馏亚空间", "物流背包 -> 分馏亚空间 -> 背包",
            "分馏亚空间 -> 背包 -> 物流背包", "分馏亚空间 -> 物流背包 -> 背包",
        ], out takeItemPriority, TakeItemPriorityTooltip);

        OptionEntry<float> Threshold(string key, float initial, string title, string tooltip, int order) =>
            settings.BindPercent(key, initial, title, ThresholdStep)
                .DisplayName(title)
                .Tooltip(tooltip)
                .Order(order)
                .EnabledWhen(() => CanEditThresholds);

        DownloadThresholdEntry = Threshold("DownloadThreshold", DefaultDownloadThreshold,
            DownloadThresholdTitle, DownloadThresholdTooltip, 5);
        UploadThresholdEntry = Threshold("UploadThreshold", DefaultUploadThreshold,
            UploadThresholdTitle, UploadThresholdTooltip, 6);
        ApplyThresholds(DownloadThreshold, UploadThreshold);
        DownloadThresholdEntry.OnChanged(_ => ApplyThresholds(DownloadThreshold, UploadThreshold, keepDownload: true));
        UploadThresholdEntry.OnChanged(_ => ApplyThresholds(DownloadThreshold, UploadThreshold));

        EnableConfirmationDialogEntry = settings.BindBool("EnableConfirmationDialog", true, "启用确认弹窗")
            .DisplayName("启用确认弹窗")
            .Order(7);
        EnablePackageLogisticEntry = settings.BindBool("PackageLogistic", false, "PackageLogistic兼容亚空间")
            .DisplayName("PackageLogistic兼容亚空间")
            .Order(8);
        ShowNotStoredItemEntry = mod.OptionsSection("Item Interaction", "FE.ModTitle")
            .BindBool("Show Not Stored Item", false, "是否显示未存储的物品。")
            .DisplayName("显示未存储的物品")
            .Order(9);
    }

    internal static int GetThresholdStep(float value) =>
        Mathf.RoundToInt(Mathf.Clamp(value, 1f / ThresholdStepCount, 1f - 1f / ThresholdStepCount) * ThresholdStepCount);

    internal static float GetThresholdValue(int step) => (float)step / ThresholdStepCount;

    private static void ApplyThresholds(float download, float upload, bool keepDownload = false) {
        if (updatingThresholds) { return; }

        download = float.IsNaN(download) ? DefaultDownloadThreshold : GetThresholdValue(GetThresholdStep(download));
        upload = float.IsNaN(upload) ? DefaultUploadThreshold : GetThresholdValue(GetThresholdStep(upload));
        if (keepDownload) {
            upload = Math.Max(download, upload);
        } else {
            download = Math.Min(download, upload);
        }

        // 联动写入会触发另一条滑块的刷新，但本次调整方向只取决于先动的滑块。
        updatingThresholds = true;
        try {
            DownloadThresholdEntry.Value = download;
            UploadThresholdEntry.Value = upload;
        } finally {
            updatingThresholds = false;
        }
    }

    /// <summary>读取物流阈值块；仅联机客户端应用主机设置。</summary>
    /// <param name="r">当前 Miscellaneous 存档块的读取器。</param>
    public static void Import(BinaryReader r) {
        float? download = null;
        float? upload = null;
        r.ReadBlocks(
            ("Thresholds", br => {
                float legacyDownload = br.ReadSingle();
                float legacyUpload = br.ReadSingle();
                download = legacyDownload;
                upload = legacyUpload;
            }),
            ("DownloadThreshold", br => download = br.ReadSingle()),
            ("UploadThreshold", br => upload = br.ReadSingle())
        );
        if (NebulaMultiplayerModAPI.IsClient && (download.HasValue || upload.HasValue)) {
            ApplyThresholds(download ?? DownloadThreshold, upload ?? UploadThreshold,
                keepDownload: download.HasValue && !upload.HasValue);
        }
    }

    /// <summary>下载和上传阈值分别保存，缺少一个字段不影响另一个。</summary>
    /// <param name="w">当前 Miscellaneous 存档块的写入器。</param>
    public static void Export(BinaryWriter w) {
        w.WriteBlocks(
            ("DownloadThreshold", bw => bw.Write(DownloadThreshold)),
            ("UploadThreshold", bw => bw.Write(UploadThreshold))
        );
    }
}
