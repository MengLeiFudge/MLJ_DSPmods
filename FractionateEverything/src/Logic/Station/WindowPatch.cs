using System;
using System.Collections.Generic;
using DSPCore;
using FE.Logic.Enhancements.Stacking;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using static FE.Logic.Station.StationManager;
using static FE.Utils.Utils;

namespace FE.Logic.Station;

/// <summary>
/// 物流站独立窗口按钮创建与槽位交互视图层（与 StationManager 运行态解耦）。
/// </summary>
public static partial class StationWindowPresentation {
    [HarmonyPostfix]
    [HarmonyPatch(typeof(UIStationWindow), nameof(UIStationWindow._OnCreate))]
    public static void UIStationWindow_OnCreate_Postfix(UIStationWindow __instance) {
        if (__instance?.windowTrans != null) {
            // 缓存窗口的原始宽度，用于之后根据是否为交互站动态扩展
            GetOrCacheOriginal(windowOriginalWidth, __instance.windowTrans, x => x.sizeDelta.x);
        }

    }

    /// <summary>窗口销毁前清理缓存的窗口尺寸和按钮状态</summary>
    /// <param name="__instance">当前的 UIStationWindow 实例</param>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(UIStationWindow), nameof(UIStationWindow._OnDestroy))]
    public static void UIStationWindow__OnDestroy_Prefix(UIStationWindow __instance) {
        windowOriginalWidth.Clear();
        sliderOriginalSize.Clear();
        sliderOriginalPosition.Clear();
        storageWidth.Clear();
        storageButtonOriginalX.Clear();
        storagePopup.Clear();
        transferButtons.Clear();
        capacityButtons.Clear();
        stationPilerLabelOriginalState.Clear();
        windowSpacingX = 0f;
    }

    /// <summary>每个实际打开的槽位独立注入按钮，覆盖其他模组动态新增的行。</summary>
    /// <param name="__instance">当前的 UIStationStorage 实例。</param>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(UIStationStorage), nameof(UIStationStorage._OnOpen))]
    public static void UIStationStorage__OnOpen_Prefix(UIStationStorage __instance) {
        // 原始 _OnOpen 会先调用 RefreshValues，按钮与基准坐标必须在此之前就绪。
        CacheStorageButtonBaseX(__instance);
        if (!transferButtons.ContainsKey(__instance)) {
            transferButtons[__instance] = CreateStorageModeButton(__instance.localSdButton, "FE_transferModeButton",
                () => ShowStorageModePopup(__instance, true));
            capacityButtons[__instance] = CreateStorageModeButton(__instance.localSdButton, "FE_capacityModeButton",
                () => ShowStorageModePopup(__instance, false));
        }
        __instance.popupBoxRect.SetAsLastSibling();
    }

    /// <summary>两种物流站窗口共用 DSPCore 按钮，位置和样式跟随当前槽位的原版供需按钮。</summary>
    private static StorageModeButtonView CreateStorageModeButton(Button template, string name, Action onClick) {
        var parent = (RectTransform)template.transform.parent;
        var button = parent.Find(name)?.GetComponent<UiFlatButton>();
        if (button == null) {
            button = Ui.FlatButton(parent, 0, 0, objectName: name);
            var source = (RectTransform)template.transform;
            button.RectTrans.anchorMin = source.anchorMin;
            button.RectTrans.anchorMax = source.anchorMax;
            button.RectTrans.pivot = source.pivot;
            button.RectTrans.sizeDelta = source.sizeDelta;
            button.UiButton.transitions = [];
            button.transform.Find("frame")?.gameObject.SetActive(false);
            if (button.LabelText != null) { button.LabelText.gameObject.SetActive(false); }
            var label = template.GetComponentInChildren<Text>(true);
            if (label != null) { UnityEngine.Object.Instantiate(label, button.transform, false); }
        }
        Image icon = button.GetComponent<Image>() ?? button.gameObject.AddComponent<Image>();
        if (template.image != null) {
            icon.sprite = template.image.sprite;
            icon.type = template.image.type;
        }
        Button click = button.UiButton.button;
        click.targetGraphic = icon;
        click.colors = template.colors;
        click.transition = template.transition;
        click.onClick.RemoveAllListeners();
        click.onClick.AddListener(() => onClick());
        button.gameObject.SetActive(false);
        Text[] texts = button.GetComponentsInChildren<Text>(true);
        Text clonedLabel = texts.Length > 0 ? texts[texts.Length - 1] : button.LabelText;
        return new StorageModeButtonView {
            GameObject = button.gameObject,
            Label = clonedLabel,
            Icon = icon,
            Rect = button.RectTrans,
        };
    }


    /// <summary>关闭槽位弹窗后恢复原版位置。</summary>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(UIStationStorage), nameof(UIStationStorage.ClosePopMenu))]
    public static void UIStationStorage_ClosePopMenu_Postfix(UIStationStorage __instance) {
        ResetStorageModePopup(__instance);
    }

