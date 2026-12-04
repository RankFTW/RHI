// Localization.cs -- RHI's UI translations (docs/localization-plan.md, issue #68).
// The English text in the code is the key: UI text is written as L("Updates") or L("Installed ReShade in {0}", name).
// A language is one flat JSON file, Languages/<code>.json: { "_language": "Français", "_translators": [...],
// "English text": "translation", ... }. Language files are embedded in RHI.exe; the ones listed in the manifest's
// "languages" are also downloaded from GitHub main (LanguageUpdateService, Languages\downloaded\) and laid over the
// embedded copy, so fixes and new languages need no new build. A file with the same name in
// %LocalAppData%\RHI\Languages\ wins over both, so translators can test without building. Anything missing, empty or broken
// falls back to English, per string. Only the UI language changes: CurrentCulture is never touched (ini / number
// parsing must not change with the language). Logs, Copy Report, names and internal values are never translated.
//
// tools/i18n.py finds L("...") / Lc("context", "...") / Plural(n, "...", "...") / N("...") calls by their literal
// arguments, so pass string literals (or N()-marked ones) to them, never $"..." or concatenations.

using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace RenoDXCommander.Services;

public static class Localization
{
    /// <summary>The built-in language (no file).</summary>
    public const string English = "en";

    /// <summary>Dev-only pseudo-language: every translatable string is accented and ~35% longer, so text that isn't
    /// wrapped yet (still plain English) and text that gets clipped both show up.</summary>
    public const string Pseudo = "qps";

    private const string ResourcePrefix = "RHI.Languages.";
    private const string TemplateName = "template";

    private static volatile IReadOnlyDictionary<string, string> _strings = new Dictionary<string, string>();
    private static readonly ConcurrentDictionary<string, byte> _formatFailures = new();

    /// <summary>The active language code ("en" when no translation is used).</summary>
    public static string Current { get; private set; } = English;

    /// <summary>True while a translation (or the pseudo-language) is active.</summary>
    public static bool IsTranslated => Current != English;

    /// <summary>Folder for drop-in language files (win over the embedded ones).</summary>
    public static string DropInFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RHI", "Languages");

    /// <summary>Language files downloaded from GitHub main (<see cref="LanguageUpdateService"/>).</summary>
    public static string DownloadedFolder => Path.Combine(DropInFolder, "downloaded");

    // ── Lookups ─────────────────────────────────────────────────────────────────────

    /// <summary>The English UI text in the active language (English when there's no translation).</summary>
    public static string L(string english)
    {
        if (Current == English || string.IsNullOrEmpty(english)) return english;
        if (Current == Pseudo) return PseudoText(english);
        return _strings.TryGetValue(english, out var t) && t.Length > 0 ? t : english;
    }

    /// <summary>The English text with <c>{0}</c>, <c>{1}</c>... placeholders, translated, then formatted.
    /// A translation whose placeholders don't fit is logged once and English is used instead.</summary>
    public static string L(string english, params object?[] args)
    {
        var text = L(english);
        return Format(english, text, args);
    }

    /// <summary>For the rare English text that needs two translations ("Off" the switch vs "Off" the mode).
    /// Key in the language file: "context|English".</summary>
    public static string Lc(string context, string english)
    {
        if (Current == English || string.IsNullOrEmpty(english)) return english;
        if (Current == Pseudo) return PseudoText(english);
        if (_strings.TryGetValue(context + "|" + english, out var t) && t.Length > 0) return t;
        return english;
    }

    /// <summary>One / many: <c>Plural(n, "1 game", "{0} games")</c>. Both forms are translated; {0} is the number.</summary>
    public static string Plural(long count, string one, string other) =>
        count == 1 ? Format(one, L(one), new object?[] { count }) : Format(other, L(other), new object?[] { count });

    /// <summary>Marks English text for the translation list without translating it here: for text that is only
    /// translated later through a variable, e.g. a value passed to <see cref="L(string)"/> at display time.</summary>
    public static string N(string english) => english;

