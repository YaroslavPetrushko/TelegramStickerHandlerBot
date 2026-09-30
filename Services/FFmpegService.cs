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
        VideoCompressionCategory compressionCategory, 
        VideoCompressionMode compressionMode, 
        VideoSpeed videoSpeed, 
        CornerRadius corners, 
        GifBackground removeGifBg,
        VideoEffect effect,
        CancellationToken cancellationToken)
    {
        string effectiveInputPath = inputPath;
        string? tempPngPath = null;
        string? candidatePath = null;

        try
        {
            // Bugfix 1: If input is a static WebP sticker, pre-convert it to transparent PNG
            // because FFmpeg loop demuxer often discards the alpha channel for WebP files.
            if (isPhoto && Path.GetExtension(inputPath).ToLower() == ".webp")
            {
                tempPngPath = Path.Combine(Path.GetDirectoryName(inputPath)!, $"{Guid.NewGuid()}.png");
                _logger.LogInformation("Input is WebP photo. Pre-converting to temporary PNG to preserve alpha channel: {TempPngPath}", tempPngPath);
                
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

            // Common filter pipeline builder: ensures original aspect ratio is preserved without empty/extra pixels
            string BuildFilterGraph(double speedup, VideoEffect activeEffect, double targetDur, VideoCompressionCategory category)
            {
                var preFilters = new List<string> { "format=yuva420p" };

                if (removeGifBg == GifBackground.Black)
                {
                    preFilters.Add("colorkey=black:0.05:0.05");
                }
                else if (removeGifBg == GifBackground.White)
                {
                    preFilters.Add("colorkey=white:0.05:0.05");
                }

                // Preserve original aspect ratio: scale the largest side to 512, keeping the other side even and <= 512
                preFilters.Add("scale='if(gte(iw,ih),512,-2)':'if(gte(iw,ih),-2,512)'");

                if (speedup > 1.01)
                {
                    preFilters.Add($"setpts={(1.0 / speedup).ToString(System.Globalization.CultureInfo.InvariantCulture)}*PTS");
                }

                preFilters.Add("fps=30");

                var postFilters = new List<string>();
                if (corners == CornerRadius.Circle)
                {
                    postFilters.Add("geq=lum='p(X,Y)':a='if(lte(pow(X-W/2,2)/pow(W/2,2)+pow(Y-H/2,2)/pow(H/2,2),1),alpha(X,Y),0)'");
                }
                else if (corners != CornerRadius.None)
                {
                    int r = (int)corners;
                    // Clamp corner radius to min(r, min(W/2, H/2)) to prevent geometric distortions
                    postFilters.Add($"geq=lum='p(X,Y)':a='st(0,min({r},min(W/2,H/2)));if(gt(abs(W/2-X),W/2-ld(0))*gt(abs(H/2-Y),H/2-ld(0)),if(lte(hypot(ld(0)-(W/2-abs(W/2-X)),ld(0)-(H/2-abs(H/2-Y))),ld(0)),alpha(X,Y),0),alpha(X,Y))'");
                }

                string preStr = string.Join(",", preFilters);
                string postStr = postFilters.Count > 0 ? "," + string.Join(",", postFilters) : "";
                var culture = System.Globalization.CultureInfo.InvariantCulture;

                switch (activeEffect)
                {
                    case VideoEffect.Reverse:
                        return $"{preStr},reverse{postStr}";

                    case VideoEffect.FreezeFrame:
                    {
                        double freezeActionDur = Math.Max(0.5, targetDur - 1.0);
                        return $"{preStr},trim=0:{freezeActionDur.ToString("F4", culture)},setpts=PTS-STARTPTS,tpad=stop_mode=clone:stop_duration=1{postStr}";
                    }

                    case VideoEffect.Boomerang:
                    {
                        if (category == VideoCompressionCategory.UpTo3s)
                        {
                            // Boomerang with auto-speedup: plays entire segment up to 3s at 2x speed forward + backward without trimming
                            return $"{preStr},trim=0:{targetDur.ToString("F4", culture)},setpts=0.5*PTS,split=2[fwd][to_rev];[to_rev]reverse[rev];[fwd][rev]concat=n=2:v=1:a=0,format=yuva420p{postStr}";
                        }
                        else
                        {
                            // Boomerang with full length: normal speed forward + backward up to 10s sticker limit
                            double halfDur = targetDur / 2.0;
                            return $"{preStr},trim=0:{halfDur.ToString("F4", culture)},setpts=PTS-STARTPTS,split=2[fwd][to_rev];[to_rev]reverse[rev];[fwd][rev]concat=n=2:v=1:a=0,format=yuva420p{postStr}";
                        }
                    }

                    case VideoEffect.Crossfade:
                    {
                        const double transitionDur = 5.0 / 30.0; // 5 frames @ 30 fps (~0.166667s)
                        double offset = targetDur - (2.0 * transitionDur);
                        return $"{preStr},trim=0:{targetDur.ToString("F4", culture)},setpts=PTS-STARTPTS,split=2[main][loop];[main]trim={transitionDur.ToString("F4", culture)}:{targetDur.ToString("F4", culture)},setpts=PTS-STARTPTS[m];[loop]trim=0:{transitionDur.ToString("F4", culture)},setpts=PTS-STARTPTS[l];[m][l]xfade=transition=fade:duration={transitionDur.ToString("F4", culture)}:offset={offset.ToString("F4", culture)},format=yuva420p{postStr}";
                    }

                    case VideoEffect.None:
                    default:
                        return string.IsNullOrEmpty(postStr) ? preStr : preStr + postStr;
                }
            }

            // Case 1: Photo -> Video Sticker (Standard default parameters: 3s loop, CRF 24, 300 Kbps)
            if (isPhoto)
            {
                _logger.LogInformation("Converting photo {InputPath} to WebM sticker with default parameters (Duration: 3s, CRF: 24, Bitrate: 300K).", inputPath);
                string photoFilters = BuildFilterGraph(1.0, VideoEffect.None, 3.0, compressionCategory);
                string photoArgs = $"-loop 1 -i \"{effectiveInputPath}\" -vf \"{photoFilters}\" -c:v libvpx-vp9 -crf 24 -b:v 300K -pix_fmt yuva420p -an -t 3 -y \"{outputPath}\"";

                await RunFFmpegCommandAsync(photoArgs, cancellationToken);

                if (File.Exists(outputPath))
                {
                    long size = new FileInfo(outputPath).Length;
                    _logger.LogInformation("Photo sticker created successfully. Size: {SizeKB:F2} KB", size / 1024.0);
                    if (size > 256 * 1024)
                    {
                        _logger.LogWarning("Photo sticker exceeds 256 KB ({SizeKB:F2} KB). Retrying with CRF 28, 200 Kbps.", size / 1024.0);
                        string fallbackArgs = $"-loop 1 -i \"{effectiveInputPath}\" -vf \"{photoFilters}\" -c:v libvpx-vp9 -crf 28 -b:v 200K -pix_fmt yuva420p -an -t 3 -y \"{outputPath}\"";
                        await RunFFmpegCommandAsync(fallbackArgs, cancellationToken);
                    }
                }
                return;
            }

            // Case 2: Video -> Sticker
            string inputDecoder = "";
            var codec = await GetVideoCodecAsync(inputPath, cancellationToken);
            if (codec == "vp9")
            {
                inputDecoder = "-c:v libvpx-vp9 ";
                _logger.LogInformation("Input uses VP9. Using libvpx-vp9 decoder to preserve alpha transparency.");
            }
            else if (codec == "vp8")
            {
                inputDecoder = "-c:v libvpx ";
                _logger.LogInformation("Input uses VP8. Using libvpx decoder to preserve alpha transparency.");
            }

            double probedDuration = await GetVideoDurationAsync(inputPath, cancellationToken);
            if (probedDuration <= 0.1) probedDuration = 3.0;

            double speedupFactor = videoSpeed switch
            {
                VideoSpeed.Speed1_5x => 1.5,
                VideoSpeed.Speed2x => 2.0,
                _ => 1.0
            };

            double maxAllowedDuration = compressionCategory == VideoCompressionCategory.UpTo10s ? 10.0 : 3.0;
            double effectiveDuration = probedDuration / speedupFactor;
            double targetDuration = Math.Min(effectiveDuration, maxAllowedDuration);
            if (targetDuration < 0.5) targetDuration = 0.5;

            // Effect duration safety checks
            VideoEffect activeEffect = effect;
            if (activeEffect == VideoEffect.Crossfade)
            {
                // Crossfade needs at least 2 * 5 frames (approx 0.34s) plus margin -> min 1.0s
                if (targetDuration < 1.0)
                {
                    _logger.LogWarning("Video duration ({Duration:F2}s) is too short for crossfade. Disabling crossfade effect.", targetDuration);
                    activeEffect = VideoEffect.None;
                }
            }
            else if (activeEffect == VideoEffect.FreezeFrame)
            {
                // Freeze frame requires at least 1.5s (0.5s action + 1s freeze)
                if (targetDuration < 1.5)
                {
                    _logger.LogWarning("Video duration ({Duration:F2}s) is too short for freeze frame. Disabling freeze frame effect.", targetDuration);
                    activeEffect = VideoEffect.None;
                }
            }

            // Output duration and target duration after effect processing
            double outputDuration = targetDuration;
            if (activeEffect == VideoEffect.Crossfade)
            {
                // xfade overlap reduces total duration by transition duration (5 frames @ 30fps)
                outputDuration = targetDuration - (5.0 / 30.0);
            }
            else if (activeEffect == VideoEffect.Boomerang)
            {
                if (compressionCategory == VideoCompressionCategory.UpTo3s)
                {
                    // Boomerang (Auto-SpeedUp): preserves entire video up to 3s, speeds up 2x -> output is targetDuration <= 3.0s
                    outputDuration = targetDuration;
                }
                else
                {
                    // Boomerang (Full Length): plays up to 5s at normal speed forward + backward -> output up to 10.0s
                    double halfDur = Math.Min(effectiveDuration, 5.0);
                    if (halfDur < 0.5) halfDur = 0.5;
                    outputDuration = halfDur * 2.0;
                    targetDuration = outputDuration;
                }
            }

            _logger.LogInformation("Processing video sticker: Input={InputPath}, ProbedDuration={ProbedDuration:F2}s, Speed={Speedup}x, EffectiveDuration={EffectiveDuration:F2}s, TargetDuration={TargetDuration:F2}s, OutputDuration={OutputDuration:F2}s, MaxLimit={MaxAllowedDuration}s, Mode={Mode}, Effect={Effect}, Category={Category}", 
                inputPath, probedDuration, speedupFactor, effectiveDuration, targetDuration, outputDuration, maxAllowedDuration, compressionMode, activeEffect, compressionCategory);

            string videoFilters = BuildFilterGraph(speedupFactor, activeEffect, targetDuration, compressionCategory);

            // Execute selected compression algorithm
            switch (compressionMode)
            {
                case VideoCompressionMode.Trim:
                    await ExecuteTrimCompressionAsync(effectiveInputPath, outputPath, inputDecoder, videoFilters, outputDuration, cancellationToken);
                    break;

                case VideoCompressionMode.Adaptive:
                    await ExecuteAdaptiveCompressionAsync(effectiveInputPath, outputPath, inputDecoder, videoFilters, outputDuration, cancellationToken);
                    break;

                case VideoCompressionMode.Heavy:
                    candidatePath = outputPath + ".candidate.webm";
                    await ExecuteHeavyCompressionAsync(effectiveInputPath, outputPath, candidatePath, inputDecoder, videoFilters, outputDuration, cancellationToken);
                    break;
            }

            if (!File.Exists(outputPath))
            {
                throw new Exception("FFmpeg failed to produce an output file.");
            }
        }
        finally
        {
            if (tempPngPath != null && File.Exists(tempPngPath))
            {
                try { File.Delete(tempPngPath); } catch { }
            }
            if (candidatePath != null && File.Exists(candidatePath))
            {
                try { File.Delete(candidatePath); } catch { }
            }
        }
    }

    #region Compression Algorithms

    /// <summary>
    /// Mode 1: Trim
    /// Preserves original visual quality as much as possible, trimming video cleanly to target duration.
    /// </summary>
    private async Task ExecuteTrimCompressionAsync(
        string inputPath, 
        string outputPath, 
        string inputDecoder, 
        string videoFilters, 
        double duration, 
        CancellationToken cancellationToken)
    {
        _logger.LogInformation("--> Executing Trim compression: Target duration {Duration:F2}s", duration);

        int crf = 15;
        int bitrateKbps = Math.Clamp((int)(1900.0 / duration), 120, 500);

        for (int attempt = 1; attempt <= 3; attempt++)
        {
            string args = $"{inputDecoder}-i \"{inputPath}\" -vf \"{videoFilters}\" -c:v libvpx-vp9 -crf {crf} -b:v {bitrateKbps}K -pix_fmt yuva420p -g 30 -speed 2 -an -t {duration.ToString(System.Globalization.CultureInfo.InvariantCulture)} -y \"{outputPath}\"";

            _logger.LogInformation("[Trim Attempt {Attempt}/3] Starting encode: duration={Duration:F2}s, bitrate={Bitrate}Kbps, crf={Crf}", 
                attempt, duration, bitrateKbps, crf);

            await RunFFmpegCommandAsync(args, cancellationToken);

            if (File.Exists(outputPath))
            {
                long size = new FileInfo(outputPath).Length;
                _logger.LogInformation("[Trim Attempt {Attempt}/3] Output size: {SizeKB:F2} KB (limit: 256 KB)", attempt, size / 1024.0);

                if (size <= 256 * 1024)
                {
                    _logger.LogInformation("[Trim Success] Attempt {Attempt} produced valid sticker ({SizeKB:F2} KB <= 256 KB).", attempt, size / 1024.0);
                    return;
                }

                // Adjust for next attempt
                if (attempt == 1)
                {
                    crf = 28;
                    bitrateKbps = Math.Clamp((int)(bitrateKbps * 0.8), 80, 240);
                }
                else if (attempt == 2)
                {
                    crf = 32;
                    bitrateKbps = Math.Clamp((int)(bitrateKbps * 0.75), 60, 180);
                }
            }
        }

        _logger.LogWarning("[Trim Final] Output file slightly exceeds 256 KB. Handing over to Telegram API.");
    }

    /// <summary>
    /// Mode 2: Adaptive (Top-Down)
    /// Searches from highest quality down to lower quality until file fits within 256 KB.
    /// The first pass that meets <= 256 KB is the highest-quality candidate possible.
    /// </summary>
    private async Task ExecuteAdaptiveCompressionAsync(
        string inputPath, 
        string outputPath, 
        string inputDecoder, 
        string videoFilters, 
        double duration, 
        CancellationToken cancellationToken)
    {
        _logger.LogInformation("--> Executing Adaptive (top-down) compression: Target duration {Duration:F2}s", duration);

        int crf = 10; // High initial quality
        int bitrateKbps = Math.Clamp((int)(2000.0 / duration), 140, 1000);
        int maxAttempts = 8;

        int prevOverLimitBitrate = 0;
        int prevOverLimitCrf = 0;
        bool hasOverLimit = false;

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            string args = $"{inputDecoder}-i \"{inputPath}\" -vf \"{videoFilters}\" -c:v libvpx-vp9 -crf {crf} -b:v {bitrateKbps}K -pix_fmt yuva420p -g 30 -speed 2 -an -t {duration.ToString(System.Globalization.CultureInfo.InvariantCulture)} -y \"{outputPath}\"";

            _logger.LogInformation("[Adaptive Attempt {Attempt}/{MaxAttempts}] Starting encode: duration={Duration:F2}s, bitrate={Bitrate}Kbps, crf={Crf}", 
                attempt, maxAttempts, duration, bitrateKbps, crf);

            await RunFFmpegCommandAsync(args, cancellationToken);

            if (File.Exists(outputPath))
            {
                long size = new FileInfo(outputPath).Length;
                _logger.LogInformation("[Adaptive Attempt {Attempt}/{MaxAttempts}] Output size: {SizeKB:F2} KB (limit: 256 KB)", attempt, maxAttempts, size / 1024.0);

                if (size <= 256 * 1024)
                {
                    _logger.LogInformation("[Adaptive Success] Top-down candidate accepted on attempt {Attempt}/{MaxAttempts} ({SizeKB:F2} KB <= 256 KB, crf={Crf}, bitrate={Bitrate}Kbps).", 
                        attempt, maxAttempts, size / 1024.0, crf, bitrateKbps);

                    // Mini-step: If we stepped down from an overflowing attempt and have > 10 KB margin to 256 KB limit,
                    // interpolate a midpoint candidate between the failing high-quality pass and the current safe pass.
                    long marginBytes = (256 * 1024) - size;
                    if (hasOverLimit && marginBytes > 10 * 1024)
                    {
                        int midBitrate = (prevOverLimitBitrate + bitrateKbps) / 2;
                        int midCrf = (prevOverLimitCrf + crf) / 2;

                        if (midBitrate > bitrateKbps || midCrf < crf)
                        {
                            string candidatePath = outputPath + ".ministep.webm";
                            try
                            {
                                _logger.LogInformation("[Adaptive Mini-Step] Current size is {SizeKB:F2} KB (margin: {MarginKB:F2} KB). Testing midpoint: bitrate={MidBitrate}Kbps (prev failed: {HighBitrate}Kbps, current: {LowBitrate}Kbps), crf={MidCrf} (prev: {HighCrf}, current: {LowCrf})",
                                    size / 1024.0, marginBytes / 1024.0, midBitrate, prevOverLimitBitrate, bitrateKbps, midCrf, prevOverLimitCrf, crf);

                                string miniStepArgs = $"{inputDecoder}-i \"{inputPath}\" -vf \"{videoFilters}\" -c:v libvpx-vp9 -crf {midCrf} -b:v {midBitrate}K -pix_fmt yuva420p -g 30 -speed 2 -an -t {duration.ToString(System.Globalization.CultureInfo.InvariantCulture)} -y \"{candidatePath}\"";
                                await RunFFmpegCommandAsync(miniStepArgs, cancellationToken);

                                if (File.Exists(candidatePath))
                                {
                                    long candidateSize = new FileInfo(candidatePath).Length;
                                    _logger.LogInformation("[Adaptive Mini-Step] Candidate output size: {CandidateSizeKB:F2} KB (limit: 256 KB)", candidateSize / 1024.0);

                                    if (candidateSize <= 256 * 1024)
                                    {
                                        File.Copy(candidatePath, outputPath, overwrite: true);
                                        _logger.LogInformation("[Adaptive Mini-Step Success] Candidate accepted ({CandidateSizeKB:F2} KB <= 256 KB, crf={Crf}, bitrate={Bitrate}Kbps). Quality boosted.",
                                            candidateSize / 1024.0, midCrf, midBitrate);
                                    }
                                    else
                                    {
                                        _logger.LogInformation("[Adaptive Mini-Step Overflow] Candidate exceeded 256 KB ({CandidateSizeKB:F2} KB). Retaining safe attempt {Attempt} ({SizeKB:F2} KB).",
                                            candidateSize / 1024.0, attempt, size / 1024.0);
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                _logger.LogWarning(ex, "[Adaptive Mini-Step] Failed during mini-step execution. Retaining safe attempt {Attempt}.", attempt);
                            }
                            finally
                            {
                                if (File.Exists(candidatePath))
                                {
                                    try { File.Delete(candidatePath); } catch { }
                                }
                            }
                        }
                    }

                    return;
                }

                // File exceeds 256 KB: record overflowing parameters before stepping down
                prevOverLimitBitrate = bitrateKbps;
                prevOverLimitCrf = crf;
                hasOverLimit = true;

                // File exceeds 256 KB: calculate dynamic step-down ratio to target ~235 KB
                double ratio = (235.0 * 1024.0) / size;
                if (ratio >= 0.95) ratio = 0.85; // ensure meaningful reduction
                bitrateKbps = Math.Max(40, (int)(bitrateKbps * ratio));
                crf = Math.Min(48, crf + 4);

                _logger.LogInformation("[Adaptive Step-Down] Adjusting parameters for attempt {NextAttempt}: new bitrate={Bitrate}Kbps, new crf={Crf}", 
                    attempt + 1, bitrateKbps, crf);
            }
        }

        _logger.LogWarning("[Adaptive Final] Completed {MaxAttempts} attempts. Sending best output file.", maxAttempts);
    }

    /// <summary>
    /// Mode 3: Heavy (Bottom-Up)
    /// Starts from safe conservative parameters (guaranteeing <= 256 KB fit),
    /// then tests higher quality passes. If a higher quality pass exceeds 256 KB,
    /// falls back to the previous successful candidate.
    /// </summary>
    private async Task ExecuteHeavyCompressionAsync(
        string inputPath, 
        string outputPath, 
        string candidatePath, 
        string inputDecoder, 
        string videoFilters, 
        double duration, 
        CancellationToken cancellationToken)
    {
        _logger.LogInformation("--> Executing Heavy (bottom-up) compression: Target duration {Duration:F2}s", duration);

        // Pass 1: Baseline conservative parameters guaranteed to fit under 256 KB
        int crf = 16;
        int bitrateKbps = Math.Clamp((int)(1100.0 / duration), 35, 400);
        long bestSize = 0;

        string pass1Args = $"{inputDecoder}-i \"{inputPath}\" -vf \"{videoFilters}\" -c:v libvpx-vp9 -crf {crf} -b:v {bitrateKbps}K -pix_fmt yuva420p -g 30 -speed 2 -an -t {duration.ToString(System.Globalization.CultureInfo.InvariantCulture)} -y \"{candidatePath}\"";

        _logger.LogInformation("[Heavy Attempt 1/3 (Baseline)] Starting encode: duration={Duration:F2}s, bitrate={Bitrate}Kbps, crf={Crf}", 
            duration, bitrateKbps, crf);

        await RunFFmpegCommandAsync(pass1Args, cancellationToken);

        if (!File.Exists(candidatePath))
        {
            throw new Exception("FFmpeg Heavy mode failed to produce candidate file on baseline pass.");
        }

        long pass1Size = new FileInfo(candidatePath).Length;
        _logger.LogInformation("[Heavy Attempt 1/3 (Baseline)] Output size: {SizeKB:F2} KB", pass1Size / 1024.0);

        if (pass1Size <= 256 * 1024)
        {
            File.Copy(candidatePath, outputPath, overwrite: true);
            bestSize = pass1Size;
            _logger.LogInformation("[Heavy Promoted] Baseline pass accepted as candidate ({SizeKB:F2} KB <= 256 KB). Attempting quality upgrade (bottom-up)...", bestSize / 1024.0);

            // Pass 2: Boost quality by ~35% bitrate and lower CRF by 5
            int pass2Bitrate = (int)(bitrateKbps * 1.35);
            int pass2Crf = Math.Max(22, crf - 5);

            string pass2Args = $"{inputDecoder}-i \"{inputPath}\" -vf \"{videoFilters}\" -c:v libvpx-vp9 -crf {pass2Crf} -b:v {pass2Bitrate}K -pix_fmt yuva420p -g 30 -speed 2 -an -t {duration.ToString(System.Globalization.CultureInfo.InvariantCulture)} -y \"{candidatePath}\"";

            _logger.LogInformation("[Heavy Attempt 2/3 (Upgrade 1)] Starting encode: bitrate={Bitrate}Kbps, crf={Crf}", pass2Bitrate, pass2Crf);
            await RunFFmpegCommandAsync(pass2Args, cancellationToken);

            if (File.Exists(candidatePath))
            {
                long pass2Size = new FileInfo(candidatePath).Length;
                _logger.LogInformation("[Heavy Attempt 2/3 (Upgrade 1)] Output size: {SizeKB:F2} KB", pass2Size / 1024.0);

                if (pass2Size <= 256 * 1024)
                {
                    File.Copy(candidatePath, outputPath, overwrite: true);
                    bestSize = pass2Size;
                    _logger.LogInformation("[Heavy Promoted] Upgrade 1 accepted ({SizeKB:F2} KB <= 256 KB). Attempting Upgrade 2...", bestSize / 1024.0);

                    // Pass 3: Final fine-tuning upgrade
                    int pass3Bitrate = (int)(pass2Bitrate * 1.25);
                    int pass3Crf = Math.Max(20, pass2Crf - 4);

                    string pass3Args = $"{inputDecoder}-i \"{inputPath}\" -vf \"{videoFilters}\" -c:v libvpx-vp9 -crf {pass3Crf} -b:v {pass3Bitrate}K -pix_fmt yuva420p -g 30 -speed 2 -an -t {duration.ToString(System.Globalization.CultureInfo.InvariantCulture)} -y \"{candidatePath}\"";

                    _logger.LogInformation("[Heavy Attempt 3/3 (Upgrade 2)] Starting encode: bitrate={Bitrate}Kbps, crf={Crf}", pass3Bitrate, pass3Crf);
                    await RunFFmpegCommandAsync(pass3Args, cancellationToken);

                    if (File.Exists(candidatePath))
                    {
                        long pass3Size = new FileInfo(candidatePath).Length;
                        _logger.LogInformation("[Heavy Attempt 3/3 (Upgrade 2)] Output size: {SizeKB:F2} KB", pass3Size / 1024.0);

                        if (pass3Size <= 256 * 1024)
                        {
                            File.Copy(candidatePath, outputPath, overwrite: true);
                            bestSize = pass3Size;
                            _logger.LogInformation("[Heavy Success] Upgrade 2 accepted ({SizeKB:F2} KB <= 256 KB). Max possible quality achieved.", bestSize / 1024.0);
                        }
                        else
                        {
                            _logger.LogInformation("[Heavy Reverted] Upgrade 2 exceeded 256 KB ({SizeKB:F2} KB). Retaining best candidate from Upgrade 1 ({BestSizeKB:F2} KB).", 
                                pass3Size / 1024.0, bestSize / 1024.0);
                        }
                    }
                }
                else
                {
                    _logger.LogInformation("[Heavy Reverted] Upgrade 1 exceeded 256 KB ({SizeKB:F2} KB). Retaining safe baseline candidate ({BestSizeKB:F2} KB).", 
                        pass2Size / 1024.0, bestSize / 1024.0);
                }
            }
        }
        else
        {
            // Edge case: baseline exceeded 256 KB -> perform emergency fallback pass
            _logger.LogWarning("[Heavy Emergency] Baseline pass exceeded 256 KB ({SizeKB:F2} KB). Running emergency minimum-bitrate encode.", pass1Size / 1024.0);
            string emergencyArgs = $"{inputDecoder}-i \"{inputPath}\" -vf \"{videoFilters}\" -c:v libvpx-vp9 -crf 48 -b:v 35K -pix_fmt yuva420p -g 30 -speed 2 -an -t {duration.ToString(System.Globalization.CultureInfo.InvariantCulture)} -y \"{outputPath}\"";
            await RunFFmpegCommandAsync(emergencyArgs, cancellationToken);
        }
    }

    private async Task RunFFmpegCommandAsync(string arguments, CancellationToken cancellationToken)
    {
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
        await WaitForProcessWithCancellationAsync(process, cancellationToken);

        if (process.ExitCode != 0)
        {
            string errorOutput = errorBuilder.ToString();
            _logger.LogError("FFmpeg failed with exit code {ExitCode}. Error output: {ErrorOutput}", process.ExitCode, errorOutput);
            throw new Exception($"FFmpeg process exited with code {process.ExitCode}. Errors: {errorOutput}");
        }
    }

    #endregion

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
