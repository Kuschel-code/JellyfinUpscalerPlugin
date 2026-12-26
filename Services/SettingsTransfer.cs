using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>
    /// Settings backup and restore. Both used to be hand-written lists and fell behind: the chosen
    /// libraries, filters and object masking were missing, so restoring a backup silently reset them.
    /// </summary>
    internal static class SettingsTransfer
    {
        // Credentials stay out of a file people attach to bug reports; the version is not a setting.
        private static readonly string[] NotExported = { "AiServiceApiToken", "WebhookUrl", "PluginVersion" };

        /// <summary>Text settings that only accept certain values. Anything else in the file is ignored.</summary>
        private static readonly Dictionary<string, Func<string, bool>> Accepted = new()
        {
            [nameof(PluginConfiguration.QualityLevel)] = QualityLevelRegistry.Levels.Contains,
            [nameof(PluginConfiguration.ButtonPosition)] = ButtonPositionRegistry.Positions.Contains,
            [nameof(PluginConfiguration.OutputCodec)] = CodecRegistry.OutputCodecs.Contains,
            [nameof(PluginConfiguration.RealtimeMode)] = RealtimeModeRegistry.AcceptedAtImport.Contains,
            [nameof(PluginConfiguration.ActiveFilterPreset)] = VideoFilterService.SupportedPresets.Contains,
            [nameof(PluginConfiguration.DenoisePrefilterMethod)] = VideoFilterService.SupportedDenoiseMethods.Contains,
            [nameof(PluginConfiguration.ObjectMaskMode)] = mode => mode is "box" or "blur",
            [nameof(PluginConfiguration.EnabledLibraryIds)] = ids => Regex.IsMatch(ids, @"^[a-fA-F0-9,\-]*$"),
            [nameof(PluginConfiguration.FilterLutPath)] = path => !path.Contains(".."),
            [nameof(PluginConfiguration.AiServiceUrl)] = IsWebAddress,
            [nameof(PluginConfiguration.WebhookUrl)] = url => url.Length == 0 || IsWebAddress(url),
        };

        private static bool IsWebAddress(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

        private static IEnumerable<PropertyInfo> Settings => typeof(PluginConfiguration)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanRead && p.CanWrite);

        /// <summary>Every setting by name. New properties are included without touching this code.</summary>
        public static Dictionary<string, object?> Export(PluginConfiguration config)
        {
            var settings = Settings.Where(p => !NotExported.Contains(p.Name)).ToDictionary(p => p.Name, p => p.GetValue(config));
            settings["WebhookUrl"] = "[REDACTED]";
            return settings;
        }

        /// <summary>
        /// Applies what is present and valid; returns the names of values of the wrong type. Names this
        /// version does not know (from an older or newer one) are ignored.
        /// </summary>
        public static List<string> Import(JsonElement settings, PluginConfiguration config)
        {
            var skipped = new List<string>();
            foreach (var setting in Settings.Where(p => p.Name != nameof(PluginConfiguration.PluginVersion)))
            {
                if (!settings.TryGetProperty(setting.Name, out var json)) continue;
                try
                {
                    var value = json.Deserialize(setting.PropertyType);
                    if (value is string text)
                    {
                        text = text.Trim();
                        if (Accepted.TryGetValue(setting.Name, out var accepts) && !accepts(text)) continue;
                        value = text;
                    }
                    if (value != null) setting.SetValue(config, value);
                }
                catch (JsonException)
                {
                    skipped.Add(setting.Name);
                }
            }
            return skipped;
        }
    }
}
