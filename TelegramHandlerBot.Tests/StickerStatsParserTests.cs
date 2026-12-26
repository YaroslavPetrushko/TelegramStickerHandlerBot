using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TelegramHandlerBot.Services;

namespace TelegramHandlerBot.Tests;

public class StickerStatsParserTests
{
    [Fact]
    public void Parse_EnglishStickersReport_ExtractsTotalsAndMetadata()
    {
        var msg = new Message
        {
            Text = """
                Stats for sticker set [Chibi Tekken](https://t.me/addstickers/chibi_tekken):

                Usage today: 120
                Installed today: 8
                Removed today: 1

                Total usage: 12,684
                Total installed: 746
                Total removed: 29
                """
        };

        var result = StickerStatsParser.Parse(msg);

        Assert.True(result.Success);
        Assert.Equal("chibi_tekken", result.ShortName);
        Assert.Equal("Chibi Tekken", result.Title);
        Assert.Equal(12684, result.Used);
        Assert.Equal(746, result.Installed);
        Assert.Equal(29, result.Deleted);
    }

    [Fact]
    public void Parse_UkrainianStickersReport_HandlesNonBreakingSpaces()
    {
        var msg = new Message
        {
            Text = "Статистика набору наліпок [Мої Стікери](https://telegram.me/addstickers/my_pack_ua):\n\n" +
                   "Використано сьогодні: 15\n" +
                   "Встановлено сьогодні: 2\n" +
                   "Вилучено сьогодні: 0\n\n" +
                   "Усього використань: 12\u00A0684\n" +
                   "Усього встановлень: 1\u202F042\n" +
                   "Усього вилучень: 29"
        };

        var result = StickerStatsParser.Parse(msg);

        Assert.True(result.Success);
        Assert.Equal("my_pack_ua", result.ShortName);
        Assert.Equal("Мої Стікери", result.Title);
        Assert.Equal(12684, result.Used);
        Assert.Equal(1042, result.Installed);
        Assert.Equal(29, result.Deleted);
    }

    [Fact]
    public void Parse_NativeTextLinkEntity_ExtractsShortNameAndTitle()
    {
        const string title = "Tekken Pack";
        var text = $"Stats for sticker set {title}:\nTotal usage: 100\nTotal installed: 10\nTotal removed: 2";
        var msg = new Message
        {
            Text = text,
            Entities =
            [
                new MessageEntity
                {
                    Type = MessageEntityType.TextLink,
                    Offset = text.IndexOf(title, StringComparison.Ordinal),
                    Length = title.Length,
                    Url = "https://t.me/addstickers/tekken_native"
                }
            ]
        };

        var result = StickerStatsParser.Parse(msg);

        Assert.True(result.Success);
        Assert.Equal("tekken_native", result.ShortName);
        Assert.Equal(title, result.Title);
        Assert.Equal(100, result.Used);
        Assert.Equal(10, result.Installed);
        Assert.Equal(2, result.Deleted);
    }

    [Theory]
    [InlineData("/setstats cool_pack 500 40 3", "cool_pack", 500, 40, 3)]
    [InlineData("/setstats https://t.me/addstickers/link_pack 1,200 55 4", "link_pack", 1200, 55, 4)]
    public void Parse_ManualSetStats_ValidInputs(string text, string expectedName, long used, long installed, long deleted)
    {
        var result = StickerStatsParser.Parse(new Message { Text = text });

        Assert.True(result.Success);
        Assert.Equal(expectedName, result.ShortName);
        Assert.Equal(used, result.Used);
        Assert.Equal(installed, result.Installed);
        Assert.Equal(deleted, result.Deleted);
    }

    [Theory]
    [InlineData("/setstats only_two_args 10")]
    [InlineData("/setstats bad_pack abc 10 2")]
    public void Parse_ManualSetStats_InvalidInputs_ReturnFailure(string text)
    {
        var result = StickerStatsParser.Parse(new Message { Text = text });

        Assert.False(result.Success);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Theory]
    [InlineData("Hello, how are you?", false)]
    [InlineData("/settings", false)]
    [InlineData("/setstats my_pack 1 2 3", true)]
    [InlineData("Статистика набору наліпок Тест:", true)]
    [InlineData("Check https://t.me/addstickers/abc\nTotal usage: 5", true)]
    public void IsStickersRelatedMessage_ClassifiesCorrectly(string text, bool expected)
    {
        var actual = StickerStatsParser.IsStickersRelatedMessage(new Message { Text = text });
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void TryParseChannelPostReference_SupportsForwardIdAndUrls()
    {
        var forwarded = new Message
        {
            ForwardOrigin = new MessageOriginChannel
            {
                Chat = new Chat { Id = -1001234567890, Type = ChatType.Channel },
                MessageId = 99,
                Date = DateTime.UtcNow
            }
        };
        Assert.True(StickerStatsParser.TryParseChannelPostReference(forwarded, out var fwdId));
        Assert.Equal(99, fwdId);

        Assert.True(StickerStatsParser.TryParseChannelPostReference(new Message { Text = "142" }, out var directId));
        Assert.Equal(142, directId);

        Assert.True(StickerStatsParser.TryParseChannelPostReference(new Message { Text = "https://t.me/c/12345/678" }, out var privId));
        Assert.Equal(678, privId);

        Assert.True(StickerStatsParser.TryParseChannelPostReference(new Message { Text = "t.me/public_chan/42" }, out var pubId));
        Assert.Equal(42, pubId);

        Assert.False(StickerStatsParser.TryParseChannelPostReference(new Message { Text = "not a link" }, out _));
    }

    [Fact]
    public void ExtractShortName_SupportsStickerUrlEntityAndIdentifier()
    {
        Assert.Equal("from_sticker", StickerStatsParser.ExtractShortName(new Message
        {
            Sticker = new Sticker { SetName = "from_sticker" }
        }));

        Assert.Equal("from_url", StickerStatsParser.ExtractShortName(new Message
        {
            Text = "https://t.me/addstickers/from_url"
        }));

        Assert.Equal("from_entity", StickerStatsParser.ExtractShortName(new Message
        {
            Text = "Pack",
            Entities =
            [
                new MessageEntity
                {
                    Type = MessageEntityType.TextLink,
                    Offset = 0,
                    Length = 4,
                    Url = "https://telegram.me/addstickers/from_entity"
                }
            ]
        }));

        Assert.Equal("valid_pack_name", StickerStatsParser.ExtractShortName(new Message { Text = "valid_pack_name" }));
        Assert.Null(StickerStatsParser.ExtractShortName(new Message { Text = "invalid pack name with spaces" }));
    }
}
