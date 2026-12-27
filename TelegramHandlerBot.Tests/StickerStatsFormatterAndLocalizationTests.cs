using System.Text.RegularExpressions;
using System.Xml.Linq;
using TelegramHandlerBot.Services;

namespace TelegramHandlerBot.Tests;

public class StickerStatsFormatterAndLocalizationTests
{
    [Theory]
    [InlineData(0, "0")]
    [InlineData(999, "999")]
    [InlineData(12684, "12 684")]
    [InlineData(1234567, "1 234 567")]
    public void FormatNumber_UsesSpaceThousandsSeparator(long value, string expected)
    {
        Assert.Equal(expected, StickerStatsFormatter.FormatNumber(value));
    }

    [Theory]
    [InlineData(1972, true, "+1 972 📈")]
    [InlineData(5, false, "+5")]
    [InlineData(-12, true, "-12 📉")]
    [InlineData(0, true, "+0")]
    public void FormatDiff_FormatsSignAndOptionalEmoji(long diff, bool emoji, string expected)
    {
        Assert.Equal(expected, StickerStatsFormatter.FormatDiff(diff, emoji));
    }

    [Fact]
    public void EscapeHtml_EscapesSpecialCharacters()
    {
        Assert.Equal(string.Empty, StickerStatsFormatter.EscapeHtml(null));
        Assert.Equal(string.Empty, StickerStatsFormatter.EscapeHtml(string.Empty));
        Assert.Equal("&lt;tag attr=&quot;x&quot;&gt; &amp; ok",
            StickerStatsFormatter.EscapeHtml("<tag attr=\"x\"> & ok"));
    }

    [Fact]
    public void FormatMessage_SpecialCharactersInTitle_ProducesValidHtml()
    {
        var pack = new TrackedStickerPack
        {
            ShortName = "chibi_tekken",
            Title = "[My_Pack <2026> & *Friends*]",
            CreatedDate = new DateTime(2026, 3, 4),
            AllTimeUsed = 12684,
            AllTimeInstalled = 746,
            AllTimeDeleted = 29,
            DiffUsed = 1972,
            DiffInstalled = 91,
            DiffDeleted = 5
        };

        var html = StickerStatsFormatter.FormatMessage(pack);
        var xml = XElement.Parse($"<root>{html}</root>");

        Assert.Equal("[My_Pack <2026> & *Friends*]", xml.Element("a")?.Value);
        Assert.Contains("<b>Last stats</b>", html);
    }

    [Fact]
    public void AllHtmlLocalizationTemplates_ProduceValidHtml_InAllLoadedLocales()
    {
        Assert.Empty(Localization.LoadErrors);
        Assert.True(Localization.IsAvailable("uk"));
        Assert.True(Localization.IsAvailable("en"));
        Assert.True(Localization.AvailableLocales.Count >= 2);

        object[] escapedArgs =
        [
            StickerStatsFormatter.EscapeHtml("UA &amp; ENG"),
            StickerStatsFormatter.EscapeHtml("WebM - 3s - 1x"),
            StickerStatsFormatter.EscapeHtml("Adaptive"),
            StickerStatsFormatter.EscapeHtml("16:9"),
            StickerStatsFormatter.EscapeHtml("None"),
            StickerStatsFormatter.EscapeHtml("Enabled"),
            StickerStatsFormatter.EscapeHtml("Black"),
            StickerStatsFormatter.EscapeHtml("Crossfade"),
            StickerStatsFormatter.EscapeHtml("WebP [Trim, PNG]")
        ];

        foreach (var key in Localization.HtmlTemplateKeys)
        {
            foreach (var locale in Localization.AvailableLocales)
            {
                var rendered = Localization.Format(key, locale.Code, escapedArgs);
                var ex = Record.Exception(() => XElement.Parse($"<root>{rendered}</root>"));
                Assert.True(ex is null, $"Invalid HTML in Localization key '{key}' ({locale.Code}): {ex?.Message}\n{rendered}");
                Assert.DoesNotMatch(@"\{\d+\}", rendered);
            }
        }
    }

    [Fact]
    public void AllLocaleFiles_HaveCompleteKeyParity_AndMatchingPlaceholders()
    {
        Assert.Empty(Localization.LoadErrors);
        var baseline = Localization.GetAllStrings("en");
        Assert.NotEmpty(baseline);

        var placeholderRegex = new Regex(@"\{[0-9]+(?::[^}]+)?\}", RegexOptions.Compiled);

        foreach (var locale in Localization.AvailableLocales)
        {
            var dict = Localization.GetAllStrings(locale.Code);
            var missingKeys = baseline.Keys.Except(dict.Keys, StringComparer.Ordinal).ToList();
            var extraKeys = dict.Keys.Except(baseline.Keys, StringComparer.Ordinal).ToList();

            Assert.True(missingKeys.Count == 0,
                $"Locale '{locale.Code}' is missing keys: {string.Join(", ", missingKeys)}");
            Assert.True(extraKeys.Count == 0,
                $"Locale '{locale.Code}' has extra keys: {string.Join(", ", extraKeys)}");

            foreach (var (key, baseValue) in baseline)
            {
                var expectedPlaceholders = placeholderRegex.Matches(baseValue)
                    .Select(m => m.Value)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(v => v, StringComparer.Ordinal)
                    .ToList();
                var actualPlaceholders = placeholderRegex.Matches(dict[key])
                    .Select(m => m.Value)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(v => v, StringComparer.Ordinal)
                    .ToList();

                Assert.True(expectedPlaceholders.SequenceEqual(actualPlaceholders),
                    $"Placeholder mismatch in key '{key}' for locale '{locale.Code}': expected [{string.Join(", ", expectedPlaceholders)}], got [{string.Join(", ", actualPlaceholders)}]");
            }
        }
    }

