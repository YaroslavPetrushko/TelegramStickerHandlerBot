namespace TelegramHandlerBot.Services;

public enum BotLanguage
{
    UA,
    ENG
}

public enum LongVideoAction
{
    Trim,             // Trim video to first 3s
    Compress10s,      // Speed up (up to 1.5x) and trim to 10s
    CompressAdaptive, // Trim dynamically to maintain >= 150 Kbps quality
    CompressHeavy     // Keep full duration (up to 30s) and compress
}

public enum CornerRadius
{
    None = 0,
    Small = 20,
    Medium = 40,
    Large = 80,
    Circle = 999
}

public enum GifBackground
{
    None,
    Black,
    White
}

public class UserSettings
{
    public long UserId { get; set; }
    public LongVideoAction LongVideo { get; set; } = LongVideoAction.Compress10s;
    public CornerRadius Corners { get; set; } = CornerRadius.None;
    public BotLanguage Language { get; set; } = BotLanguage.UA;
    public bool ReformatStickers { get; set; } = true;
    public GifBackground RemoveGifBackground { get; set; } = GifBackground.None;
    public bool IsWhitelisted { get; set; } = false;
}
