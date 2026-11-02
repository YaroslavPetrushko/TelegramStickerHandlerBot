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
    // Match sticker pack link: t.me/addstickers/<name>
    private static readonly Regex AddStickersUrlRegex = new(
        @"(?:https?:\/\/)?(?:t\.me|telegram\.me)\/addstickers\/(?<name>[a-zA-Z0-9_]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Multilingual header: EN (Sticker set/pack, Stats for), UA (Набір стікерів/наліпок, Стікерпак, Статистика для), RU (Набор стикеров, Стикерпак)
    private static readonly Regex StickerSetLineRegex = new(
        @"(?:Sticker\s+(?:set|pack)|(?:Набір|Пак)\s+(?:стікерів|наліпок|стикеров)|Стікерпак|Стикерпак|Статистика\s+для)\s*[:\-—]?\s*(?<title>.+?)(?:\s*\((?<url>[^\)]+)\))?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline);

    // Section for Total / All time stats:
    // Matches "Total:", "In total:", "За весь час:", "Усього:", "Всього:", "Всего:"
    private static readonly Regex TotalSectionRegex = new(
        @"(?:^|\n)\s*(?:Total|In\s+total|За\s+весь\s+час|Усього|Всього|Загалом|Всего)\s*[:\-—]?\s*\n(?<content>[\s\S]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Metric 1: Used / Usage (EN, UA, RU)
    private static readonly Regex UsedRegex = new(
        @"(?:Total\s+usage|Total\s+used|Usage|Used|(?:Усього|Всього|Загалом|Всего)?\s*(?:використано|використань|використання|использовано|использований))\s*[:\-—]?\s*(?<val>[0-9\s,\.\u00A0\u202F\u2009]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Metric 2: Installed / Added (EN, UA, RU)
    private static readonly Regex InstalledRegex = new(
        @"(?:Total\s+installed|Total\s+installs|Installed|Installs|(?:Усього|Всього|Загалом|Всего)?\s*(?:встановлено|встановлень|встановлення|додано|установлено|установок|добавлено))\s*[:\-—]?\s*(?<val>[0-9\s,\.\u00A0\u202F\u2009]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Metric 3: Removed / Deleted (EN, UA, RU)
    private static readonly Regex RemovedRegex = new(
        @"(?:Total\s+removed|Total\s+deleted|Removed|Deleted|(?:Усього|Всього|Загалом|Всего)?\s*(?:видалено|видалень|видалення|удалено|удалений|удаление))\s*[:\-—]?\s*(?<val>[0-9\s,\.\u00A0\u202F\u2009]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Channel post URL: t.me/c/<channelId>/<messageId> or t.me/<channel>/<messageId>
    private static readonly Regex ChannelPostUrlRegex = new(
        @"(?:https?:\/\/)?(?:t\.me|telegram\.me)\/(?:c\/\d+|[a-zA-Z0-9_]+)\/(?<msgId>\d+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Checks whether an incoming message is likely a statistics report from @Stickers,
    /// forwarded from @Stickers, or contains a /setstats manual command.
    /// </summary>
    public static bool IsStickersRelatedMessage(Message message)
    {
        // 1. Forwarded from @Stickers bot
        if (message.ForwardOrigin is MessageOriginUser userOrigin &&
            userOrigin.SenderUser.Username?.Equals("Stickers", StringComparison.OrdinalIgnoreCase) == true)
        {
            return true;
        }

        if (message.ForwardFrom?.Username?.Equals("Stickers", StringComparison.OrdinalIgnoreCase) == true)
        {
            return true;
        }

        var text = (message.Text ?? message.Caption ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(text)) return false;

        // 2. Contains manual /setstats command
        if (text.StartsWith("/setstats", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // 3. Contains stickerpack header
        if (StickerSetLineRegex.IsMatch(text))
        {
            return true;
        }

        // 4. Contains sticker link and at least one metric
        var hasStickerLink = AddStickersUrlRegex.IsMatch(text) || HasAddStickersEntity(message);
        var hasUsed = UsedRegex.IsMatch(text);
        var hasInstalled = InstalledRegex.IsMatch(text);
        var hasRemoved = RemovedRegex.IsMatch(text);

        if (hasStickerLink && (hasUsed || hasInstalled || hasRemoved))
        {
            return true;
        }

        // 5. Contains all 3 metrics (Used, Installed, Removed) even without an explicit URL
        if (hasUsed && hasInstalled && hasRemoved)
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Parses stickerpack statistics from a message (forwarded from @Stickers or manual).
    /// Supports English, Ukrainian, and Russian variations, as well as multi-period reports.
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

        // 1. Extract short name from text URLs or MessageEntities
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

        // 2. Extract Title if present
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

        // 3. Extract metrics:
        // If message has a "Total" / "Усього" / "За весь час" section, search there first!
        string searchScope = text;
        var totalSectionMatch = TotalSectionRegex.Match(text);
        if (totalSectionMatch.Success)
        {
            searchScope = totalSectionMatch.Groups["content"].Value;
        }

        var usedMatch = GetBestMetricMatch(UsedRegex, searchScope, text);
        var installedMatch = GetBestMetricMatch(InstalledRegex, searchScope, text);
        var removedMatch = GetBestMetricMatch(RemovedRegex, searchScope, text);

        if (usedMatch == null || installedMatch == null || removedMatch == null)
        {
            return new ParsedStickerStats
            {
                Success = false,
                ShortName = shortName,
                Title = title,
                ErrorMessage = "Не вдалося розпізнати показники статистики (Використано / Встановлено / Видалено)."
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

    private static Match? GetBestMetricMatch(Regex regex, string sectionScope, string fullText)
    {
        // 1. Try finding in the Total section
        var match = regex.Match(sectionScope);
        if (match.Success) return match;

        // 2. If not found in section, check full text
        var allMatches = regex.Matches(fullText);
        if (allMatches.Count > 0)
        {
            // If multiple matches (e.g. Today vs Total), the last one is typically "Total"
            return allMatches[^1];
        }

        return null;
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

        if (TryParseMetric(parts[2], out var used) &&
            TryParseMetric(parts[3], out var installed) &&
            TryParseMetric(parts[4], out var deleted))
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
        // Clean out standard spaces, non-breaking spaces, thin spaces, commas, and dots
        var cleaned = raw.Trim()
            .Replace(" ", "")
            .Replace("\u00A0", "") // Non-breaking space
            .Replace("\u202F", "") // Narrow non-breaking space
            .Replace("\u2009", "") // Thin space
            .Replace(",", "")
            .Replace(".", "");

        return long.TryParse(cleaned, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
    }

    private static bool HasAddStickersEntity(Message message)
    {
        if (message.Entities == null) return false;
        foreach (var entity in message.Entities)
        {
            if (entity.Type == MessageEntityType.TextLink &&
                !string.IsNullOrEmpty(entity.Url) &&
                AddStickersUrlRegex.IsMatch(entity.Url))
            {
                return true;
            }
        }
        return false;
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

        if (int.TryParse(text, out var directId) && directId > 0)
        {
            messageId = directId;
            return true;
        }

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

        if (Regex.IsMatch(text, @"^[a-zA-Z0-9_]{3,64}$"))
        {
            return text;
        }

        return null;
    }
}
