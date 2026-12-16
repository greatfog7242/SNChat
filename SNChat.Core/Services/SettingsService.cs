using System.Text.Json;
using SNChat.Core.Models;

namespace SNChat.Core.Services;

public class SettingsService
{
    /// <summary>
    /// Settings are hand-edited to configure things the UI does not expose yet,
    /// such as MCP servers. Case-insensitive matching means a hand-written
    /// "mcpServers" binds as readily as the "McpServers" we serialize, instead
    /// of silently deserializing to the default and looking like no config at all.
    /// </summary>
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true
    };

    /// <summary>
    /// The shape the code expects. A file carrying less than this is brought up
    /// to it by <see cref="Migrate"/> on load; one carrying more was written by a
    /// newer build and is left alone.
    /// </summary>
    private const int CurrentVersion = 1;

    private readonly string _settingsPath;
    private AppSettings? _cachedSettings;

    public SettingsService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var configDir = Path.Combine(appData, "SNChat", "config");
        Directory.CreateDirectory(configDir);
        _settingsPath = Path.Combine(configDir, "settings.json");
    }

    public async Task<AppSettings> LoadSettingsAsync()
    {
        if (_cachedSettings != null)
            return _cachedSettings;

        if (!File.Exists(_settingsPath))
        {
            _cachedSettings = new AppSettings { Version = CurrentVersion };
            await SaveSettingsAsync(_cachedSettings);
            return _cachedSettings;
        }

        try
        {
            var json = await File.ReadAllTextAsync(_settingsPath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, ReadOptions)
                ?? new AppSettings();

            if (Migrate(settings))
            {
                await SaveSettingsAsync(settings);
                return settings;
            }

            _cachedSettings = settings;
            return _cachedSettings;
        }
        catch
        {
            _cachedSettings = new AppSettings { Version = CurrentVersion };
            return _cachedSettings;
        }
    }

    /// <summary>
    /// Brings an older file up to the current shape, for the cases where a
    /// default did not merely change but changed meaning. Returns whether
    /// anything was altered, which is when the file is worth rewriting.
    ///
    /// Only runs once per revision, which is the point of the version number: a
    /// value the user has deliberately chosen since should survive, even when it
    /// happens to equal the old default.
    /// </summary>
    private static bool Migrate(AppSettings settings)
    {
        if (settings.Version >= CurrentVersion)
            return false;

        // Version 1 pinned the Ollama context window. Zero used to be the
        // default and means "you decide", which turned out to make Ollama size
        // the window to each prompt and reload the model on nearly every turn -
        // see OLLAMA_PERFORMANCE.md. Anyone who still wants that can set it back,
        // and this will not overwrite it a second time.
        if (settings.Providers.OllamaContextWindow == 0)
            settings.Providers.OllamaContextWindow = ProviderSettings.DefaultContextWindow;

        settings.Version = CurrentVersion;
        return true;
    }

    public async Task SaveSettingsAsync(AppSettings settings)
    {
        _cachedSettings = settings;
        var json = JsonSerializer.Serialize(settings, WriteOptions);
        await File.WriteAllTextAsync(_settingsPath, json);
    }

    /// <summary>
    /// What the tools read, since they are built once at startup and cannot
    /// await a load mid-call. Defaults until something has been loaded.
    ///
    /// Virtual so a test can supply a fixture: the settings file is a real one
    /// under AppData, and a tool whose permission boundary comes from settings
    /// cannot be tested honestly against whatever the developer happens to have
    /// configured.
    /// </summary>
    public virtual AppSettings GetCachedSettings()
    {
        return _cachedSettings ?? new AppSettings();
    }
}
