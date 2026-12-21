using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using JellyfinUpscalerPlugin.Services;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services;

public class SettingsTransferTests
{
    private static readonly string[] Secret = { "AiServiceApiToken", "WebhookUrl", "PluginVersion" };

    private static IEnumerable<PropertyInfo> Settings => typeof(PluginConfiguration)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite && !Secret.Contains(p.Name));

    // Validated text needs a value that is allowed; everything else can be derived.
    private static object Changed(PropertyInfo p, object? value) => (p.Name, value) switch
    {
        ("QualityLevel", _) => "high",
        ("ButtonPosition", _) => "left",
        ("OutputCodec", _) => "hevc_nvenc",
        ("RealtimeMode", _) => "anime4k",
        ("ActiveFilterPreset", _) => "noir",
        ("DenoisePrefilterMethod", _) => "nlmeans",
        ("ObjectMaskMode", _) => "blur",
        ("AiServiceUrl", _) => "http://ai.example:5000",
        ("EnabledLibraryIds", _) => "abc123",
        ("LibraryScanProfiles", _) => new[] { new LibraryScanProfile { LibraryId = "abc", Model = "auto", QualityLevel = "high" } },
        (_, bool b) => !b,
        (_, int i) => i + 1,
        (_, long l) => l + 1,
        (_, double d) => d + 0.25,
        (_, string s) => s + "x",
        _ => throw new NotSupportedException(p.Name)
    };

    [Fact]
    public void Every_setting_survives_a_backup_and_restore()
    {
        var source = new PluginConfiguration();
        foreach (var p in Settings) p.SetValue(source, Changed(p, p.GetValue(source)));

        var json = JsonSerializer.SerializeToElement(SettingsTransfer.Export(source));
        var restored = new PluginConfiguration();
        Assert.Empty(SettingsTransfer.Import(json, restored));

        var lost = Settings.Where(p => JsonSerializer.Serialize(p.GetValue(source)) != JsonSerializer.Serialize(p.GetValue(restored)))
            .Select(p => p.Name);
        Assert.Empty(lost);
    }

    [Fact]
    public void Credentials_are_not_exported_and_a_restore_keeps_the_present_ones()
    {
        var config = new PluginConfiguration { AiServiceApiToken = "token-1", WebhookUrl = "https://hooks.example/secret" };
        var json = JsonSerializer.Serialize(SettingsTransfer.Export(config));
        Assert.DoesNotContain("token-1", json);
        Assert.DoesNotContain("hooks.example", json);

        SettingsTransfer.Import(JsonDocument.Parse(json).RootElement, config);
        Assert.Equal("token-1", config.AiServiceApiToken);
        Assert.Equal("https://hooks.example/secret", config.WebhookUrl);
    }

    [Fact]
    public void A_wrong_value_is_reported_and_does_not_stop_the_rest()
    {
        var config = new PluginConfiguration();
        var skipped = SettingsTransfer.Import(JsonDocument.Parse(
            """{"EnablePlugin":"yes","ScaleFactor":1.5,"LibraryScanProfiles":[7],"MaxQueueSize":42}""").RootElement, config);
        Assert.Equal(new[] { "EnablePlugin", "LibraryScanProfiles", "ScaleFactor" }, skipped.OrderBy(x => x));
        Assert.Equal(42, config.MaxQueueSize);
    }
}
