using System;
using System.IO;
using System.Text.RegularExpressions;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>
    /// Renders beside the target and replaces it only once the encode has succeeded. ffmpeg used
    /// to write straight to "&lt;name&gt;_upscaled.ext" with -y, so a failed re-run destroyed the good
    /// file it was meant to replace, and a crash left a truncated one that every later scan took
    /// for finished work.
    /// </summary>
    internal static class PartialOutput
    {
        // Jellyfin's library scan ignores dot files on every platform (IgnorePatterns "**/.*").
        private const string Prefix = ".upscaling-";
        private static readonly Regex Name = new(@"^\.upscaling-[0-9a-f]{32}\.[A-Za-z0-9]+$", RegexOptions.CultureInvariant);
        private static readonly TimeSpan Abandoned = TimeSpan.FromHours(24);

        /// <summary>A unique hidden sibling: same folder, so the final move is a rename.</summary>
        public static string PathFor(string outputPath) =>
            Path.Combine(Path.GetDirectoryName(outputPath) ?? "",
                Prefix + Guid.NewGuid().ToString("N") + Path.GetExtension(outputPath));

        public static void Commit(string partialPath, string outputPath)
        {
            if (!File.Exists(partialPath) || new FileInfo(partialPath).Length == 0)
                throw new InvalidDataException("The encoder reported success but wrote no video.");
            File.Move(partialPath, outputPath, overwrite: true);
        }

        public static void Discard(string partialPath)
        {
            try { File.Delete(partialPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* swept by a later job */ }
        }

        /// <summary>Remove leftovers of a killed server. A running encode keeps its file's time fresh.</summary>
        public static void SweepAbandoned(string? directory)
        {
            if (string.IsNullOrEmpty(directory)) return;
            try
            {
                foreach (var file in Directory.EnumerateFiles(directory, Prefix + "*"))
                {
                    if (Name.IsMatch(Path.GetFileName(file)) &&
                        DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > Abandoned)
                        Discard(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* housekeeping only */ }
        }

        public static bool SamePath(string a, string b) => string.Equals(
            Path.GetFullPath(a), Path.GetFullPath(b),
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }
}
