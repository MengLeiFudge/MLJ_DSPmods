using System.Collections.Generic;
using System.Linq;
using DSPCore;

namespace FE.UI.MainPanel.Shell.Analysis;

/// <summary>将分馏主面板的可见页面接入统计窗双轴导航。</summary>
public sealed class AnalysisMainPanelWindow : UiStatWindow {
    // MainWindow 在通信资格、沙盒模式或语言变化时重建窗口，窗口内复用同一份目录。
    private IReadOnlyList<UiStatCategory> categories;

    protected override IReadOnlyList<UiStatCategory> GetCategories() =>
        categories ??= MainWindow.AnalysisPageCategories.Select(category =>
            new UiStatCategory(category.CategoryName, category.Pages.Select(page =>
                new UiStatPage(page.CategoryName, page.SubpageName, page.CreateUI, page.UpdateUI)).ToArray())).ToArray();
}
