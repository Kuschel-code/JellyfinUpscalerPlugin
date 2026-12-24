using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>
    /// The encoders a finished film can be written with. RegistryDriftLockTests keeps the list equal
    /// to the #OutputCodec dropdown of the settings page.
    /// </summary>
    internal static class CodecRegistry
    {
        /// <summary>
        /// Options, the switch for the quality and its value for "medium". Without a quality the
        /// hardware encoders use a fixed 1-2 Mbit/s, far too little for upscaled films.
        /// </summary>
        private static readonly Dictionary<string, (string Options, string Switch, int Medium)> Encoders = new(StringComparer.OrdinalIgnoreCase)
        {
            ["libx264"] = ("-preset medium", "-crf", 23),
            ["libx265"] = ("-preset medium", "-crf", 26),
            ["libsvtav1"] = ("-preset 6", "-crf", 30),
            ["libvpx-vp9"] = ("-row-mt 1 -b:v 0", "-crf", 31),
            ["h264_nvenc"] = ("-preset p4 -tune hq -b:v 0", "-cq", 23),
            ["hevc_nvenc"] = ("-preset p4 -tune hq -b:v 0", "-cq", 25),
            ["av1_nvenc"] = ("-preset p4 -tune hq -b:v 0", "-cq", 30),
            ["h264_qsv"] = ("-preset slow", "-global_quality", 23),
            ["hevc_qsv"] = ("-preset slow", "-global_quality", 25),
            ["av1_qsv"] = ("-preset slow", "-global_quality", 30),
            // No "copy": every film is made of new frames, so there is no video stream to copy.
        };

        internal static readonly HashSet<string> OutputCodecs = new(Encoders.Keys, StringComparer.OrdinalIgnoreCase);

        /// <summary>The ffmpeg options for a saved codec and quality setting.</summary>
        internal static IEnumerable<string> Options(string? codec, string? quality)
        {
            // Older versions offered an AV1 encoder that Jellyfin's ffmpeg does not contain.
            if (codec == "libaom-av1") codec = "libsvtav1";
            var name = codec != null && Encoders.ContainsKey(codec) ? codec.ToLowerInvariant() : "libx264";
            var (options, quantizer, medium) = Encoders[name];
            // These scales count what is thrown away: a lower value is a better picture and a larger file.
            var value = quality?.ToLowerInvariant() switch { "high" => medium - 5, "low" => medium + 5, _ => medium };
            return new[] { "-c:v", name }.Concat(options.Split(' '))
                .Concat(new[] { quantizer, value.ToString(CultureInfo.InvariantCulture) });
        }
    }
}