    private static string Format(string english, string text, object?[] args)
    {
        if (args.Length == 0) return text;
        try { return string.Format(CultureInfo.CurrentCulture, text, args); }
        catch (FormatException ex)
        {
            if (!ReferenceEquals(text, english) && _formatFailures.TryAdd(english, 0))
                CrashReporter.Log($"[Localization.Format] Bad placeholders in the {Current} translation of '{english}' — {ex.Message}");
            try { return string.Format(CultureInfo.CurrentCulture, english, args); }
            catch (FormatException) { return english; }
        }
    }

    // ── Languages ───────────────────────────────────────────────────────────────────

    /// <summary>One language RHI can show.</summary>
    /// <param name="Code">File name without .json ("fr", "zh-CN"); "en" for English.</param>
    /// <param name="Name">The language's own name ("Français").</param>
    /// <param name="Percent">Share of the English strings translated (100 for English), or -1 when unknown.</param>
    /// <param name="Translators">Names from the file's "_translators" (shown in About).</param>
    public sealed record LanguageInfo(string Code, string Name, int Percent, IReadOnlyList<string> Translators);

    /// <summary>English plus every embedded and drop-in language file (the pseudo-language with unlock.txt).</summary>
    public static IReadOnlyList<LanguageInfo> Available()
    {
        var list = new List<LanguageInfo> { new(English, "English", 100, Array.Empty<string>()) };
        int total = TemplateKeys().Count;
        foreach (var code in AvailableCodes())
        {
            var file = LoadFile(code);
            if (file == null) continue;
            var template = TemplateKeys();
            int pct = total > 0 ? (int)Math.Min(100, Math.Round(100.0 * file.Strings.Count(kv => kv.Value.Length > 0 && template.Contains(kv.Key)) / total)) : -1;
            list.Add(new LanguageInfo(code, file.Name ?? code, pct, file.Translators));
        }
        if (DevUnlockService.IsUnlocked) list.Add(new LanguageInfo(Pseudo, "Pseudo (testing)", 100, Array.Empty<string>()));
        return list;
    }

