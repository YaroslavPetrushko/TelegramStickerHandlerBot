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
    public void AllHtmlLocalizationTemplates_ProduceValidHtml_InBothLanguages()
    {
        object[] escapedArgs =
        [
            StickerStatsFormatter.EscapeHtml("UA & ENG"),
            StickerStatsFormatter.EscapeHtml("Adaptive 3s 1x"),
            StickerStatsFormatter.EscapeHtml("None"),
            StickerStatsFormatter.EscapeHtml("Enabled"),
            StickerStatsFormatter.EscapeHtml("Black"),
            StickerStatsFormatter.EscapeHtml("Crossfade"),
            StickerStatsFormatter.EscapeHtml("WebP [Trim, 1:1, PNG]"),
            StickerStatsFormatter.EscapeHtml("16:9")
        ];

        foreach (var key in Localization.HtmlTemplateKeys)
        {
            foreach (var lang in Enum.GetValues<BotLanguage>())
            {
                var rendered = Localization.Format(key, lang, escapedArgs);
                var ex = Record.Exception(() => XElement.Parse($"<root>{rendered}</root>"));
                Assert.True(ex is null, $"Invalid HTML in Localization key '{key}' ({lang}): {ex?.Message}\n{rendered}");
            }
        }
    }
}
