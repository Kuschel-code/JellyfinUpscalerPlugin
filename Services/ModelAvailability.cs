using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>Availability and pipeline suitability come from the embedded service catalog.</summary>
    internal static class ModelAvailability
    {
        private static readonly Dictionary<string, JsonElement> Models = ReadCatalog();
        /// <summary>Entries that left the catalog because nobody could download or use them. Saved settings may still name one.</summary>
        private static readonly HashSet<string> Retired = new(StringComparer.OrdinalIgnoreCase)
        {
            "animesr-v2-x4", "apisr-x3", "bhi-realplksr-x4", "cain", "craft-x2", "craft-x4", "dat-light-x2", "dat-light-x4",
            "drct-l-x4", "edvr-m-x4", "ifrnet", "man-x2", "man-x4", "ncnn-realsr-x4", "nomos8k-hat-x4", "real-cugan-x2",
            "real-cugan-x4", "realbasicvsr-x4", "rife-v4.6", "rife-v4.6-lite", "rife-v4.7", "rife-v4.8", "rife-v4.9", "rife-v4.25",
        };

        private static Dictionary<string, JsonElement> ReadCatalog()
        {
            using var stream = typeof(ModelAvailability).Assembly.GetManifestResourceStream(
                "JellyfinUpscalerPlugin.Resources.models-fallback.json")
                ?? throw new InvalidDataException("Embedded model catalog missing");
            using var doc = JsonDocument.Parse(stream);
            return doc.RootElement.GetProperty("models").EnumerateArray().ToDictionary(
                model => model.GetProperty("id").GetString()!, model => model.Clone(), StringComparer.OrdinalIgnoreCase);
        }

        public static bool UsesOpenCv(string? id) =>
            id != null && Models.TryGetValue(id, out var model) && model.GetProperty("type").GetString() == "pb";

        /// <summary>Category of a catalog model, null for imports and unknown ids.</summary>
        public static string? CategoryOf(string? id) =>
            id != null && Models.TryGetValue(id, out var model) ? model.GetProperty("category").GetString()?.ToLowerInvariant() : null;

        /// <summary>Imports are not in the bundled catalog and count as upscalers.</summary>
        public static bool IsUsableUpscaler(string? modelId) =>
            !string.IsNullOrWhiteSpace(modelId) && !Retired.Contains(modelId)
            && CategoryOf(modelId) is not ("face_restore" or "face-restore" or "object-detection");

        /// <summary>True without a choice, and for a saved model that no longer exists: its replacement has to fit the hardware.</summary>
        public static bool IsAuto(string? modelId) =>
            string.Equals(modelId, "auto", StringComparison.OrdinalIgnoreCase) || !IsUsableUpscaler(modelId);

        /// <summary>The model to use and the ones to fall back to, without entries that cannot upscale. Never empty.</summary>
        public static List<string> Chain(string model, string? fallbacks) =>
            (fallbacks ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Prepend(model).Distinct(StringComparer.OrdinalIgnoreCase).Where(IsUsableUpscaler).DefaultIfEmpty("realesrgan-x4").ToList();

        public static string PickAvailable(string preferred, params string[] fallbacks)
        {
            if (IsUsableUpscaler(preferred)) return preferred;
            foreach (var fallback in fallbacks)
                if (IsUsableUpscaler(fallback)) return fallback;
            return "realesrgan-x4";
        }
    }
}
