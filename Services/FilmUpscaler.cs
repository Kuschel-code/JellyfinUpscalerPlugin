using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using JellyfinUpscalerPlugin.Models;
using Microsoft.Extensions.Logging;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>The AI service did not enlarge a frame. The original must never take its place.</summary>
    public sealed class AiUpscalingUnavailableException(string message) : InvalidOperationException(message)
    {
    }

    /// <summary>
    /// Upscales a film in one pass: ffmpeg takes the frames out, the AI service enlarges them and a
    /// second ffmpeg writes them into the new file.
    /// </summary>
    internal sealed class FilmUpscaler
    {
        private readonly ILogger _logger;
        private readonly IUpscalerCore _core;
        private readonly IHttpClientFactory _clients;

        public FilmUpscaler(ILogger logger, IUpscalerCore core, IHttpClientFactory clients)
        {
            _logger = logger;
            _core = core;
            _clients = clients;
        }

        public async Task RunAsync(string ffmpeg, ProcessingJob job, string output, Func<bool> isPaused,
            PluginConfiguration config, CancellationToken cancellationToken)
        {
            var (info, options) = (job.InputInfo, job.OptimizedOptions);
            var hdr = HdrFrameContract.IsHdr(info);
            HdrFrameContract.Validate(info, config.OutputCodec);

            // Service images from before 1.8.3.43 share one OpenCV network between all requests.
            var parallel = ModelAvailability.UsesOpenCv(options.Model) ? 1
                : Math.Max(1, (await _core.DetectHardwareAsync()).MaxConcurrentStreams);
            var expected = (int)Math.Round(info.Duration.TotalSeconds * FFmpegArguments.FrameRate(info));
            _logger.LogInformation("Upscaling {File}: about {Frames} frames, {Parallel} at a time, model {Model}",
                Path.GetFileName(job.InputPath), expected, parallel, options.Model);

            var clock = Stopwatch.StartNew();
            var logged = TimeSpan.Zero;
            void Report(int done, int scale)
            {
                options.ScaleFactor = scale;
                var fps = done / clock.Elapsed.TotalSeconds;
                JobProgress.Report(job.Id, done, expected, fps);
                if (clock.Elapsed - logged < TimeSpan.FromMinutes(1)) return;
                logged = clock.Elapsed;
                _logger.LogInformation("Upscaled {Done} of {Expected} frames ({Fps:F1} fps)", done, expected, fps);
            }

            using var decoder = new FFmpegProcess(ffmpeg, FFmpegArguments.Decoder(job.InputPath, info, config));
            using var encoder = new FFmpegProcess(ffmpeg,
                FFmpegArguments.Encoder(job.InputPath, output, info, config.OutputCodec, options.QualityLevel), takesInput: true);
            var frames = 0;
            IOException? broken = null;
            try
            {
                frames = await FrameStream.RunAsync(decoder.Output, encoder.Input, parallel,
                    (frame, token) => hdr ? UpscaleHdrAsync(frame, options.ScaleFactor, token) : UpscaleAsync(frame, options, token),
                    async token => { while (isPaused()) await Task.Delay(500, token); },
                    Report, cancellationToken);
            }
            catch (IOException ex) when (!cancellationToken.IsCancellationRequested)
            {
                // One of the two ended early, and its own message says more than "broken pipe".
                broken = ex;
            }
            await encoder.FinishAsync(cancellationToken);
            await decoder.FinishAsync(cancellationToken);
            if (broken != null) throw broken;
            if (frames == 0) throw new InvalidDataException("ffmpeg found no frames in this film.");
        }

        private async Task<byte[]> UpscaleAsync(byte[] frame, VideoProcessingOptions options, CancellationToken cancellationToken)
        {
            var result = await _core.UpscaleImageAsync(frame, options.Model, options.ScaleFactor, cancellationToken, unpacked: true);
            // Never put the original frame in its place: the film would look finished and not be upscaled.
            return result.UsedAi ? result.Data
                : throw new AiUpscalingUnavailableException($"The AI service did not upscale a frame: {result.Error}");
        }

        internal async Task<byte[]> UpscaleHdrAsync(byte[] frame, int scale, CancellationToken cancellationToken)
        {
            HttpContent CreateContent()
            {
                var image = new ByteArrayContent(frame);
                image.Headers.ContentType = new MediaTypeHeaderValue("image/png");
                return new MultipartFormDataContent
                {
                    { image, "file", "frame.png" },
                    { new StringContent(scale.ToString(CultureInfo.InvariantCulture)), "scale" },
                    { new StringContent("smpte2084"), "transfer" },
                    { new StringContent("bt2020"), "primaries" }
                };
            }

            HdrFrameContract.ValidateRgb16Png(frame);
            var url = (Plugin.Instance?.Configuration.AiServiceUrl ?? "http://localhost:5000").TrimEnd('/');
            using var response = await HttpUpscalerService.PostWhenFreeAsync(
                _clients.CreateClient("UpscalerHDR"), $"{url}/upscale-hdr", CreateContent, _logger, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new AiUpscalingUnavailableException(
                    $"The AI service refused an HDR frame (HTTP {(int)response.StatusCode}): {await response.Content.ReadAsStringAsync(cancellationToken)}");
            var output = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            HdrFrameContract.ValidateOutput(frame, output);
            return output;
        }
    }
}
