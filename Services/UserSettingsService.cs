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
                    RemoveGifBackground INTEGER NOT NULL,
                    IsWhitelisted INTEGER NOT NULL DEFAULT 0
                );";

            using (var command = new SqliteCommand(createTableSql, connection))
            {
                command.ExecuteNonQuery();
            }

            // Schema migration: Alter table to add IsWhitelisted if upgrading from an older version
            try
            {
                using var alterCommand = new SqliteCommand("ALTER TABLE UserSettings ADD COLUMN IsWhitelisted INTEGER NOT NULL DEFAULT 0;", connection);
                alterCommand.ExecuteNonQuery();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 1) // Column already exists, SQLITE_ERROR
            {
                // Ignore
            }

            var createStatsTableSql = @"
                CREATE TABLE IF NOT EXISTS GlobalStats (
                    StatKey TEXT PRIMARY KEY,
                    StatValue INTEGER NOT NULL
                );";
            using (var command = new SqliteCommand(createStatsTableSql, connection))
            {
                command.ExecuteNonQuery();
            }

            var createUsernameMapSql = @"
                CREATE TABLE IF NOT EXISTS UsernameMap (
                    Username TEXT PRIMARY KEY,
                    UserId INTEGER NOT NULL
                );";
            using (var command = new SqliteCommand(createUsernameMapSql, connection))
            {
                command.ExecuteNonQuery();
            }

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
                        INSERT OR REPLACE INTO UserSettings (UserId, LongVideo, Corners, Language, ReformatStickers, RemoveGifBackground, IsWhitelisted)
                        VALUES ($userId, $longVideo, $corners, $language, $reformatStickers, $removeGifBackground, 0);";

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

    public void ResetSettings(long userId, bool preserveLanguage = true)
    {
        lock (_lock)
        {
            var userSettings = GetSettings(userId);
            var preservedLang = userSettings.Language;
            var isWhitelisted = userSettings.IsWhitelisted;

            userSettings.LongVideo = LongVideoAction.Compress10s;
            userSettings.Corners = CornerRadius.None;
            userSettings.ReformatStickers = true;
            userSettings.RemoveGifBackground = GifBackground.None;
            if (!preserveLanguage)
            {
                userSettings.Language = BotLanguage.UA;
            }
            userSettings.IsWhitelisted = isWhitelisted;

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
                SELECT LongVideo, Corners, Language, ReformatStickers, RemoveGifBackground, IsWhitelisted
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
                    RemoveGifBackground = (GifBackground)reader.GetInt32(4),
                    IsWhitelisted = reader.GetInt32(5) != 0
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
                INSERT OR REPLACE INTO UserSettings (UserId, LongVideo, Corners, Language, ReformatStickers, RemoveGifBackground, IsWhitelisted)
                VALUES ($userId, $longVideo, $corners, $language, $reformatStickers, $removeGifBackground, $isWhitelisted);";

            using var command = new SqliteCommand(insertSql, connection);
            command.Parameters.AddWithValue("$userId", settings.UserId);
            command.Parameters.AddWithValue("$longVideo", (int)settings.LongVideo);
            command.Parameters.AddWithValue("$corners", (int)settings.Corners);
            command.Parameters.AddWithValue("$language", (int)settings.Language);
            command.Parameters.AddWithValue("$reformatStickers", settings.ReformatStickers ? 1 : 0);
            command.Parameters.AddWithValue("$removeGifBackground", (int)settings.RemoveGifBackground);
            command.Parameters.AddWithValue("$isWhitelisted", settings.IsWhitelisted ? 1 : 0);

            command.ExecuteNonQuery();
            _logger.LogDebug("Saved user settings for UserId {UserId} to SQLite.", settings.UserId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save user settings for UserId {UserId} to SQLite.", settings.UserId);
        }
    }

    #region Global Stats Helpers

    public void IncrementStat(string key, long value = 1)
    {
        lock (_lock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = @"
                    INSERT INTO GlobalStats (StatKey, StatValue)
                    VALUES ($key, $value)
                    ON CONFLICT(StatKey) DO UPDATE SET StatValue = StatValue + $value;";

                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$key", key);
                command.Parameters.AddWithValue("$value", value);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to increment stat {Key} by {Value}.", key, value);
            }
        }
    }

    public Dictionary<string, long> GetGlobalStats()
    {
        var stats = new Dictionary<string, long>
        {
            { "MediaReceived", 0 },
            { "StickersCreated", 0 },
            { "StickersReformatted", 0 },
            { "ProcessedBytes", 0 }
        };

        lock (_lock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = "SELECT StatKey, StatValue FROM GlobalStats;";
                using var command = new SqliteCommand(sql, connection);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    var key = reader.GetString(0);
                    var val = reader.GetInt64(1);
                    stats[key] = val;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to retrieve global stats.");
            }
        }

        return stats;
    }

    #endregion

    #region Username Registry & Whitelist Helpers

    public void SaveUsernameMap(string username, long userId)
    {
        var normalized = username.TrimStart('@').ToLower();
        lock (_lock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = "INSERT OR REPLACE INTO UsernameMap (Username, UserId) VALUES ($username, $userId);";
                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$username", normalized);
                command.Parameters.AddWithValue("$userId", userId);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to save username map for {Username} -> {UserId}", username, userId);
            }
        }
    }

    public long? GetUserIdByUsername(string username)
    {
        var normalized = username.TrimStart('@').ToLower();
        lock (_lock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = "SELECT UserId FROM UsernameMap WHERE Username = $username;";
                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$username", normalized);
                
                var result = command.ExecuteScalar();
                if (result != null && result != DBNull.Value)
                {
                    return Convert.ToInt64(result);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to look up UserId for username {Username}", username);
            }
        }
        return null;
    }

    public List<(long UserId, string? Username)> GetWhitelistedUsers()
    {
        var result = new List<(long UserId, string? Username)>();
        lock (_lock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = @"
                    SELECT s.UserId, m.Username 
                    FROM UserSettings s
                    LEFT JOIN UsernameMap m ON s.UserId = m.UserId
                    WHERE s.IsWhitelisted = 1;";

                using var command = new SqliteCommand(sql, connection);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    long userId = reader.GetInt64(0);
                    string? username = reader.IsDBNull(1) ? null : reader.GetString(1);
                    result.Add((userId, username));
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load whitelisted users list.");
            }
        }
        return result;
    }

    #endregion
}