    /// <summary>刷新独立物流站存储槽时同步按钮位置、颜色与宽度</summary>
    /// <param name="__instance">当前的 UIStationStorage 实例</param>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(UIStationStorage), nameof(UIStationStorage.RefreshValues))]
    public static void UIStationStorage_RefreshValues_Postfix(UIStationStorage __instance) {
        UIStationStorage storage = __instance;
        if (storage == null || storage.stationWindow?.factory == null || storage.station == null
            || storage.station.entityId <= 0) {
            return;
        }

        if (storagePopup.TryGetValue(storage, out StorageModePopup popup)
            && (popup.Rect == null || !popup.Rect.gameObject.activeSelf
                || popup.Slot != GetPopupStateKey(storage))) {
            storage.ClosePopMenu();
        }
        float spacingX = GetStorageSpacing(storage);
        // 获取塔对应的物品ID
        int buildingID = storage.stationWindow.factory.entityPool[storage.station.entityId].protoId;

        // 栏位本身
        RectTransform rectTransform = storage.transform as RectTransform;
        // 如果不是物流交互站，则恢复原版布局和按钮状态
        if (!IsInteractionStation(buildingID)) {
            if (storagePopup.ContainsKey(storage)) { storage.ClosePopMenu(); }
            // 还原栏位宽度、沙盒锁与原版物流按钮位置
            if (rectTransform != null && storageWidth.TryGetValue(storage, out float addedWidth)) {
                storageWidth.Remove(storage);
                rectTransform.sizeDelta =
                    new Vector2(rectTransform.sizeDelta.x - addedWidth, rectTransform.sizeDelta.y);
                RectTransform keepModeComponent = storage.keepModeButton?.transform as RectTransform;
                if (keepModeComponent != null) {
                    keepModeComponent.anchoredPosition = new Vector2(keepModeComponent.anchoredPosition.x + addedWidth,
                        keepModeComponent.anchoredPosition.y);
                }
                RestoreStorageButtonBaseX(storage);
            }

            // 隐藏两个新增的按钮
            HideStorageModeButton(transferButtons, storage);
            HideStorageModeButton(capacityButtons, storage);

            return;
        }

        // 增加栏位宽度、向前移动沙盒锁位置
        // 初次遇到自定义塔时扩展栏位宽度，并把沙盒锁按钮向前移
        if (rectTransform != null && !storageWidth.ContainsKey(storage)) {
            CacheStorageButtonBaseX(storage);
            storageWidth[storage] = spacingX;
            rectTransform.sizeDelta =
                new Vector2(rectTransform.sizeDelta.x + spacingX, rectTransform.sizeDelta.y);
            RectTransform keepModeComponent = storage.keepModeButton?.transform as RectTransform;
            if (keepModeComponent != null) {
                keepModeComponent.anchoredPosition = new Vector2(keepModeComponent.anchoredPosition.x - spacingX,
                    keepModeComponent.anchoredPosition.y);
            }
        }

        // 基于原版基准 X 绝对定位原版按钮，避免空槽或行星塔远程按钮在原版未重置时每帧向左漂移。
        if (storageWidth.ContainsKey(storage)) {
            RectTransform localComponent = storage.localSdButton?.transform as RectTransform;
            if (localComponent != null) {
                float localBaseX =
                    GetOrCacheOriginal(storageButtonOriginalX, localComponent, x => x.anchoredPosition.x);
                localComponent.anchoredPosition = new Vector2(localBaseX - spacingX, localComponent.anchoredPosition.y);
            }
            RectTransform remoteComponent = storage.remoteSdButton?.transform as RectTransform;
            if (remoteComponent != null) {
                float remoteBaseX =
                    GetOrCacheOriginal(storageButtonOriginalX, remoteComponent, x => x.anchoredPosition.x);
                remoteComponent.anchoredPosition = new Vector2(remoteBaseX - spacingX, remoteComponent.anchoredPosition.y);
            }
        }

        // 根据塔类型计算垂直位置
        (float topY, float bottomY) = GetStorageModeButtonY(storage);

        // 原版本地物流模式按钮用于确定我们新按钮的起始坐标
        RectTransform refRect = storage.localSdButton?.transform as RectTransform;
        if (refRect == null) {
            return;
        }

        int planetId = storage.stationWindow?.factory?.planetId ?? 0;
        bool buttonActive = storage.localSdButton.gameObject.activeSelf;
        int uploadMode = GetUploadMode(planetId, storage.station.entityId, storage.index);
        bool download = IsDownloadEnabled(planetId, storage.station.entityId, storage.index);
        if (transferButtons.TryGetValue(storage, out StorageModeButtonView transfer)) {
            RenderStorageModeButton(transfer, uploadMode, upload: true,
                uploadMode == 0 ? storage.noneSpColor
                    : uploadMode == 1 ? storage.supplyColor : storage.demandColor,
                buttonActive,
                new Vector2(refRect.anchoredPosition.x + spacingX, topY));
        }
        if (capacityButtons.TryGetValue(storage, out StorageModeButtonView capacity)) {
            RenderStorageModeButton(capacity, download ? 1 : 0, upload: false,
                download ? storage.demandColor : storage.noneSpColor,
                buttonActive,
                new Vector2(refRect.anchoredPosition.x + spacingX, bottomY));
        }
    }


