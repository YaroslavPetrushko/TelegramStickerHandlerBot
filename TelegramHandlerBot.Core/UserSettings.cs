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
    None = 0,
    Black = 1,
    White = 2,
    Green = 3,
    Blue = 4
}

public enum ChromaKeyTolerance
{
    Low = 0,     // 0.05 / 0.05
    Medium = 1,  // 0.15 / 0.08
    High = 2     // 0.28 / 0.12
}

public enum VideoOutputFormat
{
    WebmSticker = 0,
    Gif = 2
}

public enum VideoEffect
{
    None = 0,
    Crossfade = 1,
    Boomerang = 2,
    Reverse = 3,
    FreezeFrame = 4
}

public enum StaticWebpDelivery
{
    Sticker = 0,
    Document = 1,
    Both = 2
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
    public bool StaticWebpAutoTrim { get; set; } = false;
    public bool StaticWebpSquare1x1 { get; set; } = false;
    public StaticWebpDelivery WebpDelivery { get; set; } = StaticWebpDelivery.Sticker;
    public GifBackground RemoveGifBackground { get; set; } = GifBackground.None;
    public ChromaKeyTolerance ChromaTolerance { get; set; } = ChromaKeyTolerance.Low;
    public VideoOutputFormat VideoFormat { get; set; } = VideoOutputFormat.WebmSticker;
    public VideoEffect Effect { get; set; } = VideoEffect.None;
    public bool IsWhitelisted { get; set; } = false;

    public UserSettings Clone() => (UserSettings)MemberwiseClone();
}