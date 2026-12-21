using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>
    /// Settings backup and restore. The export used to be a hand-written list and fell behind: the
    /// chosen libraries, scan profiles, night mode, filters and object masking were missing from
    /// every backup, so restoring one silently reset them.
    /// </summary>
    internal static class SettingsTransfer
    {
        // Credentials stay out of a file people attach to bug reports; the version is not a setting.
        private static readonly string[] NotExported = { "AiServiceApiToken", "WebhookUrl", "PluginVersion" };
        private static readonly JsonSerializerOptions ProfileJson = new() { PropertyNameCaseInsensitive = true };

        /// <summary>Every setting by name. New properties are included without touching this code.</summary>
        public static Dictionary<string, object?> Export(PluginConfiguration config)
        {
            var settings = typeof(PluginConfiguration)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.CanWrite && !NotExported.Contains(p.Name))
                .ToDictionary(p => p.Name, p => p.GetValue(config));
            settings["WebhookUrl"] = "[REDACTED]";
            return settings;
        }

        /// <summary>Applies what is present and valid; returns the names of values of the wrong type.</summary>
        public static List<string> Import(JsonElement settings, PluginConfiguration config)
        {
            // Apply each setting if present — wrap typed getters to handle type mismatches gracefully
            var skipped = new List<string>();
            void TryApply(string key, Action<JsonElement> apply)
            {
                if (settings.TryGetProperty(key, out var val))
                {
                    try { apply(val); }
                    catch (Exception ex) when (ex is InvalidOperationException or FormatException or JsonException)
                    {
                        skipped.Add(key);
                    }
                }
            }

            TryApply("EnablePlugin", val => config.EnablePlugin = val.GetBoolean());
            TryApply("Model", val => config.Model = val.GetString() ?? "realesrgan-x4");
            TryApply("ScaleFactor", val => config.ScaleFactor = val.GetInt32());
            // v1.7.0 - QualityLevelRegistry single source of truth (UI-match: low/medium/high).
            // Was {fast, medium, high} pre-v1.7.0 -- "low" was silently dropped on import.
            TryApply("QualityLevel", val =>
            {
                var ql = val.GetString() ?? "medium";
                if (QualityLevelRegistry.Levels.Contains(ql)) config.QualityLevel = ql;
            });
            TryApply("HardwareAcceleration", val => config.HardwareAcceleration = val.GetBoolean());
            TryApply("MaxConcurrentStreams", val => config.MaxConcurrentStreams = val.GetInt32());
            TryApply("MaxVRAMUsage", val => config.MaxVRAMUsage = val.GetInt32());
            TryApply("CpuThreads", val => config.CpuThreads = val.GetInt32());
            TryApply("AiServiceUrl", val =>
            {
                var url = val.GetString() ?? "http://localhost:5000";
                if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https"))
                    config.AiServiceUrl = url;
            });
            TryApply("PlayerButton", val => config.PlayerButton = val.GetBoolean());
            TryApply("Notifications", val => config.Notifications = val.GetBoolean());
            TryApply("AutoRetryButton", val => config.AutoRetryButton = val.GetBoolean());
            // v1.7.0 - ButtonPositionRegistry single source of truth (UI-match: left/right/center).
            // Was {left, right} pre-v1.7.0 -- "center" silently dropped despite full CSS+keyframes.
            TryApply("ButtonPosition", val =>
            {
                var pos = val.GetString() ?? "right";
                if (ButtonPositionRegistry.Positions.Contains(pos)) config.ButtonPosition = pos;
            });
            TryApply("EnableComparisonView", val => config.EnableComparisonView = val.GetBoolean());
            TryApply("EnablePerformanceMetrics", val => config.EnablePerformanceMetrics = val.GetBoolean());
            TryApply("EnableAutoBenchmarking", val => config.EnableAutoBenchmarking = val.GetBoolean());
            TryApply("EnablePreProcessingCache", val => config.EnablePreProcessingCache = val.GetBoolean());
            TryApply("MaxCacheAgeDays", val => config.MaxCacheAgeDays = val.GetInt32());
            TryApply("CacheSizeMB", val => config.CacheSizeMB = val.GetInt32());
            TryApply("GpuDeviceIndex", val => config.GpuDeviceIndex = Math.Max(0, val.GetInt32()));
            // Quality Metrics & Face Enhancement
            TryApply("EnableQualityMetrics", val => config.EnableQualityMetrics = val.GetBoolean());
            TryApply("EnableFaceEnhancement", val => config.EnableFaceEnhancement = val.GetBoolean());
            TryApply("FaceEnhanceStrength", val => config.FaceEnhanceStrength = val.GetDouble());
            // Grain Management
            TryApply("EnableGrainManagement", val => config.EnableGrainManagement = val.GetBoolean());
            TryApply("GrainDenoiseStrength", val => config.GrainDenoiseStrength = val.GetInt32());
            TryApply("GrainReaddIntensity", val => config.GrainReaddIntensity = val.GetDouble());
            // Model Management
            TryApply("EnableCustomModelUpload", val => config.EnableCustomModelUpload = val.GetBoolean());
            TryApply("EnableAutoModelSelection", val => config.EnableAutoModelSelection = val.GetBoolean());
            TryApply("ModelFallbackChain", val => config.ModelFallbackChain = val.GetString() ?? "");
            TryApply("PreferredAnimeModel", val => config.PreferredAnimeModel = val.GetString() ?? "");
            TryApply("PreferredLiveActionModel", val => config.PreferredLiveActionModel = val.GetString() ?? "");
            TryApply("EnableModelPreloading", val => config.EnableModelPreloading = val.GetBoolean());
            TryApply("ModelDiskQuotaMB", val => config.ModelDiskQuotaMB = val.GetInt32());
            TryApply("EnableModelAutoCleanup", val => config.EnableModelAutoCleanup = val.GetBoolean());
            TryApply("ModelCleanupDays", val => config.ModelCleanupDays = val.GetInt32());
            // Output & Processing
            // v1.6.1.23 (P0) - was a 3-entry inline list silently rejecting 9 of 12 UI options.
            // CodecRegistry.OutputCodecs is the single source of truth, kept in lockstep with
            // the #OutputCodec dropdown in configurationpage.html via CodecRegistryTests.
            TryApply("OutputCodec", val =>
            {
                var codec = val.GetString() ?? "libx264";
                if (CodecRegistry.OutputCodecs.Contains(codec)) config.OutputCodec = codec;
            });
            TryApply("MaxUpscaledFileSizeMB", val => config.MaxUpscaledFileSizeMB = Math.Max(0, val.GetInt64()));
            TryApply("EnableProcessingQueue", val => config.EnableProcessingQueue = val.GetBoolean());
            TryApply("MaxQueueSize", val => config.MaxQueueSize = val.GetInt32());
            TryApply("PauseQueueDuringPlayback", val => config.PauseQueueDuringPlayback = val.GetBoolean());
            TryApply("PersistQueueAcrossRestarts", val => config.PersistQueueAcrossRestarts = val.GetBoolean());
            // Real-Time Upscaling
            TryApply("EnableRealtimeUpscaling", val => config.EnableRealtimeUpscaling = val.GetBoolean());
            // v1.7.1 - RealtimeModeRegistry single source of truth.
            // UI exposes {auto, lanczos, anime4k, ai-webgpu, server}. Import additionally
            // accepts {webgl} as backwards-compat alias for v1.6.x saved configs;
            // player-integration.js re-maps webgl -> lanczos at runtime.
            TryApply("RealtimeMode", val =>
            {
                var mode = val.GetString() ?? "auto";
                if (RealtimeModeRegistry.AcceptedAtImport.Contains(mode)) config.RealtimeMode = mode;
            });
            TryApply("RealtimeTargetFps", val => config.RealtimeTargetFps = val.GetInt32());
            TryApply("RealtimeCaptureWidth", val => config.RealtimeCaptureWidth = val.GetInt32());
            // Notifications & Webhooks
            TryApply("EnableProgressNotifications", val => config.EnableProgressNotifications = val.GetBoolean());
            TryApply("WebhookUrl", val =>
            {
                var url = val.GetString() ?? "";
                if (string.IsNullOrEmpty(url) || (Uri.TryCreate(url, UriKind.Absolute, out var wUri) && (wUri.Scheme == "http" || wUri.Scheme == "https")))
                    config.WebhookUrl = url;
            });
            TryApply("WebhookOnComplete", val => config.WebhookOnComplete = val.GetBoolean());
            TryApply("WebhookOnFailure", val => config.WebhookOnFailure = val.GetBoolean());
            // Health & Monitoring
            TryApply("EnableHealthMonitoring", val => config.EnableHealthMonitoring = val.GetBoolean());
            TryApply("HealthCheckIntervalSeconds", val => config.HealthCheckIntervalSeconds = val.GetInt32());
            TryApply("EnableGpuFallbackToCpu", val => config.EnableGpuFallbackToCpu = val.GetBoolean());
            TryApply("CircuitBreakerThreshold", val => config.CircuitBreakerThreshold = val.GetInt32());
            TryApply("CircuitBreakerResetSeconds", val => config.CircuitBreakerResetSeconds = val.GetInt32());
            // Scan Filtering
            TryApply("MinResolutionWidth", val => config.MinResolutionWidth = val.GetInt32());
            TryApply("MinResolutionHeight", val => config.MinResolutionHeight = val.GetInt32());
            TryApply("MaxItemsPerScan", val => config.MaxItemsPerScan = val.GetInt32());
            TryApply("RestrictToUnwatchedContent", val => config.RestrictToUnwatchedContent = val.GetBoolean());
            TryApply("SkipDuplicatesAndCopies", val => config.SkipDuplicatesAndCopies = val.GetBoolean());
            TryApply("SkipUpscaledOnRescan", val => config.SkipUpscaledOnRescan = val.GetBoolean());
            // API
            TryApply("EnableApiDocs", val => config.EnableApiDocs = val.GetBoolean());

            // v1.7.0 - 18 properties that were silently lost on Settings-Import. Each
            // had UI surface (or property in PluginConfiguration) but no TryApply, so a
            // backup-restore reset them to defaults. Now imported.
            TryApply("AiServiceApiToken", val => config.AiServiceApiToken = (val.GetString() ?? "").Trim());
            TryApply("EnabledLibraryIds", val =>
            {
                var ids = val.GetString() ?? "";
                if (Regex.IsMatch(ids, @"^[a-fA-F0-9,\-]*$"))
                    config.EnabledLibraryIds = ids;
            });
            TryApply("EnableFaceRestore", val => config.EnableFaceRestore = val.GetBoolean());
            TryApply("FaceRestoreModel", val => config.FaceRestoreModel = val.GetString() ?? "gfpgan-v1.4");
            TryApply("FaceRestoreMaxPerFrame", val => config.FaceRestoreMaxPerFrame = val.GetInt32());
            TryApply("FaceRestoreMaxWidth", val => config.FaceRestoreMaxWidth = val.GetInt32());
            TryApply("EnableVideoFilters", val => config.EnableVideoFilters = val.GetBoolean());
            TryApply("ActiveFilterPreset", val =>
            {
                var preset = val.GetString() ?? "none";
                if (VideoFilterService.SupportedPresets.Contains(preset)) config.ActiveFilterPreset = preset;
            });
            TryApply("FilterLutPath", val => { var p = val.GetString() ?? ""; if (!p.Contains("..")) config.FilterLutPath = p; });
            TryApply("FilterBrightness", val => config.FilterBrightness = val.GetDouble());
            TryApply("FilterContrast", val => config.FilterContrast = val.GetDouble());
            TryApply("FilterSaturation", val => config.FilterSaturation = val.GetDouble());
            TryApply("FilterGamma", val => config.FilterGamma = val.GetDouble());
            TryApply("FilterSharpness", val => config.FilterSharpness = val.GetDouble());
            TryApply("FilterVignette", val => config.FilterVignette = val.GetDouble());
            TryApply("FilterDenoise", val => config.FilterDenoise = val.GetDouble());
            TryApply("FilterColorTemperature", val => config.FilterColorTemperature = val.GetInt32());
            TryApply("FilterFilmGrain", val => config.FilterFilmGrain = val.GetInt32());
            // v1.8.2 - denoise-before-encode prefilter
            TryApply("EnableDenoisePrefilter", val => config.EnableDenoisePrefilter = val.GetBoolean());
            TryApply("DenoisePrefilterMethod", val =>
            {
                var m = val.GetString() ?? "hqdn3d";
                if (VideoFilterService.SupportedDenoiseMethods.Contains(m)) config.DenoisePrefilterMethod = m.ToLowerInvariant();
            });
            TryApply("DenoisePrefilterStrength", val => config.DenoisePrefilterStrength = val.GetDouble());

            TryApply("FavoriteModels", val => config.FavoriteModels = val.GetString() ?? "");
            TryApply("ModelDownloadUrl", val => config.ModelDownloadUrl = val.GetString() ?? "");
            TryApply("ClientDriverUpscalingActive", val => config.ClientDriverUpscalingActive = val.GetBoolean());
            TryApply("EnablePipelineParallelism", val => config.EnablePipelineParallelism = val.GetBoolean());
            TryApply("LibraryScanProfiles", val => config.LibraryScanProfiles =
                val.Deserialize<LibraryScanProfile[]>(ProfileJson) ?? Array.Empty<LibraryScanProfile>());
            TryApply("EnableSmartNightMode", val => config.EnableSmartNightMode = val.GetBoolean());
            TryApply("NightStartHour", val => config.NightStartHour = Math.Clamp(val.GetInt32(), 0, 23));
            TryApply("NightEndHour", val => config.NightEndHour = Math.Clamp(val.GetInt32(), 0, 23));
            TryApply("EnableObjectMasking", val => config.EnableObjectMasking = val.GetBoolean());
            TryApply("ObjectMaskModel", val => config.ObjectMaskModel = val.GetString() ?? "");
            TryApply("ObjectMaskClasses", val => config.ObjectMaskClasses = val.GetString() ?? "animals");
            TryApply("ObjectMaskMode", val => { if (val.GetString() is "box" or "blur") config.ObjectMaskMode = val.GetString()!; });
            TryApply("ObjectMaskPadding", val => config.ObjectMaskPadding = val.GetInt32());
            TryApply("ObjectMaskConfidence", val => config.ObjectMaskConfidence = val.GetDouble());
            return skipped;
        }
    }
}
