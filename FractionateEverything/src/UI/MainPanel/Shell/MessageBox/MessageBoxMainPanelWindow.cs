using System;
using DSPCore;
using FE.Lifecycle;
using UnityEngine;

namespace FE.UI.MainPanel.Shell.MessageBox;

/// <summary>
/// 消息框风格 FE 主面板窗口壳。
/// </summary>
public class MessageBoxMainPanelWindow : UiSidebarWindow {
    // 旧版主窗口对齐新版黑色内容区 1102x787，并额外保留左侧标签区宽度。
    private const float LegacyContentWidth = 1102f;
    private const float LegacyContentHeight = 787f;
    private const float LegacyLeftNavSpan = Margin + TabWidth + Spacing;
    private const float LegacyWindowWidth = LegacyContentWidth + LegacyLeftNavSpan;
    private const float LegacyWindowHeight = LegacyContentHeight + TitleHeight;

    public static Action<MessageBoxMainPanelWindow, RectTransform> OnUICreated;
    public static Action OnUpdateUI;

    private RectTransform _windowTrans;

    public static MessageBoxMainPanelWindow CreateInstance(string name, string title = "") {
        return FeatureBootstrap.Mod.CreateWindow<MessageBoxMainPanelWindow>(name, title);
    }

    public static void DestroyInstance(MessageBoxMainPanelWindow win) {
        win?.DestroyWindow();
    }

    public override void _OnCreate() {
        base._OnCreate();
        _windowTrans = GetComponent<RectTransform>();
        _windowTrans.SetParent(UIRoot.instance.uiGame.inserterWindow.transform.parent, false);
        _windowTrans.sizeDelta = new(LegacyWindowWidth, LegacyWindowHeight);
        OnUICreated?.Invoke(this, _windowTrans);
        SetCurrentPage(0);
        OnUpdateUI?.Invoke();
    }

    public override void _OnDestroy() {
        _windowTrans = null;
        base._OnDestroy();
    }

    public override bool _OnInit() {
        if (!base._OnInit()) return false;
        _windowTrans.anchoredPosition = new(0, 0);
        return true;
    }

    public override void _OnOpen() {
        _windowTrans.sizeDelta = new(LegacyWindowWidth, LegacyWindowHeight);
    }

    protected override void _OnUpdate() {
        base._OnUpdate();
        if (VFInput.escape && !VFInput.inputing) {
            VFInput.UseEscape();
            _Close();
            return;
        }
        OnUpdateUI?.Invoke();
    }
}
