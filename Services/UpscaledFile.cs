using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>Where an upscaled film is kept: beside its source, as "film_upscaled.mkv".</summary>
    internal static class UpscaledFile
    {
        internal const string Suffix = "_upscaled";

        /// <summary>Jellyfin also writes .nfo files and pictures with the film's name.</summary>
        internal static readonly HashSet<string> VideoEndings = new(StringComparer.OrdinalIgnoreCase)
        {
            ".mkv", ".mp4", ".m4v", ".avi", ".mov", ".wmv", ".webm", ".ts", ".m2ts", ".mts",
            ".mpg", ".mpeg", ".flv", ".ogv", ".3gp", ".vob", ".divx", ".asf"
        };

        /// <summary>
        /// MKV and MP4 films keep their format, all others become MKV: WebM, WMV, AVI or TS refuse the
        /// new picture with some codecs, and with others they write a file that nothing can play.
        /// </summary>
        public static string PathFor(string film) =>
            Named(film, Path.GetExtension(film).ToLowerInvariant() is ".mkv" or ".mp4" ? Path.GetExtension(film) : ".mkv");

        /// <summary>Older versions kept every ending, so their files count as well.</summary>
        public static bool ExistsFor(string film) => File.Exists(PathFor(film)) || File.Exists(Named(film, Path.GetExtension(film)));

        /// <summary>True for "film_upscaled.mkv" while a film of that name is beside it.</summary>
        public static bool IsCopy(string path)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            if (name.Length <= Suffix.Length || !name.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase)) return false;
            var film = Path.Combine(Path.GetDirectoryName(path) ?? "", name[..^Suffix.Length]);
            return VideoEndings.Append(Path.GetExtension(path)).Any(ending => File.Exists(film + ending));
        }

        private static string Named(string film, string ending) =>
            Path.Combine(Path.GetDirectoryName(film) ?? "", Path.GetFileNameWithoutExtension(film) + Suffix + ending);
    }
}
