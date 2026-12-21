using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using FFMpegCore;
using CliWrap;
using JellyfinUpscalerPlugin.Models;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>
    /// Analyzes video files using FFprobe to extract metadata, HDR properties, and interlace detection.
    /// </summary>
    public class VideoAnalyzer
    {
        private readonly ILogger _logger;
        private string _ffprobePath;

        internal static double AverageFrameRate(string? ratio, double fallback)
        {
            var parts = ratio?.Split('/');
            if (parts?.Length != 2 || !long.TryParse(parts[0], out var n) ||
                !long.TryParse(parts[1], out var d) || n <= 0 || d <= 0) return fallback;
            return (double)n / d;
        }

        /// <summary>
        /// Width, height and pixel shape as ffmpeg's decoder delivers them. ffmpeg applies the
        /// display rotation (phone videos), so a 90 degree turn swaps the coded dimensions.
        /// </summary>
        internal static void ReadGeometry(JsonElement stream, VideoInfo info)
        {
            long sarN = 1, sarD = 1;
            if (stream.TryGetProperty("sample_aspect_ratio", out var sar))
            {
                var parts = sar.GetString()?.Split(':');
                if (parts?.Length == 2 && long.TryParse(parts[0], out var n) &&
                    long.TryParse(parts[1], out var d) && n > 0 && d > 0) (sarN, sarD) = (n, d);
            }

            double rotation = 0;
            if (stream.TryGetProperty("side_data_list", out var sideData) && sideData.ValueKind == JsonValueKind.Array)
            {
                foreach (var side in sideData.EnumerateArray())
                    if (side.TryGetProperty("rotation", out var value) && value.TryGetDouble(out var degrees))
                        rotation = degrees;
            }

            if ((int)Math.Round(Math.Abs(rotation) / 90) % 2 == 1)
            {
                (info.Width, info.Height) = (info.Height, info.Width);
                (sarN, sarD) = (sarD, sarN);
            }

            info.SampleAspectRatio = sarN == sarD ? null : FormattableString.Invariant($"{sarN}/{sarD}");
            info.AspectRatio = info.Height > 0 ? (double)info.Width * sarN / ((double)info.Height * sarD) : 0;
        }

        public VideoAnalyzer(ILogger logger, string ffprobePath)
        {
            _logger = logger;
            _ffprobePath = ffprobePath;
        }

        /// <summary>
        /// Update the ffprobe path after construction — required when Jellyfin's MediaEncoder
        /// resolves its ProbePath late (after plugin singletons are already built).
        /// </summary>
        public void UpdateFFprobePath(string newPath)
        {
            if (!string.IsNullOrEmpty(newPath))
            {
                _ffprobePath = newPath;
            }
        }

        /// <summary>
        /// Analyze video properties using FFprobe
        /// </summary>
        public async Task<VideoInfo> AnalyzeVideoAsync(string inputPath, CancellationToken cancellationToken = default)
        {
            try
            {
                // FFMpegCore leaves its "kill ffprobe" callback on the token after ffprobe has ended.
                // On the job's own token it fired when the job was cancelled later and threw; disposing
                // a linked source takes the callback with it.
                using var probeToken = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var mediaInfo = await FFProbe.AnalyseAsync(inputPath, cancellationToken: probeToken.Token);
                var videoStream = mediaInfo.VideoStreams.FirstOrDefault();

                if (videoStream == null)
                {
                    throw new InvalidOperationException("No video stream found");
                }

                var info = new VideoInfo
                {
                    Width = videoStream.Width,
                    Height = videoStream.Height,
                    FrameRate = videoStream.FrameRate,
                    Duration = mediaInfo.Duration,
                    Codec = videoStream.CodecName,
                    BitRate = videoStream.BitRate,
                    PixelFormat = videoStream.PixelFormat,
                    ColorSpace = videoStream.PixelFormat ?? "unknown",
                    ColorRange = "unknown",
                    FileSize = new FileInfo(inputPath).Length,
                    HasAudio = mediaInfo.AudioStreams.Any(),
                    HasSubtitles = mediaInfo.SubtitleStreams.Any(),
                    SubtitleCodecs = mediaInfo.SubtitleStreams.Select(s => s.CodecName ?? "").ToArray()
                };

                // Enhanced analysis
                info.EstimatedQuality = EstimateVideoQuality(info);

                // Detect HDR properties via raw FFprobe for color_transfer/color_primaries/bit_depth
                await DetectHDRPropertiesAsync(inputPath, info, cancellationToken);

                info.IsHDR = IsHDRVideo(videoStream, info);
                info.IsInterlaced = await DetectInterlacedAsync(inputPath, cancellationToken);

                _logger.LogInformation("Video analysis: {Width}x{Height} @ {Fps}fps, {Codec}, {BitRate}kbps, HDR: {IsHDR}, BitDepth: {BitDepth}, Interlaced: {Interlaced}",
                    info.Width, info.Height, info.FrameRate.ToString("F1"), info.Codec, info.BitRate, info.IsHDR, info.BitDepth, info.IsInterlaced);

                return info;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Video analysis failed");
                throw;
            }
        }

        /// <summary>
        /// Estimate video quality based on bit rate per pixel
        /// </summary>
        public VideoQuality EstimateVideoQuality(VideoInfo info)
        {
            var pixelRate = (double)info.Width * info.Height * info.FrameRate;
            if (pixelRate <= 0) return VideoQuality.VeryLow;
            var bitRatePerPixel = info.BitRate / pixelRate;

            return bitRatePerPixel switch
            {
                > 0.1 => VideoQuality.High,
                > 0.05 => VideoQuality.Medium,
                > 0.02 => VideoQuality.Low,
                _ => VideoQuality.VeryLow
            };
        }

        /// <summary>
        /// Check if video is HDR using pixel format, color transfer, color primaries, and bit depth
        /// </summary>
        public bool IsHDRVideo(FFMpegCore.VideoStream? videoStream, VideoInfo info)
        {
            // One definition of HDR for analysis and processing. The shortcuts that used to
            // sit here (a p010 pixel format, BT.2020 primaries at 10 bit) were bit depth or
            // gamut, not HDR, and pushed SDR files into the HDR-only path.
            return videoStream != null && HdrFrameContract.IsHdr(info);
        }

        /// <summary>
        /// Detect HDR properties (color_transfer, color_primaries, bit_depth) via raw FFprobe JSON output
        /// </summary>
        public async Task DetectHDRPropertiesAsync(string inputPath, VideoInfo info, CancellationToken cancellationToken = default)
        {
            try
            {
                var stdoutBuffer = new StringBuilder();
                var result = await Cli.Wrap(_ffprobePath)
                    .WithArguments(args => args
                        .Add("-v").Add("quiet")
                        .Add("-select_streams").Add("v:0")
                        .Add("-show_streams")
                        .Add("-print_format").Add("json")
                        .Add(inputPath))
                    .WithValidation(CommandResultValidation.None)
                    .WithStandardOutputPipe(PipeTarget.ToStringBuilder(stdoutBuffer))
                    .ExecuteAsync(cancellationToken);

                if (result.ExitCode != 0)
                {
                    _logger.LogDebug("FFprobe HDR detection returned non-zero exit code for {File}", Path.GetFileName(inputPath));
                    throw new InvalidDataException("Could not establish the video color/HDR contract with ffprobe.");
                }

                var json = stdoutBuffer.ToString();
                if (string.IsNullOrWhiteSpace(json)) throw new InvalidDataException("Empty ffprobe color metadata response");

                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("streams", out var streams)) throw new InvalidDataException("Missing ffprobe streams");
                if (streams.GetArrayLength() == 0) throw new InvalidDataException("Missing video stream");

                var stream = streams[0];
                ReadGeometry(stream, info);
                HdrFrameContract.ReadMetadata(stream, info);
                // r_frame_rate can be the timestamp grid (e.g. 10 for 5 fps H.264).
                if (stream.TryGetProperty("avg_frame_rate", out var rate))
                    info.FrameRate = AverageFrameRate(rate.GetString(), info.FrameRate);
                if (stream.TryGetProperty("color_space", out var matrix))
                    info.ColorSpace = matrix.GetString() ?? "unknown";

                if (stream.TryGetProperty("color_transfer", out var ct))
                {
                    info.ColorTransfer = ct.GetString() ?? "";
                }

                if (stream.TryGetProperty("color_primaries", out var cp))
                {
                    info.ColorPrimaries = cp.GetString() ?? "";
                }

                if (stream.TryGetProperty("bits_per_raw_sample", out var bprs))
                {
                    var bprsStr = bprs.GetString() ?? "";
                    if (int.TryParse(bprsStr, out var bitDepth) && bitDepth > 0)
                    {
                        info.BitDepth = bitDepth;
                    }
                }

                // Fallback: infer bit depth from pixel format name
                if (info.BitDepth == 8 && !string.IsNullOrEmpty(info.PixelFormat))
                {
                    var pf = info.PixelFormat.ToLowerInvariant();
                    if (pf.Contains("p010") || pf.Contains("10le") || pf.Contains("10be"))
                        info.BitDepth = 10;
                    else if (pf.Contains("p012") || pf.Contains("12le") || pf.Contains("12be"))
                        info.BitDepth = 12;
                    else if (pf.Contains("p016") || pf.Contains("16le") || pf.Contains("16be") || pf.StartsWith("rgb48"))
                        info.BitDepth = 16;
                }

                // Jellyfin FFprobe can expose PQ/BT.2020 only on decoded frames.
                if (info.BitDepth >= 10 && HdrFrameContract.NeedsColorProbe(info))
                {
                    var sample = new StringBuilder();
                    await Cli.Wrap(_ffprobePath)
                        .WithArguments(args => args.Add("-v").Add("error").Add("-select_streams").Add("v:0")
                            .Add("-read_intervals").Add("%+#32").Add("-show_frames")
                            .Add("-show_entries").Add("frame=color_transfer,color_primaries")
                            .Add("-of").Add("json").Add(inputPath))
                        .WithStandardOutputPipe(PipeTarget.ToStringBuilder(sample)).ExecuteAsync(cancellationToken);
                    using var decoded = JsonDocument.Parse(sample.ToString());
                    HdrFrameContract.FillMissingColor(decoded.RootElement.GetProperty("frames"), info);
                    HdrFrameContract.ReadMetadata(decoded.RootElement, info);
                }

                if (HdrFrameContract.IsHdr(info))
                {
                    // Dynamic metadata may live on frames rather than the stream. Inspect
                    // every frame before allowing an HDR job to enter extraction/inference.
                    var frameMetadata = new StringBuilder();
                    var probe = await Cli.Wrap(_ffprobePath)
                        .WithArguments(args => args.Add("-v").Add("error").Add("-select_streams").Add("v:0")
                            .Add("-show_frames").Add("-show_entries").Add("frame=side_data_list")
                            .Add("-of").Add("json").Add(inputPath))
                        .WithStandardOutputPipe(PipeTarget.ToStringBuilder(frameMetadata)).ExecuteAsync(cancellationToken);
                    using var framesDoc = JsonDocument.Parse(frameMetadata.ToString());
                    HdrFrameContract.ReadMetadata(framesDoc.RootElement, info);
                    info.IsHDR = true;
                    HdrFrameContract.ValidateInput(info);
                }

                _logger.LogDebug("HDR properties: ColorTransfer={Transfer}, ColorPrimaries={Primaries}, BitDepth={BitDepth}",
                    info.ColorTransfer, info.ColorPrimaries, info.BitDepth);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Could not establish HDR properties for {File}", Path.GetFileName(inputPath));
                throw;
            }
        }

        /// <summary>
        /// Detect whether the video is interlaced using FFprobe field_order and stream info
        /// </summary>
        public async Task<bool> DetectInterlacedAsync(string inputPath, CancellationToken cancellationToken = default)
        {
            try
            {
                var stdOutBuffer = new StringBuilder();
                var result = await Cli.Wrap(_ffprobePath)
                    .WithArguments(args => args
                        .Add("-v").Add("quiet")
                        .Add("-select_streams").Add("v:0")
                        .Add("-show_entries").Add("stream=field_order")
                        .Add("-of").Add("json")
                        .Add(inputPath))
                    .WithStandardOutputPipe(PipeTarget.ToStringBuilder(stdOutBuffer))
                    .WithValidation(CommandResultValidation.None)
                    .ExecuteAsync(cancellationToken);

                if (result.ExitCode == 0)
                {
                    var output = stdOutBuffer.ToString();

                    if (output.Contains("\"tt\"") || output.Contains("\"bb\"") ||
                        output.Contains("\"tb\"") || output.Contains("\"bt\""))
                    {
                        _logger.LogInformation("Interlaced content detected via field_order for {File}", Path.GetFileName(inputPath));
                        return true;
                    }

                    if (output.Contains("\"progressive\""))
                    {
                        return false;
                    }
                }

                // Fallback: check full stream info for interlaced indicators
                var stdOutBuffer2 = new StringBuilder();
                var result2 = await Cli.Wrap(_ffprobePath)
                    .WithArguments(args => args
                        .Add("-v").Add("quiet")
                        .Add("-select_streams").Add("v:0")
                        .Add("-show_streams")
                        .Add("-of").Add("json")
                        .Add(inputPath))
                    .WithStandardOutputPipe(PipeTarget.ToStringBuilder(stdOutBuffer2))
                    .WithValidation(CommandResultValidation.None)
                    .ExecuteAsync(cancellationToken);

                if (result2.ExitCode == 0)
                {
                    var streamJson = stdOutBuffer2.ToString();
                    using var doc = JsonDocument.Parse(streamJson);
                    if (doc.RootElement.TryGetProperty("streams", out var streams) && streams.GetArrayLength() > 0)
                    {
                        var stream = streams[0];
                        if (stream.TryGetProperty("field_order", out var fieldOrder))
                        {
                            var fo = fieldOrder.GetString()?.ToLowerInvariant() ?? "";
                            if (fo is "tt" or "bb" or "tb" or "bt")
                            {
                                _logger.LogInformation("Interlaced content detected via stream field_order for {File}", Path.GetFileName(inputPath));
                                return true;
                            }
                        }
                    }
                }

                return false;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Interlace detection failed for {File}, assuming progressive", Path.GetFileName(inputPath));
                return false;
            }
        }
    }
}
