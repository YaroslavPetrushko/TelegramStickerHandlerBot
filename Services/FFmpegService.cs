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

    public async Task<double> GetVideoDurationAsync(string inputPath, CancellationToken cancellationToken)
    {
        var ffprobePath = Path.Combine(Path.GetDirectoryName(_ffmpegPath)!, "ffprobe.exe");
        if (!File.Exists(ffprobePath))
        {
            ffprobePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffprobe.exe");
        }
        if (!File.Exists(ffprobePath))
        {
            ffprobePath = "ffprobe"; // Fallback to PATH
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = ffprobePath,
            Arguments = $"-v error -show_entries format=duration -of default=noprint_wrappers=1:nokey=1 \"{inputPath}\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        try
        {
            using var process = new Process { StartInfo = startInfo };
            process.Start();
            var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);

            if (process.ExitCode == 0 && double.TryParse(output.Trim(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double duration))
            {
                return duration;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to probe duration of {InputPath} using ffprobe.", inputPath);
        }

        return 0.0;
    }

    public async Task ConvertToWebmStickerAsync(
        string inputPath, 
        string outputPath, 
        bool isPhoto, 
        LongVideoAction longVideo,
        CornerRadius corners,
        CancellationToken cancellationToken)
    {
        _logger.LogInformation("Converting {InputPath} to WebM sticker at {OutputPath}. IsPhoto: {IsPhoto}, LongVideoAction: {LongVideo}, Corners: {Corners}", 
            inputPath, outputPath, isPhoto, longVideo, corners);

        double duration = 3.0;
        int bitrateKbps = 300;

        if (!isPhoto)
        {
            var probedDuration = await GetVideoDurationAsync(inputPath, cancellationToken);
            if (probedDuration > 0.1)
            {
                if (probedDuration <= 3.0)
                {
                    duration = probedDuration;
                    bitrateKbps = 300; // Easily fits inside 256 KB
                }
                else
                {
                    if (longVideo == LongVideoAction.Trim)
                    {
                        duration = 3.0;
                        bitrateKbps = 300;
                    }
                    else // LongVideoAction.Compress
                    {
                        // Limit to maximum 10 seconds to prevent huge processing time/memory usage
                        duration = Math.Min(10.0, probedDuration);
                        
                        // Dynamically calculate bitrate (Kbps) to stay under 256 KB (256 KB * 8 = 2048 Kb)
                        // Use a safety margin, e.g. 1900 / duration
                        bitrateKbps = (int)(1900.0 / duration);
                        bitrateKbps = Math.Max(50, bitrateKbps); // Ensure quality is not absolute zero
                        
                        _logger.LogInformation("Compressing long video ({ProbedDuration}s). Dynamic bitrate set to {Bitrate} Kbps for target duration {Duration}s.", 
                            probedDuration, bitrateKbps, duration);
                    }
                }
            }
        }

        // Build dynamic filters
        var filterList = new List<string>
        {
            // Force conversion to transparent pixel format first to preserve transparency during scaling
            "format=yuva420p",
            // Scale so that the largest side is exactly 512px, other side is even and <= 512px
            "scale='if(gte(iw,ih),512,-2)':'if(gte(iw,ih),-2,512)'",
            "fps=30"
        };

        // Apply corners rounding using geq filter to manipulate alpha channel
        if (corners == CornerRadius.Circle)
        {
            // Circle/Ellipse mask: (X-W/2)^2 / (W/2)^2 + (Y-H/2)^2 / (H/2)^2 <= 1. Combines with original alpha.
            filterList.Add("geq=lum='p(X,Y)':a='if(lte(pow(X-W/2,2)/pow(W/2,2)+pow(Y-H/2,2)/pow(H/2,2),1),alpha(X,Y),0)'");
        }
        else if (corners != CornerRadius.None)
        {
            int r = (int)corners;
            // Rounded corners formula. Combines with original alpha.
            filterList.Add($"geq=lum='p(X,Y)':a='if(gt(abs(W/2-X),W/2-{r})*gt(abs(H/2-Y),H/2-{r}),if(lte(hypot({r}-(W/2-abs(W/2-X)),{r}-(H/2-abs(H/2-Y))),{r}),alpha(X,Y),0),alpha(X,Y))'");
        }

        string videoFilters = string.Join(",", filterList);

        string arguments;
        if (isPhoto)
        {
            // For photo, we loop the image for 3 seconds with Constrained Quality mode (CRF 24, max 300K)
            arguments = $"-loop 1 -i \"{inputPath}\" -vf \"{videoFilters}\" -c:v libvpx-vp9 -crf 24 -b:v 300K -pix_fmt yuva420p -an -t 3 -y \"{outputPath}\"";
        }
        else
        {
            // For video, we encode with dynamic bitrate capping, Constrained Quality mode, fixed 1s keyframe interval and optimized speed preset
            int crf = (duration <= 3.0) ? 24 : 32;
            arguments = $"-i \"{inputPath}\" -vf \"{videoFilters}\" -c:v libvpx-vp9 -crf {crf} -b:v {bitrateKbps}K -pix_fmt yuva420p -g 30 -speed 2 -an -t {duration.ToString(System.Globalization.CultureInfo.InvariantCulture)} -y \"{outputPath}\"";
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
