namespace TelegramHandlerBot.Services;

public enum BotLanguage
{
    UA,
    ENG
}

public enum LongVideoAction
{
    Trim,       // Trim video to first 3s
    Compress    // Keep full duration and compress bitrate to fit 256 KB
}

public enum CornerRadius
{
    None = 0,
    Small = 20,
    Medium = 40,
    Large = 80,
    Circle = 999
}

public class UserSettings
{
    public long UserId { get; set; }
    public LongVideoAction LongVideo { get; set; } = LongVideoAction.Compress;
    public CornerRadius Corners { get; set; } = CornerRadius.None;
    public BotLanguage Language { get; set; } = BotLanguage.UA;
    public bool ReformatStickers { get; set; } = true;
}
