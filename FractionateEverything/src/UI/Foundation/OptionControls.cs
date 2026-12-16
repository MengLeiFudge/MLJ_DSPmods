using System;
using DSPCore;

namespace FE.UI.Foundation;

/// <summary>将 DSPCore 设置项绑定到分馏窗口，随窗口释放设置订阅。</summary>
internal static class OptionControls {
    internal static LayoutLeaf CheckBox(UiWindow window, OptionEntry<bool> option, string label,
        (int, int) pos, (int, int)? span = null, string objectName = "checkbox-node", Action onChanged = null) {
        return GridDsl.CheckBoxNode(option.Value, label, pos: pos, span: span, objectName: objectName, onBuilt: box => {
            box.OnChecked += () => option.Value = box.Checked;
            option.Changed += Refresh;
            window.OnFree += () => option.Changed -= Refresh;

            void Refresh(bool value) {
                box.Checked = value;
                onChanged?.Invoke();
            }
        });
    }
}
