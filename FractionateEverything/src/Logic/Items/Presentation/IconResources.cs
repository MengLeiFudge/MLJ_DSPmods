using System.IO;
using UnityEngine;

namespace FE.Logic.Items.Presentation;

/// <summary>从独立资源程序集加载图标，并为原型预加载提供共享的纹理和精灵。</summary>
internal static class IconResources {
    private const string PathPrefix = "Assets/fe/";
    private const string ResourcePrefix = "FE.Icons.";
    private const string AssemblyFileName = "FractionateEverything.Resources.dll";

    internal static void Load(string modPath) {
        var mount = DSPCore.ModResources.MountResourceAssembly(PluginInfo.PLUGIN_GUID,
            Path.Combine(modPath, AssemblyFileName), ResourcePrefix, PathPrefix);
        if (mount.IconCount == 0) { throw new InvalidDataException($"FE 资源程序集没有图标：{mount.SourcePath}。"); }
        foreach (string path in mount.IconPaths) {
            Texture2D texture = Resources.Load<Texture2D>(path);
            if (texture == null || texture.width != 80 || texture.height != 80) {
                throw new InvalidDataException($"FE 图标必须是 80×80 PNG：{path}");
            }
        }
    }
}
