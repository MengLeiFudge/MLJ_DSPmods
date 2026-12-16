using System;
using System.IO;
using BepInEx.Configuration;
using DSPCore;
using FE.Compatibility.Nebula;
using FE.Lifecycle;
using UnityEngine;
using static FE.Utils.Utils;

namespace FE.Configuration;

/// <summary>共享玩家偏好与物流阈值；业务和界面读取同一份配置，不依赖页面生命周期。</summary>
public static class ModSettings {
    internal static readonly int[] ClickTakeCounts = [1, 3, 5, 10, 30, 50, 100];
    internal static ConfigEntry<int> LeftClickTakeCountEntry;
    internal static ConfigEntry<int> RightClickTakeCountEntry;
    internal static ConfigEntry<int> ExtractTargetEntry;

    private static readonly int[][] TakeItemPriorityArr = [
        [0, 1, 2],
        [0, 2, 1],
        [1, 0, 2],
        [1, 2, 0],
        [2, 0, 1],
        [2, 1, 0],
    ];
    internal static ConfigEntry<int> TakeItemPriorityEntry;

    internal const int ThresholdStepCount = 20;
    private const float DefaultDownloadThreshold = 0.2f;
    private const float DefaultUploadThreshold = 0.8f;
    private static bool updatingThresholds;

    internal const string DownloadThresholdTitle = "物流交互站开始下载阈值";
    internal const string UploadThresholdTitle = "物流交互站开始上传阈值";
    internal static ConfigEntry<float> DownloadThresholdEntry;
    internal static ConfigEntry<float> UploadThresholdEntry;
    internal static OptionEntry<bool> EnableConfirmationDialogEntry;
    internal static OptionEntry<bool> EnablePackageLogisticEntry;
    internal static OptionEntry<bool> ShowNotStoredItemEntry;
    public static int LeftClickTakeCount => ClickTakeCounts[Mathf.Clamp(LeftClickTakeCountEntry.Value, 0, ClickTakeCounts.Length - 1)];
    public static int RightClickTakeCount => ClickTakeCounts[Mathf.Clamp(RightClickTakeCountEntry.Value, 0, ClickTakeCounts.Length - 1)];
    public static bool ExtractToHand => ExtractTargetEntry.Value == 0;
    public static int[] TakeItemPriority => TakeItemPriorityArr[Mathf.Clamp(TakeItemPriorityEntry.Value, 0, TakeItemPriorityArr.Length - 1)];
    public static float DownloadThreshold => DownloadThresholdEntry.Value;
    public static float UploadThreshold => UploadThresholdEntry.Value;
    public static bool EnableConfirmationDialog => EnableConfirmationDialogEntry.Value;
    public static bool EnablePackageLogistic => EnablePackageLogisticEntry.Value;

    /// <summary>绑定既有 Miscellaneous 配置键，并校正物流阈值。</summary>
    /// <param name="configFile">插件配置文件。</param>
    public static void LoadConfig(ConfigFile configFile) {
        LeftClickTakeCountEntry = configFile.Bind("Miscellaneous", "LeftClickTakeCount", 0, "左键单击时提取几组物品");
        if (LeftClickTakeCountEntry.Value < 0 || LeftClickTakeCountEntry.Value >= ClickTakeCounts.Length) {
            LeftClickTakeCountEntry.Value = 0;
        }
        RightClickTakeCountEntry = configFile.Bind("Miscellaneous", "RightClickTakeCount", 3, "右键单击时提取几组物品");
        if (RightClickTakeCountEntry.Value < 0 || RightClickTakeCountEntry.Value >= ClickTakeCounts.Length) {
            RightClickTakeCountEntry.Value = 3;
        }
        ExtractTargetEntry = configFile.Bind("Miscellaneous", "ExtractTarget", 0, "物品提取目标");
        if (ExtractTargetEntry.Value < 0 || ExtractTargetEntry.Value >= 2) {
            ExtractTargetEntry.Value = 0;
        }

        TakeItemPriorityEntry = configFile.Bind("Miscellaneous", "TakeItemPriority", 1, "物品消耗顺序");
        if (TakeItemPriorityEntry.Value < 0 || TakeItemPriorityEntry.Value >= TakeItemPriorityArr.Length) {
            TakeItemPriorityEntry.Value = 1;
        }

        DownloadThresholdEntry = configFile.Bind("Miscellaneous", "DownloadThreshold",
            DefaultDownloadThreshold, DownloadThresholdTitle);
        UploadThresholdEntry = configFile.Bind("Miscellaneous", "UploadThreshold",
            DefaultUploadThreshold, UploadThresholdTitle);
        ApplyThresholds(DownloadThreshold, UploadThreshold);
        DownloadThresholdEntry.SettingChanged += (_, _) => ApplyThresholds(DownloadThreshold, UploadThreshold, keepDownload: true);
        UploadThresholdEntry.SettingChanged += (_, _) => ApplyThresholds(DownloadThreshold, UploadThreshold);

        // DSPCore 在原配置文件内保存这些键，两个界面共用同一个句柄。
        var mod = FeatureBootstrap.Mod;
        if (!ReferenceEquals(mod.Config, configFile)) {
            mod = DspCore.Mod(mod.Guid, config: configFile);
        }
        var settings = mod.OptionsSection("Miscellaneous", "万物分馏").ForSettingsPage();
        EnableConfirmationDialogEntry = settings.BindBool("EnableConfirmationDialog", true, "启用确认弹窗",
            new OptionUi(DisplayName: "启用确认弹窗") { Order = 1 });
        EnablePackageLogisticEntry = settings.BindBool("PackageLogistic", false, "PackageLogistic兼容亚空间",
            new OptionUi(DisplayName: "PackageLogistic兼容亚空间") { Order = 2 });
        ShowNotStoredItemEntry = mod.OptionsSection("Item Interaction", "万物分馏").ForSettingsPage()
            .BindBool("Show Not Stored Item", false, "是否显示未存储的物品。",
                new OptionUi(DisplayName: "显示未存储的物品") { Order = 3 });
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
