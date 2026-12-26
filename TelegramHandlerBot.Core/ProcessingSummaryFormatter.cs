using System.Globalization;

namespace TelegramHandlerBot.Services;

public sealed record ProcessingSummaryInfo(
    string InputExtension,
    bool IsPhotoInput,
    string OutputLabel,
    long InputBytes,
    long OutputBytes,
    long? SecondaryOutputBytes,
    int? OutputWidth,
    int? OutputHeight,
    TimeSpan Elapsed,
    UserSettings Settings,
    bool OutputStaticWebp,
    bool OutputGif);

public sealed record UpscaleSummaryInfo(
    string InputExtension,
    string EngineName,
    long InputBytes,
    long OutputBytes,
    int InputWidth,
    int InputHeight,
    int OutputWidth,
    int OutputHeight,
    string OutputExtension,
    TimeSpan Elapsed,
    UserSettings Settings);

public static class ProcessingSummaryFormatter
{
    public static bool ShouldSendSummary(bool? configOverride, bool isDebugBuild, bool isDevelopmentEnv)
        => configOverride ?? (isDebugBuild || isDevelopmentEnv);

    public static string FormatBytes(long bytes)
    {
        var inv = CultureInfo.InvariantCulture;
        if (bytes < 1024)
            return string.Create(inv, $"{bytes} B");
        if (bytes < 1024 * 1024)
            return string.Create(inv, $"{bytes / 1024.0:F1} KB");
        return string.Create(inv, $"{bytes / (1024.0 * 1024.0):F2} MB");
    }

    public static string FormatHtml(ProcessingSummaryInfo info)
    {
        var inv = CultureInfo.InvariantCulture;
        var s = info.Settings;

        var ext = (info.InputExtension ?? string.Empty).Trim().TrimStart('.').ToUpperInvariant();
        if (string.IsNullOrEmpty(ext))
            ext = "MEDIA";

        var inputSize = FormatBytes(info.InputBytes);
        var sizePart = info.SecondaryOutputBytes.HasValue
            ? $"{FormatBytes(info.OutputBytes)} + {FormatBytes(info.SecondaryOutputBytes.Value)}"
            : FormatBytes(info.OutputBytes);
        var dimsPart = info.OutputWidth.HasValue && info.OutputHeight.HasValue
            ? $" · {info.OutputWidth.Value}×{info.OutputHeight.Value}"
            : string.Empty;
        var elapsedSec = string.Create(inv, $"{info.Elapsed.TotalSeconds:F2}s");

        var ar = FormatAspectRatio(s.AspectRatio);
        var corners = FormatCorners(s.Corners);
        var chroma = FormatChroma(s.RemoveGifBackground, s.ChromaTolerance);
        var effect = FormatEffect(s.Effect);
        var category = s.CompressionCategory == VideoCompressionCategory.UpTo10s ? "10s" : "3s";
        var speed = FormatSpeed(s.Speed);
        var mode = FormatCompressionMode(s.CompressionMode);

        var safeExt = StickerStatsFormatter.EscapeHtml(ext);
        var safeOut = StickerStatsFormatter.EscapeHtml(info.OutputLabel);
        var safeChroma = StickerStatsFormatter.EscapeHtml(chroma);

        string line4;
        string line5;

        if (info.IsPhotoInput && info.OutputStaticWebp)
        {
            line4 = $"<b>AR:</b> {ar} | <b>Corners:</b> {corners} | <b>Chroma:</b> {safeChroma}";
            line5 = $"<b>Auto-trim:</b> {(s.StaticWebpAutoTrim ? "ON" : "OFF")}";
        }
        else if (info.IsPhotoInput)
        {
            line4 = $"<b>AR:</b> {ar} | <b>Corners:</b> {corners} | <b>Chroma:</b> {safeChroma}";
            line5 = "<b>Effects:</b> None (static input)";
        }
        else if (info.OutputGif)
        {
            line4 = $"<b>Effects:</b> {effect} | <b>AR:</b> {ar} | <b>Corners:</b> {corners} | <b>Chroma:</b> {safeChroma}";
            line5 = $"<b>Limit:</b> {category} | <b>Speed:</b> {speed} | <b>Time:</b> {elapsedSec}";
        }
        else
        {
            line4 = $"<b>Effects:</b> {effect} | <b>AR:</b> {ar} | <b>Corners:</b> {corners} | <b>Chroma:</b> {safeChroma}";
            line5 = $"<b>Compression:</b> {mode} ({category}) | <b>Speed:</b> {speed} | <b>Time:</b> {elapsedSec}";
        }

        return string.Join('\n',
            "🛠 <b>Dev Summary</b>",
            $"<b>Input:</b> <code>{safeExt}</code> ({inputSize})",
            $"<b>Output:</b> <code>{safeOut}</code> · {sizePart}{dimsPart}",
            line4,
            line5);
    }