    /// <summary>独立窗口每帧更新时扩展能量条与位置</summary>
    /// <param name="__instance">当前的 UIStationWindow 实例</param>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(UIStationWindow), nameof(UIStationWindow._OnUpdate))]
    public static void UIStationWindow_OnUpdate_Postfix(UIStationWindow __instance) {
        // 重命名
        UIStationWindow stationWindow = __instance;
        if (stationWindow?.factory == null || stationWindow.transport == null
            || stationWindow.stationId <= 0
            || stationWindow.stationId >= stationWindow.transport.stationPool.Length) {
            return;
        }
        StationComponent station = stationWindow.transport.stationPool[stationWindow.stationId];
        if (station == null || station.id != stationWindow.stationId || station.entityId <= 0) {
            return;
        }
        // 获取塔对应的物品ID
        int buildingID = stationWindow.factory.entityPool[station.entityId].protoId;
        // 如果不是自定义的塔
        if (!IsInteractionStation(buildingID)) {
            return;
        }
        float spacingX = windowSpacingX;
        bool logisticShipWarpDrive = GameMain.history.logisticShipWarpDrive;
        Vector2 targetPowerSize = new((station.isStellar ? (logisticShipWarpDrive ? 320f : 380f) : 440f) + spacingX, 40f);
        if (stationWindow.powerGroupRect.sizeDelta != targetPowerSize) {
            stationWindow.powerGroupRect.sizeDelta = targetPowerSize;
        }

        // 调整能量数值的位置，每帧随电量变化。
        float energyMax = station.energyMax > 0 ? station.energyMax : 1f;
        float num2 = (float)station.energy / energyMax;
        float num4 = (station.isStellar ? (logisticShipWarpDrive ? 180f : 240f) : 300f) + spacingX;
        stationWindow.energyText.rectTransform.anchoredPosition = num2 > 0.7f
            ? new Vector2(Mathf.Round(num4 * num2 - 30f), 0f)
            : new Vector2(Mathf.Round(num4 * num2 + 30f), 0f);
    }

