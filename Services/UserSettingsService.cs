using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace TelegramHandlerBot.Services;

public class UserSettingsService
{
    private readonly string _dbPath;
    private readonly string _connectionString;
    private readonly ILogger<UserSettingsService> _logger;
    private readonly Dictionary<long, UserSettings> _settings = new();
    private readonly object _lock = new();

    public UserSettingsService(ILogger<UserSettingsService> logger)
    {
        _logger = logger;
        _dbPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "usersettings.db");
        _connectionString = $"Data Source={_dbPath}";
        
        InitializeDatabase();
        MigrateJsonSettingsIfNeeded();
    }

    private void InitializeDatabase()
    {
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var createTableSql = @"
                CREATE TABLE IF NOT EXISTS UserSettings (
                    UserId INTEGER PRIMARY KEY,
                    LongVideo INTEGER NOT NULL,
                    Corners INTEGER NOT NULL,
                    Language INTEGER NOT NULL,
                    ReformatStickers INTEGER NOT NULL,
                    RemoveGifBackground INTEGER NOT NULL
                );";

            using var command = new SqliteCommand(createTableSql, connection);
            command.ExecuteNonQuery();
            _logger.LogInformation("SQLite database initialized successfully at {DbPath}.", _dbPath);
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "Failed to initialize SQLite database at {DbPath}.", _dbPath);
            throw;
        }
    }

    private void MigrateJsonSettingsIfNeeded()
    {
        var jsonFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "usersettings.json");
        if (!File.Exists(jsonFilePath))
        {
            return;
        }

        _logger.LogInformation("Found legacy usersettings.json. Starting migration to SQLite...");

        try
        {
            var json = File.ReadAllText(jsonFilePath);
            var loaded = JsonSerializer.Deserialize<Dictionary<string, UserSettings>>(json);
            if (loaded != null && loaded.Count > 0)
            {
                lock (_lock)
                {
                    using var connection = new SqliteConnection(_connectionString);
                    connection.Open();

                    using var transaction = connection.BeginTransaction();

                    var insertSql = @"
                        INSERT OR REPLACE INTO UserSettings (UserId, LongVideo, Corners, Language, ReformatStickers, RemoveGifBackground)
                        VALUES ($userId, $longVideo, $corners, $language, $reformatStickers, $removeGifBackground);";

                    using var command = new SqliteCommand(insertSql, connection, transaction);
                    
                    var userIdParam = command.Parameters.Add("$userId", SqliteType.Integer);
                    var longVideoParam = command.Parameters.Add("$longVideo", SqliteType.Integer);
                    var cornersParam = command.Parameters.Add("$corners", SqliteType.Integer);
                    var languageParam = command.Parameters.Add("$language", SqliteType.Integer);
                    var reformatParam = command.Parameters.Add("$reformatStickers", SqliteType.Integer);
                    var removeBgParam = command.Parameters.Add("$removeGifBackground", SqliteType.Integer);

                    int migratedCount = 0;
                    foreach (var kvp in loaded)
                    {
                        if (long.TryParse(kvp.Key, out long userId))
                        {
                            var settings = kvp.Value;
                            userIdParam.Value = userId;
                            longVideoParam.Value = (int)settings.LongVideo;
                            cornersParam.Value = (int)settings.Corners;
                            languageParam.Value = (int)settings.Language;
                            reformatParam.Value = settings.ReformatStickers ? 1 : 0;
                            removeBgParam.Value = (int)settings.RemoveGifBackground;

                            command.ExecuteNonQuery();
                            migratedCount++;

                            // Cache the settings as well
                            settings.UserId = userId;
                            _settings[userId] = settings;
                        }
                    }

                    transaction.Commit();
                    _logger.LogInformation("Successfully migrated {Count} user settings from JSON to SQLite.", migratedCount);
                }
            }

            // Rename the legacy JSON file so we don't attempt migration again
            var backupPath = jsonFilePath + ".bak";
            if (File.Exists(backupPath))
            {
                File.Delete(backupPath);
            }
            File.Move(jsonFilePath, backupPath);
            _logger.LogInformation("Legacy usersettings.json renamed to usersettings.json.bak.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to migrate legacy settings from {JsonPath} to SQLite.", jsonFilePath);
        }
    }

    public UserSettings GetSettings(long userId)
    {
        lock (_lock)
        {
            if (_settings.TryGetValue(userId, out var cachedSettings))
            {
                return cachedSettings;
            }

            // Load from Database
            var dbSettings = LoadSettingsFromDb(userId);
            if (dbSettings != null)
            {
                _settings[userId] = dbSettings;
                return dbSettings;
            }

            // Fallback: Create and save defaults
            var defaults = new UserSettings { UserId = userId };
            SaveSettingsToDb(defaults);
            _settings[userId] = defaults;
            return defaults;
        }
    }

    public void UpdateSettings(long userId, Action<UserSettings> updateAction)
    {
        lock (_lock)
        {
            var userSettings = GetSettings(userId);
            updateAction(userSettings);
            SaveSettingsToDb(userSettings);
        }
    }

    private UserSettings? LoadSettingsFromDb(long userId)
    {
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var querySql = @"
                SELECT LongVideo, Corners, Language, ReformatStickers, RemoveGifBackground
                FROM UserSettings
                WHERE UserId = $userId;";

            using var command = new SqliteCommand(querySql, connection);
            command.Parameters.AddWithValue("$userId", userId);

            using var reader = command.ExecuteReader();
            if (reader.Read())
            {
                return new UserSettings
                {
                    UserId = userId,
                    LongVideo = (LongVideoAction)reader.GetInt32(0),
                    Corners = (CornerRadius)reader.GetInt32(1),
                    Language = (BotLanguage)reader.GetInt32(2),
                    ReformatStickers = reader.GetInt32(3) != 0,
                    RemoveGifBackground = (GifBackground)reader.GetInt32(4)
                };
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load user settings for UserId {UserId} from SQLite.", userId);
        }

        return null;
    }

    private void SaveSettingsToDb(UserSettings settings)
    {
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var insertSql = @"
                INSERT OR REPLACE INTO UserSettings (UserId, LongVideo, Corners, Language, ReformatStickers, RemoveGifBackground)
                VALUES ($userId, $longVideo, $corners, $language, $reformatStickers, $removeGifBackground);";

            using var command = new SqliteCommand(insertSql, connection);
            command.Parameters.AddWithValue("$userId", settings.UserId);
            command.Parameters.AddWithValue("$longVideo", (int)settings.LongVideo);
            command.Parameters.AddWithValue("$corners", (int)settings.Corners);
            command.Parameters.AddWithValue("$language", (int)settings.Language);
            command.Parameters.AddWithValue("$reformatStickers", settings.ReformatStickers ? 1 : 0);
            command.Parameters.AddWithValue("$removeGifBackground", (int)settings.RemoveGifBackground);

            command.ExecuteNonQuery();
            _logger.LogDebug("Saved user settings for UserId {UserId} to SQLite.", settings.UserId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save user settings for UserId {UserId} to SQLite.", settings.UserId);
        }
    }
}
