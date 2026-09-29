using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace TelegramHandlerBot.Services;

public class FFmpegService
{
    private readonly ILogger<FFmpegService> _logger;
    private readonly string _ffmpegPath;
    private readonly string _ffprobePath;

    public FFmpegService(ILogger<FFmpegService> logger, IOptions<BotSettings> botSettings)
    {
        _logger = logger;
        var settings = botSettings?.Value;

        // 1. Resolve ffmpeg.exe
        string? ffmpegExe = null;
        if (!string.IsNullOrWhiteSpace(settings?.FFmpegPath) && File.Exists(settings.FFmpegPath))
        {
            ffmpegExe = settings.FFmpegPath;
        }
        else
        {
            var candidatePaths = new[]
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg", "bin", "ffmpeg.exe"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg", "ffmpeg.exe"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tools", "ffmpeg", "win-x64", "ffmpeg.exe"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg.exe")
            };
            ffmpegExe = candidatePaths.FirstOrDefault(File.Exists);
        }

        if (string.IsNullOrEmpty(ffmpegExe))
        {
            ffmpegExe = "ffmpeg";
            _logger.LogWarning("ffmpeg.exe could not be found locally in the output directory. Will try to invoke it globally via system PATH.");
        }
        else
        {
            _logger.LogInformation("FFmpeg found locally at: {FFmpegPath}", ffmpegExe);
        }
        _ffmpegPath = ffmpegExe;

        // 2. Resolve ffprobe.exe
        string? ffprobeExe = null;
        if (!string.IsNullOrWhiteSpace(settings?.FFprobePath) && File.Exists(settings.FFprobePath))
        {
            ffprobeExe = settings.FFprobePath;
        }
        else
        {
            var ffmpegDir = Path.GetDirectoryName(_ffmpegPath);
            var candidateProbePaths = new[]
            {
                !string.IsNullOrEmpty(ffmpegDir) ? Path.Combine(ffmpegDir, "ffprobe.exe") : null,
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg", "bin", "ffprobe.exe"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg", "ffprobe.exe"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tools", "ffmpeg", "win-x64", "ffprobe.exe"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffprobe.exe")
            };
            ffprobeExe = candidateProbePaths.FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p));
        }

        if (string.IsNullOrEmpty(ffprobeExe))
        {
            ffprobeExe = "ffprobe";
            _logger.LogWarning("ffprobe.exe could not be found locally in the output directory. Will try to invoke it globally via system PATH.");
        }
        else
        {
            _logger.LogInformation("FFprobe found locally at: {FFprobePath}", ffprobeExe);
        }
        _ffprobePath = ffprobeExe;

        _logger.LogInformation("FFmpeg service initialized. FFmpeg path: {FFmpegPath}, FFprobe path: {FFprobePath}", _ffmpegPath, _ffprobePath);
    }

    private string GetFfprobePath() => _ffprobePath;

    private async Task WaitForProcessWithCancellationAsync(Process process, CancellationToken cancellationToken)
    {
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    _logger.LogInformation("Killing FFmpeg/FFprobe process (PID {ProcessId}) due to cancellation.", process.Id);
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to kill process on cancellation.");
            }
            throw;
        }
    }

    public async Task<double> GetVideoDurationAsync(string inputPath, CancellationToken cancellationToken)
    {
        var ffprobePath = GetFfprobePath();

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
            await WaitForProcessWithCancellationAsync(process, cancellationToken);

            if (process.ExitCode == 0 && double.TryParse(output.Trim(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double duration))
            {
                return duration;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to probe duration of {InputPath} using ffprobe.", inputPath);
        }

        return 0.0;
    }

    public async Task<string> GetVideoCodecAsync(string inputPath, CancellationToken cancellationToken)
    {
        var ffprobePath = GetFfprobePath();

        var startInfo = new ProcessStartInfo
        {
            FileName = ffprobePath,
            Arguments = $"-v error -select_streams v:0 -show_entries stream=codec_name -of default=noprint_wrappers=1:nokey=1 \"{inputPath}\"",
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
            await WaitForProcessWithCancellationAsync(process, cancellationToken);

            if (process.ExitCode == 0)
            {
                return output.Trim().ToLower();
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to probe video codec of {InputPath} using ffprobe.", inputPath);
        }

        return string.Empty;
    }

    public async Task ConvertToWebmStickerAsync(
        string inputPath, 
        string outputPath, 
        bool isPhoto, 
        LongVideoAction longVideo,
        CornerRadius corners,
        GifBackground removeGifBg,
        CancellationToken cancellationToken)
    {
        _logger.LogInformation("Converting {InputPath} to WebM sticker at {OutputPath}. IsPhoto: {IsPhoto}, LongVideoAction: {LongVideo}, Corners: {Corners}, RemoveGifBg: {RemoveGifBg}", 
            inputPath, outputPath, isPhoto, longVideo, corners, removeGifBg);

        string effectiveInputPath = inputPath;
        string? tempPngPath = null;

        try
        {
            // Bugfix 1: If input is a static WebP sticker, pre-convert it to transparent PNG
            // because FFmpeg loop demuxer often discards the alpha channel for WebP files.
            if (isPhoto && Path.GetExtension(inputPath).ToLower() == ".webp")
            {
                tempPngPath = Path.Combine(Path.GetDirectoryName(inputPath)!, $"{Guid.NewGuid()}.png");
                _logger.LogInformation("Input is WebP photo. Converting to temporary PNG first to preserve alpha channel: {TempPngPath}", tempPngPath);
                
                var pngStartInfo = new ProcessStartInfo
                {
                    FileName = _ffmpegPath,
                    Arguments = $"-i \"{inputPath}\" -y \"{tempPngPath}\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using (var pngProcess = new Process { StartInfo = pngStartInfo })
                {
                    pngProcess.Start();
                    await WaitForProcessWithCancellationAsync(pngProcess, cancellationToken);
                    if (pngProcess.ExitCode == 0 && File.Exists(tempPngPath))
                    {
                        effectiveInputPath = tempPngPath;
                    }
                    else
                    {
                        _logger.LogWarning("Failed to pre-convert WebP to PNG. Attempting direct WebP processing.");
                        tempPngPath = null;
                    }
                }
            }

            double duration = 3.0;
            int bitrateKbps = 300;
            string inputDecoder = "";
            double speedupFactor = 1.0;

            if (!isPhoto)
            {
                // Bugfix 2: For WebM inputs with transparency (VP9/VP8), we must explicitly set
                // the libvpx-vp9/libvpx decoder before the input flag to preserve the alpha channel track.
                var codec = await GetVideoCodecAsync(inputPath, cancellationToken);
                if (codec == "vp9")
                {
                    inputDecoder = "-c:v libvpx-vp9 ";
                    _logger.LogInformation("WebM input uses VP9. Using libvpx-vp9 input decoder to preserve alpha.");
                }
                else if (codec == "vp8")
                {
                    inputDecoder = "-c:v libvpx ";
                    _logger.LogInformation("WebM input uses VP8. Using libvpx input decoder to preserve alpha.");
                }

                var probedDuration = await GetVideoDurationAsync(inputPath, cancellationToken);
                if (probedDuration > 0.1)
                {
                    if (probedDuration <= 3.0)
                    {
                        duration = probedDuration;
                        bitrateKbps = 300;
                    }
                    else
                    {
                        switch (longVideo)
                        {
                            case LongVideoAction.Trim:
                                duration = 3.0;
                                bitrateKbps = 300;
                                _logger.LogInformation("Trimming long video ({ProbedDuration}s) to 3s.", probedDuration);
                                break;

                            case LongVideoAction.Compress10s:
                                speedupFactor = probedDuration > 10.0 ? Math.Min(1.5, probedDuration / 10.0) : 1.0;
                                duration = Math.Min(10.0, probedDuration / speedupFactor);
                                bitrateKbps = Math.Clamp((int)(1800.0 / duration), 50, 300);
                                _logger.LogInformation("Compress10s: long video ({ProbedDuration}s) -> speedup {SpeedupFactor}x, target duration {Duration}s, bitrate {BitrateKbps} Kbps.", 
                                    probedDuration, speedupFactor, duration, bitrateKbps);
                                break;

                            case LongVideoAction.CompressAdaptive:
                                double targetD = Math.Min(probedDuration, 12.0);
                                duration = targetD;
                                bitrateKbps = Math.Clamp((int)(1800.0 / duration), 50, 300);
                                _logger.LogInformation("CompressAdaptive: long video ({ProbedDuration}s) -> target duration {Duration}s, bitrate {BitrateKbps} Kbps.", 
                                    probedDuration, duration, bitrateKbps);
                                break;

                            case LongVideoAction.CompressHeavy:
                                duration = Math.Min(30.0, probedDuration);
                                bitrateKbps = Math.Clamp((int)(1800.0 / duration), 50, 300);
                                _logger.LogInformation("CompressHeavy: long video ({ProbedDuration}s) -> target duration {Duration}s, bitrate {BitrateKbps} Kbps.", 
                                    probedDuration, duration, bitrateKbps);
                                break;
                        }
                    }
                }
            }

            int crf = 32;
            if (duration <= 3.0)
            {
                crf = 24;
            }
            else if (duration > 15.0)
            {
                crf = 36;
            }

            int maxAttempts = 4;
            int attempt = 0;
            bool success = false;

            while (attempt < maxAttempts)
            {
                attempt++;

                // Build dynamic filters
                var filterList = new List<string>
                {
                    // Force conversion to transparent pixel format first to preserve transparency during scaling
                    "format=yuva420p"
                };

                if (removeGifBg == GifBackground.Black)
                {
                    // colorkey=color:similarity:blend
                    filterList.Add("colorkey=black:0.05:0.05");
                }
                else if (removeGifBg == GifBackground.White)
                {
                    filterList.Add("colorkey=white:0.05:0.05");
                }

                // Scale so that the largest side is exactly 512px, other side is even and <= 512px
                filterList.Add("scale='if(gte(iw,ih),512,-2)':'if(gte(iw,ih),-2,512)'");

                if (speedupFactor > 1.01)
                {
                    filterList.Add($"setpts={(1.0 / speedupFactor).ToString(System.Globalization.CultureInfo.InvariantCulture)}*PTS");
                }

                filterList.Add("fps=30");

                // Apply corners rounding using geq filter to manipulate alpha channel
                if (corners == CornerRadius.Circle)
                {
                    filterList.Add("geq=lum='p(X,Y)':a='if(lte(pow(X-W/2,2)/pow(W/2,2)+pow(Y-H/2,2)/pow(H/2,2),1),alpha(X,Y),0)'");
                }
                else if (corners != CornerRadius.None)
                {
                    int r = (int)corners;
                    filterList.Add($"geq=lum='p(X,Y)':a='if(gt(abs(W/2-X),W/2-{r})*gt(abs(H/2-Y),H/2-{r}),if(lte(hypot({r}-(W/2-abs(W/2-X)),{r}-(H/2-abs(H/2-Y))),{r}),alpha(X,Y),0),alpha(X,Y))'");
                }

                string videoFilters = string.Join(",", filterList);

                string arguments;
                if (isPhoto)
                {
                    arguments = $"-loop 1 -i \"{effectiveInputPath}\" -vf \"{videoFilters}\" -c:v libvpx-vp9 -crf 24 -b:v 300K -pix_fmt yuva420p -an -t 3 -y \"{outputPath}\"";
                }
                else
                {
                    arguments = $"{inputDecoder}-i \"{effectiveInputPath}\" -vf \"{videoFilters}\" -c:v libvpx-vp9 -crf {crf} -b:v {bitrateKbps}K -pix_fmt yuva420p -g 30 -speed 2 -an -t {duration.ToString(System.Globalization.CultureInfo.InvariantCulture)} -y \"{outputPath}\"";
                }

                _logger.LogInformation("Processing attempt {Attempt}/{MaxAttempts} with duration={Duration}s, speedup={Speedup}x, bitrate={Bitrate}Kbps, crf={Crf}", 
                    attempt, maxAttempts, duration, speedupFactor, bitrateKbps, crf);

                var startInfo = new ProcessStartInfo
                {
                    FileName = _ffmpegPath,
                    Arguments = arguments,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using (var process = new Process { StartInfo = startInfo })
                {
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

                    await WaitForProcessWithCancellationAsync(process, cancellationToken);

                    if (process.ExitCode != 0)
                    {
                        string errorOutput = errorBuilder.ToString();
                        _logger.LogError("FFmpeg failed with exit code {ExitCode}. Error output: {ErrorOutput}", process.ExitCode, errorOutput);
                        throw new Exception($"FFmpeg process exited with code {process.ExitCode}. Errors: {errorOutput}");
                    }
                }

                if (File.Exists(outputPath))
                {
                    long fileSize = new FileInfo(outputPath).Length;
                    _logger.LogInformation("Attempt {Attempt} output file size: {FileSize} bytes ({FileSizeKB:F2} KB)", 
                        attempt, fileSize, fileSize / 1024.0);

                    if (fileSize <= 256 * 1024 || isPhoto)
                    {
                        success = true;
                        _logger.LogInformation("Successfully converted to WebM sticker under 256 KB. Size: {FileSizeKB:F2} KB.", fileSize / 1024.0);
                        break;
                    }
                    else
                    {
                        _logger.LogWarning("File size {FileSizeKB:F2} KB exceeds the 256 KB limit.", fileSize / 1024.0);
                        if (attempt == maxAttempts)
                        {
                            break;
                        }

                        if (longVideo == LongVideoAction.CompressAdaptive)
                        {
                            if (duration > 3.1)
                            {
                                int prevBitrate = bitrateKbps;
                                duration = Math.Max(3.0, duration - 1.0);
                                int calculatedBitrate = Math.Clamp((int)(1800.0 / duration), 50, 300);
                                bitrateKbps = Math.Min(prevBitrate, calculatedBitrate);
                                _logger.LogInformation("Adaptive mode: trimmed 1s. New duration: {Duration}s, bitrate: {Bitrate} Kbps (capped from {PrevBitrate} Kbps).", duration, bitrateKbps, prevBitrate);
                            }
                            else
                            {
                                bitrateKbps = Math.Max(30, (int)(bitrateKbps * 0.8));
                                crf = Math.Min(50, crf + 4);
                                _logger.LogInformation("Adaptive mode already at minimum duration (3s). Reducing bitrate to {Bitrate} Kbps and increasing CRF to {Crf}.", bitrateKbps, crf);
                            }
                        }
                        else
                        {
                            double ratio = 240.0 * 1024.0 / fileSize;
                            if (ratio >= 0.95) ratio = 0.85; // ensure a significant drop
                            bitrateKbps = Math.Max(30, (int)(bitrateKbps * ratio));
                            crf = Math.Min(50, crf + 4);
                            _logger.LogInformation("Reducing bitrate to {Bitrate} Kbps and increasing CRF to {Crf}.", bitrateKbps, crf);
                        }
                    }
                }
                else
                {
                    throw new Exception("FFmpeg completed but output file was not found.");
                }
            }

            if (!success)
            {
                _logger.LogWarning("Failed to compress video below 256 KB after {MaxAttempts} attempts. Sending final file anyway.", maxAttempts);
            }

            _logger.LogInformation("Successfully converted {InputPath} to WebM sticker.", inputPath);
        }
        finally
        {
            // Clean up temporary PNG if it was created
            if (!string.IsNullOrEmpty(tempPngPath) && File.Exists(tempPngPath))
            {
                try
                {
                    File.Delete(tempPngPath);
                    _logger.LogDebug("Deleted temporary pre-converted PNG: {Path}", tempPngPath);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to delete temporary PNG: {Path}", tempPngPath);
                }
            }
        }
    }

    public async Task ConvertToPngAsync(string inputPath, string outputPath, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            Arguments = $"-i \"{inputPath}\" -pix_fmt rgba -y \"{outputPath}\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = startInfo };
        process.Start();
        await WaitForProcessWithCancellationAsync(process, cancellationToken);
        if (process.ExitCode != 0)
        {
            throw new Exception($"FFmpeg failed to convert WebP to PNG with exit code {process.ExitCode}");
        }
    }
}
