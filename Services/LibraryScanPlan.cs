using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>Which films a scan may touch and with which settings, decided by the library they belong to.</summary>
    internal sealed class LibraryScanPlan
    {
        private readonly bool _restricted;
        private readonly List<(string Root, bool Selected, LibraryScanProfile? Profile)> _roots = new();

        public LibraryScanPlan(PluginConfiguration config, IEnumerable<(string Id, string[] Folders)> libraries)
        {
            _restricted = !string.IsNullOrWhiteSpace(config.EnabledLibraryIds);
            if (!_restricted && config.LibraryScanProfiles.Length == 0) return;

            static Guid Id(string? text) => Guid.TryParse(text, out var id) ? id : Guid.Empty;
            var selected = config.EnabledLibraryIds.Split(',').Select(Id).ToHashSet();
            foreach (var (id, folders) in libraries)
            {
                var library = Id(id);
                if (library == Guid.Empty) continue;
                var profile = config.LibraryScanProfiles.LastOrDefault(p => Id(p?.LibraryId) == library);
                foreach (var folder in folders.Where(Path.IsPathFullyQualified))
                {
                    var root = Path.GetFullPath(folder);
                    if (!Path.EndsInDirectorySeparator(root)) root += Path.DirectorySeparatorChar;
                    _roots.Add((root, !_restricted || selected.Contains(library), profile));
                }
            }
            // The innermost folder decides; of two libraries with the same folder the selected one.
            _roots = _roots.OrderByDescending(r => r.Root.Length).ThenByDescending(r => r.Selected).ToList();
        }

        /// <summary>False for a film outside the selected libraries.</summary>
        public bool TryResolve(string path, out LibraryScanProfile? profile)
        {
            var full = Path.IsPathFullyQualified(path) ? Path.GetFullPath(path) : path;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var match = _roots.Find(r => full.StartsWith(r.Root, comparison));
            profile = match.Selected ? match.Profile : null;
            // A selection whose libraries are all gone must not turn into "every library".
            return match.Root != null ? match.Selected : !_restricted;
        }

        /// <summary>From this size on a film is left alone. 0 stands for full HD.</summary>
        public static (int Width, int Height) FullSize(PluginConfiguration? config) =>
            (config?.MinResolutionWidth is > 0 and var width ? width : 1920, config?.MinResolutionHeight is > 0 and var height ? height : 1080);

        /// <summary>Smaller in both directions: most films in full HD are only 800 lines high.</summary>
        public static bool IsSmall(int width, int height, (int Width, int Height) full) => width < full.Width && height < full.Height;

        /// <summary>Model ("auto" picks one per film) and quality for a film of that library.</summary>
        public static (string Model, string Quality) SettingsFor(PluginConfiguration config, LibraryScanProfile? profile)
        {
            var model = profile?.Model?.Trim() is { Length: > 0 } own ? own
                : config.EnableAutoModelSelection || string.IsNullOrWhiteSpace(config.Model) ? "auto" : config.Model;
            var quality = QualityLevelRegistry.Levels.Contains(profile?.QualityLevel ?? "") ? profile!.QualityLevel : config.QualityLevel;
            return (model, quality);
        }

        private static readonly string[] CopyPrefixes = { "Copy of ", "Kopie von ", "Bản sao của " };
        private static readonly System.Text.RegularExpressions.Regex CopySuffix =
            new(@"( - (Copy|Kopie)( \(\d{1,2}\))?| \(\d{1,2}\))$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// True for the names file managers give a copy. A trailing number or "- Copy" can be part of
        /// a title, so that form only counts while the file it was copied from is beside it.
        /// </summary>
        public static bool IsFileCopy(string path)
        {
            // Files from macOS arrive with decomposed accents.
            var name = Path.GetFileNameWithoutExtension(path).Normalize();
            if (Array.Exists(CopyPrefixes, p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))) return true;
            var match = CopySuffix.Match(name);
            return match.Success &&
                File.Exists(Path.Combine(Path.GetDirectoryName(path) ?? "", name[..match.Index] + Path.GetExtension(path)));
        }
    }
}
