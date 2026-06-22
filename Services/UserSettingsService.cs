using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace TelegramHandlerBot.Services;

public class UserSettingsService
{
    private readonly string _filePath;
    private readonly ILogger<UserSettingsService> _logger;
    private readonly Dictionary<long, UserSettings> _settings = new();
    private readonly object _lock = new();

    public UserSettingsService(ILogger<UserSettingsService> logger)
    {
        _logger = logger;
        _filePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "usersettings.json");
        LoadSettings();
    }

    public UserSettings GetSettings(long userId)
    {
        lock (_lock)
        {
            if (_settings.TryGetValue(userId, out var userSettings))
            {
                // Return a copy or direct reference. Since it's a simple class, reference is fine,
                // but returning a new object or copy ensures isolation. For our simple bot, reference is okay.
                return userSettings;
            }
            
            // Create default settings if not exists
            var defaults = new UserSettings { UserId = userId };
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
            SaveSettings();
        }
    }

    private void LoadSettings()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                var json = File.ReadAllText(_filePath);
                var loaded = JsonSerializer.Deserialize<Dictionary<string, UserSettings>>(json);
                if (loaded != null)
                {
                    lock (_lock)
                    {
                        _settings.Clear();
                        foreach (var kvp in loaded)
                        {
                            if (long.TryParse(kvp.Key, out long userId))
                            {
                                _settings[userId] = kvp.Value;
                            }
                        }
                    }
                    _logger.LogInformation("Loaded user settings for {Count} users from {Path}.", _settings.Count, _filePath);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load user settings from {Path}.", _filePath);
        }
    }

    private void SaveSettings()
    {
        try
        {
            string json;
            lock (_lock)
            {
                // JsonSerializer dictionary keys must be string to serialize correctly in all target frameworks
                var serializableDict = _settings.ToDictionary(k => k.Key.ToString(), v => v.Value);
                json = JsonSerializer.Serialize(serializableDict, new JsonSerializerOptions { WriteIndented = true });
            }
            File.WriteAllText(_filePath, json);
            _logger.LogDebug("Saved user settings to {Path}.", _filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save user settings to {Path}.", _filePath);
        }
    }
}
