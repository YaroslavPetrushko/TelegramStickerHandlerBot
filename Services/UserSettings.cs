namespace TelegramHandlerBot.Services;

public enum VideoCompressionCategory
{
    UpTo3s = 3,
    UpTo10s = 10
}

public enum VideoCompressionMode
{
    Adaptive,
    Trim,
    Heavy
}

public enum VideoSpeed
{
    Speed1x = 1,
    Speed1_5x = 2,
    Speed2x = 3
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

public enum VideoEffect
{
    None = 0,
    Crossfade = 1,
    Boomerang = 2,
    Reverse = 3,
    FreezeFrame = 4
}

public class UserSettings
{
    public long UserId { get; set; }
    public VideoCompressionCategory CompressionCategory { get; set; } = VideoCompressionCategory.UpTo3s;
    public VideoCompressionMode CompressionMode { get; set; } = VideoCompressionMode.Adaptive;
    public VideoSpeed Speed { get; set; } = VideoSpeed.Speed1x;
    public CornerRadius Corners { get; set; } = CornerRadius.None;
    public BotLanguage Language { get; set; } = BotLanguage.UA;
    public bool ReformatStickers { get; set; } = true;
    public bool StaticImageAsWebp { get; set; } = false;
    public GifBackground RemoveGifBackground { get; set; } = GifBackground.None;
    public VideoEffect Effect { get; set; } = VideoEffect.None;
    public bool IsWhitelisted { get; set; } = false;

    public UserSettings Clone() => (UserSettings)MemberwiseClone();
}