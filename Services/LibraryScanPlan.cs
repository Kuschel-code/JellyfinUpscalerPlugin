using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>Match each video to the most specific Jellyfin library root before applying scan scope.</summary>
    internal sealed class LibraryScanPlan
    {
        private readonly bool _restricted;
        private readonly List<(string Root, bool Selected, LibraryScanProfile? Profile)> _roots = new();

        public LibraryScanPlan(PluginConfiguration config, IEnumerable<(string Id, string[] Locations)> folders)
        {
            _restricted = !string.IsNullOrWhiteSpace(config.EnabledLibraryIds);
            var profiles = config.LibraryScanProfiles ?? Array.Empty<LibraryScanProfile>();
            if (!_restricted && profiles.Length == 0) return;

            var selected = new HashSet<Guid>();
            foreach (var value in (config.EnabledLibraryIds ?? "").Split(','))
                if (Guid.TryParse(value, out var id)) selected.Add(id);

            var overrides = new Dictionary<Guid, LibraryScanProfile>();
            foreach (var profile in profiles)
                if (Guid.TryParse(profile?.LibraryId, out var id)) overrides[id] = profile!;

            foreach (var (id, locations) in folders)
            {
                if (!Guid.TryParse(id, out var key)) continue;
                overrides.TryGetValue(key, out var profile);
                foreach (var location in locations)
                {
                    if (string.IsNullOrWhiteSpace(location) || !Path.IsPathFullyQualified(location)) continue;
                    var root = Path.GetFullPath(location);
                    if (!Path.EndsInDirectorySeparator(root)) root += Path.DirectorySeparatorChar;
                    _roots.Add((root, !_restricted || selected.Contains(key), profile));
                }
            }

            // Prefer a selected library if two folders use exactly the same path.
            _roots = _roots.OrderByDescending(r => r.Root.Length).ThenByDescending(r => r.Selected).ToList();
        }

        public bool TryResolve(string path, out LibraryScanProfile? profile)
        {
            profile = null;
            if (_roots.Count == 0 || !Path.IsPathFullyQualified(path)) return !_restricted;
            var full = Path.GetFullPath(path);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            foreach (var entry in _roots)
            {
                if (!full.StartsWith(entry.Root, comparison)) continue;
                profile = entry.Selected ? entry.Profile : null;
                return entry.Selected;
            }

            // An empty or stale selection must never silently widen to the whole library.
            return !_restricted;
        }

        public static (string Model, bool Automatic, string Quality) SettingsFor(
            PluginConfiguration config, LibraryScanProfile? profile)
        {
            var model = profile?.Model?.Trim();
            var inherit = string.IsNullOrEmpty(model);
            if (inherit) model = config.Model ?? "realesrgan-x4";
            var automatic = inherit
                ? config.EnableAutoModelSelection && (string.IsNullOrEmpty(model) || model == "auto")
                : model == "auto";
            var quality = profile?.QualityLevel is "high" or "medium" or "low"
                ? profile.QualityLevel : config.QualityLevel ?? "medium";
            return (model!, automatic, quality);
        }
    }
}
