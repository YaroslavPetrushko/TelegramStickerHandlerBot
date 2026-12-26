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

        var sharedDir = FFmpegBootstrapper.ResolveSharedToolsDirectory(settings);
        var ffmpegExeName = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        var ffprobeExeName = OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe";

        // 1. Resolve ffmpeg
        string? ffmpegExe = null;
        if (!string.IsNullOrWhiteSpace(settings?.FFmpegPath) && File.Exists(settings.FFmpegPath))
        {
            ffmpegExe = settings.FFmpegPath;
        }
        else
        {
            var candidatePaths = new[]
            {
                Path.Combine(sharedDir, ffmpegExeName),
                Path.Combine(AppContext.BaseDirectory, "tools", "ffmpeg", FFmpegBootstrapper.GetPlatformFolder(), ffmpegExeName),
                Path.Combine(AppContext.BaseDirectory, "ffmpeg", "bin", ffmpegExeName),
                Path.Combine(AppContext.BaseDirectory, "ffmpeg", ffmpegExeName),
                Path.Combine(AppContext.BaseDirectory, ffmpegExeName)
            };
            ffmpegExe = candidatePaths.FirstOrDefault(File.Exists);
        }

        if (string.IsNullOrEmpty(ffmpegExe))
        {
            ffmpegExe = "ffmpeg";
            _logger.LogWarning("{ExeName} could not be found locally. Will try to invoke it globally via system PATH.", ffmpegExeName);
        }
        else
        {
            _logger.LogInformation("FFmpeg found locally at: {FFmpegPath}", ffmpegExe);
        }
        _ffmpegPath = ffmpegExe;

        // 2. Resolve ffprobe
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
                !string.IsNullOrEmpty(ffmpegDir) ? Path.Combine(ffmpegDir, ffprobeExeName) : null,
                Path.Combine(sharedDir, ffprobeExeName),
                Path.Combine(AppContext.BaseDirectory, "tools", "ffmpeg", FFmpegBootstrapper.GetPlatformFolder(), ffprobeExeName),
                Path.Combine(AppContext.BaseDirectory, "ffmpeg", "bin", ffprobeExeName),
                Path.Combine(AppContext.BaseDirectory, "ffmpeg", ffprobeExeName),
                Path.Combine(AppContext.BaseDirectory, ffprobeExeName)
            };
            ffprobeExe = candidateProbePaths.FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p));
        }

        if (string.IsNullOrEmpty(ffprobeExe))
        {
            ffprobeExe = "ffprobe";
            _logger.LogWarning("{ExeName} could not be found locally. Will try to invoke it globally via system PATH.", ffprobeExeName);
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
                    await ExecuteHeavyCompressionAsync(effectiveInputPath, outputPath, inputDecoder, videoFilters, outputDuration, cancellationToken);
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

    // =====================================================================
    // Shared "maximum quality under the size limit" engine (Adaptive + Heavy)
    // =====================================================================

    private const long MaxStickerBytes = 256 * 1024;
    private const long MaxStaticWebpStickerBytes = 512 * 1024;

    // In constrained-quality mode CRF is only a quality ceiling, the bitrate is what really
    // controls file size. So bitrate is the ONLY parameter the search moves.
    private const int QualityCeilingCrf = 10;

    private const int MinBitrateKbps = 20;

    private sealed record SearchProfile(
        string Name,
        double InitialFill,   // first guess = InitialFill * (bitrate that would fill the limit exactly)
        double AcceptFill,    // stop as soon as a valid file uses >= AcceptFill of the limit
        int MaxEncodes,       // max number of pass-2 encodes
        int Pass1Speed,
        int Pass2Speed);

    // Adaptive: optimistic start (usually 1-2 encodes), fast encoder, ~95% fill is good enough.
    private static readonly SearchProfile AdaptiveProfile = new("Adaptive", 0.95, 0.95, 5, 4, 2);

    // Heavy: conservative start (a valid file exists after the 1st encode), slower encoder, tighter fill.
    private static readonly SearchProfile HeavyProfile = new("Heavy", 0.60, 0.985, 7, 4, 1);

    private Task ExecuteAdaptiveCompressionAsync(
        string inputPath, string outputPath, string inputDecoder, string videoFilters,
        double duration, CancellationToken cancellationToken)
        => SearchBestFitAsync(AdaptiveProfile, inputPath, outputPath, inputDecoder, videoFilters, duration, cancellationToken);

    private Task ExecuteHeavyCompressionAsync(
        string inputPath, string outputPath, string inputDecoder, string videoFilters,
        double duration, CancellationToken cancellationToken)
        => SearchBestFitAsync(HeavyProfile, inputPath, outputPath, inputDecoder, videoFilters, duration, cancellationToken);

    private static string BuildVp9Args(string sourcePath, int bitrateKbps, int speed, int pass, string passLogPrefix, string outputPath)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"-y -i \"{sourcePath}\" ");
        sb.Append($"-c:v libvpx-vp9 -pix_fmt yuva420p -b:v {bitrateKbps}K -crf {QualityCeilingCrf} ");
        // One GOP for the whole clip (<= 10 s * 30 fps): key frames are expensive and a sticker never needs seeking.
        sb.Append($"-g 300 -auto-alt-ref 1 -lag-in-frames 25 -row-mt 1 -speed {speed} -an ");
        sb.Append($"-pass {pass} -passlogfile \"{passLogPrefix}\" ");
        sb.Append(pass == 1 ? "-f null -" : $"\"{outputPath}\"");
        return sb.ToString();
    }

    private async Task SearchBestFitAsync(
        SearchProfile profile,
        string inputPath,
        string outputPath,
        string inputDecoder,
        string videoFilters,
        double duration,
        CancellationToken cancellationToken)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var workDir = Path.GetDirectoryName(Path.GetFullPath(outputPath))!;
        var token = Guid.NewGuid().ToString("N");
        var sourcePath = Path.Combine(workDir, $"{token}_src.mkv");     // filtered, lossless intermediate
        var passLog = Path.Combine(workDir, $"{token}_pass");           // unique per job (bot is concurrent)
        var candidatePath = Path.Combine(workDir, $"{token}_cand.webm");
        var bestPath = Path.Combine(workDir, $"{token}_best.webm");

        // Bitrate (kbps) that would fill the limit exactly. Container overhead (~1-2 KB) is absorbed by AcceptFill.
        double exactFitKbps = MaxStickerBytes * 8.0 / 1000.0 / duration;
        double maxKbps = exactFitKbps * 1.8;
        double bitrate = exactFitKbps * profile.InitialFill;
        double aim = MaxStickerBytes * (profile.AcceptFill + 1.0) / 2.0;   // middle of the accept window

        (double Kbps, long Size)? lo = null;    // highest bitrate that FIT
        (double Kbps, long Size)? hi = null;    // lowest bitrate that OVERFLOWED
        (double Kbps, long Size)? prev = null;
        long bestSize = 0;
        int encodes = 0;

        try
        {
            // Filters (scale, geq corners, colorkey...) are expensive: run them ONCE into a lossless intermediate.
            await RunFFmpegCommandAsync(
                $"-y {inputDecoder}-i \"{inputPath}\" -vf \"{videoFilters}\" -an -t {duration.ToString(inv)} -c:v ffv1 -pix_fmt yuva420p \"{sourcePath}\"",
                cancellationToken);

            // First pass ONCE: its statistics do not depend on the target bitrate, so every pass 2 below reuses it.
            await RunFFmpegCommandAsync(
                BuildVp9Args(sourcePath, (int)bitrate, profile.Pass1Speed, 1, passLog, candidatePath), cancellationToken);

            for (int attempt = 1; attempt <= profile.MaxEncodes; attempt++)
            {
                int kbps = Math.Max(MinBitrateKbps, (int)Math.Round(bitrate));
                await RunFFmpegCommandAsync(
                    BuildVp9Args(sourcePath, kbps, profile.Pass2Speed, 2, passLog, candidatePath), cancellationToken);
                encodes++;

                long size = new FileInfo(candidatePath).Length;
                _logger.LogInformation("[{Mode} {Attempt}/{Max}] bitrate={Kbps}Kbps size={SizeKB:F1} KB ({Fill:P1} of limit)",
                    profile.Name, attempt, profile.MaxEncodes, kbps, size / 1024.0, (double)size / MaxStickerBytes);

                if (size <= MaxStickerBytes)
                {
                    if (size > bestSize)
                    {
                        File.Move(candidatePath, bestPath, overwrite: true);   // never lose a valid candidate
                        bestSize = size;
                    }
                    if (lo is null || kbps > lo.Value.Kbps) lo = (kbps, size);
                    if (size >= profile.AcceptFill * MaxStickerBytes) break;
                }
                else if (hi is null || kbps < hi.Value.Kbps)
                {
                    hi = (kbps, size);
                }

                // ---- choose the next bitrate ----
                if (lo is { } l && hi is { } h)
                {
                    if (h.Kbps / l.Kbps < 1.015) break;   // bracket is tight, nothing left to gain

                    // Log-log interpolation between the best fitting and the smallest overflowing point.
                    double denom = Math.Log(h.Size) - Math.Log(l.Size);
                    double t = denom > 0 ? (Math.Log(aim) - Math.Log(l.Size)) / denom : 0.5;
                    t = Math.Clamp(t, 0.1, 0.9);           // stay strictly inside the bracket
                    bitrate = Math.Exp(Math.Log(l.Kbps) + t * (Math.Log(h.Kbps) - Math.Log(l.Kbps)));
                }
                else if (size > MaxStickerBytes)
                {
                    if (kbps <= MinBitrateKbps) break;
                    bitrate = Math.Max(MinBitrateKbps, kbps * (aim / size) * 0.97);   // extra 3% to land under the limit
                }
                else
                {
                    // Under the accept window: raise bitrate, unless size is limited by the content, not by the budget.
                    if (kbps >= maxKbps * 0.999) break;
                    if (prev is { } p && kbps > p.Kbps * 1.1 && size < p.Size * 1.03) break;
                    bitrate = Math.Min(maxKbps, kbps * Math.Min(1.6, aim / size));
                }

                prev = (kbps, size);
            }

            if (bestSize == 0)
            {
                // Explicit failure instead of sending an oversized file to Telegram.
                throw new InvalidOperationException(
                    $"[{profile.Name}] No encode fit into {MaxStickerBytes / 1024} KB after {encodes} attempts (content too complex).");
            }

            File.Move(bestPath, outputPath, overwrite: true);
            _logger.LogInformation("[{Mode} Done] {SizeKB:F1} KB ({Fill:P1} of limit) after {Encodes} encodes",
                profile.Name, bestSize / 1024.0, (double)bestSize / MaxStickerBytes, encodes);
        }
        finally
        {
            TryDelete(sourcePath);
            TryDelete(candidatePath);
            TryDelete(bestPath);
            try
            {
                foreach (var f in Directory.GetFiles(workDir, $"{token}_pass*")) TryDelete(f);
            }
            catch { /* best effort */ }
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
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

    private async Task RunFFmpegArgumentsAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var arg in arguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = startInfo };
        var errorBuilder = new System.Text.StringBuilder();
        process.ErrorDataReceived += (sender, e) =>
        {
            if (e.Data != null)
            {
                errorBuilder.AppendLine(e.Data);
            }
        };

        _logger.LogDebug("Running FFmpeg: {FFmpegPath} {Arguments}", _ffmpegPath, string.Join(" ", arguments));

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

    private static readonly System.Text.RegularExpressions.Regex BboxCropRegex = new(
        @"crop=(?<w>\d+):(?<h>\d+):(?<x>\d+):(?<y>\d+)",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    private async Task<string?> DetectAlphaBoundingBoxAsync(
        string inputPath,
        GifBackground removeGifBg,
        CancellationToken cancellationToken)
    {
        var probeFilters = new List<string> { "format=rgba" };

        if (removeGifBg == GifBackground.Black)
        {
            probeFilters.Add("colorkey=black:0.05:0.05");
        }
        else if (removeGifBg == GifBackground.White)
        {
            probeFilters.Add("colorkey=white:0.05:0.05");
        }

        // Ignore invisible ~1% alpha dust while keeping anti-aliased edges
        probeFilters.Add("alphaextract");
        probeFilters.Add("bbox=min_val=4");

        var startInfo = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var arg in new[]
        {
            "-hide_banner",
            "-i", inputPath,
            "-vf", string.Join(",", probeFilters),
            "-frames:v", "1",
            "-f", "null",
            "-"
        })
        {
            startInfo.ArgumentList.Add(arg);
        }

        try
        {
            using var process = new Process { StartInfo = startInfo };
            var errorBuilder = new System.Text.StringBuilder();
            process.ErrorDataReceived += (sender, e) =>
            {
                if (e.Data != null)
                {
                    errorBuilder.AppendLine(e.Data);
                }
            };

            if (!process.Start())
            {
                return null;
            }

            process.BeginErrorReadLine();
            await WaitForProcessWithCancellationAsync(process, cancellationToken, TimeSpan.FromSeconds(Math.Min(15, _processTimeoutSeconds)));
            // Flush async ErrorDataReceived events before inspecting stderr
            process.WaitForExit();

            var match = BboxCropRegex.Match(errorBuilder.ToString());
            if (match.Success &&
                int.TryParse(match.Groups["w"].Value, out int w) &&
                int.TryParse(match.Groups["h"].Value, out int h) &&
                int.TryParse(match.Groups["x"].Value, out int x) &&
                int.TryParse(match.Groups["y"].Value, out int y) &&
                w > 0 && h > 0)
            {
                _logger.LogInformation("Detected alpha bounding box for {InputPath}: crop={W}:{H}:{X}:{Y}", inputPath, w, h, x, y);
                return $"crop={w}:{h}:{x}:{y}";
            }

            _logger.LogInformation("No non-transparent bounding box detected for {InputPath}; skipping auto-trim.", inputPath);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to detect alpha bounding box for {InputPath}; proceeding without auto-trim.", inputPath);
        }

        return null;
    }

    private async Task<string> BuildStaticImageFilterGraphAsync(
        string inputPath,
        CornerRadius corners,
        GifBackground removeGifBg,
        bool autoTrim,
        bool square1x1,
        CancellationToken cancellationToken)
    {
        var filters = new List<string> { "format=rgba" };

        if (removeGifBg == GifBackground.Black)
        {
            filters.Add("colorkey=black:0.05:0.05");
        }
        else if (removeGifBg == GifBackground.White)
        {
            filters.Add("colorkey=white:0.05:0.05");
        }

        string? cropFilter = null;
        if (autoTrim)
        {
            cropFilter = await DetectAlphaBoundingBoxAsync(inputPath, removeGifBg, cancellationToken);
            if (!string.IsNullOrEmpty(cropFilter))
            {
                filters.Add(cropFilter);
            }
        }

        // Premultiply RGB by alpha before Lanczos downscaling to prevent white/bright halos on straight-alpha PNGs
        filters.Add("premultiply=inplace=1");

        // When both auto-trim and 1:1 square framing are enabled, leave a 6px breathing margin inside 512x512;
        // otherwise keep the longest side exactly 512px to satisfy Telegram's static sticker constraint.
        int targetSide = (autoTrim && square1x1 && !string.IsNullOrEmpty(cropFilter)) ? 500 : 512;
        filters.Add($"scale='if(gte(iw,ih),{targetSide},-1)':'if(gte(iw,ih),-1,{targetSide})':flags=lanczos");

        filters.Add("unpremultiply=inplace=1");

        // Apply corner rounding BEFORE square padding so non-square image corners are rounded properly
        if (corners == CornerRadius.Circle)
        {
            filters.Add("geq=r='r(X,Y)':g='g(X,Y)':b='b(X,Y)':a='if(lte(pow(X-W/2,2)/pow(W/2,2)+pow(Y-H/2,2)/pow(H/2,2),1),alpha(X,Y),0)'");
        }
        else if (corners != CornerRadius.None)
        {
            int r = (int)corners;
            filters.Add($"geq=r='r(X,Y)':g='g(X,Y)':b='b(X,Y)':a='st(0,min({r},min(W/2,H/2)));if(gt(abs(W/2-X),W/2-ld(0))*gt(abs(H/2-Y),H/2-ld(0)),if(lte(hypot(ld(0)-(W/2-abs(W/2-X)),ld(0)-(H/2-abs(H/2-Y))),ld(0)),alpha(X,Y),0),alpha(X,Y))'");
        }

        if (square1x1)
        {
            filters.Add("pad=512:512:(ow-iw)/2:(oh-ih)/2:color=0x00000000");
        }

        return string.Join(",", filters);
    }

    private async Task EncodeWebpWithinLimitAsync(
        string inputPath,
        string outputPath,
        string? filterGraph,
        CancellationToken cancellationToken)
    {
        int[] qualitySteps = [90, 80, 65, 50, 35];

        foreach (int quality in qualitySteps)
        {
            var args = new List<string> { "-y", "-i", inputPath };
            if (!string.IsNullOrEmpty(filterGraph))
            {
                args.Add("-vf");
                args.Add(filterGraph);
            }

            args.AddRange(new[]
            {
                "-c:v", "libwebp",
                "-lossless", "0",
                "-quality", quality.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "-compression_level", "6",
                "-pix_fmt", "bgra",
                "-frames:v", "1",
                outputPath
            });

            _logger.LogInformation("Converting static image {InputPath} to WebP sticker (quality={Quality}).", inputPath, quality);
            await RunFFmpegArgumentsAsync(args, cancellationToken);

            if (File.Exists(outputPath))
            {
                long size = new FileInfo(outputPath).Length;
                _logger.LogInformation("Static WebP sticker created (quality={Quality}): {SizeKB:F2} KB (limit: 512 KB).", quality, size / 1024.0);
                if (size <= MaxStaticWebpStickerBytes)
                {
                    return;
                }
            }
        }

        if (!File.Exists(outputPath))
        {
            throw new Exception("FFmpeg failed to produce a static WebP output file.");
        }

        long finalSize = new FileInfo(outputPath).Length;
        if (finalSize > MaxStaticWebpStickerBytes)
        {
            throw new InvalidOperationException(
                $"Static WebP sticker exceeded Telegram's 512 KB limit ({finalSize / 1024.0:F1} KB) even at lowest quality.");
        }
    }

    public async Task ConvertToStaticWebpStickerAsync(
        string inputPath,
        string outputPath,
        CornerRadius corners,
        GifBackground removeGifBg,
        bool autoTrim,
        bool square1x1,
        CancellationToken cancellationToken)
    {
        string filterGraph = await BuildStaticImageFilterGraphAsync(
            inputPath,
            corners,
            removeGifBg,
            autoTrim,
            square1x1,
            cancellationToken);

        await EncodeWebpWithinLimitAsync(inputPath, outputPath, filterGraph, cancellationToken);
    }

    public async Task ConvertToStaticPngFileAsync(
        string inputPath,
        string outputPath,
        CornerRadius corners,
        GifBackground removeGifBg,
        bool autoTrim,
        bool square1x1,
        CancellationToken cancellationToken)
    {
        string filterGraph = await BuildStaticImageFilterGraphAsync(
            inputPath,
            corners,
            removeGifBg,
            autoTrim,
            square1x1,
            cancellationToken);

        var args = new[]
        {
            "-y",
            "-i", inputPath,
            "-vf", filterGraph,
            "-c:v", "png",
            "-compression_level", "9",
            "-pix_fmt", "rgba",
            "-frames:v", "1",
            outputPath
        };

        _logger.LogInformation("Converting static image {InputPath} to lossless RGBA PNG file.", inputPath);
        await RunFFmpegArgumentsAsync(args, cancellationToken);

        if (!File.Exists(outputPath))
        {
            throw new Exception("FFmpeg failed to produce a static PNG output file.");
        }

        long size = new FileInfo(outputPath).Length;
        _logger.LogInformation("Static PNG file created: {SizeKB:F2} KB.", size / 1024.0);
    }

    public Task EncodeStaticWebpFromPngAsync(
        string filteredPngPath,
        string outputPath,
        CancellationToken cancellationToken)
    {
        return EncodeWebpWithinLimitAsync(filteredPngPath, outputPath, filterGraph: null, cancellationToken);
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