    /// <summary>切换站点 ID 时更新 UI 面板宽度与文本</summary>
    /// <param name="__instance">当前的 UIStationWindow 实例</param>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(UIStationWindow), nameof(UIStationWindow.OnStationIdChange))]
    public static void UIStationWindow_OnStationIdChange_Postfix(UIStationWindow __instance) {
        bool wasLocked = __instance.event_lock;
        try {
            __instance.event_lock = true;
            // 站点变化时按实际行宽确定扩宽量，RefreshTrans 与能量条共用该值。
            StationComponent station = __instance.transport != null
                && __instance.stationId > 0 && __instance.stationId < __instance.transport.stationPool.Length
                    ? __instance.transport.stationPool[__instance.stationId]
                    : null;
            bool isModStation = IsModStation(__instance, station);
            windowSpacingX = isModStation ? GetWindowSpacing(__instance, station) : 0f;
            AdjustSliders(__instance, windowSpacingX);
            if (station == null || station.id != __instance.stationId) {
                return;
            }

            // 六层前只扩展交互站；六层后普通物流站也显示统一上限。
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

    /// <summary>
    /// 修改物流交互站的面板的高度
    /// </summary>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(UIStationWindow), nameof(UIStationWindow.RefreshTrans))]
    public static void UIStationWindow_RefreshTrans_Postfix(UIStationWindow __instance, StationComponent station) {
        if (__instance?.factory == null || station == null || station.entityId <= 0) {
            return;
        }

        bool isModStation = IsModStation(__instance, station);
        // OnStationIdChange 会在返回前先调用 RefreshTrans，这里同步刷新当前站点行扩宽量，
        // 避免首次打开或从原版物流站切换至交互站时仍沿用旧的 0 宽度。
        windowSpacingX = isModStation ? GetWindowSpacing(__instance, station) : 0f;
        RectTransform windowTrans = __instance.windowTrans;
        if (windowTrans == null) {
            return;
        }

        float originalWidth = GetOrCacheOriginal(windowOriginalWidth, windowTrans, x => x.sizeDelta.x);
        float targetWidth = originalWidth + (isModStation ? windowSpacingX : 0f);
        if (windowTrans.sizeDelta.x != targetWidth) {
            windowTrans.sizeDelta = new Vector2(targetWidth, windowTrans.sizeDelta.y);
        }

        if (!isModStation) {
            return;
        }

        if (GetInteractionStationMaxStack() <= 1) {
            // 没解锁堆叠，不调整
            return;
        }

        if (station.isStellar) {
            if (__instance.tabIndex == 1) {
                __instance.windowTrans.sizeDelta = new Vector2(targetWidth,
                    360f + 76f * station.storage.Length + 36f + 94f);
                __instance.panelDownTrans.anchoredPosition =
                    new Vector2(__instance.panelDownTrans.anchoredPosition.x, 280f);
            } else {
                __instance.windowTrans.sizeDelta = new Vector2(targetWidth,
                    360f + 76f * station.storage.Length + 36f);
                __instance.panelDownTrans.anchoredPosition =
                    new Vector2(__instance.panelDownTrans.anchoredPosition.x, 186f);
            }
        } else {
            __instance.windowTrans.sizeDelta = new Vector2(targetWidth,
                300f + 76f * station.storage.Length + 36f);
            __instance.panelDownTrans.anchoredPosition =
                new Vector2(__instance.panelDownTrans.anchoredPosition.x, 126f);
        }
    }

    /// <summary>在独立面板展开上传或下载模式菜单，两种菜单共用同一套槽位校验。</summary>
    /// <param name="storage">当前的 UIStationStorage 实例</param>
    /// <param name="upload">true 为上传菜单，false 为下载菜单</param>
    private static void ShowStorageModePopup(UIStationStorage storage, bool upload) {
        StationComponent station = storage?.station;
        PlanetFactory factory = storage?.stationWindow?.factory;
        if (station == null || factory == null) {
            return;
        }

        StationStore stationStore = new();
        if (storage.index >= 0 && storage.index < station.storage.Length) {
            stationStore = station.storage[storage.index];
        }
        ItemProto itemProto1 = LDB.items.Select(stationStore.itemId);
        ItemProto itemProto2 = LDB.items.Select(factory.entityPool[station.entityId].protoId);
        if (itemProto1 == null || itemProto2 == null) {
            return;
        }

        if (upload) {
            int mode = GetUploadMode(storage.stationWindow?.factory?.planetId ?? 0, station.entityId, storage.index);
            int first = GetUploadOption(mode, 0);
            int second = GetUploadOption(mode, 1);
            storage.optionImage0.color = first == 0 ? storage.noneSpColor
                : first == 1 ? storage.supplyColor : storage.demandColor;
            storage.optionImage1.color = second == 0 ? storage.noneSpColor
                : second == 1 ? storage.supplyColor : storage.demandColor;
            storage.optionText0.text = UploadModeText(first);
            storage.optionText1.text = UploadModeText(second);
        } else {
            // 容量弹窗无需根据当前模式读取字典，直接展示选项
            storage.optionImage0.color = storage.noneSpColor;
            storage.optionImage1.color = storage.demandColor;
            storage.optionText0.text = "关闭下载".Translate();
            storage.optionText1.text = "开启下载".Translate();
        }

        ToggleStorageModePopup(storage, upload);
    }

    /// <summary>按语言、文本、颜色与位置缓存判定是否需要重写模式按钮。</summary>
    private static void RenderStorageModeButton(StorageModeButtonView view, int mode, bool upload, Color color,
        bool active, Vector2 position) {
        if (view.GameObject.activeSelf != active) { view.GameObject.SetActive(active); }
        if (!active) { return; }

        var state = (mode, Localization.CurrentLanguageIndex, color);
        if (view.Rendered != state) {
            if (view.Label != null) {
                view.Label.text = upload ? UploadModeText(mode) : (mode == 1 ? "开启下载" : "关闭下载").Translate();
            }
            if (view.Icon != null) { view.Icon.color = color; }
            view.Rendered = state;
        }
        if (view.Rect != null && view.Rect.anchoredPosition != position) { view.Rect.anchoredPosition = position; }
        if (view.Rect != null && view.Rect.sizeDelta.y != BtnHeight) {
            view.Rect.sizeDelta = new Vector2(view.Rect.sizeDelta.x, BtnHeight);
        }
    }

    /// <summary>隐藏本行未使用的模式按钮。</summary>
    private static void HideStorageModeButton(Dictionary<UIStationStorage, StorageModeButtonView> cache,
        UIStationStorage storage) {
        if (cache.TryGetValue(storage, out StorageModeButtonView view) && view?.GameObject != null
            && view.GameObject.activeSelf) {
            view.GameObject.SetActive(false);
        }
    }

    /// <summary>按塔类型计算本行上下两个模式按钮的 Y 坐标。</summary>
    private static (float TopY, float BottomY) GetStorageModeButtonY(UIStationStorage storage) {
        RectTransform localImgRT = storage?.localSdImage?.rectTransform;
        RectTransform remoteImgRT = storage?.remoteSdImage?.rectTransform;
        if (storage?.station != null && storage.station.isStellar && localImgRT != null && remoteImgRT != null) {
            // 大塔：使用与官方按钮相同的 Y (14 / -14)
            return (localImgRT.anchoredPosition.y, remoteImgRT.anchoredPosition.y);
        }
        if (localImgRT != null) {
            // 小塔：位于官方按钮的中心，中间再留 4f 空隙（上下各 +2f）
            float centerY = localImgRT.anchoredPosition.y;
            float halfGap = (localImgRT.sizeDelta.y - BtnHeight) / 2f + 2f;
            return (centerY + halfGap, centerY - halfGap);
        }
        return (BtnYOffset, -BtnYOffset);
    }


    /// <summary>拦截原始本地物流按钮点击并复位弹窗</summary>
    /// <param name="__instance">当前的 UIStationStorage 实例</param>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(UIStationStorage), nameof(UIStationStorage.OnLocalSdButtonClick))]
    public static void UIStationStorage_OnLocalSdButtonClick_Prefix(UIStationStorage __instance) {
        HandleStationStorageSdButtonClick(__instance);
    }

    /// <summary>拦截原始远程物流按钮点击并复位弹窗</summary>
    /// <param name="__instance">当前的 UIStationStorage 实例</param>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(UIStationStorage), nameof(UIStationStorage.OnRemoteSdButtonClick))]
    public static void UIStationStorage_OnRemoteSdButtonClick_Prefix(UIStationStorage __instance) {
        HandleStationStorageSdButtonClick(__instance);
    }

    private static void HandleStationStorageSdButtonClick(UIStationStorage storage) {
        ResetStorageModePopup(storage);
    }

    // 弹窗激活时拦截选项点击
    /// <summary>拦截独立存储选项 0 点击并应用 FE 模式</summary>
    /// <param name="__instance">当前的 UIStationStorage 实例</param>
    /// <returns>是否让原版继续执行</returns>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(UIStationStorage), nameof(UIStationStorage.OnOptionButton0Click))]
    public static bool UIStationStorage_OnOptionButton0Click_Prefix(UIStationStorage __instance) {
        return HandleOptionClick(__instance, 0);
    }

    /// <summary>拦截独立存储选项 1 点击并应用 FE 模式</summary>
    /// <param name="__instance">当前的 UIStationStorage 实例</param>
    /// <returns>是否让原版继续执行</returns>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(UIStationStorage), nameof(UIStationStorage.OnOptionButton1Click))]
    public static bool UIStationStorage_OnOptionButton1Click_Prefix(UIStationStorage __instance) {
        return HandleOptionClick(__instance, 1);
    }

    /// <summary>基于 FE 弹窗逻辑处理独立面板选项点击并更新模式</summary>
    /// <param name="__instance">当前的 UIStationStorage 实例</param>
    /// <param name="idx">选项索引（0/1）</param>
    /// <returns>是否允许原始逻辑继续执行</returns>
    private static bool HandleOptionClick(UIStationStorage __instance, int idx) {
        try {
            UIStationStorage storage = __instance;
            if (!storagePopup.TryGetValue(storage, out StorageModePopup popup)) { return true; }
            if (popup.Rect == null || popup.Rect != storage.popupBoxRect || !popup.Rect.gameObject.activeSelf
                || popup.Slot != GetPopupStateKey(storage)) {
                storage.ClosePopMenu();
                return false;
            }

            StationComponent station = storage.station;
            UIStationWindow stationWindow = storage.stationWindow;
            StationStore stationStore = new StationStore();
            // 安全读取槽位数据，避免数组越界
            if (station != null && storage.index < station.storage.Length)
                stationStore = station.storage[storage.index];
            ItemProto itemProto1 = LDB.items.Select(stationStore.itemId);
            ItemProto itemProto2 = LDB.items.Select((int)stationWindow.factory.entityPool[station.entityId].protoId);
            if (itemProto1 == null || itemProto2 == null)
                return false;
            // 数据收集完成后继续，根据 popup 类型走不同逻辑
            ApplyModeOption(stationWindow.factory, station, storage.index, popup.Upload, idx);
            storage.ClosePopMenu();
            return false;// 阻止原版 OnOptionButton* 处理方法
        }
        catch (Exception ex) {
            LogError($"FE HandleOptionClick error: {ex}");
            return true;
        }
    }

    /// <summary>在独立窗口修改集装滑块时同步强化上限</summary>
    /// <param name="__instance">当前的 UIStationWindow 实例</param>
    /// <param name="value">新的滑块数值</param>
    /// <returns>是否让原始逻辑继续执行</returns>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(UIStationWindow), nameof(UIStationWindow.OnMinPilerValueChange))]
    public static bool UIStationWindow_OnMinPilerValueChange_Prefix(UIStationWindow __instance, float value) {
        if (__instance.event_lock || __instance.stationId == 0 || __instance.factory == null) {
            return false;
        }

        StationComponent station = __instance.transport?.stationPool[__instance.stationId];
        if (station == null || station.id != __instance.stationId) {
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

    /// <summary>切换独立窗口集装自动选项并刷新 UI</summary>
    /// <param name="__instance">当前的 UIStationWindow 实例</param>
    /// <returns>是否让原始逻辑继续执行</returns>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(UIStationWindow), nameof(UIStationWindow.OnTechPilerClick))]
    public static bool UIStationWindow_OnTechPilerClick_Prefix(UIStationWindow __instance) {
        if (__instance.event_lock || __instance.stationId == 0 || __instance.factory == null) {
            return false;
        }

        StationComponent station = __instance.transport?.stationPool[__instance.stationId];
        if (station == null || station.id != __instance.stationId) {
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

    /// <summary>独立物流站面板：窗口原始宽度缓存</summary>
    private static readonly Dictionary<RectTransform, float> windowOriginalWidth = [];
    /// <summary>独立物流站面板：滑块原始尺寸缓存</summary>
    private static readonly Dictionary<RectTransform, Vector2> sliderOriginalSize = [];
    /// <summary>独立物流站面板：滑块原始位置缓存</summary>
    private static readonly Dictionary<RectTransform, Vector2> sliderOriginalPosition = [];

    private static readonly Dictionary<UIStationStorage, float> storageWidth = [];
    private readonly struct StorageModePopup(RectTransform rect, float originalX, bool upload,
        (long stationEntityId, int slotIndex) slot) {
        public readonly RectTransform Rect = rect;
        public readonly float OriginalX = originalX;
        public readonly bool Upload = upload;
        public readonly (long stationEntityId, int slotIndex) Slot = slot;
    }

    private static readonly Dictionary<UIStationStorage, StorageModePopup> storagePopup = [];

    /// <summary>本行模式按钮的控件引用与上次渲染结果，渲染一致时跳过赋值。</summary>
    private sealed class StorageModeButtonView {
        public GameObject GameObject;
        public Text Label;
        public Image Icon;
        public RectTransform Rect;
        public (int Mode, int Language, Color Color)? Rendered;
    }

    /// <summary>独立物流站面板：传输模式按钮缓存</summary>
    private static readonly Dictionary<UIStationStorage, StorageModeButtonView> transferButtons = [];
    /// <summary>独立物流站面板：容量模式按钮缓存</summary>
    private static readonly Dictionary<UIStationStorage, StorageModeButtonView> capacityButtons = [];
    /// <summary>独立物流站面板：当前站点的行扩宽量，站点变化时重算。</summary>
    private static float windowSpacingX;

    private sealed class StationPilerLabelState {
        public StationPilerLabelState(string text, string stringKey, string translation, bool hasLocalizer) {
            Text = text;
            StringKey = stringKey;
            Translation = translation;
            HasLocalizer = hasLocalizer;
        }

        public string Text { get; }
        public string StringKey { get; }
        public string Translation { get; }
        public bool HasLocalizer { get; }
    }

    /// <summary>缓存原版集装上限 label 状态，用于从交互站切回原版站时恢复。</summary>
    private static readonly Dictionary<Text, StationPilerLabelState> stationPilerLabelOriginalState = [];

    private static void ApplyInteractionStationPilerLabel(UIButton techPilerButton) {
        Text text = GetStationPilerLabelText(techPilerButton);
        if (text == null) {
            return;
        }

        CacheStationPilerLabelState(text);
        Localizer localizer = text.GetComponent<Localizer>();
        if (localizer != null) {
            localizer.stringKey = "使用强化上限";
            localizer.translation = "使用强化上限".Translate();
        }
        text.text = "使用强化上限".Translate();
    }

    private static void RestoreStationPilerLabel(UIButton techPilerButton) {
        Text text = GetStationPilerLabelText(techPilerButton);
        if (text == null || !stationPilerLabelOriginalState.TryGetValue(text, out StationPilerLabelState state)) {
            return;
        }

        Localizer localizer = text.GetComponent<Localizer>();
        if (state.HasLocalizer && localizer != null) {
            localizer.stringKey = state.StringKey;
            localizer.translation = state.Translation;
        }
        text.text = state.Text;
    }

    private static Text GetStationPilerLabelText(UIButton techPilerButton) {
        Transform label = techPilerButton?.transform.Find("label");
        return label?.GetComponent<Text>();
    }

    private static void CacheStationPilerLabelState(Text text) {
        if (stationPilerLabelOriginalState.ContainsKey(text)) {
            return;
        }

        Localizer localizer = text.GetComponent<Localizer>();
        stationPilerLabelOriginalState[text] = new StationPilerLabelState(
            text.text,
            localizer?.stringKey,
            localizer?.translation,
            localizer != null
        );
    }

    /// <summary>
    /// 调整独立物流站面板中滑块控件的位置和尺寸
    /// </summary>
    /// <param name="window">物流站窗口实例</param>
    /// <param name="delta">相对原版布局增加的宽度。</param>
    private static void AdjustSliders(UIStationWindow window, float delta) {
        if (window == null) {
            return;
        }

        AdjustSliderLayout(window.maxChargePowerSlider, window.maxChargePowerValue, delta);
        AdjustSliderLayout(window.maxTripDroneSlider, window.maxTripDroneValue, delta);
        AdjustSliderLayout(window.maxTripVesselSlider, window.maxTripVesselValue, delta);
        AdjustSliderLayout(window.warperDistanceSlider, window.warperDistanceValue, delta);
        AdjustSliderLayout(window.minDeliverDroneSlider, window.minDeliverDroneValue, delta);
        AdjustSliderLayout(window.minDeliverVesselSlider, window.minDeliverVesselValue, delta);
        AdjustSliderLayout(window.maxMiningSpeedSlider, window.maxMiningSpeedValue, delta);
        AdjustSliderLayout(window.minPilerSlider, window.minPilerValue, delta);
    }

    /// <summary>按原版基准位置平移单个滑块及其数值文本。</summary>
    private static void AdjustSliderLayout(Slider slider, Component valueText, float delta) {
        RectTransform sliderRect = slider?.GetComponent<RectTransform>();
        if (sliderRect == null) {
            return;
        }

        Vector2 originalSize = GetOrCacheOriginal(sliderOriginalSize, sliderRect, x => x.sizeDelta);
        Vector2 originalPosition = GetOrCacheOriginal(sliderOriginalPosition, sliderRect, x => x.anchoredPosition);
        sliderRect.sizeDelta = new Vector2(originalSize.x + delta, originalSize.y);
        sliderRect.anchoredPosition = new Vector2(originalPosition.x + delta, originalPosition.y);

        RectTransform valueRect = valueText?.GetComponent<RectTransform>();
        if (valueRect == null) {
            return;
        }
        Vector2 originalValuePosition =
            GetOrCacheOriginal(sliderOriginalPosition, valueRect, x => x.anchoredPosition);
        valueRect.anchoredPosition = new Vector2(originalValuePosition.x + delta, originalValuePosition.y);
    }

    /// <summary>
    /// 判断窗口中的物流站是否为Mod添加的交互站
    /// </summary>
    /// <param name="window">物流站窗口</param>
    /// <param name="station">物流站组件</param>
    /// <returns>是Mod交互站返回true，否则返回false</returns>
    private static bool IsModStation(UIStationWindow window, StationComponent station) {
        // 校验窗口、工厂和实体ID的有效性
        if (window?.factory == null || station == null || station.entityId <= 0) {
            return false;
        }

        // 从实体池获取建筑ID并判断是否为交互站
        int buildingID = window.factory.entityPool[station.entityId].protoId;
        return IsInteractionStation(buildingID);
    }


    /// <summary>六层研究后普通物流站也使用统一强化上限。</summary>
    private static bool IsPilerEnhancementAvailable(PlanetFactory factory, StationComponent station) {
        if (factory == null || station == null || station.entityId <= 0) {
            return false;
        }
        return StackingManager.IsUnlocked ||
            IsInteractionStation(factory.entityPool[station.entityId].protoId);
    }

    /// <summary>写入交互站集装上限标签与滑块状态。</summary>
    private static void ApplyStationPilerUI(StationComponent station, UIButton techPilerButton,
        Slider minPilerSlider, Text minPilerValue, GameObject minPilerGroup, GameObject pilerTechGroup) {
        ApplyInteractionStationPilerLabel(techPilerButton);
        RefreshInteractionStationPilerUI(station, minPilerSlider, minPilerValue, minPilerGroup, pilerTechGroup);
    }

    /// <summary>将模式菜单放在当前槽位的两列按钮左侧，保留原版纵向排布。</summary>
    private static void ToggleStorageModePopup(UIStationStorage storage, bool upload) {
        RectTransform popup = storage.popupBoxRect;
        if (popup.gameObject.activeSelf) {
            storage.ClosePopMenu();
            return;
        }

        ResetStorageModePopup(storage);
        popup.gameObject.SetActive(true);
        float originalX = popup.anchoredPosition.x;
        RectTransform localButton = storage.localSdButton.GetComponent<RectTransform>();
        Transform parent = popup.parent;
        float buttonLeft = parent.InverseTransformPoint(
            localButton.TransformPoint(new Vector2(localButton.rect.xMin, localButton.rect.center.y))).x;
        float popupRight = parent.InverseTransformPoint(
            popup.TransformPoint(new Vector2(popup.rect.xMax, popup.rect.center.y))).x;
        popup.anchoredPosition += new Vector2(buttonLeft - ExtraSpacing - popupRight, 0f);
        storagePopup[storage] = new StorageModePopup(popup, originalX, upload, GetPopupStateKey(storage));
    }

    private static void ResetStorageModePopup(UIStationStorage storage) {
        if (storagePopup.TryGetValue(storage, out StorageModePopup popup)) {
            storagePopup.Remove(storage);
            if (popup.Rect != null) {
                popup.Rect.anchoredPosition = new Vector2(popup.OriginalX, popup.Rect.anchoredPosition.y);
            }
        }
    }

    /// <summary>按钮额外间距（像素）</summary>
    private const float ExtraSpacing = 12f;
    /// <summary>模式按钮高度</summary>
    private const float BtnHeight = 26f;
    /// <summary>按钮Y轴偏移量</summary>
    private const float BtnYOffset = 14f;
    /// <summary>读取当前行模式按钮需要的横向空间，单位为像素。</summary>
    /// <param name="storage">物流窗口中的实际槽位。</param>
    /// <returns>本地物流按钮宽度加额外间距；无槽位时为0。</returns>
    private static float GetStorageSpacing(UIStationStorage storage) {
        RectTransform button = storage?.localSdButton?.transform as RectTransform;
        return button != null ? button.sizeDelta.x + ExtraSpacing : 0f;
    }

    /// <summary>按窗口当前站点的实际槽位取得扩宽量，兼容不同数量与宽度的行。</summary>
    private static float GetWindowSpacing(UIStationWindow window, StationComponent station) {
        UIStationStorage[] rows = window.storageUIs;
        if (rows == null) { return 0f; }
        int count = Math.Min(rows.Length, station.storage.Length);
        float spacing = 0f;
        for (int i = 0; i < count; i++) { spacing = Math.Max(spacing, GetStorageSpacing(rows[i])); }
        return spacing;
    }
    private static readonly Dictionary<RectTransform, float> storageButtonOriginalX = [];

    private static void CacheStorageButtonBaseX(UIStationStorage storage) {
        if (storage == null) {
            return;
        }
        if (storage.localSdButton != null) {
            RectTransform localRect = storage.localSdButton.GetComponent<RectTransform>();
            if (localRect != null) {
                GetOrCacheOriginal(storageButtonOriginalX, localRect, x => x.anchoredPosition.x);
            }
        }
        if (storage.remoteSdButton != null) {
            RectTransform remoteRect = storage.remoteSdButton.GetComponent<RectTransform>();
            if (remoteRect != null) {
                GetOrCacheOriginal(storageButtonOriginalX, remoteRect, x => x.anchoredPosition.x);
            }
        }
    }

    private static void RestoreStorageButtonBaseX(UIStationStorage storage) {
        if (storage == null) {
            return;
        }
        if (storage.localSdButton != null) {
            RectTransform localRect = storage.localSdButton.GetComponent<RectTransform>();
            if (localRect != null && storageButtonOriginalX.TryGetValue(localRect, out float localBaseX)) {
                localRect.anchoredPosition = new Vector2(localBaseX, localRect.anchoredPosition.y);
            }
        }
        if (storage.remoteSdButton != null) {
            RectTransform remoteRect = storage.remoteSdButton.GetComponent<RectTransform>();
            if (remoteRect != null && storageButtonOriginalX.TryGetValue(remoteRect, out float remoteBaseX)) {
                remoteRect.anchoredPosition = new Vector2(remoteBaseX, remoteRect.anchoredPosition.y);
            }
        }
    }

    /// <summary>获取或缓存RectTransform的原始Vector2值</summary>
    private static Vector2 GetOrCacheOriginal(Dictionary<RectTransform, Vector2> cache, RectTransform rect,
        Func<RectTransform, Vector2> getter) {
        // 检查缓存中是否已有该RectTransform的原始值
        if (cache.TryGetValue(rect, out Vector2 value)) {
            return value;
        }

        // 首次访问时调用getter获取原始值并存入缓存
        value = getter(rect);
        cache[rect] = value;
        return value;
    }

    /// <summary>获取或缓存RectTransform的原始float值</summary>
    private static float GetOrCacheOriginal(Dictionary<RectTransform, float> cache, RectTransform rect,
        Func<RectTransform, float> getter) {
        // 检查缓存中是否已有该RectTransform的原始float值
        if (cache.TryGetValue(rect, out float value)) {
            return value;
        }

        // 首次访问时调用getter获取原始值并存入缓存
        value = getter(rect);
        cache[rect] = value;
        return value;
    }

    private static void ApplyManualPilerCount(StationComponent station, Image automaticCheck, Text valueText, float value) {
        if (automaticCheck.enabled) { return; }
        int count = Mathf.Min(Mathf.RoundToInt(value), GetInteractionStationMaxStack());
        station.pilerCount = count;
        valueText.text = count.ToString();
    }

    private static void ToggleAutomaticPilerCount(StationComponent station, Image automaticCheck) {
        automaticCheck.enabled = !automaticCheck.enabled;
        station.pilerCount = automaticCheck.enabled ? 0 : GetInteractionStationMaxStack();
    }

    /// <summary>
    /// 刷新物流交互站的集装UI显示
    /// </summary>
    /// <param name="station">物流站组件</param>
    /// <param name="minPilerSlider">集装滑块</param>
    /// <param name="minPilerValue">集装数值文本</param>
    /// <param name="minPilerGroup">集装组GameObject</param>
    /// <param name="pilerTechGroup">科技组GameObject</param>
    private static void RefreshInteractionStationPilerUI(StationComponent station, Slider minPilerSlider,
        Text minPilerValue, GameObject minPilerGroup, GameObject pilerTechGroup) {
        // 轨道采集器没有传送带端口，保留原版隐藏集装控件的状态。
        if (station.isCollector) { return; }
        int maxStack = GetInteractionStationMaxStack();
        minPilerSlider.maxValue = maxStack;

        // 获取当前集装数量，若为0（自动模式）则显示最大值
        int pilerCount = station.pilerCount;
        int showValue = pilerCount == 0 ? maxStack : pilerCount;
        minPilerSlider.value = showValue;
        minPilerValue.text = showValue.ToString();

        // 当最大堆叠数大于1时（已解锁堆叠功能），显示集装相关UI
        if (maxStack > 1) {
            minPilerGroup.SetActive(true);
            pilerTechGroup.SetActive(true);
        }
    }

    /// <summary>
    /// 从独立面板存储槽位获取弹窗状态键值
    /// </summary>
    /// <param name="storage">存储槽位</param>
    /// <returns>(实体ID, 槽位索引)元组</returns>
    private static (long stationEntityId, int slotIndex) GetPopupStateKey(UIStationStorage storage) {
        if (storage == null) {
            return (0L, -1);
        }
        long stationKey = storage.station != null
            ? GetStationKey(storage.stationWindow?.factory?.planetId ?? 0, storage.station.entityId)
            : 0L;
        return (stationKey, storage.index);
    }


    /// <summary>
    /// 切档或重导入时先将所有处于偏移态的弹窗恢复到原始坐标并收起，再清理激活标记；
    /// 保留存活 RectTransform 的原始坐标基准，防止跨存档重复累加偏移导致弹窗漂移出屏。
    /// </summary>
    internal static void ResetForSaveSwitch() {
        foreach (UIStationStorage storage in new List<UIStationStorage>(storagePopup.Keys)) {
            if (storage != null && storage.popupBoxRect != null) {
                storage.ClosePopMenu();
            }
        }
        storagePopup.Clear();

        ResetControlPanelPopups();
    }

}
