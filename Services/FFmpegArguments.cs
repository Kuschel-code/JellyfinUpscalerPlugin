using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using JellyfinUpscalerPlugin.Models;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>
    /// What ffmpeg is told for a film: one run takes the frames out, the other writes the enlarged
    /// ones into a new file together with the sound, subtitles and chapters of the original.
    /// </summary>
    internal static class FFmpegArguments
    {
        private static readonly HashSet<string> KnownMatrices = new(StringComparer.OrdinalIgnoreCase)
        {
            "bt709", "smpte170m", "bt470bg", "fcc", "smpte240m", "bt2020nc", "bt2020c"
        };

        private static readonly HashSet<string> PictureSubtitles = new(StringComparer.OrdinalIgnoreCase)
        {
            "hdmv_pgs_subtitle", "dvd_subtitle", "dvb_subtitle", "dvb_teletext", "xsub", "arib_caption"
        };

        private static readonly HashSet<string> NotInMatroska = new(StringComparer.OrdinalIgnoreCase) { "dvb_teletext", "xsub", "eia_608" };

        private static readonly HashSet<string> MatroskaAudio = new(StringComparer.OrdinalIgnoreCase)
        {
            "aac", "aac_latm", "ac3", "eac3", "dts", "truehd", "mlp", "mp1", "mp2", "mp3", "opus", "vorbis", "flac", "alac", "tta", "wavpack",
            "pcm_s16le", "pcm_s24le", "pcm_s32le", "pcm_f32le", "pcm_s16be", "pcm_u8", "wmav1", "wmav2", "wmapro"
        };

        // Invariant: a comma separates filters, so "fps=23,976" on a German server broke every film.
        private static string Rate(VideoInfo info) => FrameRate(info).ToString(CultureInfo.InvariantCulture);

        public static double FrameRate(VideoInfo info) => info.FrameRate > 0 ? info.FrameRate : 30;

        /// <summary>Everything that happens to a frame before the AI sees it.</summary>
        public static string DecodeFilter(VideoInfo info, PluginConfiguration config)
        {
            var hdr = HdrFrameContract.IsHdr(info);
            var denoise = new VideoFilterService().BuildDenoisePrefilter(config);
            var look = new VideoFilterService().BuildFilterChain(config);
            if (hdr && (denoise ?? look) != null)
                throw new NotSupportedException("HDR denoise and creative filters have not been validated for RGB16. Disable them before processing PQ.");

            return string.Join(",", new[]
            {
                // ffmpeg converts untagged video as BT.601, whatever its size; HD is BT.709.
                !hdr && !KnownMatrices.Contains(info.ColorSpace) && (info.Width >= 1280 || info.Height >= 720) ? "setparams=colorspace=bt709" : null,
                info.IsInterlaced ? "bwdif=mode=send_frame:parity=auto:deint=all" : null,
                denoise, // first, or the AI enlarges the noise as well
                "fps=" + Rate(info), // a variable frame rate would run out of sync with the sound
                look,
                // The matrix must drive the conversion, not only the tags of the output.
                hdr ? "scale=in_color_matrix=bt2020:out_range=pc,format=rgb48be" : null
            }.Where(filter => filter != null));
        }

        /// <summary>
        /// Single pictures on standard output. BMP, because packing each frame as PNG takes ten times
        /// as long as decoding it; only HDR needs PNG for its 16 bits per colour.
        /// </summary>
        public static IReadOnlyList<string> Decoder(string input, VideoInfo info, PluginConfiguration config)
        {
            var (codec, pixels) = HdrFrameContract.IsHdr(info) ? ("png", "rgb48be") : ("bmp", "bgr24");
            // A capital V leaves out cover pictures.
            return new[] { "-nostdin", "-v", "error", "-i", input, "-map", "0:V:0", "-vf", DecodeFilter(info, config),
                "-c:v", codec, "-pix_fmt", pixels, "-f", "image2pipe", "-" };
        }

        /// <summary>The enlarged pictures arrive on standard input, everything else comes from the original.</summary>
        public static IReadOnlyList<string> Encoder(string original, string output, VideoInfo info, string? codec, string? quality)
        {
            var args = new List<string> { "-v", "error", "-framerate", Rate(info), "-i", "-", "-i", original };
            args.AddRange(StreamMapping(output, info));
            args.AddRange(CodecRegistry.Options(codec, quality));
            args.AddRange(HdrFrameContract.IsHdr(info) ? HdrColour(info) : SdrColour(info));
            args.AddRange(new[] { "-r", Rate(info), "-y", output });
            return args;
        }

        /// <summary>
        /// 4:2:0 needs even dimensions, which a 1x or 3x model on an odd source does not give. The
        /// frames from the AI carry no pixel shape, so an anamorphic source (most DVDs) has to be told
        /// its aspect ratio again.
        /// </summary>
        internal static string EncodeFilter(VideoInfo info)
        {
            const string even = "crop=trunc(iw/2)*2:trunc(ih/2)*2";
            return info.SampleAspectRatio is { } sar ? $"{even},setsar={sar}" : even;
        }

        /// <summary>
        /// RGB frames become BT.709 video and say so. Left to itself ffmpeg converts with BT.601 and
        /// writes no tag; players take HD for BT.709, so every upscaled film had shifted colours
        /// (pure red came out orange).
        /// </summary>
        private static IEnumerable<string> SdrColour(VideoInfo info)
        {
            var args = new List<string>
            {
                "-vf", EncodeFilter(info) + ",scale=out_color_matrix=bt709:out_range=tv,format=yuv420p",
                "-pix_fmt", "yuv420p", "-colorspace", "bt709", "-color_range", "tv"
            };
            static bool Known(string value) => value is not ("" or "unknown" or "unspecified" or "reserved");
            if (Known(info.ColorPrimaries)) args.AddRange(new[] { "-color_primaries", info.ColorPrimaries });
            if (Known(info.ColorTransfer)) args.AddRange(new[] { "-color_trc", info.ColorTransfer });
            return args;
        }

        private static IEnumerable<string> HdrColour(VideoInfo info) => new[]
        {
            "-vf", EncodeFilter(info) + ",scale=out_color_matrix=bt2020:in_range=pc:out_range=tv",
            "-pix_fmt", "yuv420p10le", "-colorspace", "bt2020nc", "-color_primaries", "bt2020", "-color_trc", "smpte2084",
            "-color_range", "tv", "-x265-params", HdrFrameContract.X265Parameters(info)
        };

        /// <summary>
        /// Copies the tracks of the original, with their language tags, chapters and Matroska fonts. A
        /// single track the new file cannot hold would fail the whole film, so every one is looked at.
        /// </summary>
        internal static IReadOnlyList<string> StreamMapping(string output, VideoInfo info)
        {
            var args = new List<string> { "-map", "0:v:0", "-map", "1:a?", "-c:a", "copy", "-map_metadata", "1", "-map_chapters", "1" };
            var matroska = Path.GetExtension(output).Equals(".mkv", StringComparison.OrdinalIgnoreCase);
            if (matroska)
            {
                args.AddRange(new[] { "-map", "1:t?", "-c:t", "copy" });
                // Blu-ray and DVD sound without compression, and a few very old formats.
                for (var i = 0; i < info.AudioCodecs.Length; i++)
                    if (!MatroskaAudio.Contains(info.AudioCodecs[i])) args.AddRange(new[] { $"-c:a:{i}", "flac" });
            }
            args.AddRange(new[] { "-c:s", matroska ? "copy" : "mov_text" });
            for (int i = 0, kept = 0; i < info.SubtitleCodecs.Length; i++)
            {
                var codec = info.SubtitleCodecs[i];
                // MP4 holds text only, and ffmpeg cannot turn the pictures of PGS or DVD subtitles into it.
                if ((matroska ? NotInMatroska : PictureSubtitles).Contains(codec)) continue;
                args.AddRange(new[] { "-map", $"1:s:{i}" });
                if (matroska && codec == "mov_text") args.AddRange(new[] { $"-c:s:{kept}", "srt" });
                kept++;
            }
            return args;
        }
    }
}
