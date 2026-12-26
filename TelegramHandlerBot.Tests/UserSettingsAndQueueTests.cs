using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using TelegramHandlerBot.Services;

namespace TelegramHandlerBot.Tests;

public sealed class UserSettingsAndQueueTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;

    public UserSettingsAndQueueTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"tgbot-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "usersettings.db");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { /* best effort */ }
        }
    }

    [Fact]
    public void UserSettingsService_PersistsAllFields_IsolatesClone_AndResetsDefaults()
    {
        var svc = new UserSettingsService(NullLogger<UserSettingsService>.Instance, _dbPath);

        // Guard against userId <= 0
        svc.UpdateSettings(0, s => s.IsWhitelisted = true);
        Assert.Empty(svc.GetWhitelistedUsers());

        // Clone isolation
        var snapshot = svc.GetSettings(42);
        snapshot.Corners = CornerRadius.Circle;
        Assert.Equal(CornerRadius.None, svc.GetSettings(42).Corners);

        // Full field update & persistence across fresh service instance
        svc.UpdateSettings(42, s =>
        {
            s.Language = BotLanguage.ENG;
            s.CompressionCategory = VideoCompressionCategory.UpTo10s;
            s.CompressionMode = VideoCompressionMode.Heavy;
            s.Speed = VideoSpeed.Speed2x;
            s.Corners = CornerRadius.Large;
            s.Effect = VideoEffect.Boomerang;
            s.StaticImageAsWebp = true;
            s.StaticWebpAutoTrim = true;
            s.StaticWebpSquare1x1 = true;
            s.WebpDelivery = StaticWebpDelivery.Both;
            s.RemoveGifBackground = GifBackground.Green;
            s.ChromaTolerance = ChromaKeyTolerance.High;
            s.VideoFormat = VideoOutputFormat.Gif;
            s.AspectRatio = AspectRatioPreset.Portrait9x16;
            s.IsWhitelisted = true;
        });

        var reloadedSvc = new UserSettingsService(NullLogger<UserSettingsService>.Instance, _dbPath);
        var loaded = reloadedSvc.GetSettings(42);
        Assert.Equal(BotLanguage.ENG, loaded.Language);
        Assert.Equal(VideoCompressionCategory.UpTo10s, loaded.CompressionCategory);
        Assert.Equal(VideoCompressionMode.Heavy, loaded.CompressionMode);
        Assert.Equal(VideoSpeed.Speed2x, loaded.Speed);
        Assert.Equal(CornerRadius.Large, loaded.Corners);
        Assert.Equal(VideoEffect.Boomerang, loaded.Effect);
        Assert.True(loaded.StaticImageAsWebp);
        Assert.True(loaded.StaticWebpAutoTrim);
        Assert.True(loaded.StaticWebpSquare1x1);
        Assert.Equal(StaticWebpDelivery.Both, loaded.WebpDelivery);
        Assert.Equal(GifBackground.Green, loaded.RemoveGifBackground);
        Assert.Equal(ChromaKeyTolerance.High, loaded.ChromaTolerance);
        Assert.Equal(VideoOutputFormat.Gif, loaded.VideoFormat);
        Assert.Equal(AspectRatioPreset.Portrait9x16, loaded.AspectRatio);
        Assert.True(loaded.IsWhitelisted);

        // Legacy VideoFormat = 1 (removed AnimatedWebp) should safely fall back to WebmSticker
        // and invalid AspectRatio = 999 should safely fall back to Original
        using (var conn = new SqliteConnection($"Data Source={_dbPath}"))
        {
            conn.Open();
            using var cmd = new SqliteCommand("UPDATE UserSettings SET VideoFormat = 1, AspectRatio = 999 WHERE UserId = 42;", conn);
            Assert.Equal(1, cmd.ExecuteNonQuery());
        }

        var legacyFallbackSvc = new UserSettingsService(NullLogger<UserSettingsService>.Instance, _dbPath);
        var fallbackSettings = legacyFallbackSvc.GetSettings(42);
        Assert.Equal(VideoOutputFormat.WebmSticker, fallbackSettings.VideoFormat);
        Assert.Equal(AspectRatioPreset.Original, fallbackSettings.AspectRatio);

        // Reset preserves language & whitelist
        reloadedSvc.ResetSettings(42, preserveLanguage: true);
        var afterReset = reloadedSvc.GetSettings(42);
        Assert.Equal(BotLanguage.ENG, afterReset.Language);
        Assert.True(afterReset.IsWhitelisted);
        Assert.Equal(VideoCompressionCategory.UpTo3s, afterReset.CompressionCategory);
        Assert.Equal(VideoCompressionMode.Adaptive, afterReset.CompressionMode);
        Assert.Equal(VideoSpeed.Speed1x, afterReset.Speed);
        Assert.Equal(CornerRadius.None, afterReset.Corners);
        Assert.Equal(VideoEffect.None, afterReset.Effect);
        Assert.False(afterReset.StaticImageAsWebp);
        Assert.False(afterReset.StaticWebpAutoTrim);
        Assert.False(afterReset.StaticWebpSquare1x1);
        Assert.Equal(StaticWebpDelivery.Sticker, afterReset.WebpDelivery);
        Assert.Equal(GifBackground.None, afterReset.RemoveGifBackground);
        Assert.Equal(ChromaKeyTolerance.Low, afterReset.ChromaTolerance);
        Assert.Equal(VideoOutputFormat.WebmSticker, afterReset.VideoFormat);
        Assert.Equal(AspectRatioPreset.Original, afterReset.AspectRatio);
    }

    [Fact]
    public void DeleteTrackedPack_CascadesHistory_AndChannelDeactivates()
    {
        var svc = new UserSettingsService(NullLogger<UserSettingsService>.Instance, _dbPath);

        svc.UpsertUserChannel(new UserChannelConfig
        {
            UserId = 100,
            ChannelId = -100999888,
            ChannelTitle = "Stats Channel",
            IsActive = true
        });
        Assert.True(svc.GetUserChannel(100)?.IsActive);

        svc.DeactivateUserChannelByChannelId(-100999888);
        Assert.False(svc.GetUserChannel(100)?.IsActive);

        var packId = svc.UpsertStickerPack(new TrackedStickerPack
        {
            OwnerUserId = 100,
            ShortName = "cascade_pack",
            Title = "Cascade Pack",
            ChannelId = -100999888
        });

        svc.RecordStatsHistory(packId, 100, 10, 1, 100, 10, 1);
        Assert.True(svc.DeleteTrackedPack(100, "cascade_pack"));
        Assert.Null(svc.GetTrackedPack(100, "cascade_pack"));

        using var conn = new SqliteConnection($"Data Source={_dbPath}");
        conn.Open();
        using var cmd = new SqliteCommand("SELECT COUNT(*) FROM StickerPackStatsHistory WHERE PackId = $id;", conn);
        cmd.Parameters.AddWithValue("$id", packId);
        var remaining = Convert.ToInt64(cmd.ExecuteScalar());
        Assert.Equal(0, remaining);
    }

    [Fact]
    public async Task UserMediaQueue_EnforcesFifoLimitWhitelistAndCancel()
    {
        var processed = new List<int>();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var queue = new UserMediaQueue(async (item, ct) =>
        {
            if (item.MessageId == 1)
                await gate.Task.WaitAsync(ct);

            lock (processed)
            {
                processed.Add(item.MessageId);
                if (processed.Count == 2)
                    allDone.TrySetResult();
            }
        });

        static QueueItem MakeItem(int id) => new()
        {
            ChatId = 1,
            UserId = 1,
            MessageId = id,
            FileId = $"f{id}",
            Extension = ".png",
            Settings = new UserSettings()
        };

        Assert.True(queue.TryEnqueue(MakeItem(1), isWhitelisted: false, maxQueueLimit: 2, out var full1));
        Assert.False(full1);

        Assert.True(queue.TryEnqueue(MakeItem(2), isWhitelisted: false, maxQueueLimit: 2, out var full2));
        Assert.False(full2);

        Assert.True(queue.TryEnqueue(MakeItem(3), isWhitelisted: false, maxQueueLimit: 2, out var full3));
        Assert.True(full3);

        // Whitelisted user bypasses limit
        Assert.True(queue.TryEnqueue(MakeItem(4), isWhitelisted: true, maxQueueLimit: 2, out var full4));
        Assert.False(full4);

        // Cancel clears pending and cancels active job
        Assert.True(queue.CancelActiveAndPending());
        gate.TrySetResult();
        await Task.Delay(50);

        // Now verify normal FIFO execution on a fresh queue
        var fifo = new List<int>();
        var fifoGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fifoDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fifoQueue = new UserMediaQueue(async (item, ct) =>
        {
            await fifoGate.Task.WaitAsync(ct);
            lock (fifo)
            {
                fifo.Add(item.MessageId);
                if (fifo.Count == 2)
                    fifoDone.TrySetResult();
            }
        });

        fifoQueue.TryEnqueue(MakeItem(10), isWhitelisted: true, maxQueueLimit: 2, out _);
        fifoQueue.TryEnqueue(MakeItem(20), isWhitelisted: true, maxQueueLimit: 2, out _);
        fifoGate.SetResult();
        await fifoDone.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([10, 20], fifo);
    }
}
