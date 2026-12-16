# UI/MainPanel/Theme — Main Panel Visual System

本目录放主面板页面的视觉骨架和主题素材。

## Files

- `CardBrowserPage.cs` 组织目录、筛选、翻页与详情操作。
- `PageLayout.cs` 补充卡片详情的无边框滚动区、进度条和文字材质。

## Rules

- 这里是 MainPanel 专用主题，不是全局通用 UI 主题。
- 页面尺寸基准仍以 Analysis 黑色内容区 `1082 x 767` 设计区为准。
- 通用卡片与页头使用 `DSPCore.UiPageLayout`，圆角素材复用卡片的 `Image.sprite`。
