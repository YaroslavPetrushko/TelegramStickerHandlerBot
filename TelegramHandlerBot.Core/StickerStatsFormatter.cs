using System.Globalization;
using System.Text;

namespace TelegramHandlerBot.Services;

public sealed record PeriodDelta(
    long UsedDelta,
    long InstalledDelta,
    long DeletedDelta,
    int SnapshotsCount,
    TimeSpan ActualSpan);

public static class StickerStatsFormatter
{
    private const string SparklineChars = "▁▂▃▄▅▆▇█";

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

    public static string BuildSparkline(IReadOnlyList<long> values)
    {
        if (values.Count < 2)
            return string.Empty;

        long min = values[0];
        long max = values[0];
        for (int i = 1; i < values.Count; i++)
        {
            if (values[i] < min) min = values[i];
            if (values[i] > max) max = values[i];
        }

        if (min == max)
            return new string('▄', values.Count);

        double range = max - min;
        var sb = new StringBuilder(values.Count);
        foreach (var v in values)
        {
            int idx = (int)Math.Round((v - min) / range * (SparklineChars.Length - 1));
            idx = Math.Clamp(idx, 0, SparklineChars.Length - 1);
            sb.Append(SparklineChars[idx]);
        }

        return sb.ToString();
    }

    public static PeriodDelta? ComputePeriodDelta(
        IReadOnlyList<StickerPackStatsHistory> chronologicalHistory,
        DateTime nowUtc,
        TimeSpan window)
    {
        if (chronologicalHistory.Count < 2)
            return null;

        var latest = chronologicalHistory[^1];
        var cutoff = nowUtc - window;

        int baselineIdx = -1;
        for (int i = 0; i < chronologicalHistory.Count - 1; i++)
        {
            if (chronologicalHistory[i].RecordedUtc <= cutoff)
                baselineIdx = i;
            else
                break;
        }

        if (baselineIdx < 0)
            baselineIdx = 0;

        var baseline = chronologicalHistory[baselineIdx];
        if (ReferenceEquals(baseline, latest))
            return null;

        var snapshotsInSpan = chronologicalHistory.Count - baselineIdx;
        return new PeriodDelta(
            latest.Used - baseline.Used,
            latest.Installed - baseline.Installed,
            latest.Deleted - baseline.Deleted,
            snapshotsInSpan,
            latest.RecordedUtc - baseline.RecordedUtc);
    }

    public static string FormatHistoryReport(
        TrackedStickerPack pack,
        IReadOnlyList<StickerPackStatsHistory> chronologicalHistory,
        BotLanguage lang,
        DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        var title = string.IsNullOrWhiteSpace(pack.Title) ? pack.ShortName : pack.Title;
        var safeTitle = EscapeHtml(title);
        var packLink = $"https://t.me/addstickers/{Uri.EscapeDataString(pack.ShortName)}";

        var sb = new StringBuilder();
        if (lang == BotLanguage.UA)
        {
            sb.AppendLine($"📈 <b>Історія та тренди:</b> <a href=\"{packLink}\">{safeTitle}</a>");
            sb.AppendLine($"• Збережених знімків: <code>{chronologicalHistory.Count}</code>");
            sb.AppendLine($"• Поточні: Used <b>{FormatNumber(pack.AllTimeUsed)}</b> · Installed <b>{FormatNumber(pack.AllTimeInstalled)}</b> · Deleted <b>{FormatNumber(pack.AllTimeDeleted)}</b>");
        }
        else
        {
            sb.AppendLine($"📈 <b>Stats History &amp; Trends:</b> <a href=\"{packLink}\">{safeTitle}</a>");
            sb.AppendLine($"• Saved snapshots: <code>{chronologicalHistory.Count}</code>");
            sb.AppendLine($"• Current: Used <b>{FormatNumber(pack.AllTimeUsed)}</b> · Installed <b>{FormatNumber(pack.AllTimeInstalled)}</b> · Deleted <b>{FormatNumber(pack.AllTimeDeleted)}</b>");
        }

        if (chronologicalHistory.Count < 2)
        {
            sb.AppendLine();
            sb.Append(lang == BotLanguage.UA
                ? "ℹ️ Для побудови трендів потрібно щонайменше 2 записані оновлення статистики. Перешліть звіт від @Stickers, щоб накопичити історію."
                : "ℹ️ At least 2 recorded stats updates are needed to calculate trends. Forward @Stickers reports to build history.");
            return sb.ToString();
        }

        var weekly = ComputePeriodDelta(chronologicalHistory, now, TimeSpan.FromDays(7));
        var monthly = ComputePeriodDelta(chronologicalHistory, now, TimeSpan.FromDays(30));

        if (weekly is not null)
        {
            sb.AppendLine();
            var label = lang == BotLanguage.UA ? "📅 <b>За 7 днів (тиждень):</b>" : "📅 <b>7-Day (Weekly) Growth:</b>";
            sb.AppendLine(label);
            sb.AppendLine($"• Used: {FormatDiff(weekly.UsedDelta)} · Installed: {FormatDiff(weekly.InstalledDelta)} · Deleted: {FormatDiff(weekly.DeletedDelta, false)}");
        }

        if (monthly is not null)
        {
            sb.AppendLine();
            var label = lang == BotLanguage.UA ? "🗓 <b>За 30 днів (місяць):</b>" : "🗓 <b>30-Day (Monthly) Growth:</b>";
            sb.AppendLine(label);
            sb.AppendLine($"• Used: {FormatDiff(monthly.UsedDelta)} · Installed: {FormatDiff(monthly.InstalledDelta)} · Deleted: {FormatDiff(monthly.DeletedDelta, false)}");
        }

        var sparkValues = chronologicalHistory
            .Skip(Math.Max(0, chronologicalHistory.Count - 12))
            .Select(h => h.Used)
            .ToList();
        var sparkline = BuildSparkline(sparkValues);
        if (!string.IsNullOrEmpty(sparkline))
        {
            sb.AppendLine();
            var sparkLabel = lang == BotLanguage.UA ? "📊 <b>Тренд Used:</b>" : "📊 <b>Used Trend:</b>";
            sb.AppendLine($"{sparkLabel} <code>{sparkline}</code>");
        }

        sb.AppendLine();
        sb.AppendLine(lang == BotLanguage.UA ? "🕒 <b>Останні знімки:</b>" : "🕒 <b>Recent snapshots:</b>");
        var recent = chronologicalHistory
            .Reverse()
            .Take(5)
            .ToList();
        foreach (var entry in recent)
        {
            sb.AppendLine($"• <code>{entry.RecordedUtc:dd.MM}</code>: {FormatNumber(entry.Used)} ({FormatDiff(entry.DiffUsed, false)}) · +{FormatNumber(entry.Installed)} inst");
        }

        return sb.ToString().TrimEnd();
    }
}
