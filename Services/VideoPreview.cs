using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>
    /// Ten silent seconds of a film, the original on the left and the AI's version on the right. Shows
    /// the middle of the picture in its real size, so noise and artefacts are those of the film. The
    /// time it took says how long the AI would need for all of it.
    /// </summary>
    internal static class VideoPreview
    {
        internal const int Frames = 50;
        private const string Section = "fps=5,crop=w='trunc(min(iw,320)/2)*2':h='trunc(min(ih,180)/2)*2',setsar=1";

        public static async Task<(byte[] Clip, TimeSpan WholeFilm)> RenderAsync(string path, string ffmpeg, string ffprobe,
            HttpUpscalerService service, string model, int scale, CancellationToken cancellationToken)
        {
            var info = await VideoAnalyzer.AnalyzeAsync(ffprobe, path, cancellationToken);
            if (info.IsHDR) throw new NotSupportedException("The comparison only works with SDR films.");

            // Not the opening credits.
            var start = (info.Duration.TotalSeconds / 5).ToString("F1", CultureInfo.InvariantCulture);
            var error = await service.EnsureModelAsync(model, cancellationToken);
            if (error != null) throw new AiUpscalingUnavailableException($"{model} could not be loaded: {error}");

            var clock = new Stopwatch();
            long pixels = 0;
            async Task<byte[]> UpscaleAsync(byte[] frame, CancellationToken token)
            {
                // A comparison labelled with a model must not show what another one made.
                var status = await service.GetServiceStatusAsync(token);
                if (status?.CurrentModel != model) throw new AiUpscalingUnavailableException("The AI service switched to another model.");
                clock.Start();
                var answer = await service.UpscaleImageAsync(frame, scale, token, requireSuccess: true, unpacked: true);
                clock.Stop();
                var (width, height) = FrameStream.SizeOf(frame);
                pixels += width * height;
                return answer ?? throw new AiUpscalingUnavailableException("The AI service returned no picture.");
            }

            var output = Path.Combine(Path.GetTempPath(), $"upscaler-preview-{Guid.NewGuid():N}.mp4");
            try
            {
                using var decoder = new FFmpegProcess(ffmpeg, new[] { "-nostdin", "-v", "error", "-ss", start, "-i", path, "-map", "0:V:0",
                    "-vf", Section, "-frames:v", $"{Frames}", "-c:v", "bmp", "-pix_fmt", "bgr24", "-f", "image2pipe", "-" });
                using var encoder = new FFmpegProcess(ffmpeg, new[] { "-v", "error", "-framerate", "5", "-i", "-", "-ss", start, "-i", path,
                    "-filter_complex", $"[1:V:0]{Section},scale=iw*{scale}:ih*{scale}:flags=neighbor[left];[0:v]setsar=1[right];" +
                        "[left][right]hstack=inputs=2:shortest=1,format=yuv420p",
                    "-frames:v", $"{Frames}", "-c:v", "libx264", "-preset", "veryfast", "-crf", "18", "-movflags", "+faststart", "-y", output }, takesInput: true);
                var frames = await FrameStream.RunAsync(decoder.Output, encoder.Input, 1, UpscaleAsync, _ => Task.CompletedTask,
                    (_, grown) =>
                    {
                        if (grown != scale) throw new InvalidDataException($"{model} enlarges {grown} times, not {scale} times.");
                    }, cancellationToken);
                if (frames == 0) throw new InvalidDataException("ffmpeg found no picture at this place of the film.");
                await encoder.FinishAsync(cancellationToken);
                var film = info.Duration.TotalSeconds * FFmpegArguments.FrameRate(info) * info.Width * info.Height;
                return (await File.ReadAllBytesAsync(output, cancellationToken), clock.Elapsed * (film / pixels));
            }
            finally
            {
                File.Delete(output);
            }
        }
    }
}
