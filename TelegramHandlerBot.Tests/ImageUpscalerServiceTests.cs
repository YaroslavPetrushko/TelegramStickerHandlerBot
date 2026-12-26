using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TelegramHandlerBot.Services;

namespace TelegramHandlerBot.Tests;

public sealed class ImageUpscalerServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _ffmpegPath;
    private readonly string _ffprobePath;

    public ImageUpscalerServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"tgbot-upscale-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);

        var sharedDir = FFmpegBootstrapper.ResolveSharedToolsDirectory();
        var ffmpegExe = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        var ffprobeExe = OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe";

        _ffmpegPath = Path.Combine(sharedDir, ffmpegExe);
        _ffprobePath = Path.Combine(sharedDir, ffprobeExe);
        if (!File.Exists(_ffmpegPath)) _ffmpegPath = "ffmpeg";
        if (!File.Exists(_ffprobePath)) _ffprobePath = "ffprobe";
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { /* best effort */ }
        }
    }

    private ImageUpscalerService CreateFallbackUpscaler(int maxInputDimension = 2048)
    {
        var settings = Options.Create(new BotSettings
        {
            FFmpegPath = _ffmpegPath == "ffmpeg" ? string.Empty : _ffmpegPath,
            FFprobePath = _ffprobePath == "ffprobe" ? string.Empty : _ffprobePath,
            ProcessTimeoutSeconds = 60,
            // Force deterministic FFmpeg Lanczos fallback in tests (never invoke host Vulkan GPU)
            UpscalerPath = Path.Combine(_tempDir, "missing-realesrgan.exe"),
            MaxUpscaleInputDimension = maxInputDimension
        });

        var ffmpegService = new FFmpegService(NullLogger<FFmpegService>.Instance, settings);
        return new ImageUpscalerService(ffmpegService, settings, NullLogger<ImageUpscalerService>.Instance);
    }

    private async Task RunFfmpegAsync(params string[] args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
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
        Assert.True(proc.ExitCode == 0, $"ffmpeg exited {proc.ExitCode}: {stderr}");
    }

    private async Task<(string Codec, int Width, int Height, string PixFmt)> ProbeAsync(string path)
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
            "-v", "error", "-select_streams", "v:0",
            "-show_entries", "stream=codec_name,width,height,pix_fmt",
            "-of", "csv=p=0", path
        })
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi)!;
        var stdout = (await proc.StandardOutput.ReadToEndAsync()).Trim();
        await proc.WaitForExitAsync();
        Assert.Equal(0, proc.ExitCode);
        var parts = stdout.Split(',');
        return (parts[0], int.Parse(parts[1]), int.Parse(parts[2]), parts[3]);
    }

    private async Task<byte> ProbeAlphaAsync(string path, int x, int y)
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
            "-v", "error", "-i", path,
            "-vf", $"format=rgba,crop=1:1:{x}:{y}",
            "-frames:v", "1", "-f", "rawvideo", "pipe:1"
        })
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi)!;
        using var ms = new MemoryStream();
        var copyTask = proc.StandardOutput.BaseStream.CopyToAsync(ms);
        await proc.WaitForExitAsync();
        await copyTask;
        Assert.Equal(0, proc.ExitCode);
        return ms.ToArray()[3];
    }

    [Fact]
    public async Task UpscaleImageAsync_2xOpaquePng_DoublesDimensionsWithFallback()
    {
        var input = Path.Combine(_tempDir, "in.png");
        await RunFfmpegAsync("-y", "-v", "error", "-f", "lavfi", "-i", "testsrc2=s=200x150:d=1", "-frames:v", "1", input);

        var upscaler = CreateFallbackUpscaler();
        var result = await upscaler.UpscaleImageAsync(
            input,
            Path.Combine(_tempDir, "out_2x"),
            UpscaleFactor.Upscale2x,
            UpscaleModelPreset.Photo,
            UpscaleDenoiseLevel.Medium,
            UpscaleSharpenLevel.Subtle,
            UpscaleOutputFormat.Png,
            CancellationToken.None);

        Assert.True(File.Exists(result.OutputPath));
        Assert.Equal("FFmpeg (Lanczos Fallback)", result.EngineName);
        Assert.Equal(".png", result.OutputExtension);
        Assert.Equal((200, 150), (result.InputWidth, result.InputHeight));
        Assert.Equal((400, 300), (result.OutputWidth, result.OutputHeight));

        var (codec, w, h, _) = await ProbeAsync(result.OutputPath);
        Assert.Equal("png", codec);
        Assert.Equal((400, 300), (w, h));
    }

    [Fact]
    public async Task UpscaleImageAsync_1xTransparentPng_WithDenoiseAndSharpen_PreservesAlpha()
    {
        var input = Path.Combine(_tempDir, "alpha_in.png");
        await RunFfmpegAsync(
            "-y", "-v", "error",
            "-f", "lavfi", "-i", "color=c=white@0.0:s=200x200:d=1,format=rgba",
            "-vf", "drawbox=x=50:y=50:w=100:h=100:color=red@1.0:t=fill:replace=1",
            "-frames:v", "1", input);

        var upscaler = CreateFallbackUpscaler();
        var result = await upscaler.UpscaleImageAsync(
            input,
            Path.Combine(_tempDir, "out_alpha"),
            UpscaleFactor.Restore1x,
            UpscaleModelPreset.ArtAnime,
            UpscaleDenoiseLevel.High,
            UpscaleSharpenLevel.Strong,
            UpscaleOutputFormat.Png,
            CancellationToken.None);

        var (codec, w, h, pixFmt) = await ProbeAsync(result.OutputPath);
        Assert.Equal("png", codec);
        Assert.Equal((200, 200), (w, h));
        Assert.Equal("rgba", pixFmt);
        Assert.Equal(0, await ProbeAlphaAsync(result.OutputPath, 0, 0));
        Assert.Equal(255, await ProbeAlphaAsync(result.OutputPath, 100, 100));
    }

    [Fact]
    public async Task UpscaleImageAsync_2xWebpFormat_ProducesWebp()
    {
        var input = Path.Combine(_tempDir, "in_webp.png");
        await RunFfmpegAsync("-y", "-v", "error", "-f", "lavfi", "-i", "testsrc2=s=200x150:d=1", "-frames:v", "1", input);

        var upscaler = CreateFallbackUpscaler();
        var result = await upscaler.UpscaleImageAsync(
            input,
            Path.Combine(_tempDir, "out_webp"),
            UpscaleFactor.Upscale2x,
            UpscaleModelPreset.Photo,
            UpscaleDenoiseLevel.Low,
            UpscaleSharpenLevel.Off,
            UpscaleOutputFormat.Webp,
            CancellationToken.None);

        Assert.Equal(".webp", result.OutputExtension);
        var (codec, w, h, _) = await ProbeAsync(result.OutputPath);
        Assert.Equal("webp", codec);
        Assert.Equal((400, 300), (w, h));
    }

    [Fact]
    public async Task UpscaleImageAsync_ExceedsMaxDimension_ThrowsUpscaleInputTooLargeException()
    {
        var input = Path.Combine(_tempDir, "too_large.png");
        await RunFfmpegAsync("-y", "-v", "error", "-f", "lavfi", "-i", "testsrc2=s=200x150:d=1", "-frames:v", "1", input);

        var upscaler = CreateFallbackUpscaler(maxInputDimension: 128);
        var ex = await Assert.ThrowsAsync<UpscaleInputTooLargeException>(() =>
            upscaler.UpscaleImageAsync(
                input,
                Path.Combine(_tempDir, "out_fail"),
                UpscaleFactor.Upscale2x,
                UpscaleModelPreset.Photo,
                UpscaleDenoiseLevel.Off,
                UpscaleSharpenLevel.Off,
                UpscaleOutputFormat.Png,
                CancellationToken.None));

        Assert.Equal(200, ex.Width);
        Assert.Equal(150, ex.Height);
        Assert.Equal(128, ex.MaxDimension);
    }
}
