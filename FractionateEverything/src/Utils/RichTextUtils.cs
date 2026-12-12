using System.Collections.Generic;
using UnityEngine;

namespace FE.Utils;

/// <summary>
/// 富文本颜色、字号与数值显示辅助方法。
/// </summary>
public static partial class Utils {
    // Blue/Red/Orange 等值取自 DSP UIItemTip 富文本色码，不是 Text.color 本体。
    public static Color Gray = new(150 / 255f, 150 / 255f, 150 / 255f, 255 / 255f);
    public static Color Gray2 = new(255 / 255f, 255 / 255f, 255 / 255f, 102 / 255f);//UX使用的颜色
    public static Color Gray3 = new(178 / 255f, 178 / 255f, 178 / 255f, 168 / 255f);//UX使用的颜色
    public static Color White = new(0xE0 / 255f, 0xE0 / 255f, 0xE0 / 255f, 0xB7 / 255f);
    public static Color Green = new(0x60 / 255f, 0xC0 / 255f, 0x00 / 255f, 0xCC / 255f);
    public static Color Blue = new(0x61 / 255f, 0xD8 / 255f, 0xFF / 255f, 0xB8 / 255f);
    public static Color Purple = new(0xB0 / 255f, 0x60 / 255f, 0xC0 / 255f, 0xB7 / 255f);
    public static Color Red = new(0xFF / 255f, 0x5D / 255f, 0x4C / 255f, 0xB7 / 255f);
    public static Color Orange = new(0xFD / 255f, 0x96 / 255f, 0x5E / 255f, 0xCC / 255f);
    public static Color Gold = new(0xE0 / 255f, 0xB0 / 255f, 0x00 / 255f, 0xCC / 255f);

    private const string HexDigits = "0123456789ABCDEF";

    // 常用色一次性缓存开标签，UI 刷新时只需拼一次字符串；其他颜色走即时计算。
    private static readonly Dictionary<Color, string> colorPrefixes = BuildColorPrefixes();

    private static Dictionary<Color, string> BuildColorPrefixes() {
        Color[] palette = [Gray, Gray2, Gray3, White, Green, Blue, Purple, Red, Orange, Gold];
        var prefixes = new Dictionary<Color, string>(palette.Length);
        foreach (Color color in palette) {
            prefixes[color] = $"<color={ToHexRgba(color)}>";
        }
        return prefixes;
    }

    /// <summary>
    /// 为字符串添加指定颜色的富文本标签。
    /// </summary>
    public static string WithColor(this string s, Color color) {
        return (colorPrefixes.TryGetValue(color, out string prefix) ? prefix : $"<color={ToHexRgba(color)}>") + s + "</color>";
    }

    // 直接拼字符句柄，避免每次刷新都做四次 byte 装箱与格式串解析。
    private static string ToHexRgba(Color color) {
        char[] hex = new char[9];
        hex[0] = '#';
        WriteByte(hex, 1, (byte)(color.r * 255));
        WriteByte(hex, 3, (byte)(color.g * 255));
        WriteByte(hex, 5, (byte)(color.b * 255));
        WriteByte(hex, 7, (byte)(color.a * 255));
        return new string(hex);
    }

    private static void WriteByte(char[] hex, int offset, byte value) {
        hex[offset] = HexDigits[value >> 4];
        hex[offset + 1] = HexDigits[value & 0xF];
    }

    /// <summary>
    /// 根据颜色档位为字符串添加对应富文本颜色。
    /// </summary>
    public static string WithColor(this string s, int colorIdx) {
        return colorIdx switch {
            <= 0 => s.WithColor(Gray),
            1 => s.WithColor(White),
            2 => s.WithColor(Green),
            3 => s.WithColor(Blue),
            4 => s.WithColor(Purple),
            5 => s.WithColor(Red),
            6 => s.WithColor(Orange),
            >= 7 => s.WithColor(Gold),
        };
    }

    /// <summary>
    /// 根据物品价值为字符串添加对应颜色的富文本标签。
    /// </summary>
    public static string WithColor(this string s, float itemValue) {
        return itemValue switch {
            <= 5 => s.WithColor(Gray),
            <= 20 => s.WithColor(White),
            <= 100 => s.WithColor(Green),
            <= 500 => s.WithColor(Blue),
            <= 2500 => s.WithColor(Purple),
            <= 10000 => s.WithColor(Red),
            <= 100000 => s.WithColor(Orange),
            _ => s.WithColor(Gold)
        };
    }
}
