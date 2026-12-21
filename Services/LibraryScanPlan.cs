using System;
using System.IO;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>File names the library scan must not take for a source of its own.</summary>
    internal static class LibraryScanPlan
    {
        /// <summary>True for "film_upscaled.mkv" while "film.mkv" exists beside it.</summary>
        public static bool IsUpscaledCopy(string path)
        {
            const string suffix = "_upscaled";
            var name = Path.GetFileNameWithoutExtension(path);
            return name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) &&
                File.Exists(Path.Combine(Path.GetDirectoryName(path) ?? "", name[..^suffix.Length] + Path.GetExtension(path)));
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