    /// <summary>
    /// True for a file name that is a language code ("de", "fr", "zh-CN", "pt-BR", "sr-Latn"): a 2-3 letter language,
    /// then optional "-" parts of 2-8 letters / digits. Keeps copies and backups ("de.backup-2026-12-02", "de (old)")
    /// in the drop-in folder out of the language list.
    /// </summary>
    public static bool IsLanguageCode(string name) =>
        System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})*$");

    /// <summary>Languages that have a file (embedded or drop-in), without English.</summary>
    public static IReadOnlyList<string> AvailableCodes()
    {
        var codes = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var res in typeof(Localization).Assembly.GetManifestResourceNames())
            if (res.StartsWith(ResourcePrefix, StringComparison.Ordinal) && res.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                codes.Add(res[ResourcePrefix.Length..^5]);
        try
        {
            if (Directory.Exists(DropInFolder))
                foreach (var f in Directory.EnumerateFiles(DropInFolder, "*.json"))
                {
                    var name = Path.GetFileNameWithoutExtension(f);
                    if (IsLanguageCode(name)) codes.Add(name);
                    else CrashReporter.Log($"[Localization.AvailableCodes] Skipped '{Path.GetFileName(f)}': not named like a language code (fr.json, zh-CN.json)");
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[Localization.AvailableCodes] Drop-in folder unreadable — {ex.Message}");
        }
        try
        {
            if (Directory.Exists(DownloadedFolder))
                foreach (var f in Directory.EnumerateFiles(DownloadedFolder, "*.json"))
                    if (Path.GetFileNameWithoutExtension(f) is var name && IsLanguageCode(name)) codes.Add(name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[Localization.AvailableCodes] Downloaded languages unreadable — {ex.Message}");
        }
        codes.Remove(English); // en.json is the template, never a language
        codes.Remove(TemplateName); // the embedded copy of en.json (only for the translated %)
        codes.Remove(Pseudo);
        return codes.ToList();
    }

    /// <summary>The language to use for a saved setting: the setting if RHI has it, else Windows' language if RHI
    /// has it ("" = follow Windows), else English.</summary>
    public static string Resolve(string? setting)
    {
        var codes = AvailableCodes();
        if (!string.IsNullOrWhiteSpace(setting))
        {
            if (setting.Equals(English, StringComparison.OrdinalIgnoreCase)) return English;
            if (setting.Equals(Pseudo, StringComparison.OrdinalIgnoreCase)) return DevUnlockService.IsUnlocked ? Pseudo : English;
            var hit = codes.FirstOrDefault(c => c.Equals(setting, StringComparison.OrdinalIgnoreCase));
            if (hit != null) return hit;
            // A saved language whose file is gone: follow Windows instead
        }
        return MatchCulture(CultureInfo.CurrentUICulture, codes) ?? English;
    }

    /// <summary>Picks the file for a Windows language: exact ("pt-BR"), then Chinese script (zh-Hans → zh-CN,
    /// zh-Hant → zh-TW), then the bare language ("fr-CA" → "fr"), then any region of it ("pt" → "pt-BR").</summary>
    public static string? MatchCulture(CultureInfo culture, IReadOnlyList<string> codes)
    {
        string? Find(string c) => codes.FirstOrDefault(x => x.Equals(c, StringComparison.OrdinalIgnoreCase));
        var name = culture.Name;
        if (string.IsNullOrEmpty(name)) return null;
        if (Find(name) is { } exact) return exact;
        var lang = culture.TwoLetterISOLanguageName;
        if (lang.Equals("zh", StringComparison.OrdinalIgnoreCase))
        {
            bool traditional = name.Contains("Hant", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("-TW", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("-HK", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("-MO", StringComparison.OrdinalIgnoreCase);
            return Find(traditional ? "zh-TW" : "zh-CN") ?? Find("zh");
        }
        if (lang.Equals(English, StringComparison.OrdinalIgnoreCase)) return null;
        return Find(lang) ?? codes.FirstOrDefault(x => x.StartsWith(lang + "-", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Makes <paramref name="code"/> the active language (English, the pseudo-language or a file).
    /// UI already built keeps its text: call before building it (startup, or the first-run window's rebuild).</summary>
    public static void Use(string code)
    {
        if (code.Equals(English, StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(code))
        {
            _strings = new Dictionary<string, string>();
            Current = English;
        }
        else if (code.Equals(Pseudo, StringComparison.OrdinalIgnoreCase))
        {
            _strings = new Dictionary<string, string>();
            Current = Pseudo;
        }
        else if (LoadFile(code) is { } file)
        {
            _strings = file.Strings;
            Current = code;
        }
        else
        {
            CrashReporter.Log($"[Localization.Use] No usable file for '{code}' — English");
            _strings = new Dictionary<string, string>();
            Current = English;
        }
        _formatFailures.Clear();
        CrashReporter.Log($"[Localization.Use] UI language: {Current} ({_strings.Count} strings)");
    }

    /// <summary>Tests: use a parsed file as language <paramref name="code"/>.</summary>
    internal static void UseForTests(string code, LanguageFile file)
    {
        _strings = file.Strings;
        Current = code;
        _formatFailures.Clear();
    }

    /// <summary>Translators of every language file, for About (language name → names).
    /// Reads only _language and _translators metadata without parsing translation bodies or en.json.</summary>
    public static IReadOnlyList<(string Language, IReadOnlyList<string> Translators)> Credits()
    {
        var list = new List<(string Language, IReadOnlyList<string> Translators)>();
        foreach (var code in AvailableCodes())
        {
            var meta = LoadMetadata(code);
            if (meta is { Translators.Count: > 0 })
                list.Add((meta.Name ?? code, meta.Translators));
        }
        return list;
    }

    // ── Files ───────────────────────────────────────────────────────────────────────

    internal sealed record LanguageFile(string? Name, IReadOnlyList<string> Translators, IReadOnlyDictionary<string, string> Strings);
    private sealed record LanguageMetadata(string? Name, IReadOnlyList<string> Translators);

    private static LanguageMetadata? LoadMetadata(string code)
    {
        try
        {
            var dropIn = Path.Combine(DropInFolder, code + ".json");
            if (File.Exists(dropIn))
            {
                var parsed = ParseMetadata(File.ReadAllBytes(dropIn), dropIn);
                if (parsed != null) return parsed;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[Localization.LoadMetadata] Drop-in '{code}.json' unreadable — {ex.Message}");
        }
        LanguageMetadata? downloaded = null;
        try
        {
            var path = Path.Combine(DownloadedFolder, code + ".json");
            if (File.Exists(path)) downloaded = ParseMetadata(File.ReadAllBytes(path), "downloaded " + code + ".json");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[Localization.LoadMetadata] Downloaded '{code}.json' unreadable — {ex.Message}");
        }
        LanguageMetadata? embedded = null;
        using (var stream = typeof(Localization).Assembly.GetManifestResourceStream(ResourcePrefix + code + ".json"))
            if (stream != null)
            {
                using var ms = new MemoryStream((int)Math.Min(stream.Length, 2 * 1024 * 1024));
                stream.CopyTo(ms);
                embedded = ParseMetadata(ms.GetBuffer().AsSpan(0, (int)ms.Length), "embedded " + code + ".json");
            }
        if (downloaded == null) return embedded;
        if (embedded == null) return downloaded;
        return new LanguageMetadata(
            downloaded.Name ?? embedded.Name,
            downloaded.Translators.Count > 0 ? downloaded.Translators : embedded.Translators);
    }

    private static LanguageMetadata? ParseMetadata(ReadOnlySpan<byte> utf8, string source)
    {
        try
        {
            // Strip UTF-8 BOM if present
            if (utf8.Length >= 3 && utf8[0] == 0xEF && utf8[1] == 0xBB && utf8[2] == 0xBF)
                utf8 = utf8[3..];
            var reader = new Utf8JsonReader(utf8, new JsonReaderOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;
            string? name = null;
            var translators = new List<string>();
            bool sawName = false, sawTranslators = false;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject) break;
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                if (reader.ValueTextEquals("_language"u8))
                {
                    if (!reader.Read()) break;
                    if (reader.TokenType == JsonTokenType.String) name = reader.GetString();
                    else reader.Skip();
                    sawName = true;
                }
                else if (reader.ValueTextEquals("_translators"u8))
                {
                    if (!reader.Read()) break;
                    if (reader.TokenType == JsonTokenType.StartArray)
                    {
                        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                        {
                            if (reader.TokenType == JsonTokenType.String)
                            {
                                var s = reader.GetString()?.Trim();
                                if (!string.IsNullOrEmpty(s)) translators.Add(s);
                            }
                            else reader.Skip();
                        }
                    }
                    else reader.Skip();
                    sawTranslators = true;
                }
                else
                {
                    if (!reader.Read()) break;
                    reader.Skip();
                }
                if (sawName && sawTranslators) break;
            }
            return new LanguageMetadata(string.IsNullOrWhiteSpace(name) ? null : name.Trim(), translators);
        }
        catch (JsonException ex)
        {
            CrashReporter.Log($"[Localization.ParseMetadata] {source} isn't valid JSON — {ex.Message}");
            return null;
        }
    }

    private static LanguageFile? LoadFile(string code)
    {
        // Drop-in first (a translator's work in progress), then the copy built into RHI.exe
        try
        {
            var dropIn = Path.Combine(DropInFolder, code + ".json");
            if (File.Exists(dropIn))
            {
                var parsed = Parse(File.ReadAllText(dropIn, Encoding.UTF8), dropIn);
                if (parsed != null) return parsed;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[Localization.LoadFile] Drop-in '{code}.json' unreadable — {ex.Message}");
        }
        LanguageFile? downloaded = null;
        try
        {
            var path = Path.Combine(DownloadedFolder, code + ".json");
            if (File.Exists(path)) downloaded = Parse(File.ReadAllText(path, Encoding.UTF8), "downloaded " + code + ".json");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[Localization.LoadFile] Downloaded '{code}.json' unreadable — {ex.Message}");
        }
        LanguageFile? embedded = null;
        using (var stream = typeof(Localization).Assembly.GetManifestResourceStream(ResourcePrefix + code + ".json"))
            if (stream != null)
            {
                using var reader = new StreamReader(stream, Encoding.UTF8);
                embedded = Parse(reader.ReadToEnd(), "embedded " + code + ".json");
            }
        return Overlay(embedded, downloaded);
    }

    /// <summary>The downloaded file laid over the embedded one: its non-empty strings, name and translators win; strings
    /// only the embedded copy has stay (main's file may have dropped strings this RHI version still shows).</summary>
    internal static LanguageFile? Overlay(LanguageFile? embedded, LanguageFile? downloaded)
    {
        if (downloaded == null) return embedded;
        if (embedded == null) return downloaded;
        var strings = new Dictionary<string, string>(embedded.Strings, StringComparer.Ordinal);
        foreach (var (k, v) in downloaded.Strings)
            if (v.Length > 0 || !strings.ContainsKey(k)) strings[k] = v;
        return new LanguageFile(downloaded.Name ?? embedded.Name,
            downloaded.Translators.Count > 0 ? downloaded.Translators : embedded.Translators, strings);
    }

    /// <summary>Reads a language file. "_language" and "_translators" are information about the file (only those two:
    /// UI text may itself start with "_", e.g. "_storage_ folder deleted."); anything that isn't a string value is
    /// ignored. Null (logged) when the file isn't a JSON object.</summary>
    internal static LanguageFile? Parse(string json, string source)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                CrashReporter.Log($"[Localization.Parse] {source} isn't a JSON object — ignored");
                return null;
            }
            string? name = null;
            var translators = new List<string>();
            var strings = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (p.Name == "_language" && p.Value.ValueKind == JsonValueKind.String) name = p.Value.GetString();
                else if (p.Name == "_translators" && p.Value.ValueKind == JsonValueKind.Array)
                    translators.AddRange(p.Value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String)
                        .Select(v => v.GetString()!.Trim()).Where(s => s.Length > 0));
                else if (p.Name is not ("_language" or "_translators") && p.Value.ValueKind == JsonValueKind.String)
                    strings[p.Name] = p.Value.GetString() ?? "";
            }
            return new LanguageFile(string.IsNullOrWhiteSpace(name) ? null : name.Trim(), translators, strings);
        }
        catch (JsonException ex)
        {
            CrashReporter.Log($"[Localization.Parse] {source} isn't valid JSON — {ex.Message}");
            return null;
        }
    }

    private static IReadOnlySet<string>? _templateKeys;

    /// <summary>The strings in the English template (embedded en.json), for the translated %. Only these count, so
    /// strings RHI no longer uses don't inflate it.</summary>
    private static IReadOnlySet<string> TemplateKeys()
    {
        if (_templateKeys is { } k) return k;
        using var stream = typeof(Localization).Assembly.GetManifestResourceStream(ResourcePrefix + TemplateName + ".json");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (stream != null)
        {
            using var reader = new StreamReader(stream, Encoding.UTF8);
            if (Parse(reader.ReadToEnd(), "template") is { } t) keys.UnionWith(t.Strings.Keys);
        }
        _templateKeys = keys;
        return keys;
    }

    // ── Pseudo-language ─────────────────────────────────────────────────────────────

    private static readonly Dictionary<char, char> Accents = new()
    {
        ['a'] = 'á', ['e'] = 'é', ['i'] = 'î', ['o'] = 'ö', ['u'] = 'ü', ['c'] = 'ç', ['n'] = 'ñ', ['s'] = 'š', ['y'] = 'ý', ['z'] = 'ž',
        ['A'] = 'Å', ['E'] = 'É', ['I'] = 'Î', ['O'] = 'Ö', ['U'] = 'Ü', ['C'] = 'Ç', ['N'] = 'Ñ', ['S'] = 'Š', ['Y'] = 'Ý', ['Z'] = 'Ž',
    };

    /// <summary>"[Ŝéţţîñĝš ~~~]": accented, padded ~35%, placeholders like {0} left as they are.</summary>
    internal static string PseudoText(string english)
    {
        var sb = new StringBuilder(english.Length * 2);
        sb.Append('[');
        int depth = 0;
        foreach (var ch in english)
        {
            if (ch == '{') depth++;
            if (depth == 0 && Accents.TryGetValue(ch, out var a)) sb.Append(a); else sb.Append(ch);
            if (ch == '}' && depth > 0) depth--;
        }
        int pad = Math.Max(1, (int)Math.Ceiling(english.Length * 0.35));
        sb.Append(' ').Append('~', pad).Append(']');
        return sb.ToString();
    }
}
