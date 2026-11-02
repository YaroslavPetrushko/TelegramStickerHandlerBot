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
    // Match sticker pack link: (https://telegram.me/addstickers/<name>) or (https://t.me/addstickers/<name>)
    private static readonly Regex AddStickersUrlRegex = new(
        @"(?:https?:\/\/)?(?:t\.me|telegram\.me)\/addstickers\/(?<name>[a-zA-Z0-9_]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Markdown link pattern: [Title](https://.../addstickers/<name>)
    private static readonly Regex MarkdownLinkRegex = new(
        @"\[(?<title>[^\]]+)\]\((?:https?:\/\/)?(?:t\.me|telegram\.me)\/addstickers\/(?<name>[a-zA-Z0-9_]+)\)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Header pattern for Ukrainian, English, Russian
    // e.g. "Статистика набору наліпок [Sample](...):"
    // e.g. "Stats for sticker set [Sample](...):"
    private static readonly Regex HeaderPatternRegex = new(
        @"(?:Статистика\s+(?:набору\s+)?(?:наліпок|стікерів)|Stats\s+(?:for\s+)?(?:sticker\s+)?(?:set|pack)|Sticker\s+(?:set|pack)|(?:Набір|Пак)\s+(?:стікерів|наліпок|стикеров)|Стікерпак|Стикерпак|Статистика\s+для)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Specific Total/All-time Used regex (high priority)
    // Matches: "Усього використань: 12684", "Всього використано: 12 684", "Total usage: 12684"
    private static readonly Regex TotalUsedRegex = new(
        @"(?:(?:Усього|Всього|Загалом|Всего)\s+(?:використань|використано|використання|использований|использовано)|Total\s+(?:usage|used|usages))\s*[:\-—]?\s*(?<val>[0-9\s,\.\u00A0\u202F\u2009]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Specific Total/All-time Installed regex (high priority)
    // Matches: "Усього встановлень: 746", "Всього встановлено: 746", "Total installed: 746"
    private static readonly Regex TotalInstalledRegex = new(
        @"(?:(?:Усього|Всього|Загалом|Всего)\s+(?:встановлень|встановлено|встановлення|установок|установлено|додано|добавлено)|Total\s+(?:installed|installs))\s*[:\-—]?\s*(?<val>[0-9\s,\.\u00A0\u202F\u2009]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Specific Total/All-time Removed/Deleted regex (high priority)
    // Matches: "Усього вилучень: 29", "Усього видалено: 29", "Total removed: 29"
    private static readonly Regex TotalRemovedRegex = new(
        @"(?:(?:Усього|Всього|Загалом|Всего)\s+(?:вилучень|вилучено|вилучення|видалень|видалено|видалення|удалений|удалено|удаление)|Total\s+(?:removed|deleted|removals))\s*[:\-—]?\s*(?<val>[0-9\s,\.\u00A0\u202F\u2009]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // General Used regex (fallback when "Total" prefix is not explicitly on the same line)
    private static readonly Regex GeneralUsedRegex = new(
        @"(?:^|\n)\s*(?:Використано|Використань|Використання|Использовано|Использований|Usage|Used)\s*(?:сьогодні|вчора|today|yesterday)?\s*[:\-—]?\s*(?<val>[0-9\s,\.\u00A0\u202F\u2009]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // General Installed regex (fallback)
    private static readonly Regex GeneralInstalledRegex = new(
        @"(?:^|\n)\s*(?:Встановлено|Встановлень|Встановлення|Додано|Установлено|Установок|Installed|Installs)\s*(?:сьогодні|вчора|today|yesterday)?\s*[:\-—]?\s*(?<val>[0-9\s,\.\u00A0\u202F\u2009]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // General Removed regex (fallback)
    private static readonly Regex GeneralRemovedRegex = new(
        @"(?:^|\n)\s*(?:Вилучено|Вилучень|Вилучення|Видалено|Видалень|Видалення|Удалено|Удалений|Removed|Deleted)\s*(?:сьогодні|вчора|today|yesterday)?\s*[:\-—]?\s*(?<val>[0-9\s,\.\u00A0\u202F\u2009]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Section header for "Total:" or "Усього:" as a separate line block
    private static readonly Regex TotalSectionRegex = new(
        @"(?:^|\n)\s*(?:Total|In\s+total|За\s+весь\s+час|Усього|Всього|Загалом|Всего)\s*[:\-—]?\s*\n(?<content>[\s\S]+)",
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

        // 3. Contains sticker header
        if (HeaderPatternRegex.IsMatch(text))
        {
            return true;
        }

        // 4. Contains sticker link and at least one metric keyword
        var hasStickerLink = AddStickersUrlRegex.IsMatch(text) || HasAddStickersEntity(message);
        var hasMetricKeyword = TotalUsedRegex.IsMatch(text) || TotalInstalledRegex.IsMatch(text) || TotalRemovedRegex.IsMatch(text) ||
                               GeneralUsedRegex.IsMatch(text) || GeneralInstalledRegex.IsMatch(text) || GeneralRemovedRegex.IsMatch(text);

        if (hasStickerLink && hasMetricKeyword)
        {
            return true;
        }

        // 5. Contains the 3 specific total metrics
        if (TotalUsedRegex.IsMatch(text) && TotalInstalledRegex.IsMatch(text) && TotalRemovedRegex.IsMatch(text))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Parses stickerpack statistics from a message (forwarded from @Stickers or manual).
    /// Supports Ukrainian, English, and Russian variations, including exact @Stickers /packstats layout.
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

        string? shortName = null;
        string? title = null;

        // 1. Try markdown link: [Sample](https://telegram.me/addstickers/sample)
        var mdMatch = MarkdownLinkRegex.Match(text);
        if (mdMatch.Success)
        {
            title = mdMatch.Groups["title"].Value.Trim();
            shortName = mdMatch.Groups["name"].Value;
        }

        // 2. Try entities if forwarded natively from Telegram
        if (string.IsNullOrEmpty(shortName) && message.Entities != null)
        {
            foreach (var entity in message.Entities)
            {
                if (entity.Type == MessageEntityType.TextLink && !string.IsNullOrEmpty(entity.Url))
                {
                    var entityMatch = AddStickersUrlRegex.Match(entity.Url);
                    if (entityMatch.Success)
                    {
                        shortName = entityMatch.Groups["name"].Value;
                        if (string.IsNullOrEmpty(title) && entity.Offset >= 0 && entity.Offset + entity.Length <= text.Length)
                        {
                            title = text.Substring(entity.Offset, entity.Length).Trim();
                        }
                        break;
                    }
                }
            }
        }

        // 3. Try standard URL in text
        if (string.IsNullOrEmpty(shortName))
        {
            var urlMatch = AddStickersUrlRegex.Match(text);
            if (urlMatch.Success)
            {
                shortName = urlMatch.Groups["name"].Value;
            }
        }

        // 4. Try extracting title if still null
        if (string.IsNullOrEmpty(title))
        {
            var titleMatch = Regex.Match(text, @"(?:Статистика\s+набору\s+наліпок|Stats\s+for\s+sticker\s+set|Sticker\s+set|Набір\s+наліпок)[:\s]+\[?(?<t>[^\]\(\:\n]+)", RegexOptions.IgnoreCase);
            if (titleMatch.Success)
            {
                title = titleMatch.Groups["t"].Value.Trim();
            }
        }

        // 5. Extract Total metrics with highest priority (explicit "Усього / Total")
        var usedMatch = TotalUsedRegex.Match(text);
        var installedMatch = TotalInstalledRegex.Match(text);
        var removedMatch = TotalRemovedRegex.Match(text);

        // Fallback: If not matched via specific "Усього...", check if there is a separate "Total:" / "Усього:" section
        if (!usedMatch.Success || !installedMatch.Success || !removedMatch.Success)
        {
            var sectionMatch = TotalSectionRegex.Match(text);
            if (sectionMatch.Success)
            {
                var sectionText = sectionMatch.Groups["content"].Value;
                if (!usedMatch.Success) usedMatch = GeneralUsedRegex.Match(sectionText);
                if (!installedMatch.Success) installedMatch = GeneralInstalledRegex.Match(sectionText);
                if (!removedMatch.Success) removedMatch = GeneralRemovedRegex.Match(sectionText);
            }
        }

        // Fallback: General metrics from full text, taking the last non-today match
        if (!usedMatch.Success) usedMatch = GetLastGeneralMatch(GeneralUsedRegex, text);
        if (!installedMatch.Success) installedMatch = GetLastGeneralMatch(GeneralInstalledRegex, text);
        if (!removedMatch.Success) removedMatch = GetLastGeneralMatch(GeneralRemovedRegex, text);

        if (!usedMatch.Success || !installedMatch.Success || !removedMatch.Success)
        {
            return new ParsedStickerStats
            {
                Success = false,
                ShortName = shortName,
                Title = title,
                ErrorMessage = "Не вдалося розпізнати всі три підсумкові показники (Усього використань / встановлень / вилучень)."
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

    private static Match GetLastGeneralMatch(Regex regex, string text)
    {
        var matches = regex.Matches(text);
        if (matches.Count == 0) return Match.Empty;

        // Iterate backwards and find the first match that does NOT contain "сьогодні", "вчора", "today", "yesterday"
        for (int i = matches.Count - 1; i >= 0; i--)
        {
            var matchValue = matches[i].Value;
            if (!Regex.IsMatch(matchValue, @"сьогодні|вчора|today|yesterday", RegexOptions.IgnoreCase))
            {
                return matches[i];
            }
        }

        return matches[^1];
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
