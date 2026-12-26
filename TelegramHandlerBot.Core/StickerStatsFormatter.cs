using System.Globalization;

namespace TelegramHandlerBot.Services;

public static class StickerStatsFormatter
{
    private static readonly NumberFormatInfo SpaceGroupFormat = new()
    {
        NumberGroupSeparator = " ",
        NumberDecimalDigits = 0
    };

    public static string FormatNumber(long number)
    {
        return number.ToString("N0", SpaceGroupFormat);
    }

    public static string FormatDiff(long diff, bool includeChartEmoji = true)
    {
        if (diff > 0)
        {
            var formatted = $"+{FormatNumber(diff)}";
            return includeChartEmoji ? $"{formatted} 📈" : formatted;
        }

        if (diff < 0)
        {
            var formatted = $"-{FormatNumber(Math.Abs(diff))}";
            return includeChartEmoji ? $"{formatted} 📉" : formatted;
        }

        return "+0";
    }

    public static string EscapeHtml(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return text
            .Replace("&", "&amp;")
            .Replace("<", "&lt;")
            .Replace(">", "&gt;")
            .Replace("\"", "&quot;");
    }

    public static string FormatMessage(TrackedStickerPack pack, bool includeDeletedChartEmoji = false)
    {
        var title = string.IsNullOrWhiteSpace(pack.Title) ? pack.ShortName : pack.Title;
        var safeTitle = EscapeHtml(title);
        var packLink = $"https://t.me/addstickers/{Uri.EscapeDataString(pack.ShortName)}";

        return
            $"Stickerpack: <a href=\"{packLink}\">{safeTitle}</a>\n" +
            $"Created - {pack.CreatedDate:dd.MM.yyyy}\n\n" +
            $"<b>Last stats</b>\n" +
            $"All time used: {FormatNumber(pack.AllTimeUsed)} ({FormatDiff(pack.DiffUsed, includeChartEmoji: true)})\n" +
            $"All time installed: {FormatNumber(pack.AllTimeInstalled)} ({FormatDiff(pack.DiffInstalled, includeChartEmoji: true)})\n" +
            $"All time deleted: {FormatNumber(pack.AllTimeDeleted)} ({FormatDiff(pack.DiffDeleted, includeChartEmoji: includeDeletedChartEmoji)})";
    }
}
