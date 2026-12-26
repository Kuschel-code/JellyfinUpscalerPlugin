using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using JellyfinUpscalerPlugin.Models;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>What ffprobe says about a film.</summary>
    internal static class VideoAnalyzer
    {
        public static async Task<VideoInfo> AnalyzeAsync(string ffprobe, string path, CancellationToken cancellationToken)
        {
            async Task<JsonDocument> ProbeAsync(params string[] what) => JsonDocument.Parse(await FFmpegProcess.ReadAsync(
                ffprobe, new[] { "-v", "error", "-of", "json" }.Concat(what).Append(path), cancellationToken));

            using var film = await ProbeAsync("-show_streams", "-show_format");
            var info = Read(film.RootElement);
            if (HdrFrameContract.IsHdr(info) || HdrFrameContract.IsUntagged(info.ColorTransfer) || HdrFrameContract.IsUntagged(info.ColorPrimaries))
            {
                // Colour tags, HDR10+ and Dolby Vision can sit on the frames instead of the stream. They
                // are on every one, so the first seconds are enough.
                // "frame=side_data_list" returns empty entries; the side data is a section of its own.
                using var frames = await ProbeAsync("-select_streams", "V:0", "-read_intervals", "%+10",
                    "-show_entries", "frame=color_transfer,color_primaries:frame_side_data");
                ReadFrames(frames.RootElement, info);
            }
            info.IsHDR = HdrFrameContract.IsHdr(info);
            return info;
        }

        internal static VideoInfo Read(JsonElement film)
        {
            var streams = film.GetProperty("streams").EnumerateArray().ToList();
            string Text(JsonElement of, string name) => of.TryGetProperty(name, out var value) ? value.ToString() : "";
            // A cover picture is a video stream too.
            var video = streams.FirstOrDefault(s => Text(s, "codec_type") == "video" &&
                !(s.TryGetProperty("disposition", out var role) && Text(role, "attached_pic") == "1"));
            if (video.ValueKind == JsonValueKind.Undefined) throw new InvalidDataException("There is no video in this file.");

            double.TryParse(Text(film.TryGetProperty("format", out var format) ? format : video, "duration"),
                NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds);
            int.TryParse(Text(video, "bits_per_raw_sample"), out var bits);
            // yuv420p10le, p010le, gray16be; rgb48le has 48 bits for three colours.
            var named = Regex.Match(Text(video, "pix_fmt"), @"(\d+)(?:le|be)$") is { Success: true } match ? int.Parse(match.Groups[1].Value) : 8;

            string[] Codecs(string type) => streams.Where(s => Text(s, "codec_type") == type).Select(s => Text(s, "codec_name")).ToArray();

            var info = new VideoInfo
            {
                Width = video.GetProperty("width").GetInt32(),
                Height = video.GetProperty("height").GetInt32(),
                // r_frame_rate can be the timestamp grid (e.g. 10 for 5 fps H.264).
                FrameRate = Ratio(Text(video, "avg_frame_rate")) ?? Ratio(Text(video, "r_frame_rate")) ?? 0,
                Duration = TimeSpan.FromSeconds(seconds),
                BitDepth = Math.Max(bits, Math.Min(named, 16)),
                ColorSpace = Text(video, "color_space"),
                ColorTransfer = Text(video, "color_transfer"),
                ColorPrimaries = Text(video, "color_primaries"),
                IsInterlaced = Text(video, "field_order") is "tt" or "bb" or "tb" or "bt",
                AudioCodecs = Codecs("audio"),
                SubtitleCodecs = Codecs("subtitle")
            };
            ReadGeometry(video, info);
            HdrFrameContract.ReadMetadata(video, info);
            return info;
        }

        internal static void ReadFrames(JsonElement probe, VideoInfo info)
        {
            foreach (var frame in probe.GetProperty("frames").EnumerateArray())
            {
                HdrFrameContract.ReadMetadata(frame, info);
                if (HdrFrameContract.IsUntagged(info.ColorTransfer) && frame.TryGetProperty("color_transfer", out var transfer))
                    info.ColorTransfer = transfer.GetString() ?? "";
                if (HdrFrameContract.IsUntagged(info.ColorPrimaries) && frame.TryGetProperty("color_primaries", out var primaries))
                    info.ColorPrimaries = primaries.GetString() ?? "";
            }
        }

        internal static double? Ratio(string text) =>
            text.Split('/') is [var above, var below] && long.TryParse(above, out var n) && long.TryParse(below, out var d) && n > 0 && d > 0
                ? (double)n / d : null;

        /// <summary>
        /// Width, height and pixel shape as ffmpeg's decoder delivers them. ffmpeg applies the
        /// display rotation (phone videos), so a 90 degree turn swaps the coded dimensions.
        /// </summary>
        private static void ReadGeometry(JsonElement stream, VideoInfo info)
        {
            var shape = stream.TryGetProperty("sample_aspect_ratio", out var sar) ? sar.GetString()?.Split(':') : null;
            var (wide, high) = shape is [var x, var y] && long.TryParse(x, out var n) && long.TryParse(y, out var d) && n > 0 && d > 0 ? (n, d) : (1, 1);

            double rotation = 0;
            if (stream.TryGetProperty("side_data_list", out var sideData))
                foreach (var side in sideData.EnumerateArray())
                    if (side.TryGetProperty("rotation", out var value) && value.TryGetDouble(out var degrees)) rotation = degrees;

            if ((int)Math.Round(Math.Abs(rotation) / 90) % 2 == 1)
                (info.Width, info.Height, wide, high) = (info.Height, info.Width, high, wide);
            info.SampleAspectRatio = wide == high ? null : FormattableString.Invariant($"{wide}/{high}");
        }
    }
}
