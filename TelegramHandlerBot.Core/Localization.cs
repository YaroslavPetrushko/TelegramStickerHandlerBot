using System.Collections.Frozen;
using System.Text.Json;

namespace TelegramHandlerBot.Services;

public sealed record LocaleInfo(
    string Code,
    string Name,
    string NativeName,
    string Flag,
    int Order = 100)
{
    public string DisplayLabel => string.IsNullOrWhiteSpace(Flag)
        ? NativeName
        : $"{NativeName} {Flag}";
}

public sealed class LocalizationCatalog
{
    private readonly FrozenDictionary<string, FrozenDictionary<string, string>> _locales;

    public IReadOnlyList<LocaleInfo> AvailableLocales { get; }
    public IReadOnlyList<string> LoadErrors { get; }
    public string? SourceDirectory { get; }

    private LocalizationCatalog(
        FrozenDictionary<string, FrozenDictionary<string, string>> locales,
        IReadOnlyList<LocaleInfo> availableLocales,
        IReadOnlyList<string> loadErrors,
        string? sourceDirectory)
    {
        _locales = locales;
        AvailableLocales = availableLocales;
        LoadErrors = loadErrors;
        SourceDirectory = sourceDirectory;
    }

    public static LocalizationCatalog LoadFromDirectory(string? directory)
    {
        var errors = new List<string>();
        var locales = new Dictionary<string, FrozenDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var metaList = new List<LocaleInfo>();

        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            errors.Add($"Strings directory not found: '{directory ?? "<null>"}'.");
            return new LocalizationCatalog(
                FrozenDictionary<string, FrozenDictionary<string, string>>.Empty,
                [],
                errors,
                directory);
        }

        var files = Directory.GetFiles(directory, "*.json", SearchOption.TopDirectoryOnly)
            .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            var fileName = Path.GetFileName(file);
            var fileStem = Path.GetFileNameWithoutExtension(file);
            try
            {
                var json = File.ReadAllText(file);
                using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                });

                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    errors.Add($"{fileName}: Root JSON element must be an object.");
                    continue;
                }

                string? metaCode = null;
                string? metaName = null;
                string? metaNative = null;
                string metaFlag = string.Empty;
                int metaOrder = 100;

                if (doc.RootElement.TryGetProperty("_meta", out var metaEl) &&
                    metaEl.ValueKind == JsonValueKind.Object)
                {
                    if (metaEl.TryGetProperty("code", out var cEl) && cEl.ValueKind == JsonValueKind.String)
                        metaCode = cEl.GetString();
                    if (metaEl.TryGetProperty("name", out var nEl) && nEl.ValueKind == JsonValueKind.String)
                        metaName = nEl.GetString();
                    if (metaEl.TryGetProperty("nativeName", out var nnEl) && nnEl.ValueKind == JsonValueKind.String)
                        metaNative = nnEl.GetString();
                    if (metaEl.TryGetProperty("flag", out var fEl) && fEl.ValueKind == JsonValueKind.String)
                        metaFlag = fEl.GetString() ?? string.Empty;
                    if (metaEl.TryGetProperty("order", out var oEl) && oEl.TryGetPropertyValueAsInt(out var parsedOrder))
                        metaOrder = parsedOrder;
                }

                var code = Localization.NormalizeCode(metaCode ?? fileStem);
                var strings = new Dictionary<string, string>(StringComparer.Ordinal);

                var hasStringsObject = doc.RootElement.TryGetProperty("strings", out var stringsEl) &&
                                       stringsEl.ValueKind == JsonValueKind.Object;
                var stringsRoot = hasStringsObject ? stringsEl : doc.RootElement;

                foreach (var prop in stringsRoot.EnumerateObject())
                {
                    if (!hasStringsObject && prop.Name == "_meta")
                    {
                        continue;
                    }

                    if (prop.Value.ValueKind == JsonValueKind.String)
                    {
                        strings[prop.Name] = prop.Value.GetString() ?? string.Empty;
                    }
                }

                if (strings.Count == 0)
                {
                    errors.Add($"{fileName}: No string entries found.");
                    continue;
                }

                var displayName = !string.IsNullOrWhiteSpace(metaName) ? metaName : code.ToUpperInvariant();
                var nativeName = !string.IsNullOrWhiteSpace(metaNative) ? metaNative : displayName;

                locales[code] = strings.ToFrozenDictionary(StringComparer.Ordinal);
                metaList.RemoveAll(m => string.Equals(m.Code, code, StringComparison.OrdinalIgnoreCase));
                metaList.Add(new LocaleInfo(code, displayName, nativeName, metaFlag, metaOrder));
            }
            catch (Exception ex)
            {
                errors.Add($"{fileName}: {ex.Message}");
            }
        }

        var orderedMeta = metaList
            .OrderBy(l => l.Order)
            .ThenBy(l => l.Code, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new LocalizationCatalog(
            locales.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase),
            orderedMeta,
            errors,
            directory);
    }

    public bool IsAvailable(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return false;
        var normalized = Localization.NormalizeCode(code);
        return _locales.ContainsKey(normalized);
    }

    public string ResolveLanguageCode(string? code)
    {
        var normalized = Localization.NormalizeCode(code);
        if (_locales.ContainsKey(normalized))
            return normalized;

        if (_locales.ContainsKey(Localization.FallbackLanguageCode))
            return Localization.FallbackLanguageCode;

        if (AvailableLocales.Count > 0)
            return AvailableLocales[0].Code;

        return Localization.DefaultLanguageCode;
    }

    public string GetLocaleDisplayName(string? code)
    {
        var resolved = ResolveLanguageCode(code);
        var info = AvailableLocales.FirstOrDefault(l =>
            string.Equals(l.Code, resolved, StringComparison.OrdinalIgnoreCase));
        return info?.DisplayLabel ?? resolved.ToUpperInvariant();
    }

    public string Get(string key, string? languageCode)
    {
        var normalized = Localization.NormalizeCode(languageCode);
        if (_locales.TryGetValue(normalized, out var targetDict) &&
            targetDict.TryGetValue(key, out var targetValue))
        {
            return targetValue;
        }

        if (!string.Equals(normalized, Localization.FallbackLanguageCode, StringComparison.OrdinalIgnoreCase) &&
            _locales.TryGetValue(Localization.FallbackLanguageCode, out var fallbackDict) &&
            fallbackDict.TryGetValue(key, out var fallbackValue))
        {
            return fallbackValue;
        }

        if (!string.Equals(normalized, Localization.DefaultLanguageCode, StringComparison.OrdinalIgnoreCase) &&
            _locales.TryGetValue(Localization.DefaultLanguageCode, out var defaultDict) &&
            defaultDict.TryGetValue(key, out var defaultValue))
        {
            return defaultValue;
        }

        return $"[{key}]";
    }

    public string Format(string key, string? languageCode, params object[] args)
    {
        var template = Get(key, languageCode);
        try
        {
            return string.Format(template, args);
        }
        catch
        {
            return template;
        }
    }

    public IReadOnlyDictionary<string, string> GetAllStrings(string languageCode)
    {
        var normalized = Localization.NormalizeCode(languageCode);
        return _locales.TryGetValue(normalized, out var dict)
            ? dict
            : FrozenDictionary<string, string>.Empty;
    }
}

