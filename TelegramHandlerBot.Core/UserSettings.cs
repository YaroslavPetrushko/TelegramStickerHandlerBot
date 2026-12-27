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

public enum AspectRatioPreset
{
    Original = 0,
    Square1x1 = 1,       // 1:1
    Landscape16x9 = 2,   // 16:9 (Desktop)
    Landscape4x3 = 3,    // 4:3  (Desktop)
    Landscape3x2 = 4,    // 3:2  (Desktop / Photo)
    Portrait9x16 = 5,    // 9:16 (Mobile)
    Portrait3x4 = 6,     // 3:4  (Mobile)
    Portrait4x5 = 7      // 4:5  (Mobile)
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

public enum BotWorkMode
{
    Sticker = 0,
    Upscale = 1
}

public enum UpscaleFactor
{
    Restore1x = 1,
    Upscale2x = 2
}

public enum UpscaleModelPreset
{
    Photo = 0,
    ArtAnime = 1
}

public enum UpscaleDenoiseLevel
{
    Off = 0,
    Low = 1,
    Medium = 2,
    High = 3
}

public enum UpscaleSharpenLevel
{
    Off = 0,
    Subtle = 1,
    Strong = 2
}

public enum UpscaleOutputFormat
{
    Png = 0,
    Webp = 1
}

public class UserSettings
{
    public long UserId { get; set; }
    public VideoCompressionCategory CompressionCategory { get; set; } = VideoCompressionCategory.UpTo3s;
    public VideoCompressionMode CompressionMode { get; set; } = VideoCompressionMode.Adaptive;
    public VideoSpeed Speed { get; set; } = VideoSpeed.Speed1x;
    public CornerRadius Corners { get; set; } = CornerRadius.None;
    private string _languageCode = Localization.DefaultLanguageCode;

    public string LanguageCode
    {
        get => _languageCode;
        set => _languageCode = Localization.NormalizeCode(value);
    }

    public BotLanguage Language
    {
        get => string.Equals(_languageCode, Localization.DefaultLanguageCode, StringComparison.OrdinalIgnoreCase)
            ? BotLanguage.UA
            : BotLanguage.ENG;
        set => _languageCode = Localization.ToLanguageCode(value);
    }
    public bool ReformatStickers { get; set; } = true;
    public bool StaticImageAsWebp { get; set; } = false;
    public bool StaticWebpAutoTrim { get; set; } = false;
    public StaticWebpDelivery WebpDelivery { get; set; } = StaticWebpDelivery.Sticker;
    public GifBackground RemoveGifBackground { get; set; } = GifBackground.None;
    public ChromaKeyTolerance ChromaTolerance { get; set; } = ChromaKeyTolerance.Low;
    public VideoOutputFormat VideoFormat { get; set; } = VideoOutputFormat.WebmSticker;
    public AspectRatioPreset AspectRatio { get; set; } = AspectRatioPreset.Original;
    public VideoEffect Effect { get; set; } = VideoEffect.None;
    public BotWorkMode WorkMode { get; set; } = BotWorkMode.Sticker;
    public UpscaleFactor UpscaleScale { get; set; } = UpscaleFactor.Upscale2x;
    public UpscaleModelPreset UpscaleModel { get; set; } = UpscaleModelPreset.Photo;
    public UpscaleDenoiseLevel UpscaleDenoise { get; set; } = UpscaleDenoiseLevel.Off;
    public UpscaleSharpenLevel UpscaleSharpen { get; set; } = UpscaleSharpenLevel.Off;
    public UpscaleOutputFormat UpscaleFormat { get; set; } = UpscaleOutputFormat.Png;
    public bool IsWhitelisted { get; set; } = false;

    public UserSettings Clone() => (UserSettings)MemberwiseClone();
}