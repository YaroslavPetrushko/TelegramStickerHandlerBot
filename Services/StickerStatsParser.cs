using System.Globalization;
using System.Text.RegularExpressions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace TelegramHandlerBot.Services;

public class ParsedStickerStats
{
    public bool Success { get; set; }
    public string? ShortName { get; set; }
    public string? Title { get; set; }
    public long Used { get; set; }
    public long Installed { get; set; }
    public long Deleted { get; set; }
    public string? ErrorMessage { get; set; }
}

public static class StickerStatsParser
{
    private static readonly Regex AddStickersUrlRegex = new(
        @"(?:https?:\/\/)?(?:t\.me|telegram\.me)\/addstickers\/(?<name>[a-zA-Z0-9_]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex UsedRegex = new(
        @"(?:Total\s+usage|Usage|Used):\s*(?<val>[0-9\s,\.]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex InstalledRegex = new(
        @"(?:Total\s+installed|Installed):\s*(?<val>[0-9\s,\.]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex RemovedRegex = new(
        @"(?:Total\s+removed|Removed|Deleted):\s*(?<val>[0-9\s,\.]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex StickerSetLineRegex = new(
        @"Sticker\s+set:\s*(?<title>.+?)(?:\s*\((?<url>[^\)]+)\))?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline);

    private static readonly Regex ChannelPostUrlRegex = new(
        @"(?:https?:\/\/)?(?:t\.me|telegram\.me)\/(?:c\/\d+|[a-zA-Z0-9_]+)\/(?<msgId>\d+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Parses stickerpack statistics from a forwarded @Stickers message or manual /setstats command.
    /// </summary>
    public static ParsedStickerStats Parse(Message message)
    {
        var text = message.Text ?? message.Caption ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return new ParsedStickerStats { Success = false, ErrorMessage = "Повідомлення не містить тексту." };
        }

        // Check for manual /setstats command: /setstats <short_name> <used> <installed> <deleted>
        if (text.TrimStart().StartsWith("/setstats", StringComparison.OrdinalIgnoreCase))
        {
            return ParseManualSetStatsCommand(text);
        }

        // 1. Try to extract short name from text URLs or MessageEntities
        string? shortName = null;
        var urlMatch = AddStickersUrlRegex.Match(text);
        if (urlMatch.Success)
        {
            shortName = urlMatch.Groups["name"].Value;
        }
        else if (message.Entities != null)
        {
            foreach (var entity in message.Entities)
            {
                if (entity.Type == MessageEntityType.TextLink && !string.IsNullOrEmpty(entity.Url))
                {
                    var entityMatch = AddStickersUrlRegex.Match(entity.Url);
                    if (entityMatch.Success)
                    {
                        shortName = entityMatch.Groups["name"].Value;
                        break;
                    }
                }
            }
        }

        // 2. Extract Title if present (e.g. Sticker set: My Pack ...)
        string? title = null;
        var setMatch = StickerSetLineRegex.Match(text);
        if (setMatch.Success)
        {
            title = setMatch.Groups["title"].Value.Trim();
            if (string.IsNullOrEmpty(shortName) && setMatch.Groups["url"].Success)
            {
                var fromUrl = AddStickersUrlRegex.Match(setMatch.Groups["url"].Value);
                if (fromUrl.Success)
                {
                    shortName = fromUrl.Groups["name"].Value;
                }
            }
        }

        // 3. Extract metrics
        var usedMatch = UsedRegex.Match(text);
        var installedMatch = InstalledRegex.Match(text);
        var removedMatch = RemovedRegex.Match(text);

        if (!usedMatch.Success || !installedMatch.Success || !removedMatch.Success)
        {
            return new ParsedStickerStats
            {
                Success = false,
                ShortName = shortName,
                Title = title,
                ErrorMessage = "Не вдалося розпізнати всі три показники (Used, Installed, Removed)."
            };
        }

        if (!TryParseMetric(usedMatch.Groups["val"].Value, out var used) ||
            !TryParseMetric(installedMatch.Groups["val"].Value, out var installed) ||
            !TryParseMetric(removedMatch.Groups["val"].Value, out var deleted))
        {
            return new ParsedStickerStats
            {
                Success = false,
                ShortName = shortName,
                Title = title,
                ErrorMessage = "Помилка конвертації числових значень статистики."
            };
        }

        return new ParsedStickerStats
        {
            Success = true,
            ShortName = shortName,
            Title = title,
            Used = used,
            Installed = installed,
            Deleted = deleted
        };
    }

    private static ParsedStickerStats ParseManualSetStatsCommand(string text)
    {
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 5)
        {
            return new ParsedStickerStats
            {
                Success = false,
                ErrorMessage = "Формат команди: /setstats <short_name> <used> <installed> <deleted>"
            };
        }

        var shortName = parts[1].Trim().TrimStart('@');
        var linkMatch = AddStickersUrlRegex.Match(shortName);
        if (linkMatch.Success)
        {
            shortName = linkMatch.Groups["name"].Value;
        }

        if (long.TryParse(parts[2].Replace(" ", "").Replace(",", ""), out var used) &&
            long.TryParse(parts[3].Replace(" ", "").Replace(",", ""), out var installed) &&
            long.TryParse(parts[4].Replace(" ", "").Replace(",", ""), out var deleted))
        {
            return new ParsedStickerStats
            {
                Success = true,
                ShortName = shortName,
                Used = used,
                Installed = installed,
                Deleted = deleted
            };
        }

        return new ParsedStickerStats
        {
            Success = false,
            ErrorMessage = "Некоректні числові параметри у команді /setstats."
        };
    }

