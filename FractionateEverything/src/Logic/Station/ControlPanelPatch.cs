using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using static FE.Logic.Station.StationManager;
using static FE.Utils.Utils;

namespace FE.Logic.Station;

/// <summary>
/// 物流站总控面板槽位刷新与交互按钮视图层（与 StationManager 运行态解耦）。
/// </summary>
public static partial class StationWindowPresentation {
    private static readonly Dictionary<UIControlPanelStationInspector, ControlPanelInspectorView> controlPanelInspectors = [];
    private static readonly Dictionary<UIControlPanelStationStorage, ControlPanelStorageView> controlPanelRows = [];

    private sealed class ControlPanelInspectorView(UIControlPanelStationInspector inspector) {
        public readonly RectTransform RightGroup = FindInspectorRightGroupRect(inspector);
        public readonly RectTransform Master = inspector.masterWindow?.transform as RectTransform;
        public readonly RectTransform StateGroup = inspector.masterWindow?.filterPanel?.stateFilterGroupTrans;
        public readonly float Spacing = MeasureControlPanelSpacing(inspector);
        public float OriginalRightWidth;
        public float OriginalMasterWidth;
        public float OriginalStateX;
        public Vector2 OriginalPowerSize;
        public bool IsWidened;
        public bool PowerLayoutDirty;
    }

