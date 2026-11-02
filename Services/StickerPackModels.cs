namespace TelegramHandlerBot.Services;

public enum StatsUpdateInterval
{
    Manual = 0,
    Daily = 1,
    MonthlyFirstDay = 2,
    CustomHours = 3
}

public class UserChannelConfig
{
    public long UserId { get; set; }
    public long ChannelId { get; set; }
    public string ChannelTitle { get; set; } = string.Empty;
    public StatsUpdateInterval UpdateInterval { get; set; } = StatsUpdateInterval.Daily;
    public int CustomIntervalHours { get; set; } = 24;
    public DateTime? LastGlobalSyncUtc { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public class TrackedStickerPack
{
    public long Id { get; set; }
    public long OwnerUserId { get; set; }
    public string ShortName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public long? ChannelId { get; set; }
    public int? ChannelMessageId { get; set; }

    public StatsUpdateInterval UpdateInterval { get; set; } = StatsUpdateInterval.Daily;
    public int CustomIntervalHours { get; set; } = 24;
    public DateTime? NextReminderUtc { get; set; }
    public DateTime? LastReminderSentUtc { get; set; }

    // Stats
    public long AllTimeUsed { get; set; }
    public long AllTimeInstalled { get; set; }
    public long AllTimeDeleted { get; set; }

    // Diffs
    public long DiffUsed { get; set; }
    public long DiffInstalled { get; set; }
    public long DiffDeleted { get; set; }

    public DateTime? LastUpdatedUtc { get; set; }
}

public class StickerPackStatsHistory
{
    public long Id { get; set; }
    public long PackId { get; set; }
    public DateTime RecordedUtc { get; set; } = DateTime.UtcNow;
    public long Used { get; set; }
    public long Installed { get; set; }
    public long Deleted { get; set; }
    public long DiffUsed { get; set; }
    public long DiffInstalled { get; set; }
    public long DiffDeleted { get; set; }
}
