using System.Xml.Linq;
using TelegramHandlerBot.Services;

namespace TelegramHandlerBot.Tests;

public class ProcessingSummaryFormatterTests
{
    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, true, false)]
    [InlineData(null, true, false, true)]
    [InlineData(null, false, true, true)]
    [InlineData(null, false, false, false)]
    public void ShouldSendSummary_RespectsOverrideAndEnvironment(
        bool? configOverride,
        bool isDebugBuild,
        bool isDevelopmentEnv,
        bool expected)
    {
        Assert.Equal(expected,
            ProcessingSummaryFormatter.ShouldSendSummary(configOverride, isDebugBuild, isDevelopmentEnv));
    }

    [Theory]
    [InlineData(512, "512 B")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(2 * 1024 * 1024 + 524288, "2.50 MB")]
    public void FormatBytes_FormatsReadableUnits(long bytes, string expected)
    {
        Assert.Equal(expected, ProcessingSummaryFormatter.FormatBytes(bytes));
    }

    [Fact]
    public void FormatHtml_StaticPngToWebpSticker_ProducesValidHtmlWithoutVideoFields()
    {
        var settings = new UserSettings
        {
            AspectRatio = AspectRatioPreset.Square1x1,
            StaticWebpAutoTrim = true,
            Corners = CornerRadius.None,
            RemoveGifBackground = GifBackground.None
        };

        var html = ProcessingSummaryFormatter.FormatHtml(new ProcessingSummaryInfo(
            ".png",
            IsPhotoInput: true,
            "Sticker (WebP)",
            InputBytes: 102400,
            OutputBytes: 42496,
            SecondaryOutputBytes: null,
            OutputWidth: 512,
            OutputHeight: 512,
            Elapsed: TimeSpan.FromMilliseconds(420),
            settings,
            OutputStaticWebp: true,
            OutputGif: false));

        var ex = Record.Exception(() => XElement.Parse($"<root>{html}</root>"));
        Assert.Null(ex);
        Assert.Contains("PNG", html);
        Assert.Contains("Sticker (WebP)", html);
        Assert.Contains("1:1", html);
        Assert.Contains("Auto-trim:</b> ON", html);
        Assert.DoesNotContain("Compression:", html);
        Assert.DoesNotContain("Speed:", html);
        Assert.DoesNotContain("Time:", html);
    }

    [Fact]
    public void FormatHtml_StaticPngToBoth_IncludesBothSizes()
    {
        var settings = new UserSettings
        {
            AspectRatio = AspectRatioPreset.Original,
            StaticWebpAutoTrim = false
        };

        var html = ProcessingSummaryFormatter.FormatHtml(new ProcessingSummaryInfo(
            ".png",
            IsPhotoInput: true,
            "Sticker (WebP) + PNG",
            InputBytes: 204800,
            OutputBytes: 51200,
            SecondaryOutputBytes: 153600,
            OutputWidth: 512,
            OutputHeight: 384,
            Elapsed: TimeSpan.FromSeconds(1.25),
            settings,
            OutputStaticWebp: true,
            OutputGif: false));

        var ex = Record.Exception(() => XElement.Parse($"<root>{html}</root>"));
        Assert.Null(ex);
        Assert.Contains("Sticker (WebP) + PNG", html);
        Assert.Contains("50.0 KB + 150.0 KB", html);
        Assert.Contains("512×384", html);
        Assert.DoesNotContain("Time:", html);
    }

    [Fact]
    public void FormatHtml_VideoToWebmSticker_IncludesAllVideoSettings()
    {
        var settings = new UserSettings
        {
            Effect = VideoEffect.Crossfade,
            AspectRatio = AspectRatioPreset.Portrait4x5,
            Corners = CornerRadius.Medium,
            RemoveGifBackground = GifBackground.Green,
            ChromaTolerance = ChromaKeyTolerance.High,
            CompressionMode = VideoCompressionMode.Adaptive,
            CompressionCategory = VideoCompressionCategory.UpTo3s,
            Speed = VideoSpeed.Speed1_5x
        };

        var html = ProcessingSummaryFormatter.FormatHtml(new ProcessingSummaryInfo(
            ".mp4",
            IsPhotoInput: false,
            "Video Sticker (WebM)",
            InputBytes: 1048576,
            OutputBytes: 246784,
            SecondaryOutputBytes: null,
            OutputWidth: 410,
            OutputHeight: 512,
            Elapsed: TimeSpan.FromSeconds(3.4),
            settings,
            OutputStaticWebp: false,
            OutputGif: false));

        var ex = Record.Exception(() => XElement.Parse($"<root>{html}</root>"));
        Assert.Null(ex);
        Assert.Contains("Crossfade", html);
        Assert.Contains("4:5", html);
        Assert.Contains("Medium", html);
        Assert.Contains("Green (High)", html);
        Assert.Contains("Adaptive (3s)", html);
        Assert.Contains("1.5x", html);
        Assert.Contains("410×512", html);
        Assert.Contains("Time:", html);
    }

    [Fact]
    public void FormatHtml_VideoToGif_ShowsLimitWithoutCompression()
    {
        var settings = new UserSettings
        {
            Effect = VideoEffect.Boomerang,
            CompressionCategory = VideoCompressionCategory.UpTo10s,
            Speed = VideoSpeed.Speed2x,
            AspectRatio = AspectRatioPreset.Landscape16x9
        };

        var html = ProcessingSummaryFormatter.FormatHtml(new ProcessingSummaryInfo(
            ".mp4",
            IsPhotoInput: false,
            "GIF",
            InputBytes: 512000,
            OutputBytes: 819200,
            SecondaryOutputBytes: null,
            OutputWidth: 400,
            OutputHeight: 226,
            Elapsed: TimeSpan.FromSeconds(2.1),
            settings,
            OutputStaticWebp: false,
            OutputGif: true));

        var ex = Record.Exception(() => XElement.Parse($"<root>{html}</root>"));
        Assert.Null(ex);
        Assert.Contains("GIF", html);
        Assert.Contains("Boomerang", html);
        Assert.Contains("Limit:</b> 10s", html);
        Assert.Contains("2x", html);
        Assert.Contains("Time:", html);
        Assert.DoesNotContain("Compression:", html);
    }

    [Fact]
    public void FormatUpscaleHtml_ProducesValidHtmlWithAllFields()
    {
        var settings = new UserSettings
        {
            UpscaleScale = UpscaleFactor.Upscale2x,
            UpscaleModel = UpscaleModelPreset.ArtAnime,
            UpscaleDenoise = UpscaleDenoiseLevel.Medium,
            UpscaleSharpen = UpscaleSharpenLevel.Strong
        };

        var html = ProcessingSummaryFormatter.FormatUpscaleHtml(new UpscaleSummaryInfo(
            ".jpg",
            "Real-ESRGAN (Vulkan)",
            InputBytes: 120_000,
            OutputBytes: 1_800_000,
            InputWidth: 512,
            InputHeight: 512,
            OutputWidth: 1024,
            OutputHeight: 1024,
            OutputExtension: ".png",
            Elapsed: TimeSpan.FromSeconds(4.2),
            Settings: settings));

        var ex = Record.Exception(() => XElement.Parse($"<root>{html}</root>"));
        Assert.Null(ex);
        Assert.Contains("Real-ESRGAN (Vulkan)", html);
        Assert.Contains("512×512", html);
        Assert.Contains("1024×1024", html);
        Assert.Contains("2x", html);
        Assert.Contains("Art &amp; Anime", html);
        Assert.Contains("Medium", html);
        Assert.Contains("Strong", html);
        Assert.Contains("4.20s", html);
    }
}
