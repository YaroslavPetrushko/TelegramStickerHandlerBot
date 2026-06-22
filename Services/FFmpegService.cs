using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace TelegramHandlerBot.Services;

public class FFmpegService
{
    private readonly ILogger<FFmpegService> _logger;
    private readonly string _ffmpegPath;

    public FFmpegService(ILogger<FFmpegService> logger)
    {
        _logger = logger;
        
        // Find ffmpeg.exe copied by FFMpegInstaller.Windows.x64 NuGet package
        var ffmpegExe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg", "bin", "ffmpeg.exe");

        if (!File.Exists(ffmpegExe))
        {
            // Fallback: check directly in base directory
            ffmpegExe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg.exe");
        }

        if (!File.Exists(ffmpegExe))
        {
            // Fallback: check if it's available globally in system PATH
            ffmpegExe = "ffmpeg"; 
            _logger.LogWarning("ffmpeg.exe could not be found locally in the output directory. Will try to invoke it globally via system PATH.");
        }
        else
        {
            _logger.LogInformation("FFmpeg found locally at: {FFmpegPath}", ffmpegExe);
        }

        _ffmpegPath = ffmpegExe;
        _logger.LogInformation("FFmpeg service initialized. FFmpeg path: {FFmpegPath}", _ffmpegPath);
    }

    public async Task ConvertToWebmStickerAsync(string inputPath, string outputPath, bool isPhoto, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Converting {InputPath} to WebM sticker at {OutputPath}. IsPhoto: {IsPhoto}", inputPath, outputPath, isPhoto);

        // Telegram requirements:
        // - VP9 codec
        // - No audio
        // - 30 fps max
        // - 3 seconds max duration
        // - Size: max 512px on one side, other side <= 512px (scaled)
        // - File size: max 256 KB (we'll limit bitrate to ~200k to ensure it is small enough)
        
        // scale filter explanation:
        // if input width (iw) >= input height (ih), scale width to 512, height to -2 (maintains aspect ratio, forces even height)
        // if input width < input height, scale width to -2, height to 512 (maintains aspect ratio, forces even width)
        string videoFilters = "scale='if(gte(iw,ih),512,-2)':'if(gte(iw,ih),-2,512)',fps=30";

        string arguments;
        if (isPhoto)
        {
            arguments = $"-loop 1 -i \"{inputPath}\" -vf \"{videoFilters}\" -c:v libvpx-vp9 -b:v 200K -pix_fmt yuva420p -an -t 3 -y \"{outputPath}\"";
        }
        else
        {
            arguments = $"-i \"{inputPath}\" -vf \"{videoFilters}\" -c:v libvpx-vp9 -b:v 200K -pix_fmt yuva420p -an -t 3 -y \"{outputPath}\"";
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = startInfo };
        
        var errorBuilder = new System.Text.StringBuilder();
        process.ErrorDataReceived += (sender, e) =>
        {
            if (e.Data != null)
            {
                errorBuilder.AppendLine(e.Data);
            }
        };

        _logger.LogDebug("Running FFmpeg: {FFmpegPath} {Arguments}", _ffmpegPath, arguments);

        if (!process.Start())
        {
            throw new Exception("Failed to start FFmpeg process.");
        }

        process.BeginErrorReadLine();

        // Wait for exit asynchronously or with cancellation support
        await process.WaitForExitAsync(cancellationToken);

        if (process.ExitCode != 0)
        {
            string errorOutput = errorBuilder.ToString();
            _logger.LogError("FFmpeg failed with exit code {ExitCode}. Error output: {ErrorOutput}", process.ExitCode, errorOutput);
            throw new Exception($"FFmpeg process exited with code {process.ExitCode}. Errors: {errorOutput}");
        }

        _logger.LogInformation("Successfully converted {InputPath} to WebM sticker.", inputPath);
    }
}
