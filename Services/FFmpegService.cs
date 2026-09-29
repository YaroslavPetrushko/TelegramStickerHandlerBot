using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace TelegramHandlerBot.Services;

public class FFmpegService
{
    private readonly ILogger<FFmpegService> _logger;
    private readonly string _ffmpegPath;
    private readonly string _ffprobePath;
    private readonly int _processTimeoutSeconds;

    public FFmpegService(ILogger<FFmpegService> logger, IOptions<BotSettings> botSettings)
    {
        _logger = logger;
        var settings = botSettings?.Value;

        _processTimeoutSeconds = settings?.ProcessTimeoutSeconds > 0 ? settings.ProcessTimeoutSeconds : 60;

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

        _logger.LogInformation("FFmpeg service initialized. FFmpeg path: {FFmpegPath}, FFprobe path: {FFprobePath}, ProcessTimeout: {ProcessTimeoutSeconds}s", 
            _ffmpegPath, _ffprobePath, _processTimeoutSeconds);
    }

    private string GetFfprobePath() => _ffprobePath;

    private async Task WaitForProcessWithCancellationAsync(Process process, CancellationToken cancellationToken, TimeSpan? timeout = null)
    {
        var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(_processTimeoutSeconds);
        using var timeoutCts = new CancellationTokenSource(effectiveTimeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            await process.WaitForExitAsync(linkedCts.Token);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogError("FFmpeg/FFprobe process (PID {ProcessId}) exceeded execution timeout of {TimeoutSeconds}s. Terminating process.", 
                process.Id, effectiveTimeout.TotalSeconds);
            TryKillProcessTree(process);
            throw new TimeoutException($"Process timed out after {effectiveTimeout.TotalSeconds} seconds.");
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Killing FFmpeg/FFprobe process (PID {ProcessId}) due to cancellation.", process.Id);
            TryKillProcessTree(process);
            throw;
        }
    }

    private void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to kill process tree for PID {ProcessId}.", process.Id);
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

            var readOutputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            await WaitForProcessWithCancellationAsync(process, cancellationToken, TimeSpan.FromSeconds(Math.Min(15, _processTimeoutSeconds)));
            var output = await readOutputTask;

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

            var readOutputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            await WaitForProcessWithCancellationAsync(process, cancellationToken, TimeSpan.FromSeconds(Math.Min(15, _processTimeoutSeconds)));
            var output = await readOutputTask;

            if (process.ExitCode == 0 && !string.IsNullOrWhiteSpace(output))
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
            _logger.LogWarning(ex, "Failed to probe codec of {InputPath} using ffprobe.", inputPath);
        }

        return "";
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
                                break;

                            case LongVideoAction.Compress10s:
                                double targetDuration = Math.Min(probedDuration, 10.0);
                                speedupFactor = targetDuration / 3.0;
                                duration = 3.0;
                                bitrateKbps = 300;
                                break;

                            case LongVideoAction.CompressAdaptive:
                                duration = Math.Min(probedDuration, 10.0);
                                bitrateKbps = Math.Clamp((int)(1800.0 / duration), 50, 300);
                                break;

                            case LongVideoAction.CompressHeavy:
                                duration = probedDuration;
                                bitrateKbps = Math.Clamp((int)(1600.0 / duration), 30, 200);
                                break;
                        }
                    }
                }
            }

            int crf = 30;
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
                    // Clamp corner radius to at most half of the smaller dimension: min(r, min(W/2, H/2))
                    // This prevents geometric distortions (e.g. elongated ellipses or overlapping arcs) on wide or tall media.
                    filterList.Add($"geq=lum='p(X,Y)':a='st(0,min({r},min(W/2,H/2)));if(gt(abs(W/2-X),W/2-ld(0))*gt(abs(H/2-Y),H/2-ld(0)),if(lte(hypot(ld(0)-(W/2-abs(W/2-X)),ld(0)-(H/2-abs(H/2-Y))),ld(0)),alpha(X,Y),0),alpha(X,Y))'");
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
                            _logger.LogInformation("Reducing bitrate to {Bitrate} Kbps and increasing CRF to {Crf} for next attempt.", bitrateKbps, crf);
                        }
                    }
                }
                else
                {
                    _logger.LogWarning("Output file was not created on attempt {Attempt}.", attempt);
                }
            }

            if (!success && !File.Exists(outputPath))
            {
                throw new Exception("FFmpeg failed to produce an output file.");
            }
        }
        finally
        {
            if (tempPngPath != null && File.Exists(tempPngPath))
            {
                try
                {
                    File.Delete(tempPngPath);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to delete temporary PNG file: {TempPngPath}", tempPngPath);
                }
            }
        }
    }

    public async Task ConvertToPngAsync(string inputPath, string outputPath, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            Arguments = $"-i \"{inputPath}\" -y \"{outputPath}\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = startInfo };
        process.Start();
        await WaitForProcessWithCancellationAsync(process, cancellationToken);

        if (process.ExitCode != 0 || !File.Exists(outputPath))
        {
            throw new Exception($"FFmpeg failed to convert static sticker to PNG. Exit code: {process.ExitCode}");
        }
    }
}
