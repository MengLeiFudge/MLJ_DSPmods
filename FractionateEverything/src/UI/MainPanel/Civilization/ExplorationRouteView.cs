using System.Collections.Generic;
using FE.Logic.Civilization;
using UnityEngine;

namespace FE.UI.MainPanel.Civilization;

/// <summary>用原版球面线绘制已发现的固定航迹；只显示，不创建移动命令。</summary>
internal static class ExplorationRouteView {
    private static readonly List<LineGizmo> Lines = [];
    private static GalaxyData galaxy;
    private static int planetId;
    private static float nextRefresh;
    private static ExplorationMark[] snapshot;

    /// <summary>可见时同步本星球航迹；快照引用变化立即重建，否则每隔0.2秒刷新进度颜色。</summary>
    /// <param name="visible">HUD整体可见且不在全屏界面中。</param>
    public static void Update(bool visible) {
        int current = GameMain.localPlanet?.id ?? 0;
        if (!visible || current == 0 || !ExplorationManager.HasRouteChallenges) {
            if (snapshot != null || Lines.Count != 0) { Clear(); }
            return;
        }
        if (!ReferenceEquals(galaxy, GameMain.galaxy) || planetId != current) {
            Clear(); galaxy = GameMain.galaxy; planetId = current;
        }
        ExplorationMark[] marks = ExplorationManager.GetActiveMarks();
        // 快照引用未变时地点和航线都不会变化，只需按既有线段刷新进度颜色。
        bool changed = !ReferenceEquals(snapshot, marks);
        if (!changed && Time.unscaledTime < nextRefresh) { return; }
        snapshot = marks;
        nextRefresh = Time.unscaledTime + 0.2f;
        Sync(marks, current);
    }

    /// <summary>按快照对齐线段数量与端点；航迹数组写后固定只读，不复制也不修改。</summary>
    /// <param name="marks">逻辑域缓存的当前快照引用。</param>
    /// <param name="currentPlanet">本地星球ID，其他星球的航迹不绘制。</param>
    private static void Sync(ExplorationMark[] marks, int currentPlanet) {
        int index = 0;
        foreach (ExplorationMark mark in marks) {
            if (mark.PlanetId != currentPlanet
                || !ExplorationManager.TryGetChallengeRoute(mark.Id, out Vector3[] route, out int progress)) { continue; }
            for (int i = 0; i + 1 < route.Length; i++) {
                LineGizmo line = index < Lines.Count ? Lines[index] : null;
                if (line) {
                    line.startPoint = route[i]; line.endPoint = route[i + 1];
                } else {
                    line = CreateLine(route[i], route[i + 1]);
                    if (index < Lines.Count) {
                        if (Lines[index]) { Lines[index].Close(); }
                        Lines[index] = line;
                    } else { Lines.Add(line); }
                }
                line.color = i < progress ? new Color(0.25f, 0.7f, 0.4f, 0.45f)
                    : i == progress ? new Color(0.4f, 1f, 1f, 0.95f) : new Color(0.5f, 0.75f, 1f, 0.5f);
                index++;
            }
        }
        for (int i = Lines.Count - 1; i >= index; i--) {
            if (Lines[i]) { Lines[i].Close(); }
            Lines.RemoveAt(i);
        }
    }

    /// <summary>按原版球面线参数创建一条航迹段并立即显示。</summary>
    private static LineGizmo CreateLine(Vector3 start, Vector3 end) {
        LineGizmo line = LineGizmo.Create(0, start, end);
        line.autoRefresh = true; line.spherical = true; line.width = 1.2f;
        line.Open();
        return line;
    }

    /// <summary>Close后对象归原版池管理，必须丢弃引用，防止后来误开被别处复用的线。</summary>
    private static void Clear() {
        foreach (LineGizmo line in Lines) { if (line) { line.Close(); } }
        Lines.Clear(); snapshot = null; nextRefresh = 0;
    }
}
