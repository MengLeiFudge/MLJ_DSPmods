using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using LocalizationTable = DSPCore.LocalizationTable;

namespace FE.Utils;

/// <summary>
/// 从嵌入资源统一注册万物分馏的五语翻译。
/// </summary>
public static partial class Utils {
    /// <summary>FE 提供译文的游戏语言代码；德语和日语使用数字 LCID。</summary>
    private static readonly string[] TranslationLanguages = ["enUS", "zhCN", "frFR", "1031", "1041"];
    /// <summary>依赖检查插件和主插件共用资源，只向 DSPCore 注册一次。</summary>
    private static bool translationsLoaded;

    /// <summary>
    /// 在 Awake 阶段读取 Locale/translations.json，逐条注册；缺失译文回退英文并记录错误。
    /// 没有英文时保留其他有效译文，没有可用译文的词条单独跳过。
    /// </summary>
    public static void LoadTranslationsFromJson() {
        if (translationsLoaded) { return; }
        const string resourceName = "FE.Locale.translations.json";
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
        if (stream == null) {
            LogError($"Embedded resource '{resourceName}' not found.");
            return;
        }
        using var reader = new StreamReader(stream, Encoding.UTF8);
        Dictionary<string, Dictionary<string, string>> table;
        try {
            table = TranslationJsonParser.Parse(reader.ReadToEnd());
        }
        catch (FormatException ex) {
            LogError($"Failed to load {resourceName}: {ex.Message}");
            return;
        }
        int registeredCount = 0;
        foreach (var entry in table) {
            if (string.IsNullOrWhiteSpace(entry.Key)) {
                LogError("Skipping translation with an empty key.");
                continue;
            }
            // 直接复用解析出的字典：LocalizationTable.Register 只逐条复制文本，不保留也不改写这个对象。
            Dictionary<string, string> translations = entry.Value;
            bool hasEnglish = translations.TryGetValue("enUS", out string english) && !string.IsNullOrWhiteSpace(english);
            foreach (string language in TranslationLanguages) {
                if (!translations.TryGetValue(language, out string text) || string.IsNullOrWhiteSpace(text)) {
                    LogError($"Translation '{entry.Key}' has no {language} text; "
                             + (hasEnglish ? "using enUS fallback." : "no enUS fallback is available; skipping this language."));
                    if (!hasEnglish) {
                        translations.Remove(language);
                        continue;
                    }
                    translations[language] = english;
                }
            }
            List<string> unsupported = null;
            foreach (string language in translations.Keys) {
                if (Array.IndexOf(TranslationLanguages, language) < 0) {
                    LogError($"Translation '{entry.Key}' contains unsupported language '{language}'; ignoring this language.");
                    (unsupported ??= []).Add(language);
                }
            }
            if (unsupported != null) {
                foreach (string language in unsupported) {
                    translations.Remove(language);
                }
            }
            if (translations.Count == 0) { continue; }
            ValidateTranslationPlaceholders(entry.Key, translations);
            LocalizationTable.Register(entry.Key, translations, PluginInfo.PLUGIN_GUID);
            registeredCount++;
        }
        translationsLoaded = true;
        LogInfo($"Loaded {registeredCount} of {table.Count} translations from {resourceName}");
    }

    private static void ValidateTranslationPlaceholders(string key, Dictionary<string, string> translations) {
        string referenceLanguage = translations.ContainsKey("enUS") ? "enUS" : null;
        if (referenceLanguage == null) {
            foreach (string lang in translations.Keys) {
                referenceLanguage = lang;
                break;
            }
        }
        if (referenceLanguage == null) {
            return;
        }
        if (!TryCollectFormatMask(translations[referenceLanguage], out ulong referenceMask)) {
            LogWarning($"Translation '{key}' ({referenceLanguage}) contains malformed '{{' or '}}' format braces.");
            return;
        }
        foreach (var pair in translations) {
            if (pair.Key == referenceLanguage) {
                continue;
            }
            if (!TryCollectFormatMask(pair.Value, out ulong mask)) {
                LogWarning($"Translation '{key}' ({pair.Key}) contains malformed '{{' or '}}' format braces.");
            } else if (mask != referenceMask) {
                LogWarning($"Translation '{key}' ({pair.Key}) format placeholders do not match {referenceLanguage}.");
            }
        }
    }

    private static bool TryCollectFormatMask(string text, out ulong mask) {
        mask = 0UL;
        if (string.IsNullOrEmpty(text)) {
            return true;
        }
        int length = text.Length;
        int i = 0;
        while (i < length) {
            char ch = text[i];
            if (ch == '{') {
                if (i + 1 < length && text[i + 1] == '{') {
                    i += 2;
                    continue;
                }
                int close = i + 1;
                int indexValue = 0;
                bool hasDigit = false;
                while (close < length && text[close] >= '0' && text[close] <= '9') {
                    hasDigit = true;
                    indexValue = indexValue * 10 + (text[close] - '0');
                    if (indexValue >= 64) {
                        return false;
                    }
                    close++;
                }
                if (!hasDigit) {
                    return false;
                }
                if (close < length && (text[close] == ',' || text[close] == ':')) {
                    close++;
                    while (close < length && text[close] != '}') {
                        if (text[close] == '{') {
                            return false;
                        }
                        close++;
                    }
                }
                if (close >= length || text[close] != '}') {
                    return false;
                }
                mask |= 1UL << indexValue;
                i = close + 1;
            } else if (ch == '}') {
                if (i + 1 < length && text[i + 1] == '}') {
                    i += 2;
                    continue;
                }
                return false;
            } else {
                i++;
            }
        }
        return true;
    }
}