    public static string FormatUpscaleHtml(UpscaleSummaryInfo info)
    {
        var inv = CultureInfo.InvariantCulture;
        var s = info.Settings;

        var inExt = (info.InputExtension ?? string.Empty).Trim().TrimStart('.').ToUpperInvariant();
        if (string.IsNullOrEmpty(inExt))
            inExt = "IMAGE";

        var outExt = (info.OutputExtension ?? string.Empty).Trim().TrimStart('.').ToUpperInvariant();
        if (string.IsNullOrEmpty(outExt))
            outExt = "PNG";

        var scale = s.UpscaleScale == UpscaleFactor.Restore1x ? "1x" : "2x";
        var model = s.UpscaleModel == UpscaleModelPreset.ArtAnime ? "Art & Anime" : "Photo";
        var denoise = s.UpscaleDenoise switch
        {
            UpscaleDenoiseLevel.Low => "Low",
            UpscaleDenoiseLevel.Medium => "Medium",
            UpscaleDenoiseLevel.High => "High",
            _ => "Off"
        };
        var sharpen = s.UpscaleSharpen switch
        {
            UpscaleSharpenLevel.Subtle => "Subtle",
            UpscaleSharpenLevel.Strong => "Strong",
            _ => "Off"
        };
        var elapsedSec = string.Create(inv, $"{info.Elapsed.TotalSeconds:F2}s");

        return string.Join('\n',
            "🛠 <b>Dev Summary (Upscale)</b>",
            $"<b>Engine:</b> <code>{StickerStatsFormatter.EscapeHtml(info.EngineName)}</code>",
            $"<b>Input:</b> <code>{StickerStatsFormatter.EscapeHtml(inExt)}</code> ({FormatBytes(info.InputBytes)} · {info.InputWidth}×{info.InputHeight})",
            $"<b>Output:</b> <code>{StickerStatsFormatter.EscapeHtml(outExt)}</code> ({FormatBytes(info.OutputBytes)} · {info.OutputWidth}×{info.OutputHeight})",
            $"<b>Scale:</b> {scale} | <b>Model:</b> {StickerStatsFormatter.EscapeHtml(model)} | <b>Denoise:</b> {denoise} | <b>Sharpen:</b> {sharpen} | <b>Time:</b> {elapsedSec}");
    }

    private static string FormatAspectRatio(AspectRatioPreset preset) => preset switch
    {
        AspectRatioPreset.Square1x1 => "1:1",
        AspectRatioPreset.Landscape16x9 => "16:9",
        AspectRatioPreset.Landscape4x3 => "4:3",
        AspectRatioPreset.Landscape3x2 => "3:2",
        AspectRatioPreset.Portrait9x16 => "9:16",
        AspectRatioPreset.Portrait3x4 => "3:4",
        AspectRatioPreset.Portrait4x5 => "4:5",
        _ => "Original"
    };

    private static string FormatCorners(CornerRadius corners) => corners switch
    {
        CornerRadius.Small => "Small",
        CornerRadius.Medium => "Medium",
        CornerRadius.Large => "Large",
        CornerRadius.Circle => "Circle",
        _ => "None"
    };

    private static string FormatChroma(GifBackground bg, ChromaKeyTolerance tolerance)
    {
        if (bg == GifBackground.None)
            return "None";

        var color = bg switch
        {
            GifBackground.Black => "Black",
            GifBackground.White => "White",
            GifBackground.Green => "Green",
            GifBackground.Blue => "Blue",
            _ => bg.ToString()
        };

        var tol = tolerance switch
        {
            ChromaKeyTolerance.Medium => "Medium",
            ChromaKeyTolerance.High => "High",
            _ => "Low"
        };

        return $"{color} ({tol})";
    }

    private static string FormatEffect(VideoEffect effect) => effect switch
    {
        VideoEffect.Crossfade => "Crossfade",
        VideoEffect.Boomerang => "Boomerang",
        VideoEffect.Reverse => "Reverse",
        VideoEffect.FreezeFrame => "Freeze Frame",
        _ => "None"
    };

    private static string FormatCompressionMode(VideoCompressionMode mode) => mode switch
    {
        VideoCompressionMode.Trim => "Trim",
        VideoCompressionMode.Heavy => "Heavy",
        _ => "Adaptive"
    };

    private static string FormatSpeed(VideoSpeed speed) => speed switch
    {
        VideoSpeed.Speed1_5x => "1.5x",
        VideoSpeed.Speed2x => "2x",
        _ => "1x"
    };
}
