using System.IO;
using Cloudict.Abstractions;
using Cloudict.Services;
using Cloudict.Speech.Offline;
using Newtonsoft.Json;
using Xunit;

namespace Cloudict.Core.Tests;

/// <summary>Shortcuts that switch the offline model, and how they and the chosen models are kept.</summary>
public class ModelShortcutTests
{
    private static ModelShortcut Shortcut(string key, bool ctrl = true, bool alt = true, bool shift = false) =>
        new() { Language = "fa", Model = OfflineModels.Formal, Key = key, Ctrl = ctrl, Alt = alt, Shift = shift };

    private static int Problem(params ModelShortcut[] shortcuts) =>
        ModelShortcut.FirstProblem(new AppSettings { ModelShortcuts = new(shortcuts) });

    [Fact]
    public void Different_keys_are_fine()
    {
        Assert.Equal(-1, Problem());
        Assert.Equal(-1, Problem(Shortcut("1"), Shortcut("2"), Shortcut("1", shift: true), Shortcut("f5", alt: false)));
    }

    [Theory]
    [InlineData("A")]           // start dictation, by default Ctrl+Alt+A
    [InlineData("s")]           // stop dictation
    [InlineData("1")]           // the shortcut before it
    [InlineData("")]
    [InlineData("ش")]           // not a key Cloudict can register
    public void A_shortcut_that_could_not_work_is_found(string key) =>
        Assert.Equal(1, Problem(Shortcut("1"), Shortcut(key)));

    [Fact]
    public void A_key_without_ctrl_or_alt_would_be_taken_from_every_program() =>
        Assert.Equal(0, Problem(Shortcut("1", ctrl: false, alt: false, shift: true)));

    [Fact]
    public void New_shortcuts_get_the_next_free_number()
    {
        Assert.Equal("1", ModelShortcut.FreeKey(new ModelShortcut[0]));
        Assert.Equal("3", ModelShortcut.FreeKey(new[] { Shortcut("1"), Shortcut("2"), Shortcut("4") }));
    }

    [Fact]
    public void Models_and_shortcuts_survive_a_backup()
    {
        var settings = new AppSettings { TypingLanguage = "fa", LegacyVoiceCommandsMigrated = true };
        settings.ChooseOfflineModel("fa", OfflineModels.Conversational);
        settings.ModelShortcuts.Add(Shortcut("2", shift: true));

        var restored = SettingsTransfer.ImportSettings(SettingsTransfer.ExportSettings(settings));

        Assert.Equal(OfflineModels.Conversational, restored.OfflineModelIdFor("fa"));
        Assert.Equal(JsonConvert.SerializeObject(settings.ModelShortcuts), JsonConvert.SerializeObject(restored.ModelShortcuts));
    }

    [Fact]
    public void Damaged_model_settings_are_refused()
    {
        var json = SettingsTransfer.ExportSettings(new AppSettings()).Replace("\"ModelShortcuts\": []", "\"ModelShortcuts\": [null]");
        Assert.Throws<InvalidDataException>(() => SettingsTransfer.ImportSettings(json));
    }

    [Fact]
    public void Settings_from_3_3_55_start_without_automatic_punctuation()
    {
        var settings = JsonConvert.DeserializeObject<AppSettings>("{\"OfflinePunctuation\": true, \"TypingLanguage\": \"fa\"}");
        Assert.False(settings.AutoPunctuation);
        Assert.Empty(settings.ModelShortcuts);
        Assert.Equal(OfflineModels.Standard, OfflineModels.Active(settings).Id);
    }
}