    private sealed class ControlPanelStorageView(UIControlPanelStationStorage storage) {
        public readonly RectTransform TopGroup = storage.transform.Find("top-group") as RectTransform;
        public readonly RectTransform Background = storage.transform.Find("bg") as RectTransform;
        public readonly RectTransform Local = storage.localSdButton.transform as RectTransform;
        public readonly RectTransform Remote = storage.remoteSdButton?.transform as RectTransform;
        public readonly RectTransform KeepMode = storage.keepModeButton?.transform as RectTransform;
        public readonly StorageModeButtonView Transfer = CreateStorageModeButton(storage.localSdButton,
            "FE_cp_transferModeButton", () => ShowTransferPopup(storage));
        public readonly StorageModeButtonView Download = CreateStorageModeButton(storage.localSdButton,
            "FE_cp_capacityModeButton", () => ShowCapacityPopup(storage));
        public float OriginalTopWidth;
        public float OriginalBgWidth;
        public float OriginalLocalX;
        public float OriginalRemoteX;
        public float OriginalKeepModeX;
        public bool IsWidened;
        public RectTransform ShiftedPopup;
        public float OriginalPopupX;
        public bool? PopupUpload;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(UIControlPanelWindow), nameof(UIControlPanelWindow._OnDestroy))]
    public static void UIControlPanelWindow_OnDestroy_Prefix(UIControlPanelWindow __instance) {
        if (__instance.stationInspector != null) { controlPanelInspectors.Remove(__instance.stationInspector); }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(UIControlPanelStationStorage), nameof(UIControlPanelStationStorage._OnDestroy))]
    private static void UIControlPanelStationStorage_OnDestroy_Prefix(UIControlPanelStationStorage __instance) {
        controlPanelRows.Remove(__instance);
    }

    /// <summary>分页复用同一行控件时关闭旧槽弹窗，避免把旧选项应用到新槽。</summary>
    [HarmonyPrefix]
    [HarmonyPriority(Priority.Last)]
    [HarmonyPatch(typeof(UIControlPanelStationStorage), nameof(UIControlPanelStationStorage.SetData))]
    public static void UIControlPanelStationStorage_SetData_Prefix(UIControlPanelStationStorage __instance,
        PlanetFactory _factory, StationComponent _station, int _index) {
        if (__instance.factory == _factory && __instance.station == _station && __instance.index == _index) { return; }
        __instance.ClosePopMenu();
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(UIControlPanelStationStorage), nameof(UIControlPanelStationStorage.ClosePopMenu))]
    private static void UIControlPanelStationStorage_ClosePopMenu_Postfix(UIControlPanelStationStorage __instance) {
        if (controlPanelRows.TryGetValue(__instance, out ControlPanelStorageView view)) {
            view.PopupUpload = null;
            RestoreControlPanelPopupPosition(view);
        }
    }

    private static ControlPanelStorageView GetControlPanelRow(UIControlPanelStationStorage storage) {
        if (!controlPanelRows.TryGetValue(storage, out ControlPanelStorageView view)) {
            view = new ControlPanelStorageView(storage);
            controlPanelRows.Add(storage, view);
            storage.popupBoxRect?.SetAsLastSibling();
        }
        return view;
    }

    /// <summary>总控的原版供需菜单沿按钮左移，FE 菜单复用原位。</summary>
    private static void SetControlPanelStoragePopupShift(UIControlPanelStationStorage storage, bool shiftLeft) {
        if (!controlPanelRows.TryGetValue(storage, out ControlPanelStorageView view)) { return; }
        RestoreControlPanelPopupPosition(view);
        RectTransform popup = storage.popupBoxRect;
        if (shiftLeft && view.IsWidened && popup != null) {
            view.ShiftedPopup = popup;
            view.OriginalPopupX = popup.anchoredPosition.x;
            SetControlPanelX(popup, view.OriginalPopupX - GetControlPanelSpacing(storage.masterInspector));
        }
    }

    private static void RestoreControlPanelPopupPosition(ControlPanelStorageView view) {
        SetControlPanelX(view.ShiftedPopup, view.OriginalPopupX);
        view.ShiftedPopup = null;
    }

    private static void ResetControlPanelPopups() {
        foreach (var pair in controlPanelRows) {
            if (pair.Key != null && (pair.Value.PopupUpload.HasValue || pair.Value.ShiftedPopup != null)) {
                pair.Key.ClosePopMenu();
            }
        }
    }

    /// <summary>刷新本行可见的模式按钮，以及原版每次刷新都会写回的供需按钮坐标。</summary>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(UIControlPanelStationStorage), nameof(UIControlPanelStationStorage.RefreshValues))]
    public static void UIControlPanelStationStorage_RefreshValues_Postfix(UIControlPanelStationStorage __instance) {
        UIControlPanelStationStorage storage = __instance;
        StationComponent station = storage.station;
        UIControlPanelStationInspector inspector = storage.masterInspector;
        if (station == null || station.entityId <= 0 || storage.factory == null || inspector == null
            || inspector.currentTabPanel != EUIControlPanelStationPanel.Info
            || !IsInteractionStation(storage.factory.entityPool[station.entityId].protoId)) {
            if (controlPanelRows.TryGetValue(storage, out ControlPanelStorageView oldView)) {
                SetControlPanelRowWidth(storage, oldView, 0f);
            }
            return;
        }
        if (storage.localSdButton == null) { return; }
        ControlPanelStorageView view = GetControlPanelRow(storage);
        float spacing = GetControlPanelSpacing(inspector);
        SetControlPanelRowWidth(storage, view, spacing);
        SetControlPanelX(view.Local, view.OriginalLocalX - spacing);
        SetControlPanelX(view.Remote, view.OriginalRemoteX - spacing);

        RectTransform localImage = storage.localSdImage?.rectTransform;
        RectTransform remoteImage = storage.remoteSdImage?.rectTransform;
        float center = localImage == null ? 0f : localImage.anchoredPosition.y;
        float halfGap = localImage == null ? BtnYOffset : (localImage.sizeDelta.y - BtnHeight) / 2f + 2f;
        bool hasRemoteRow = station.isStellar && localImage != null && remoteImage != null;
        float top = hasRemoteRow ? center : center + halfGap;
        float bottom = hasRemoteRow ? remoteImage.anchoredPosition.y : center - halfGap;
        float x = view.OriginalLocalX;
        bool active = storage.localSdButton.gameObject.activeSelf;
        int upload = GetUploadMode(storage.factory.planetId, station.entityId, storage.index);
        bool download = IsDownloadEnabled(storage.factory.planetId, station.entityId, storage.index);
        RenderStorageModeButton(view.Transfer, upload, upload: true,
            upload == 0 ? inspector.storageNoneSpColor : upload == 1 ? inspector.storageSupplyColor : inspector.storageDemandColor,
            active, new Vector2(x, top));
        RenderStorageModeButton(view.Download, download ? 1 : 0, upload: false,
            download ? inspector.storageDemandColor : inspector.storageNoneSpColor, active, new Vector2(x, bottom));
    }

    /// <summary>拦截总控面板本地物流按钮点击以清理 FE 弹窗状态</summary>
    /// <param name="__instance">当前的 UIControlPanelStationStorage 实例</param>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(UIControlPanelStationStorage), nameof(UIControlPanelStationStorage.OnLocalSdButtonClick))]
    public static void UIControlPanelStationStorage_OnLocalSdButtonClick_Prefix(
        UIControlPanelStationStorage __instance) {
        HandleControlPanelStationStorageSdButtonClick(__instance);
    }

    /// <summary>拦截总控面板远程物流按钮点击以清理 FE 弹窗状态</summary>
    /// <param name="__instance">当前的 UIControlPanelStationStorage 实例</param>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(UIControlPanelStationStorage), nameof(UIControlPanelStationStorage.OnRemoteSdButtonClick))]
    public static void UIControlPanelStationStorage_OnRemoteSdButtonClick_Prefix(
        UIControlPanelStationStorage __instance) {
        HandleControlPanelStationStorageSdButtonClick(__instance);
    }

    private static void HandleControlPanelStationStorageSdButtonClick(
        UIControlPanelStationStorage storage) {
        if (controlPanelRows.TryGetValue(storage, out ControlPanelStorageView view)) { view.PopupUpload = null; }
        SetControlPanelStoragePopupShift(storage, true);
    }

    /// <summary>处理总控面板选项按钮 0 的点击逻辑</summary>
    /// <param name="__instance">当前的 UIControlPanelStationStorage 实例</param>
    /// <returns>是否允许原始逻辑继续执行</returns>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(UIControlPanelStationStorage), nameof(UIControlPanelStationStorage.OnOptionButton0Click))]
    public static bool
        UIControlPanelStationStorage_OnOptionButton0Click_Prefix(UIControlPanelStationStorage __instance) {
        return HandleOptionClick(__instance, 0);
    }

    /// <summary>处理总控面板选项按钮 1 的点击逻辑</summary>
    /// <param name="__instance">当前的 UIControlPanelStationStorage 实例</param>
    /// <returns>是否允许原始逻辑继续执行</returns>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(UIControlPanelStationStorage), nameof(UIControlPanelStationStorage.OnOptionButton1Click))]
    public static bool
        UIControlPanelStationStorage_OnOptionButton1Click_Prefix(UIControlPanelStationStorage __instance) {
        return HandleOptionClick(__instance, 1);
    }

    /// <summary>在总控面板显示上传模式弹窗并同步 FE 弹窗状态</summary>
    /// <param name="__instance">当前的 UIControlPanelStationStorage 实例</param>
    private static void ShowTransferPopup(UIControlPanelStationStorage __instance) {
        UIControlPanelStationStorage storage = __instance;
        StationComponent station = storage.station;
        StationStore stationStore = new StationStore();
        if (station != null && storage.index < station.storage.Length) {
            stationStore = station.storage[storage.index];
        }

        ItemProto itemProto1 = LDB.items.Select(stationStore.itemId);
        ItemProto itemProto2 = station != null && storage.factory != null
            ? LDB.items.Select(storage.factory.entityPool[storage.station.entityId].protoId)
            : null;
        if (itemProto1 == null || itemProto2 == null) {
            return;
        }

        // 确认弹窗存在，否则无法展示
        if (storage.popupBoxRect == null) {
            return;
        }

        int mode = GetUploadMode(storage.factory?.planetId ?? 0, station.entityId, storage.index);
        int first = GetUploadOption(mode, 0);
        int second = GetUploadOption(mode, 1);
        storage.optionImage0.color = first == 0 ? storage.masterInspector.storageNoneSpColor
            : first == 1 ? storage.masterInspector.storageSupplyColor : storage.masterInspector.storageDemandColor;
        storage.optionImage1.color = second == 0 ? storage.masterInspector.storageNoneSpColor
            : second == 1 ? storage.masterInspector.storageSupplyColor : storage.masterInspector.storageDemandColor;
        storage.optionText0.text = UploadModeText(first);
        storage.optionText1.text = UploadModeText(second);
        storage.popupBoxRect.gameObject.SetActive(!storage.popupBoxRect.gameObject.activeSelf);
        ControlPanelStorageView view = GetControlPanelRow(storage);
        view.PopupUpload = storage.popupBoxRect.gameObject.activeSelf ? true : null;
        SetControlPanelStoragePopupShift(storage, false);
    }

    /// <summary>在总控面板显示下载模式弹窗并记录弹窗类型</summary>
    /// <param name="__instance">当前的 UIControlPanelStationStorage 实例</param>
    private static void ShowCapacityPopup(UIControlPanelStationStorage __instance) {
        UIControlPanelStationStorage storage = __instance;
        StationComponent station = storage.station;
        StationStore stationStore = new StationStore();
        if (station != null && storage.index < station.storage.Length) {
            stationStore = station.storage[storage.index];
        }

        ItemProto itemProto1 = LDB.items.Select(stationStore.itemId);
        ItemProto itemProto2 = station != null && storage.factory != null
            ? LDB.items.Select(storage.factory.entityPool[storage.station.entityId].protoId)
            : null;
        if (itemProto1 == null || itemProto2 == null) {
            return;
        }

        // 确保弹窗存在，后续才能设置选项与记录状态
        if (storage.popupBoxRect == null) {
            return;
        }

        storage.optionImage0.color = storage.masterInspector.storageNoneSpColor;
        storage.optionImage1.color = storage.masterInspector.storageDemandColor;
        storage.optionText0.text = "关闭下载".Translate();
        storage.optionText1.text = "开启下载".Translate();
        storage.popupBoxRect.gameObject.SetActive(!storage.popupBoxRect.gameObject.activeSelf);
        ControlPanelStorageView view = GetControlPanelRow(storage);
        view.PopupUpload = storage.popupBoxRect.gameObject.activeSelf ? false : null;
        SetControlPanelStoragePopupShift(storage, false);
    }

    /// <summary>基于 FE 弹窗逻辑处理总控面板选项点击并更新模式</summary>
    /// <param name="__instance">当前的 UIControlPanelStationStorage 实例</param>
    /// <param name="idx">选项索引（0/1）</param>
    /// <returns>是否允许原始逻辑继续执行</returns>
    private static bool HandleOptionClick(UIControlPanelStationStorage __instance, int idx) {
        try {
            UIControlPanelStationStorage storage = __instance;
            if (!controlPanelRows.TryGetValue(storage, out ControlPanelStorageView view)
                || view.PopupUpload is not bool upload) {
                return true;
            }

            StationComponent station = __instance.station;
            if (storage.popupBoxRect == null
                || !storage.popupBoxRect.gameObject.activeSelf) {
                // 弹窗引用不一致时，不接管，避免误拦截。
                return true;
            }

            StationStore stationStore = new StationStore();
            if (station != null && storage.index < station.storage.Length) {
                stationStore = station.storage[storage.index];
            }
            // 复制槽位数据用于安全检查

            ItemProto itemProto1 = LDB.items.Select(stationStore.itemId);
            ItemProto itemProto2 = station != null && storage.factory != null
                ? LDB.items.Select(storage.factory.entityPool[station.entityId].protoId)
                : null;
            if (itemProto1 == null || itemProto2 == null) {
                return false;
            }
            // 有效性检查过后开始应用对应模式逻辑

            ApplyModeOption(storage.factory, station, storage.index, upload, idx);

            // 与独立面板保持一致：处理完立即收起弹窗。
            storage.ClosePopMenu();
            return false;
        }
        catch (Exception ex) {
            LogError($"FE HandleOptionClick(UIControlPanelStationStorage) error: {ex}");
            return true;
        }
    }
    /// <summary>切换总控站点 ID 时刷新面板的堆叠描述和按钮</summary>
    /// <param name="__instance">当前的 UIControlPanelStationInspector 实例</param>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(UIControlPanelStationInspector), nameof(UIControlPanelStationInspector.OnStationIdChange))]
    public static void UIControlPanelStationInspector_OnStationIdChange_Postfix(
        UIControlPanelStationInspector __instance) {
        RefreshControlPanelStationPilerUI(__instance);
    }

    /// <summary>刷新总控页签时同步面板的堆叠描述和按钮</summary>
    /// <param name="__instance">当前的 UIControlPanelStationInspector 实例</param>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(UIControlPanelStationInspector), nameof(UIControlPanelStationInspector.RefreshTabPanelUI))]
    public static void UIControlPanelStationInspector_RefreshTabPanelUI_Postfix(
        UIControlPanelStationInspector __instance) {
        RefreshControlPanelStationPilerUI(__instance);
    }

    private static void RefreshControlPanelStationPilerUI(UIControlPanelStationInspector __instance) {
        bool wasLocked = __instance.event_lock;
        try {
            __instance.event_lock = true;
            // 站点或页签变化时一并重排面板宽度与行布局。
            RefreshControlPanelStationLayout(__instance);
            StationComponent station = GetControlPanelStation(__instance);
            if (station == null) {
                return;
            }

            if (!IsPilerEnhancementAvailable(__instance.factory, station)) {
                RestoreStationPilerLabel(__instance.techPilerButton);
                return;
            }

            ApplyStationPilerUI(station, __instance.techPilerButton, __instance.minPilerSlider,
                __instance.minPilerValue, __instance.minPilerGroup.gameObject, __instance.pilerTechGroup.gameObject);
        }
        finally {
            __instance.event_lock = wasLocked;
        }
    }

    /// <summary>查找总控面板右侧区域的 RectTransform 引用</summary>
    /// <param name="inspector">目标的 UIControlPanelStationInspector</param>
    /// <returns>右侧区域的 RectTransform 或 null</returns>
    private static RectTransform FindInspectorRightGroupRect(UIControlPanelStationInspector inspector) {
        if (inspector == null) {
            return null;
        }

        RectTransform inspectorRect = inspector.rectTransform;
        Transform rightGroupTransform = inspectorRect?.parent?.Find("right-group");
        if (rightGroupTransform == null && inspector.masterWindow != null) {
            rightGroupTransform = inspector.masterWindow.transform.Find("right-group");
        }

        if (rightGroupTransform == null && inspectorRect != null && inspectorRect.name == "right-group") {
            return inspectorRect;
        }

        if (rightGroupTransform == null && inspector.masterWindow != null) {
            RectTransform[] children = inspector.masterWindow.GetComponentsInChildren<RectTransform>(true);
            foreach (RectTransform child in children) {
                if (child != null && child.name == "right-group") {
                    rightGroupTransform = child;
                    break;
                }
            }
        }

        return rightGroupTransform as RectTransform;
    }

    private static float GetControlPanelSpacing(UIControlPanelStationInspector inspector) =>
        inspector != null && controlPanelInspectors.TryGetValue(inspector, out ControlPanelInspectorView view)
            ? view.Spacing : MeasureControlPanelSpacing(inspector);

    private static float MeasureControlPanelSpacing(UIControlPanelStationInspector inspector) {
        return inspector?.storageUIPrefab?.localSdButton?.transform is RectTransform button
            ? button.sizeDelta.x + ExtraSpacing : 0f;
    }

    private static void SetControlPanelX(RectTransform rect, float x) {
        if (rect != null && rect.anchoredPosition.x != x) {
            rect.anchoredPosition = new Vector2(x, rect.anchoredPosition.y);
        }
    }

    private static void SetControlPanelWidth(RectTransform rect, float width) {
        if (rect != null && rect.sizeDelta.x != width) {
            rect.sizeDelta = new Vector2(width, rect.sizeDelta.y);
        }
    }

    private static void SetControlPanelRowWidth(UIControlPanelStationStorage storage, ControlPanelStorageView view,
        float spacing) {
        bool widen = spacing > 0f;
        if (view.IsWidened == widen) { return; }
        if (widen) {
            view.OriginalTopWidth = view.TopGroup == null ? 0f : view.TopGroup.sizeDelta.x;
            view.OriginalBgWidth = view.Background == null ? 0f : view.Background.sizeDelta.x;
            view.OriginalLocalX = view.Local == null ? 0f : view.Local.anchoredPosition.x;
            view.OriginalRemoteX = view.Remote == null ? 0f : view.Remote.anchoredPosition.x;
            view.OriginalKeepModeX = view.KeepMode == null ? 0f : view.KeepMode.anchoredPosition.x;
        } else {
            SetControlPanelX(view.Local, view.OriginalLocalX);
            SetControlPanelX(view.Remote, view.OriginalRemoteX);
            if (view.PopupUpload.HasValue || view.ShiftedPopup != null) { storage.ClosePopMenu(); }
            view.Transfer.GameObject.SetActive(false);
            view.Download.GameObject.SetActive(false);
        }
        SetControlPanelWidth(view.TopGroup, view.OriginalTopWidth + spacing);
        SetControlPanelWidth(view.Background, view.OriginalBgWidth + spacing);
        SetControlPanelX(view.KeepMode, view.OriginalKeepModeX - spacing);
        view.IsWidened = widen;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(UIControlPanelStationInspector), nameof(UIControlPanelStationInspector._OnUpdate))]
    public static void UIControlPanelStationInspector_OnUpdate_Postfix(UIControlPanelStationInspector __instance) {
        if (!controlPanelInspectors.TryGetValue(__instance, out ControlPanelInspectorView view) || !view.IsWidened) { return; }
        StationComponent station = GetControlPanelStation(__instance);
        if (station == null || __instance.powerGroupRect == null || __instance.energyText == null) { return; }

        float spacing = view.Spacing;
        bool warper = GameMain.history.logisticShipWarpDrive;
        float powerWidth = (station.isStellar ? (warper ? 320f : 380f) : 440f) + spacing;
        if (view.PowerLayoutDirty || __instance.powerGroupRect.sizeDelta.x != powerWidth) {
            __instance.powerGroupRect.sizeDelta = new Vector2(powerWidth, 40f);
            view.PowerLayoutDirty = false;
        }
        float fraction = station.energyMax > 0 ? (float)((double)station.energy / station.energyMax) : 0f;
        float barWidth = (station.isStellar ? (warper ? 180f : 240f) : 300f) + spacing;
        __instance.energyText.rectTransform.anchoredPosition =
            new Vector2(Mathf.Round(barWidth * fraction + (fraction > 0.7f ? -30f : 30f)), 0f);
    }

    /// <summary>读取当前站点，已拆除和越界的站点不参与布局。</summary>
    private static StationComponent GetControlPanelStation(UIControlPanelStationInspector inspector) {
        StationComponent[] pool = inspector.transport?.stationPool;
        int id = inspector.stationId;
        if (pool == null || id <= 0 || id >= pool.Length) { return null; }
        StationComponent station = pool[id];
        return station != null && station.id == id && station.entityId > 0 ? station : null;
    }

    /// <summary>切换站点或页签时修改外壳宽度；新出现的行也可在自身刷新时套用布局。</summary>
    private static void RefreshControlPanelStationLayout(UIControlPanelStationInspector inspector) {
        StationComponent station = GetControlPanelStation(inspector);
        bool widen = station != null && inspector.factory != null
            && inspector.currentTabPanel == EUIControlPanelStationPanel.Info
            && IsInteractionStation(inspector.factory.entityPool[station.entityId].protoId);
        if (!controlPanelInspectors.TryGetValue(inspector, out ControlPanelInspectorView view)) {
            if (!widen) { return; }
            view = new ControlPanelInspectorView(inspector);
            controlPanelInspectors.Add(inspector, view);
        }
        if (view.IsWidened == widen) { return; }

        float spacing = widen ? view.Spacing : 0f;
        if (widen) {
            view.OriginalMasterWidth = view.Master == null ? 0f : view.Master.sizeDelta.x;
            view.OriginalRightWidth = view.RightGroup == null ? 0f : view.RightGroup.sizeDelta.x;
            view.OriginalStateX = view.StateGroup == null ? 0f : view.StateGroup.anchoredPosition.x;
            view.OriginalPowerSize = inspector.powerGroupRect == null ? Vector2.zero : inspector.powerGroupRect.sizeDelta;
        } else if (inspector.powerGroupRect != null) {
            if (station != null) {
                bool warper = GameMain.history.logisticShipWarpDrive;
                inspector.powerGroupRect.sizeDelta = new Vector2(station.isStellar ? (warper ? 320f : 380f) : 440f, 40f);
            } else {
                inspector.powerGroupRect.sizeDelta = view.OriginalPowerSize;
            }
        }
        SetControlPanelWidth(view.Master, view.OriginalMasterWidth + spacing);
        SetControlPanelWidth(view.RightGroup, view.OriginalRightWidth + spacing);
        SetControlPanelX(view.StateGroup, view.OriginalStateX + spacing);
        if (inspector.storageUIs != null) {
            foreach (UIControlPanelStationStorage storage in inspector.storageUIs) {
                if (storage != null && controlPanelRows.TryGetValue(storage, out ControlPanelStorageView row)) {
                    SetControlPanelRowWidth(storage, row, spacing);
                }
            }
        }
        view.IsWidened = widen;
        view.PowerLayoutDirty = widen;
    }

    /// <summary>在总控面板修改集装滑块时同步强化上限</summary>
    /// <param name="__instance">当前的 UIControlPanelStationInspector 实例</param>
    /// <param name="value">新的滑块数值</param>
    /// <returns>是否让原始逻辑继续执行</returns>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(UIControlPanelStationInspector), nameof(UIControlPanelStationInspector.OnMinPilerValueChange))]
    public static bool UIControlPanelStationInspector_OnMinPilerValueChange_Prefix(
        UIControlPanelStationInspector __instance, float value) {
        if (__instance.event_lock || __instance.stationId == 0 || __instance.factory == null) {
            return false;
        }

        StationComponent station = GetControlPanelStation(__instance);
        if (station == null) {
            return false;
        }

        // 六层研究后，普通物流站也使用同一堆叠选择范围。
        if (!IsPilerEnhancementAvailable(__instance.factory, station)) {
            return true;
        }

        ApplyManualPilerCount(station, __instance.techPilerCheck, __instance.minPilerValue, value);

        __instance.OnStationIdChange();
        return false;
    }

    /// <summary>切换总控面板集装自动选项并刷新 UI</summary>
    /// <param name="__instance">当前的 UIControlPanelStationInspector 实例</param>
    /// <returns>是否让原始逻辑继续执行</returns>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(UIControlPanelStationInspector), nameof(UIControlPanelStationInspector.OnTechPilerClick))]
    public static bool
        UIControlPanelStationInspector_OnTechPilerClick_Prefix(UIControlPanelStationInspector __instance) {
        if (__instance.event_lock || __instance.stationId == 0 || __instance.factory == null) {
            return false;
        }

        StationComponent station = GetControlPanelStation(__instance);
        if (station == null) {
            return false;
        }

        // 六层研究后，普通物流站也使用同一堆叠选择范围。
        if (!IsPilerEnhancementAvailable(__instance.factory, station)) {
            return true;
        }

        ToggleAutomaticPilerCount(station, __instance.techPilerCheck);
        __instance.OnStationIdChange();
        return false;
    }
}
