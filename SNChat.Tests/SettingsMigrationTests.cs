using SNChat.Core.Models;

namespace SNChat.Tests;

/// <summary>
/// Pinning the Ollama context window changed what zero means rather than merely
/// changing a default, so an existing settings file carrying the old zero has to
/// be brought up to it - but only once, or a zero chosen deliberately afterwards
/// would be overwritten on every launch.
///
/// The migration itself is private to SettingsService, which reads a fixed path
/// under %APPDATA%; these cover the shape it depends on instead, which is what
/// would break silently if the version field or the named default moved.
/// </summary>
public class SettingsMigrationTests
{
    [Fact]
    public void A_file_written_before_versioning_reads_as_version_zero()
    {
        // Which is exactly the set of files needing the first migration. If this
        // ever defaulted to the current version, no old file would be migrated.
        Assert.Equal(0, new AppSettings().Version);
    }

    [Fact]
    public void A_fresh_settings_object_pins_the_window_rather_than_leaving_it_to_Ollama()
    {
        Assert.Equal(ProviderSettings.DefaultContextWindow, new ProviderSettings().OllamaContextWindow);
        Assert.NotEqual(0, new ProviderSettings().OllamaContextWindow);
    }

    [Fact]
    public void The_named_default_is_the_window_that_fits_a_27B_model_on_a_24GB_card()
    {
        // The figure is quoted in the Settings help text, in OLLAMA_PERFORMANCE.md
        // and in OllamaRuntimeOptions.Default; this is the one the migration uses.
        Assert.Equal(32768, ProviderSettings.DefaultContextWindow);
    }

    [Fact]
    public void A_fresh_settings_object_keeps_the_model_loaded_and_thinking_off()
    {
        var providers = new ProviderSettings();

        Assert.Equal("30m", providers.OllamaKeepAlive);
        Assert.False(providers.OllamaThinking);
    }
}
