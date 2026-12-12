using System;
using System.Text;

namespace FE.Utils;

/// <summary>
/// 数字、百分比和物品名称格式化辅助方法。
/// </summary>
public static partial class Utils {
    private static readonly string[] DecimalFormats = [
        "0.##", "0.###", "0.####", "0.#####", "0.######", "0.#######", "0.########", "0.#########",
    ];
    private static readonly string[] PercentFormats = [
        "0.###%", "0.####%", "0.#####%", "0.######%", "0.#######%", "0.########%", "0.#########%",
    ];
    /// <summary>
    /// 将浮点数转化为字符串，至少保留2位有效数字。
    /// </summary>
    public static string FormatF(this float value) {
        return FormatSignificant(value, DecimalFormats, 100d, "0", true);
    }

    /// <summary>
    /// 将小数转化为字符串，至少保留2位有效数字。
    /// </summary>
    public static string FormatD(this double value) {
        return FormatSignificant(value, DecimalFormats, 100d, "0", false);
    }

    /// <summary>
    /// 将浮点数转化为百分比字符串，至少保留3位有效数字。
    /// </summary>
    public static string FormatP(this float value) {
        return FormatSignificant(value, PercentFormats, 1000d, "0%", true);
    }

    /// <summary>
    /// 按有效数字位数生成格式串；float 调用仍以 Single.ToString 输出，避免先转 double 改变末位。
    /// </summary>
    private static string FormatSignificant(double value, string[] formats, double scale, string zero, bool single) {
        if (value == 0d) { return zero; }
        if (value < 0d) { return "-" + FormatSignificant(-value, formats, scale, zero, single); }
        for (int i = 0; i < formats.Length; i++, scale *= 10d) {
            if (value * scale >= 1d) {
                return single ? ((float)value).ToString(formats[i]) : value.ToString(formats[i]);
            }
        }
        return zero;
    }

    // WriteKMG 就地改写缓冲区，按线程各持一份，避免跨线程调用互相覆盖。
    [ThreadStatic]
    private static StringBuilder countSb;

    /// <summary>
    /// 将给定的数值按照游戏的WriteKMG格式化。
    /// </summary>
    public static string FormatKMG(this long count) {
        if (count >= -10000 && count <= 10000) {
            return count.ToString();
        }
        StringBuilder sb = countSb ??= new StringBuilder("                ", 16);
        sb.Length = 16;
        for (int i = 0; i < 16; i++) {
            sb[i] = ' ';
        }
        StringBuilderUtility.WriteKMG(sb, 8, count, blank: true);
        // WriteKMG 从右往左写入，两端留的都是补位空白；按有效区间一次取串，省掉 Trim 的第二次分配。
        int start = 0;
        while (start < 16 && IsKmgBlank(sb[start])) {
            start++;
        }
        int end = 16;
        while (end > start && IsKmgBlank(sb[end - 1])) {
            end--;
        }
        return sb.ToString(start, end - start);
    }

    private static bool IsKmgBlank(char c) => c == ' ' || c == '\u2009';

    /// <summary>
    /// 格式化物品/配方名称，去除多余的空格、特殊字符等。
    /// </summary>
    public static string FormatName(string s) {
        if (s == null) {
            return "null";
        }
        return s.Translate()
            .Replace(" ", "")
            .Replace(" ", "")
            .Replace(" ", "")
            .Replace("“", "")
            .Replace("”", "")
            .Replace(":", "")
            .Replace("：", "")
            .Replace("!", "")
            .Replace("-", "")
            .Replace(".", "")
            .Replace("（", "")
            .Replace("）", "");
    }
}
