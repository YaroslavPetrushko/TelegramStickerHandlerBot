using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TelegramHandlerBot.Services;

namespace TelegramHandlerBot.Tests;

public sealed class FFmpegServiceIntegrationTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _ffmpegPath;
    private readonly string _ffprobePath;
    private readonly FFmpegService _service;

    public FFmpegServiceIntegrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"tgbot-ffmpeg-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);

        var sharedDir = FFmpegBootstrapper.ResolveSharedToolsDirectory();
        var ffmpegExe = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        var ffprobeExe = OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe";

        _ffmpegPath = Path.Combine(sharedDir, ffmpegExe);
        _ffprobePath = Path.Combine(sharedDir, ffprobeExe);

        if (!File.Exists(_ffmpegPath))
            _ffmpegPath = "ffmpeg";
        if (!File.Exists(_ffprobePath))
            _ffprobePath = "ffprobe";

        var settings = Options.Create(new BotSettings
        {
            FFmpegPath = _ffmpegPath == "ffmpeg" ? string.Empty : _ffmpegPath,
            FFprobePath = _ffprobePath == "ffprobe" ? string.Empty : _ffprobePath,
            ProcessTimeoutSeconds = 60
        });

        _service = new FFmpegService(NullLogger<FFmpegService>.Instance, settings);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { /* best effort */ }
        }
    }

    private async Task RunToolAsync(string exe, params string[] args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var proc = Process.Start(psi)!;
        var stderrTask = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        var stderr = await stderrTask;
        Assert.True(proc.ExitCode == 0, $"{exe} exited {proc.ExitCode}: {stderr}");
    }

    private async Task<(string Codec, int Width, int Height, string PixFmt)> ProbeVideoStreamAsync(string path)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _ffprobePath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in new[]
        {
            "-v", "error",
            "-select_streams", "v:0",
            "-show_entries", "stream=codec_name,width,height,pix_fmt",
            "-of", "csv=p=0",
            path
        })
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi)!;
        var stdout = (await proc.StandardOutput.ReadToEndAsync()).Trim();
        await proc.WaitForExitAsync();
        Assert.Equal(0, proc.ExitCode);

        var parts = stdout.Split(',');
        Assert.True(parts.Length >= 4, $"Unexpected ffprobe output: '{stdout}'");
        return (parts[0], int.Parse(parts[1]), int.Parse(parts[2]), parts[3]);
    }

    private async Task<string> GenerateMarginPngAsync()
    {
        var path = Path.Combine(_tempDir, "margin_input.png");
        // 600x900 transparent white canvas with opaque 300x500 box inside
        await RunToolAsync(_ffmpegPath,
            "-y", "-v", "error",
            "-f", "lavfi",
            "-i", "color=c=white@0.0:s=600x900:d=1,format=rgba",
            "-vf", "drawbox=x=150:y=200:w=300:h=500:color=red@1.0:t=fill",
            "-frames:v", "1",
            path);
        return path;
    }

    [Fact]
    public async Task ConvertToWebmStickerAsync_Mp4_ProducesVp9Under256Kb()
    {
        var inputMp4 = Path.Combine(_tempDir, "sample.mp4");
        var outputWebm = Path.Combine(_tempDir, "out.webm");

        await RunToolAsync(_ffmpegPath,
            "-y", "-v", "error",
            "-f", "lavfi",
            "-i", "testsrc2=s=320x240:r=30:d=1.5",
            "-c:v", "libx264", "-pix_fmt", "yuv420p",
            inputMp4);

        await _service.ConvertToWebmStickerAsync(
            inputMp4,
            outputWebm,
            isPhoto: false,
            VideoCompressionCategory.UpTo3s,
            VideoCompressionMode.Adaptive,
            VideoSpeed.Speed1x,
            CornerRadius.Medium,
            GifBackground.None,
            VideoEffect.None,
            CancellationToken.None);

        Assert.True(File.Exists(outputWebm));
        Assert.True(new FileInfo(outputWebm).Length <= 256 * 1024);

        var (codec, width, height, _) = await ProbeVideoStreamAsync(outputWebm);
        Assert.Equal("vp9", codec);
        Assert.Equal(512, Math.Max(width, height));
    }

    [Fact]
    public async Task ConvertToStaticWebpStickerAsync_AutoTrimSquare_Produces512x512Under512Kb()
    {
        var inputPng = await GenerateMarginPngAsync();
        var outputWebp = Path.Combine(_tempDir, "out.webp");

        await _service.ConvertToStaticWebpStickerAsync(
            inputPng,
            outputWebp,
            CornerRadius.None,
            GifBackground.None,
            autoTrim: true,
            CancellationToken.None,
            ChromaKeyTolerance.Low,
            AspectRatioPreset.Square1x1);

        Assert.True(File.Exists(outputWebp));
        Assert.True(new FileInfo(outputWebp).Length <= 512 * 1024);

        var (codec, width, height, _) = await ProbeVideoStreamAsync(outputWebp);
        Assert.Equal("webp", codec);
        Assert.Equal(512, width);
        Assert.Equal(512, height);
    }

    [Fact]
    public async Task ConvertToStaticPngFileAsync_AutoTrimWithoutSquare_CropsMarginsAndKeepsRgba()
    {
        var inputPng = await GenerateMarginPngAsync();
        var outputPng = Path.Combine(_tempDir, "out.png");

        await _service.ConvertToStaticPngFileAsync(
            inputPng,
            outputPng,
            CornerRadius.None,
            GifBackground.None,
            autoTrim: true,
            CancellationToken.None);

        Assert.True(File.Exists(outputPng));

        var (codec, width, height, pixFmt) = await ProbeVideoStreamAsync(outputPng);
        Assert.Equal("png", codec);
        Assert.Equal("rgba", pixFmt);
        Assert.Equal(512, height);
        Assert.True(width < 512, $"Expected cropped width < 512, got {width}");
    }

    private async Task<string> ProbeFrameRateAsync(string path)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _ffprobePath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in new[]
        {
            "-v", "error",
            "-select_streams", "v:0",
            "-show_entries", "stream=r_frame_rate",
            "-of", "csv=p=0",
            path
        })
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi)!;
        var stdout = (await proc.StandardOutput.ReadToEndAsync()).Trim();
        await proc.WaitForExitAsync();
        Assert.Equal(0, proc.ExitCode);
        return stdout;
    }

    [Fact]
    public async Task ConvertToWebmStickerAsync_Opaque24FpsMp4_PreservesYuv420pAndNativeFps()
    {
        var inputMp4 = Path.Combine(_tempDir, "opaque24.mp4");
        var outputWebm = Path.Combine(_tempDir, "opaque24.webm");

        await RunToolAsync(_ffmpegPath,
            "-y", "-v", "error",
            "-f", "lavfi",
            "-i", "testsrc2=s=320x240:r=24:d=1.5",
            "-c:v", "libx264", "-pix_fmt", "yuv420p",
            inputMp4);

        await _service.ConvertToWebmStickerAsync(
            inputMp4,
            outputWebm,
            isPhoto: false,
            VideoCompressionCategory.UpTo3s,
            VideoCompressionMode.Adaptive,
            VideoSpeed.Speed1x,
            CornerRadius.None,
            GifBackground.None,
            VideoEffect.None,
            CancellationToken.None);

        Assert.True(File.Exists(outputWebm));
        Assert.True(new FileInfo(outputWebm).Length <= 256 * 1024);

        var (codec, width, height, pixFmt) = await ProbeVideoStreamAsync(outputWebm);
        var fps = await ProbeFrameRateAsync(outputWebm);
        Assert.Equal("vp9", codec);
        Assert.Equal("yuv420p", pixFmt);
        Assert.Equal(512, Math.Max(width, height));
        Assert.Equal("24/1", fps);
    }

    private async Task<byte> ProbePixelAlphaAsync(string path, int x, int y)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in new[]
        {
            "-v", "error",
            "-i", path,
            "-vf", $"format=rgba,crop=1:1:{x}:{y}",
            "-frames:v", "1",
            "-f", "rawvideo",
            "pipe:1"
        })
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi)!;
        using var ms = new MemoryStream();
        var copyTask = proc.StandardOutput.BaseStream.CopyToAsync(ms);
        var stderrTask = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        await copyTask;
        var stderr = await stderrTask;
        Assert.True(proc.ExitCode == 0, $"ffmpeg pixel probe exited {proc.ExitCode}: {stderr}");

        var bytes = ms.ToArray();
        Assert.Equal(4, bytes.Length);
        return bytes[3];
    }

    [Fact]
    public async Task ConvertToGifAsync_RoundedCorners_PreservesTransparentCorners()
    {
        var inputMp4 = Path.Combine(_tempDir, "gif_round_src.mp4");
        var outputGif = Path.Combine(_tempDir, "round.gif");

        await RunToolAsync(_ffmpegPath,
            "-y", "-v", "error",
            "-f", "lavfi",
            "-i", "testsrc2=s=320x240:r=15:d=1.0",
            "-c:v", "libx264", "-pix_fmt", "yuv420p",
            inputMp4);

        await _service.ConvertToGifAsync(
            inputMp4,
            outputGif,
            VideoCompressionCategory.UpTo3s,
            VideoSpeed.Speed1x,
            CornerRadius.Large,
            GifBackground.None,
            ChromaKeyTolerance.Low,
            VideoEffect.None,
            CancellationToken.None);

        Assert.True(File.Exists(outputGif));
        var (codec, width, height, _) = await ProbeVideoStreamAsync(outputGif);
        Assert.Equal("gif", codec);
        Assert.Equal(320, width);
        Assert.Equal(240, height);
        Assert.True(new FileInfo(outputGif).Length <= 2 * 1024 * 1024);

        var cornerAlpha = await ProbePixelAlphaAsync(outputGif, 0, 0);
        var centerAlpha = await ProbePixelAlphaAsync(outputGif, width / 2, height / 2);
        Assert.Equal(0, cornerAlpha);
        Assert.Equal(255, centerAlpha);
    }

    [Fact]
    public async Task ConvertToGifAsync_CrossfadeAndLargeInput_DownscalesAndStaysCompact()
    {
        var inputMp4 = Path.Combine(_tempDir, "gif_large_src.mp4");
        var outputGif = Path.Combine(_tempDir, "large_xfade.gif");

        await RunToolAsync(_ffmpegPath,
            "-y", "-v", "error",
            "-f", "lavfi",
            "-i", "testsrc2=s=640x480:r=24:d=2.0",
            "-c:v", "libx264", "-pix_fmt", "yuv420p",
            inputMp4);

        await _service.ConvertToGifAsync(
            inputMp4,
            outputGif,
            VideoCompressionCategory.UpTo3s,
            VideoSpeed.Speed1x,
            CornerRadius.Large,
            GifBackground.None,
            ChromaKeyTolerance.Low,
            VideoEffect.Crossfade,
            CancellationToken.None);

        Assert.True(File.Exists(outputGif));
        var (codec, width, height, _) = await ProbeVideoStreamAsync(outputGif);
        Assert.Equal("gif", codec);
        Assert.True(Math.Max(width, height) <= 480, $"Expected max dimension <= 480, got {width}x{height}");
        Assert.True(new FileInfo(outputGif).Length <= 2 * 1024 * 1024,
            $"Expected GIF <= 2 MB, got {new FileInfo(outputGif).Length / 1024.0:F1} KB");

        var cornerAlpha = await ProbePixelAlphaAsync(outputGif, 0, 0);
        var centerAlpha = await ProbePixelAlphaAsync(outputGif, width / 2, height / 2);
        Assert.Equal(0, cornerAlpha);
        Assert.Equal(255, centerAlpha);
    }

    [Fact]
    public async Task ConvertToGifAsync_BoomerangAndGreenChromaKey_ProducesValidGif()
    {
        var inputMp4 = Path.Combine(_tempDir, "gif_src.mp4");
        var outputGif = Path.Combine(_tempDir, "out.gif");

        await RunToolAsync(_ffmpegPath,
            "-y", "-v", "error",
            "-f", "lavfi",
            "-i", "testsrc2=s=320x240:r=15:d=1.5",
            "-c:v", "libx264", "-pix_fmt", "yuv420p",
            inputMp4);

        await _service.ConvertToGifAsync(
            inputMp4,
            outputGif,
            VideoCompressionCategory.UpTo3s,
            VideoSpeed.Speed1x,
            CornerRadius.None,
            GifBackground.Green,
            ChromaKeyTolerance.Medium,
            VideoEffect.Boomerang,
            CancellationToken.None);

        Assert.True(File.Exists(outputGif));
        var (codec, width, height, _) = await ProbeVideoStreamAsync(outputGif);
        Assert.Equal("gif", codec);
        Assert.Equal(320, width);
        Assert.Equal(240, height);
        Assert.True(new FileInfo(outputGif).Length <= 2 * 1024 * 1024);
    }

    [Fact]
    public async Task ConvertToWebmStickerAsync_AspectRatioPortrait9x16_CenterCropsWithoutAlphaPadding()
    {
        var inputMp4 = Path.Combine(_tempDir, "ar_src.mp4");
        var outputWebm = Path.Combine(_tempDir, "ar_9x16.webm");

        await RunToolAsync(_ffmpegPath,
            "-y", "-v", "error",
            "-f", "lavfi",
            "-i", "testsrc2=s=640x360:r=24:d=1.5",
            "-c:v", "libx264", "-pix_fmt", "yuv420p",
            inputMp4);

        await _service.ConvertToWebmStickerAsync(
            inputMp4,
            outputWebm,
            isPhoto: false,
            VideoCompressionCategory.UpTo3s,
            VideoCompressionMode.Adaptive,
            VideoSpeed.Speed1x,
            CornerRadius.None,
            GifBackground.None,
            VideoEffect.None,
            CancellationToken.None,
            ChromaKeyTolerance.Low,
            AspectRatioPreset.Portrait9x16);

        Assert.True(File.Exists(outputWebm));
        Assert.True(new FileInfo(outputWebm).Length <= 256 * 1024);

        var (codec, width, height, pixFmt) = await ProbeVideoStreamAsync(outputWebm);
        Assert.Equal("vp9", codec);
        Assert.Equal("yuv420p", pixFmt);
        Assert.Equal(288, width);
        Assert.Equal(512, height);
    }

    [Fact]
    public async Task ConvertToStaticPngFileAsync_AspectRatioLandscape16x9_CenterCropsWithoutAlphaPadding()
    {
        var inputPng = Path.Combine(_tempDir, "ar_sq_src.png");
        var outputPng = Path.Combine(_tempDir, "ar_16x9.png");

        await RunToolAsync(_ffmpegPath,
            "-y", "-v", "error",
            "-f", "lavfi",
            "-i", "testsrc2=s=600x600:d=1",
            "-frames:v", "1",
            inputPng);

        await _service.ConvertToStaticPngFileAsync(
            inputPng,
            outputPng,
            CornerRadius.None,
            GifBackground.None,
            autoTrim: false,
            CancellationToken.None,
            ChromaKeyTolerance.Low,
            AspectRatioPreset.Landscape16x9);

        Assert.True(File.Exists(outputPng));
        var (codec, width, height, _) = await ProbeVideoStreamAsync(outputPng);
        Assert.Equal("png", codec);
        Assert.Equal(512, width);
        Assert.Equal(288, height);
        Assert.Equal(255, await ProbePixelAlphaAsync(outputPng, 0, 0));
    }

    [Fact]
    public async Task ConvertToGifAsync_AspectRatioSquare1x1_CenterCropsWithoutUpscaling()
    {
        var inputMp4 = Path.Combine(_tempDir, "ar_gif_src.mp4");
        var outputGif = Path.Combine(_tempDir, "ar_1x1.gif");

        await RunToolAsync(_ffmpegPath,
            "-y", "-v", "error",
            "-f", "lavfi",
            "-i", "testsrc2=s=640x360:r=15:d=1.0",
            "-c:v", "libx264", "-pix_fmt", "yuv420p",
            inputMp4);

        await _service.ConvertToGifAsync(
            inputMp4,
            outputGif,
            VideoCompressionCategory.UpTo3s,
            VideoSpeed.Speed1x,
            CornerRadius.None,
            GifBackground.None,
            ChromaKeyTolerance.Low,
            VideoEffect.None,
            CancellationToken.None,
            AspectRatioPreset.Square1x1);

        Assert.True(File.Exists(outputGif));
        var (codec, width, height, _) = await ProbeVideoStreamAsync(outputGif);
        Assert.Equal("gif", codec);
        Assert.Equal(360, width);
        Assert.Equal(360, height);
        Assert.True(new FileInfo(outputGif).Length <= 2 * 1024 * 1024);
    }

    [Fact]
    public async Task GetMediaDimensionsAsync_ReturnsExactDimensions_AndNullForMissingFile()
    {
        var inputPng = Path.Combine(_tempDir, "dims_src.png");
        await RunToolAsync(_ffmpegPath,
            "-y", "-v", "error",
            "-f", "lavfi",
            "-i", "testsrc2=s=410x512:d=1",
            "-frames:v", "1",
            inputPng);

        var dims = await _service.GetMediaDimensionsAsync(inputPng, CancellationToken.None);
        Assert.Equal((410, 512), dims);

        var missing = await _service.GetMediaDimensionsAsync(Path.Combine(_tempDir, "does_not_exist.png"), CancellationToken.None);
        Assert.Null(missing);
    }
}
