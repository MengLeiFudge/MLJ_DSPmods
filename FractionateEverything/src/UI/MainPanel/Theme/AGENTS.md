# UI/MainPanel/Theme — Main Panel Visual System

本目录放主面板页面的视觉骨架和主题素材。

## Files

- `CardBrowserPage.cs` 组织目录、筛选、翻页与详情操作。

## Rules

- 这里是 MainPanel 专用主题，不是全局通用 UI 主题。
- 页面尺寸基准仍以 Analysis 黑色内容区 `1082 x 767` 设计区为准。
- 卡片、页头和无边框滚动区使用 `DSPCore.UiPageLayout`，进度条使用 `UiProgressBar`。需要单独取圆角素材时使用 `UiRoundedSpriteFactory`。