file static class JsonElementExtensions
{
    public static bool TryGetPropertyValueAsInt(this JsonElement element, out int value)
    {
        value = 0;
        return element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value);
    }
}

public static class Localization
{
    public const string DefaultLanguageCode = "uk";
    public const string FallbackLanguageCode = "en";

    private static readonly Lock _reloadLock = new();
    private static volatile LocalizationCatalog _catalog =
        LocalizationCatalog.LoadFromDirectory(ResolveDefaultStringsDirectory());

    public static IReadOnlyList<string> HtmlTemplateKeys { get; } =
    [
        "Welcome",
        "StickerReplyPrompt",
        "StickerNoMediaInReply",
        "SettingsTitle",
        "SubCompressionTitle",
        "SubCornersTitle",
        "SubEffectsTitle",
        "SubStaticFormatTitle",
        "SubVideoFormatTitle",
        "SubAspectRatioTitle",
        "SubLangTitle",
        "SubRemoveBgTitle",
        "UpscaleMenuTitle",
        "UpscaleReplyPrompt",
        "StatsSummary",
        "ReminderSinglePack",
        "ReminderMultiHeader",
        "ReminderMultiFooter",
        "HistoryHeader",
        "HistoryWeeklyLabel",
        "HistoryMonthlyLabel",
        "HistorySparkLabel",
        "HistoryRecentLabel"
    ];

    public static IReadOnlyList<LocaleInfo> AvailableLocales => _catalog.AvailableLocales;
    public static IReadOnlyList<string> LoadErrors => _catalog.LoadErrors;
    public static string? SourceDirectory => _catalog.SourceDirectory;

    public static void Reload(string? stringsDirectory = null)
    {
        lock (_reloadLock)
        {
            var resolvedDir = !string.IsNullOrWhiteSpace(stringsDirectory)
                ? stringsDirectory
                : ResolveDefaultStringsDirectory();
            _catalog = LocalizationCatalog.LoadFromDirectory(resolvedDir);
        }
    }

    public static string NormalizeCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return DefaultLanguageCode;

        var trimmed = code.Trim().ToLowerInvariant();
        return trimmed switch
        {
            "ua" => "uk",
            "eng" => "en",
            _ => trimmed
        };
    }

    public static string ToLanguageCode(BotLanguage lang) => lang switch
    {
        BotLanguage.UA => "uk",
        _ => "en"
    };

    public static bool IsAvailable(string? code) => _catalog.IsAvailable(code);

    public static string ResolveLanguageCode(string? code) => _catalog.ResolveLanguageCode(code);

    public static string GetLocaleDisplayName(string? code) => _catalog.GetLocaleDisplayName(code);

    public static string Get(string key, string? languageCode) => _catalog.Get(key, languageCode);

    public static string Get(string key, BotLanguage lang) => _catalog.Get(key, ToLanguageCode(lang));

    public static string Format(string key, string? languageCode, params object[] args) =>
        _catalog.Format(key, languageCode, args);

    public static string Format(string key, BotLanguage lang, params object[] args) =>
        _catalog.Format(key, ToLanguageCode(lang), args);

    public static IReadOnlyDictionary<string, string> GetAllStrings(string languageCode) =>
        _catalog.GetAllStrings(languageCode);

    private static string? ResolveDefaultStringsDirectory()
    {
        var baseStrings = Path.Combine(AppContext.BaseDirectory, "strings");
        if (HasJsonFiles(baseStrings))
            return baseStrings;

        var cwdStrings = Path.Combine(Directory.GetCurrentDirectory(), "strings");
        if (HasJsonFiles(cwdStrings))
            return cwdStrings;

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 6 && dir is not null; i++)
        {
            var candidate = Path.Combine(dir.FullName, "strings");
            if (HasJsonFiles(candidate))
                return candidate;
            dir = dir.Parent;
        }

        return baseStrings;
    }

    private static bool HasJsonFiles(string directory) =>
        Directory.Exists(directory) &&
        Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly).Any();
}