    [Fact]
    public void LocalizationCatalog_AutoDiscoversCustomJsonLocale_FallsBackToEnglish_AndHandlesMalformedJson()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"tgbot-locales-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "en.json"), """
                {
                  "_meta": { "code": "en", "name": "English", "nativeName": "English", "flag": "🇬🇧", "order": 2 },
                  "strings": {
                    "Greeting": "Hello {0}!",
                    "FallbackOnly": "English fallback"
                  }
                }
                """);

            File.WriteAllText(Path.Combine(tempDir, "fr.json"), """
                {
                  "_meta": { "code": "fr", "name": "French", "nativeName": "Français", "flag": "🇫🇷", "order": 1 },
                  "strings": {
                    "Greeting": "Bonjour {0}!"
                  }
                }
                """);

            File.WriteAllText(Path.Combine(tempDir, "broken.json"), "{ invalid json !!!");

            var catalog = LocalizationCatalog.LoadFromDirectory(tempDir);

            Assert.Equal(["fr", "en"], catalog.AvailableLocales.Select(l => l.Code));
            Assert.Equal("Français 🇫🇷", catalog.GetLocaleDisplayName("fr"));
            Assert.Equal("Bonjour Alice!", catalog.Format("Greeting", "fr", "Alice"));
            Assert.Equal("English fallback", catalog.Get("FallbackOnly", "fr"));
            Assert.Equal("[MissingKey]", catalog.Get("MissingKey", "fr"));
            Assert.Equal("uk", Localization.NormalizeCode("ua"));
            Assert.Equal("en", Localization.NormalizeCode("eng"));
            Assert.Single(catalog.LoadErrors);
            Assert.Contains("broken.json", catalog.LoadErrors[0]);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { /* best effort */ }
        }
    }

    [Fact]
    public void CornerLabels_AndAspectRatioButton_MatchExpectedValues()
    {
        foreach (var locale in Localization.AvailableLocales.Where(l => l.Code is "uk" or "en"))
        {
            Assert.Contains("32px", Localization.Get("CornersSmall", locale.Code));
            Assert.Contains("64px", Localization.Get("CornersMedium", locale.Code));
            Assert.Contains("128px", Localization.Get("CornersLarge", locale.Code));
        }

        Assert.Contains("Пропорції", Localization.Get("BtnAspectRatio", "uk"));
    }

    [Fact]
    public void BuildSparkline_MapsSeriesAndFlatValues()
    {
        Assert.Equal(string.Empty, StickerStatsFormatter.BuildSparkline([100]));
        Assert.Equal("▄▄▄", StickerStatsFormatter.BuildSparkline([50, 50, 50]));
        Assert.Equal("▁▅█", StickerStatsFormatter.BuildSparkline([0, 50, 100]));
    }

    [Fact]
    public void ComputePeriodDelta_ComputesWeeklyAndMonthlyWindows()
    {
        var now = new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);
        var history = new List<StickerPackStatsHistory>
        {
            new() { RecordedUtc = now.AddDays(-35), Used = 100, Installed = 10, Deleted = 1 },
            new() { RecordedUtc = now.AddDays(-10), Used = 200, Installed = 25, Deleted = 2 },
            new() { RecordedUtc = now.AddDays(-2), Used = 260, Installed = 30, Deleted = 2 },
            new() { RecordedUtc = now, Used = 350, Installed = 40, Deleted = 4 }
        };

        var weekly = StickerStatsFormatter.ComputePeriodDelta(history, now, TimeSpan.FromDays(7));
        Assert.NotNull(weekly);
        Assert.Equal(150, weekly!.UsedDelta);
        Assert.Equal(15, weekly.InstalledDelta);
        Assert.Equal(2, weekly.DeletedDelta);

        var monthly = StickerStatsFormatter.ComputePeriodDelta(history, now, TimeSpan.FromDays(30));
        Assert.NotNull(monthly);
        Assert.Equal(250, monthly!.UsedDelta);
        Assert.Equal(30, monthly.InstalledDelta);
        Assert.Equal(3, monthly.DeletedDelta);
    }

    [Fact]
    public void FormatHistoryReport_ProducesValidHtml_InBothLanguages()
    {
        var now = new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);
        var pack = new TrackedStickerPack
        {
            ShortName = "chibi_pack",
            Title = "Chibi <Test> & Co",
            AllTimeUsed = 350,
            AllTimeInstalled = 40,
            AllTimeDeleted = 4
        };

        var history = new List<StickerPackStatsHistory>
        {
            new() { RecordedUtc = now.AddDays(-10), Used = 200, Installed = 25, Deleted = 2, DiffUsed = 50 },
            new() { RecordedUtc = now, Used = 350, Installed = 40, Deleted = 4, DiffUsed = 150 }
        };

        foreach (var lang in Enum.GetValues<BotLanguage>())
        {
            var fullHtml = StickerStatsFormatter.FormatHistoryReport(pack, history, lang, now);
            Assert.Null(Record.Exception(() => XElement.Parse($"<root>{fullHtml}</root>")));
            Assert.Contains("▁█", fullHtml);

            var shortHtml = StickerStatsFormatter.FormatHistoryReport(pack, [history[0]], lang, now);
            Assert.Null(Record.Exception(() => XElement.Parse($"<root>{shortHtml}</root>")));
        }
    }
}
