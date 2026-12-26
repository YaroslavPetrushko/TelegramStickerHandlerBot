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
            square1x1: true,
            CancellationToken.None);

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
            square1x1: false,
            CancellationToken.None);

        Assert.True(File.Exists(outputPng));

        var (codec, width, height, pixFmt) = await ProbeVideoStreamAsync(outputPng);
        Assert.Equal("png", codec);
        Assert.Equal("rgba", pixFmt);
        Assert.Equal(512, height);
        Assert.True(width < 512, $"Expected cropped width < 512, got {width}");
    }
}
