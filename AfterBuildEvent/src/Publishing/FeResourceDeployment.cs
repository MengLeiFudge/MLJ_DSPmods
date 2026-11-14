using System;
using System.IO;

using static AfterBuildEvent.PathConfig;

namespace AfterBuildEvent;

static partial class AfterBuildEvent {
    /// <summary>取得 2.2 使用的图标包；存在本地 Unity 构建产物时，先同步到项目素材目录。</summary>
    /// <returns>模式 1 打包和计算器部署共用的 AssetBundle 路径。</returns>
    private static string GetFeAssetBundlePath() {
        string source = @"D:\project\unity\DSP_FEAssets\AssetBundles\StandaloneWindows64\fe";
        string path = Path.Combine(SolutionFullDir, "FractionateEverything", "Assets", "fe");
        if (File.Exists(source)) {
            File.Copy(source, path, true);
        }
        if (!File.Exists(path)) {
            throw new FileNotFoundException("缺少 FE 2.2 图标资源包，请检查 FractionateEverything/Assets/fe。", path);
        }
        return path;
    }
}
