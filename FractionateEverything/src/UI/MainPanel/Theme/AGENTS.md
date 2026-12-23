# UI/MainPanel/Theme — Main Panel Visual System

本目录放主面板页面的视觉骨架和主题素材。

## Files

- `CardBrowserPage.cs`：基于 `Ui.CardBrowser<T>` 组织目录、筛选、翻页与详情操作。
- `FeUiStyle.cs`：FE 主面板页面常量、矩形锚点、语义字体亮度校准与按钮卡片外观辅助。

## Rules

- 这里是 MainPanel 专用主题，不是全局通用 UI 主题。
- 页面尺寸基准仍以 Analysis 黑色内容区 `1082 x 767` 设计区为准。
- 通用控件和卡片浏览器优先使用 DSPCore 0.3.0 `Ui.*` 与 `GridDsl.*`，进度条使用 `UiProgressBar`。
