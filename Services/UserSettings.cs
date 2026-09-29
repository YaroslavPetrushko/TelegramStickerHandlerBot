namespace TelegramHandlerBot.Services;

public enum LongVideoAction
{
    Trim,
    Compress10s,
    CompressAdaptive,
    CompressHeavy
}

public enum CornerRadius
{
    None = 0,
    Small = 32,
    Medium = 64,
    Large = 128,
    Circle = 256
}

public enum BotLanguage
{
    UA,
    ENG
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
