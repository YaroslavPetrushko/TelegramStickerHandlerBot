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

    public string FFmpegPath => _ffmpegPath;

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

    public async Task<(int Width, int Height)?> GetMediaDimensionsAsync(string mediaPath, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(mediaPath) || !File.Exists(mediaPath))
            return null;

        var startInfo = new ProcessStartInfo
        {
            FileName = GetFfprobePath(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var arg in new[]
        {
            "-v", "error",
            "-select_streams", "v:0",
            "-show_entries", "stream=width,height",
            "-of", "csv=p=0",
            mediaPath
        })
        {
            startInfo.ArgumentList.Add(arg);
        }

        try
        {
            using var process = new Process { StartInfo = startInfo };
            process.Start();

            var readOutputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            await WaitForProcessWithCancellationAsync(process, cancellationToken, TimeSpan.FromSeconds(Math.Min(15, _processTimeoutSeconds)));
            var output = (await readOutputTask).Trim();

            if (process.ExitCode == 0 && !string.IsNullOrWhiteSpace(output))
            {
                var line = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)[0];
                var parts = line.Split(',');
                if (parts.Length >= 2 &&
                    int.TryParse(parts[0].Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int width) &&
                    int.TryParse(parts[1].Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int height) &&
                    width > 0 && height > 0)
                {
                    return (width, height);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to probe dimensions of {MediaPath} using ffprobe.", mediaPath);
        }

        return null;
    }

    public sealed record ImageProbeInfo(int Width, int Height, bool HasAlpha);

    public async Task<ImageProbeInfo?> ProbeImageInfoAsync(string imagePath, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
            return null;

        var startInfo = new ProcessStartInfo
        {
            FileName = GetFfprobePath(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var arg in new[]
        {
            "-v", "error",
            "-select_streams", "v:0",
            "-show_entries", "stream=width,height,pix_fmt",
            "-of", "csv=p=0",
            imagePath
        })
        {
            startInfo.ArgumentList.Add(arg);
        }

        try
        {
            using var process = new Process { StartInfo = startInfo };
            process.Start();

            var readOutputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            await WaitForProcessWithCancellationAsync(process, cancellationToken, TimeSpan.FromSeconds(Math.Min(15, _processTimeoutSeconds)));
            var output = (await readOutputTask).Trim();

            if (process.ExitCode == 0 && !string.IsNullOrWhiteSpace(output))
            {
                var line = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)[0];
                var parts = line.Split(',');
                if (parts.Length >= 3 &&
                    int.TryParse(parts[0].Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int width) &&
                    int.TryParse(parts[1].Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int height) &&
                    width > 0 && height > 0)
                {
                    var pixFmt = parts[2].Trim().ToLowerInvariant();
                    bool hasAlpha = pixFmt.Contains("rgba") ||
                                    pixFmt.Contains("bgra") ||
                                    pixFmt.Contains("argb") ||
                                    pixFmt.Contains("abgr") ||
                                    pixFmt.Contains("yuva") ||
                                    pixFmt.Contains("pal8") ||
                                    pixFmt.Contains("ya8") ||
                                    pixFmt.Contains("gbrap");
                    return new ImageProbeInfo(width, height, hasAlpha);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to probe image info of {ImagePath} using ffprobe.", imagePath);
        }

        return null;
    }

    private sealed record VideoProbeInfo(string Codec, string PixFmt, double Duration, double Fps, bool HasAlpha);

    private static string? BuildColorkeyFilter(GifBackground bg, ChromaKeyTolerance tolerance)
    {
        if (bg == GifBackground.None)
            return null;

        string color = bg switch
        {
            GifBackground.Black => "black",
            GifBackground.White => "white",
            GifBackground.Green => "0x00FF00",
            GifBackground.Blue => "0x0000FF",
            _ => "black"
        };

        var (sim, blend) = tolerance switch
        {
            ChromaKeyTolerance.Medium => ("0.15", "0.08"),
            ChromaKeyTolerance.High => ("0.28", "0.12"),
            _ => ("0.05", "0.05")
        };

        return $"colorkey={color}:{sim}:{blend}";
    }

    private async Task<VideoProbeInfo> ProbeVideoInfoAsync(string inputPath, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = GetFfprobePath(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var arg in new[]
        {
            "-v", "error",
            "-select_streams", "v:0",
            "-show_entries", "stream=codec_name,pix_fmt,avg_frame_rate:stream_tags=alpha_mode:format=duration",
            "-of", "json",
            inputPath
        })
        {
            startInfo.ArgumentList.Add(arg);
        }

        string codec = "";
        string pixFmt = "";
        double duration = 3.0;
        double fps = 30.0;
        bool hasAlpha = false;

        try
        {
            using var process = new Process { StartInfo = startInfo };
            process.Start();

            var readOutputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            await WaitForProcessWithCancellationAsync(process, cancellationToken, TimeSpan.FromSeconds(Math.Min(15, _processTimeoutSeconds)));
            var json = await readOutputTask;

            if (process.ExitCode == 0 && !string.IsNullOrWhiteSpace(json))
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.TryGetProperty("streams", out var streams) && streams.GetArrayLength() > 0)
                {
                    var stream = streams[0];
                    if (stream.TryGetProperty("codec_name", out var cEl))
                        codec = (cEl.GetString() ?? "").Trim().ToLowerInvariant();
                    if (stream.TryGetProperty("pix_fmt", out var pEl))
                        pixFmt = (pEl.GetString() ?? "").Trim().ToLowerInvariant();

                    if (stream.TryGetProperty("avg_frame_rate", out var fpsEl) && fpsEl.GetString() is { } rateStr)
                    {
                        var parts = rateStr.Split('/');
                        if (parts.Length == 2 &&
                            double.TryParse(parts[0], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double num) &&
                            double.TryParse(parts[1], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double den) &&
                            den > 0)
                        {
                            double parsedFps = num / den;
                            if (parsedFps is >= 1.0 and <= 120.0)
                                fps = parsedFps;
                        }
                    }

                    bool alphaTag = stream.TryGetProperty("tags", out var tags) &&
                                    tags.TryGetProperty("alpha_mode", out var amEl) &&
                                    amEl.GetString() == "1";

                    hasAlpha = alphaTag ||
                               pixFmt.Contains("yuva") ||
                               pixFmt.Contains("rgba") ||
                               pixFmt.Contains("bgra") ||
                               pixFmt.Contains("argb") ||
                               pixFmt.Contains("abgr") ||
                               pixFmt.Contains("pal8") ||
                               pixFmt.Contains("ya8") ||
                               pixFmt.Contains("gbrap");
                }

                if (root.TryGetProperty("format", out var fmt) &&
                    fmt.TryGetProperty("duration", out var durEl) &&
                    double.TryParse(durEl.GetString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double parsedDur) &&
                    parsedDur > 0.1)
                {
                    duration = parsedDur;
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to probe full video metadata for {InputPath} using ffprobe.", inputPath);
        }

        return new VideoProbeInfo(codec, pixFmt, duration, fps, hasAlpha);
    }

    private static (double TargetDuration, double OutputDuration, VideoEffect ActiveEffect, double SpeedupFactor) ComputeVideoTiming(
        double probedDuration,
        VideoCompressionCategory compressionCategory,
        VideoSpeed videoSpeed,
        VideoEffect effect)
    {
        double speedupFactor = videoSpeed switch
        {
            VideoSpeed.Speed1_5x => 1.5,
            VideoSpeed.Speed2x => 2.0,
            _ => 1.0
        };

        double maxAllowedDuration = compressionCategory == VideoCompressionCategory.UpTo10s ? 10.0 : 3.0;
        double effectiveDuration = probedDuration / speedupFactor;
        double targetDuration = Math.Clamp(effectiveDuration, 0.5, maxAllowedDuration);

        VideoEffect activeEffect = effect;
        if (activeEffect == VideoEffect.Crossfade && targetDuration < 1.0)
        {
            activeEffect = VideoEffect.None;
        }
        else if (activeEffect == VideoEffect.FreezeFrame && targetDuration < 1.5)
        {
            activeEffect = VideoEffect.None;
        }

        double outputDuration = targetDuration;
        if (activeEffect == VideoEffect.Crossfade)
        {
            outputDuration = targetDuration - (5.0 / 30.0);
        }
        else if (activeEffect == VideoEffect.Boomerang)
        {
            if (compressionCategory == VideoCompressionCategory.UpTo3s)
            {
                outputDuration = targetDuration;
            }
            else
            {
                double halfDur = Math.Clamp(effectiveDuration, 0.5, 5.0);
                outputDuration = halfDur * 2.0;
                targetDuration = outputDuration;
            }
        }

        return (targetDuration, outputDuration, activeEffect, speedupFactor);
    }

    private static string? BuildAspectRatioCropFilter(AspectRatioPreset preset)
    {
        (int num, int den) = preset switch
        {
            AspectRatioPreset.Square1x1 => (1, 1),
            AspectRatioPreset.Landscape16x9 => (16, 9),
            AspectRatioPreset.Landscape4x3 => (4, 3),
            AspectRatioPreset.Landscape3x2 => (3, 2),
            AspectRatioPreset.Portrait9x16 => (9, 16),
            AspectRatioPreset.Portrait3x4 => (3, 4),
            AspectRatioPreset.Portrait4x5 => (4, 5),
            _ => (0, 0)
        };

        if (num <= 0 || den <= 0)
            return null;

        // Exact center-crop without adding transparent padding; nearest-even dimensions keep yuv420p/yuva420p happy.
        return $"crop='if(gt(iw*{den},ih*{num}),min(trunc(iw/2)*2,max(2,round(ih*{num}/{den}/2)*2)),max(2,trunc(iw/2)*2))':'if(gt(iw*{den},ih*{num}),max(2,trunc(ih/2)*2),min(trunc(ih/2)*2,max(2,round(iw*{den}/{num}/2)*2)))':'(iw-ow)/2':'(ih-oh)/2'";
    }

    private static string BuildVideoFilterGraph(
        double speedup,
        VideoEffect activeEffect,
        double targetDur,
        VideoCompressionCategory category,
        double targetFps,
        bool needsAlpha,
        CornerRadius corners,
        GifBackground removeGifBg,
        ChromaKeyTolerance chromaTolerance,
        int maxDimension = 512,
        bool allowUpscale = true,
        AspectRatioPreset aspectRatio = AspectRatioPreset.Original)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var preFilters = new List<string>();
        string targetPixFmt = needsAlpha ? "yuva420p" : "yuv420p";
        var cropFilter = BuildAspectRatioCropFilter(aspectRatio);
        string scaleFilter = allowUpscale
            ? $"scale='if(gte(iw,ih),{maxDimension},-2)':'if(gte(iw,ih),-2,{maxDimension})':flags=lanczos"
            : $"scale='if(gte(iw,ih),trunc(min(iw,{maxDimension})/2)*2,-2)':'if(gte(iw,ih),-2,trunc(min(ih,{maxDimension})/2)*2)':flags=lanczos";

        if (needsAlpha)
        {
            preFilters.Add("format=rgba");
            var keyFilter = BuildColorkeyFilter(removeGifBg, chromaTolerance);
            if (!string.IsNullOrEmpty(keyFilter))
                preFilters.Add(keyFilter);
            if (!string.IsNullOrEmpty(cropFilter))
                preFilters.Add(cropFilter);
            preFilters.Add("premultiply=inplace=1");
            preFilters.Add(scaleFilter);
            preFilters.Add("unpremultiply=inplace=1");
            preFilters.Add("format=yuva420p");
        }
        else
        {
            if (!string.IsNullOrEmpty(cropFilter))
                preFilters.Add(cropFilter);
            preFilters.Add(scaleFilter);
            preFilters.Add("format=yuv420p");
        }

        if (speedup > 1.01)
        {
            preFilters.Add($"setpts={(1.0 / speedup).ToString(culture)}*PTS");
        }

        preFilters.Add($"fps={targetFps.ToString("0.##", culture)}");

        var postFilters = new List<string>();
        if (corners == CornerRadius.Circle)
        {
            postFilters.Add("geq=lum='p(X,Y)':a='if(lte(pow(X-W/2,2)/pow(W/2,2)+pow(Y-H/2,2)/pow(H/2,2),1),alpha(X,Y),0)'");
        }
        else if (corners != CornerRadius.None)
        {
            int r = (int)corners;
            // Scale corner radius proportionally when max(W,H) < 512 and clamp to min(W/2, H/2)
            postFilters.Add($"geq=lum='p(X,Y)':a='st(0,min({r}*max(W,H)/512,min(W/2,H/2)));if(gt(abs(W/2-X),W/2-ld(0))*gt(abs(H/2-Y),H/2-ld(0)),if(lte(hypot(ld(0)-(W/2-abs(W/2-X)),ld(0)-(H/2-abs(H/2-Y))),ld(0)),alpha(X,Y),0),alpha(X,Y))'");
        }

        string preStr = string.Join(",", preFilters);
        string postStr = postFilters.Count > 0 ? "," + string.Join(",", postFilters) : "";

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
                    return $"{preStr},trim=0:{targetDur.ToString("F4", culture)},setpts=0.5*PTS,split=2[fwd][to_rev];[to_rev]reverse[rev];[fwd][rev]concat=n=2:v=1:a=0,format={targetPixFmt}{postStr}";
                }
                else
                {
                    double halfDur = targetDur / 2.0;
                    return $"{preStr},trim=0:{halfDur.ToString("F4", culture)},setpts=PTS-STARTPTS,split=2[fwd][to_rev];[to_rev]reverse[rev];[fwd][rev]concat=n=2:v=1:a=0,format={targetPixFmt}{postStr}";
                }
            }

            case VideoEffect.Crossfade:
            {
                const double transitionDur = 5.0 / 30.0; // 5 frames @ 30 fps (~0.166667s)
                double offset = targetDur - (2.0 * transitionDur);
                return $"{preStr},trim=0:{targetDur.ToString("F4", culture)},setpts=PTS-STARTPTS,split=2[main][loop];[main]trim={transitionDur.ToString("F4", culture)}:{targetDur.ToString("F4", culture)},setpts=PTS-STARTPTS[m];[loop]trim=0:{transitionDur.ToString("F4", culture)},setpts=PTS-STARTPTS[l];[m][l]xfade=transition=fade:duration={transitionDur.ToString("F4", culture)}:offset={offset.ToString("F4", culture)},format={targetPixFmt}{postStr}";
            }

            case VideoEffect.None:
            default:
                return string.IsNullOrEmpty(postStr) ? preStr : preStr + postStr;
        }
    }

    private static string[] GetAlphaInputDecoderArgs(string codec) => codec switch
    {
        "vp9" => ["-c:v", "libvpx-vp9"],
        "vp8" => ["-c:v", "libvpx"],
        _ => []
    };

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
        CancellationToken cancellationToken,
        ChromaKeyTolerance chromaTolerance = ChromaKeyTolerance.Low,
        AspectRatioPreset aspectRatio = AspectRatioPreset.Original)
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

            // Case 1: Photo -> Video Sticker (Standard default parameters: 3s loop, CRF 24, 300 Kbps; no video effects or compression search)
            if (isPhoto)
            {
                _logger.LogInformation("Converting photo {InputPath} to WebM sticker with default parameters (Duration: 3s, CRF: 24, Bitrate: 300K).", inputPath);
                string photoFilters = BuildVideoFilterGraph(1.0, VideoEffect.None, 3.0, compressionCategory, 30.0, needsAlpha: true, corners, removeGifBg, chromaTolerance, aspectRatio: aspectRatio);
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
            var probe = await ProbeVideoInfoAsync(inputPath, cancellationToken);
            string inputDecoder = "";
            if (probe.Codec == "vp9")
            {
                inputDecoder = "-c:v libvpx-vp9 ";
                _logger.LogInformation("Input uses VP9. Using libvpx-vp9 decoder to preserve alpha transparency.");
            }
            else if (probe.Codec == "vp8")
            {
                inputDecoder = "-c:v libvpx ";
                _logger.LogInformation("Input uses VP8. Using libvpx decoder to preserve alpha transparency.");
            }

            bool needsAlpha = probe.HasAlpha || corners != CornerRadius.None || removeGifBg != GifBackground.None;
            string targetPixFmt = needsAlpha ? "yuva420p" : "yuv420p";

            var (targetDuration, outputDuration, activeEffect, speedupFactor) =
                ComputeVideoTiming(probe.Duration, compressionCategory, videoSpeed, effect);

            double initialFps = activeEffect == VideoEffect.Crossfade
                ? 30.0
                : Math.Clamp(Math.Round(probe.Fps, 2), 10.0, 30.0);

            _logger.LogInformation(
                "Processing video sticker: Input={InputPath}, ProbedDuration={ProbedDuration:F2}s, ProbedFps={ProbedFps:F2}, TargetFps={TargetFps:F2}, PixFmt={PixFmt}, Speed={Speedup}x, TargetDuration={TargetDuration:F2}s, OutputDuration={OutputDuration:F2}s, Mode={Mode}, Effect={Effect}, Category={Category}",
                inputPath, probe.Duration, probe.Fps, initialFps, targetPixFmt, speedupFactor, targetDuration, outputDuration, compressionMode, activeEffect, compressionCategory);

            // Execute selected compression algorithm
            switch (compressionMode)
            {
                case VideoCompressionMode.Trim:
                {
                    string videoFilters = BuildVideoFilterGraph(speedupFactor, activeEffect, targetDuration, compressionCategory, initialFps, needsAlpha, corners, removeGifBg, chromaTolerance, aspectRatio: aspectRatio);
                    await ExecuteTrimCompressionAsync(effectiveInputPath, outputPath, inputDecoder, videoFilters, targetPixFmt, outputDuration, cancellationToken);
                    break;
                }

                case VideoCompressionMode.Adaptive:
                case VideoCompressionMode.Heavy:
                {
                    var profile = compressionMode == VideoCompressionMode.Heavy ? HeavyProfile : AdaptiveProfile;
                    var fpsLadder = new List<double> { initialFps };
                    if (activeEffect != VideoEffect.Crossfade)
                    {
                        if (initialFps > 20.5) fpsLadder.Add(20.0);
                        if (initialFps > 15.5) fpsLadder.Add(15.0);
                    }

                    bool fitFound = false;
                    for (int i = 0; i < fpsLadder.Count; i++)
                    {
                        double attemptFps = fpsLadder[i];
                        string videoFilters = BuildVideoFilterGraph(speedupFactor, activeEffect, targetDuration, compressionCategory, attemptFps, needsAlpha, corners, removeGifBg, chromaTolerance, aspectRatio: aspectRatio);
                        fitFound = await SearchBestFitAsync(profile, effectiveInputPath, outputPath, inputDecoder, videoFilters, targetPixFmt, outputDuration, cancellationToken);
                        if (fitFound)
                            break;

                        if (i + 1 < fpsLadder.Count)
                        {
                            _logger.LogWarning("[{Mode}] Could not fit under 256 KB at {Fps:F1} fps. Stepping down to {NextFps:F1} fps.",
                                profile.Name, attemptFps, fpsLadder[i + 1]);
                        }
                    }

                    if (!fitFound)
                    {
                        throw new InvalidOperationException(
                            $"[{profile.Name}] No encode fit into {MaxStickerBytes / 1024} KB even after FPS step-down (content too complex).");
                    }
                    break;
                }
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

    private sealed record GifEncodeStep(int MaxDimension, double MaxFps, int MaxColors, string Dither);

    public async Task ConvertToGifAsync(
        string inputPath,
        string outputPath,
        VideoCompressionCategory compressionCategory,
        VideoSpeed videoSpeed,
        CornerRadius corners,
        GifBackground removeGifBg,
        ChromaKeyTolerance chromaTolerance,
        VideoEffect effect,
        CancellationToken cancellationToken,
        AspectRatioPreset aspectRatio = AspectRatioPreset.Original)
    {
        var probe = await ProbeVideoInfoAsync(inputPath, cancellationToken);
        var decoderArgs = GetAlphaInputDecoderArgs(probe.Codec);

        var (targetDuration, outputDuration, activeEffect, speedupFactor) =
            ComputeVideoTiming(probe.Duration, compressionCategory, videoSpeed, effect);

        long maxGifBytes = compressionCategory == VideoCompressionCategory.UpTo10s
            ? 4 * 1024 * 1024
            : 2 * 1024 * 1024;

        GifEncodeStep[] steps = compressionCategory == VideoCompressionCategory.UpTo10s
            ? [
                new(400, 12.0, 128, "bayer:bayer_scale=5"),
                new(320, 10.0, 96, "bayer:bayer_scale=5"),
                new(260, 10.0, 64, "none")
              ]
            : [
                new(480, 15.0, 128, "bayer:bayer_scale=5"),
                new(360, 12.0, 96, "bayer:bayer_scale=5"),
                new(280, 10.0, 64, "none")
              ];

        var workDir = Path.GetDirectoryName(Path.GetFullPath(outputPath))!;
        var candidatePath = Path.Combine(workDir, $"{Guid.NewGuid():N}_gif_cand.gif");
        var bestPath = Path.Combine(workDir, $"{Guid.NewGuid():N}_gif_best.gif");
        long bestSize = long.MaxValue;

        try
        {
            for (int i = 0; i < steps.Length; i++)
            {
                var step = steps[i];
                // Never bump FPS to 30 for Crossfade in GIF export (doubles frame count and file size)
                double targetFps = Math.Clamp(Math.Round(probe.Fps, 2), 8.0, step.MaxFps);

                string baseFilters = BuildVideoFilterGraph(
                    speedupFactor,
                    activeEffect,
                    targetDuration,
                    compressionCategory,
                    targetFps,
                    needsAlpha: true,
                    corners,
                    removeGifBg,
                    chromaTolerance,
                    maxDimension: step.MaxDimension,
                    allowUpscale: false,
                    aspectRatio: aspectRatio);

                string gifFilterGraph =
                    $"{baseFilters},format=rgba,split[gif_s0][gif_s1];" +
                    $"[gif_s0]palettegen=max_colors={step.MaxColors}:stats_mode=diff:reserve_transparent=1[gif_pal];" +
                    $"[gif_s1][gif_pal]paletteuse=dither={step.Dither}:diff_mode=rectangle:alpha_threshold=128";

                var args = new List<string> { "-y" };
                args.AddRange(decoderArgs);
                args.AddRange(new[]
                {
                    "-i", inputPath,
                    "-vf", gifFilterGraph,
                    "-loop", "0",
                    "-an",
                    "-t", outputDuration.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    candidatePath
                });

                _logger.LogInformation(
                    "[GIF Attempt {Attempt}/{Total}] Encoding {InputPath} (maxDim={MaxDim}px, fps={Fps}, colors={Colors}, dither={Dither}).",
                    i + 1, steps.Length, inputPath, step.MaxDimension, targetFps, step.MaxColors, step.Dither);

                await RunFFmpegArgumentsAsync(args, cancellationToken);

                if (File.Exists(candidatePath))
                {
                    long size = new FileInfo(candidatePath).Length;
                    _logger.LogInformation(
                        "[GIF Attempt {Attempt}/{Total}] Output size: {SizeKB:F1} KB (target: <= {LimitKB} KB).",
                        i + 1, steps.Length, size / 1024.0, maxGifBytes / 1024);

                    if (size < bestSize)
                    {
                        File.Move(candidatePath, bestPath, overwrite: true);
                        bestSize = size;
                    }

                    if (size <= maxGifBytes)
                    {
                        File.Move(bestPath, outputPath, overwrite: true);
                        return;
                    }
                }
            }

            if (bestSize == long.MaxValue || !File.Exists(bestPath))
                throw new Exception("FFmpeg failed to produce a GIF file.");

            File.Move(bestPath, outputPath, overwrite: true);
            _logger.LogWarning(
                "[GIF Final] Smallest output ({SizeKB:F1} KB) exceeds target budget ({LimitKB} KB); returning smallest result.",
                bestSize / 1024.0, maxGifBytes / 1024);
        }
        finally
        {
            TryDelete(candidatePath);
            TryDelete(bestPath);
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
        string pixFmt,
        double duration, 
        CancellationToken cancellationToken)
    {
        _logger.LogInformation("--> Executing Trim compression: Target duration {Duration:F2}s, PixFmt={PixFmt}", duration, pixFmt);

        int crf = 15;
        int bitrateKbps = Math.Clamp((int)(1900.0 / duration), 120, 500);

        for (int attempt = 1; attempt <= 3; attempt++)
        {
            string args = $"{inputDecoder}-i \"{inputPath}\" -vf \"{videoFilters}\" -c:v libvpx-vp9 -crf {crf} -b:v {bitrateKbps}K -pix_fmt {pixFmt} -g 30 -speed 2 -an -t {duration.ToString(System.Globalization.CultureInfo.InvariantCulture)} -y \"{outputPath}\"";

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

    private const int MinBitrateKbps = 20;

    private sealed record SearchProfile(
        string Name,
        double InitialFill,   // first guess = InitialFill * (bitrate that would fill the limit exactly)
        double AcceptFill,    // stop as soon as a valid file uses >= AcceptFill of the limit
        int MaxEncodes,       // max number of pass-2 encodes
        int Pass1Speed,
        int Pass2Speed);

    // Adaptive: pure 2-pass VBR, high-efficiency VP9 flags, ~96.5% fill window.
    private static readonly SearchProfile AdaptiveProfile = new("Adaptive", 0.96, 0.965, 6, 4, 1);

    // Heavy: conservative start (valid file on 1st encode), slowest/highest quality encoder, tighter fill.
    private static readonly SearchProfile HeavyProfile = new("Heavy", 0.65, 0.985, 7, 4, 0);

    private static string BuildVp9Args(string sourcePath, string pixFmt, int bitrateKbps, int speed, int pass, string passLogPrefix, string outputPath)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"-y -i \"{sourcePath}\" ");
        sb.Append($"-c:v libvpx-vp9 -pix_fmt {pixFmt} -b:v {bitrateKbps}K ");
        // One GOP for the whole clip (<= 10 s * 30 fps) + AQ mode 2 + temporal dependency + altref noise reduction.
        sb.Append($"-g 300 -auto-alt-ref 1 -lag-in-frames 25 -aq-mode 2 -enable-tpl 1 -arnr-maxframes 7 -arnr-strength 4 -row-mt 1 -quality good -cpu-used {speed} -an ");
        sb.Append($"-pass {pass} -passlogfile \"{passLogPrefix}\" ");
        sb.Append(pass == 1 ? "-f null -" : $"\"{outputPath}\"");
        return sb.ToString();
    }

    private async Task<bool> SearchBestFitAsync(
        SearchProfile profile,
        string inputPath,
        string outputPath,
        string inputDecoder,
        string videoFilters,
        string pixFmt,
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
                $"-y {inputDecoder}-i \"{inputPath}\" -vf \"{videoFilters}\" -an -t {duration.ToString(inv)} -c:v ffv1 -pix_fmt {pixFmt} \"{sourcePath}\"",
                cancellationToken);

            // First pass ONCE: its statistics do not depend on the target bitrate, so every pass 2 below reuses it.
            await RunFFmpegCommandAsync(
                BuildVp9Args(sourcePath, pixFmt, (int)bitrate, profile.Pass1Speed, 1, passLog, candidatePath), cancellationToken);

            for (int attempt = 1; attempt <= profile.MaxEncodes; attempt++)
            {
                int kbps = Math.Max(MinBitrateKbps, (int)Math.Round(bitrate));
                await RunFFmpegCommandAsync(
                    BuildVp9Args(sourcePath, pixFmt, kbps, profile.Pass2Speed, 2, passLog, candidatePath), cancellationToken);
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
                return false;
            }

            File.Move(bestPath, outputPath, overwrite: true);
            _logger.LogInformation("[{Mode} Done] {SizeKB:F1} KB ({Fill:P1} of limit) after {Encodes} encodes",
                profile.Name, bestSize / 1024.0, (double)bestSize / MaxStickerBytes, encodes);
            return true;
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
        ChromaKeyTolerance chromaTolerance,
        CancellationToken cancellationToken)
    {
        var probeFilters = new List<string> { "format=rgba" };

        var keyFilter = BuildColorkeyFilter(removeGifBg, chromaTolerance);
        if (!string.IsNullOrEmpty(keyFilter))
        {
            probeFilters.Add(keyFilter);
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
        ChromaKeyTolerance chromaTolerance,
        bool autoTrim,
        CancellationToken cancellationToken,
        AspectRatioPreset aspectRatio = AspectRatioPreset.Original)
    {
        var filters = new List<string> { "format=rgba" };

        var keyFilter = BuildColorkeyFilter(removeGifBg, chromaTolerance);
        if (!string.IsNullOrEmpty(keyFilter))
        {
            filters.Add(keyFilter);
        }

        string? cropFilter = null;
        if (autoTrim)
        {
            cropFilter = await DetectAlphaBoundingBoxAsync(inputPath, removeGifBg, chromaTolerance, cancellationToken);
            if (!string.IsNullOrEmpty(cropFilter))
            {
                filters.Add(cropFilter);
            }
        }

        var aspectCropFilter = BuildAspectRatioCropFilter(aspectRatio);
        if (!string.IsNullOrEmpty(aspectCropFilter))
        {
            filters.Add(aspectCropFilter);
        }

        // Premultiply RGB by alpha before Lanczos downscaling to prevent white/bright halos on straight-alpha PNGs
        filters.Add("premultiply=inplace=1");

        // Keep longest side at 512px; use -2 for explicit aspect ratio presets to preserve exact even ratios
        string autoDim = aspectRatio != AspectRatioPreset.Original ? "-2" : "-1";
        filters.Add($"scale='if(gte(iw,ih),512,{autoDim})':'if(gte(iw,ih),{autoDim},512)':flags=lanczos");

        filters.Add("unpremultiply=inplace=1");

        // Apply corner rounding to the final cropped dimensions
        if (corners == CornerRadius.Circle)
        {
            filters.Add("geq=r='r(X,Y)':g='g(X,Y)':b='b(X,Y)':a='if(lte(pow(X-W/2,2)/pow(W/2,2)+pow(Y-H/2,2)/pow(H/2,2),1),alpha(X,Y),0)'");
        }
        else if (corners != CornerRadius.None)
        {
            int r = (int)corners;
            filters.Add($"geq=r='r(X,Y)':g='g(X,Y)':b='b(X,Y)':a='st(0,min({r},min(W/2,H/2)));if(gt(abs(W/2-X),W/2-ld(0))*gt(abs(H/2-Y),H/2-ld(0)),if(lte(hypot(ld(0)-(W/2-abs(W/2-X)),ld(0)-(H/2-abs(H/2-Y))),ld(0)),alpha(X,Y),0),alpha(X,Y))'");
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
        CancellationToken cancellationToken,
        ChromaKeyTolerance chromaTolerance = ChromaKeyTolerance.Low,
        AspectRatioPreset aspectRatio = AspectRatioPreset.Original)
    {
        string filterGraph = await BuildStaticImageFilterGraphAsync(
            inputPath,
            corners,
            removeGifBg,
            chromaTolerance,
            autoTrim,
            cancellationToken,
            aspectRatio);

        await EncodeWebpWithinLimitAsync(inputPath, outputPath, filterGraph, cancellationToken);
    }

    public async Task ConvertToStaticPngFileAsync(
        string inputPath,
        string outputPath,
        CornerRadius corners,
        GifBackground removeGifBg,
        bool autoTrim,
        CancellationToken cancellationToken,
        ChromaKeyTolerance chromaTolerance = ChromaKeyTolerance.Low,
        AspectRatioPreset aspectRatio = AspectRatioPreset.Original)
    {
        string filterGraph = await BuildStaticImageFilterGraphAsync(
            inputPath,
            corners,
            removeGifBg,
            chromaTolerance,
            autoTrim,
            cancellationToken,
            aspectRatio);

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