    private static bool TryParseMetric(string raw, out long result)
    {
        // Remove spaces, non-breaking spaces, commas, points
        var cleaned = raw.Trim()
            .Replace(" ", "")
            .Replace("\u00A0", "")
            .Replace(",", "")
            .Replace(".", "");

        return long.TryParse(cleaned, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
    }

    /// <summary>
    /// Parses a channel post reference from:
    /// 1. Forwarded channel message (MessageOriginChannel)
    /// 2. Direct numeric MessageId (e.g. "142")
    /// 3. Telegram channel post link (e.g. "https://t.me/c/12345/142" or "t.me/channel/142")
    /// </summary>
    public static bool TryParseChannelPostReference(Message message, out int messageId)
    {
        messageId = 0;

        // 1. Check if the message is forwarded from a channel
        if (message.ForwardOrigin is MessageOriginChannel channelOrigin)
        {
            messageId = channelOrigin.MessageId;
            return true;
        }

        var text = (message.Text ?? message.Caption ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        // 2. Direct integer MessageId
        if (int.TryParse(text, out var directId) && directId > 0)
        {
            messageId = directId;
            return true;
        }

        // 3. Link to channel post
        var urlMatch = ChannelPostUrlRegex.Match(text);
        if (urlMatch.Success && int.TryParse(urlMatch.Groups["msgId"].Value, out var linkId) && linkId > 0)
        {
            messageId = linkId;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Extracts stickerpack short name from a sticker, URL, or plain text name.
    /// </summary>
    public static string? ExtractShortName(Message message)
    {
        if (message.Sticker != null && !string.IsNullOrEmpty(message.Sticker.SetName))
        {
            return message.Sticker.SetName;
        }

        var text = (message.Text ?? message.Caption ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var match = AddStickersUrlRegex.Match(text);
        if (match.Success)
        {
            return match.Groups["name"].Value;
        }

        // Check text links in entities
        if (message.Entities != null)
        {
            foreach (var entity in message.Entities)
            {
                if (entity.Type == MessageEntityType.TextLink && !string.IsNullOrEmpty(entity.Url))
                {
                    var entityMatch = AddStickersUrlRegex.Match(entity.Url);
                    if (entityMatch.Success)
                    {
                        return entityMatch.Groups["name"].Value;
                    }
                }
            }
        }

        // If user typed just alphanumeric identifier
        if (Regex.IsMatch(text, @"^[a-zA-Z0-9_]{3,64}$"))
        {
            return text;
        }

        return null;
    }
}
