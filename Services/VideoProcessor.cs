using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using JellyfinUpscalerPlugin.Models;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>Runs the video jobs: waits for a free slot, analyzes the film, picks the model and upscales it.</summary>
    public class VideoProcessor : IDisposable
    {
        private readonly ILogger<VideoProcessor> _logger;
        private readonly IMediaEncoder _mediaEncoder;
        private readonly UpscalerCore _upscalerCore;
        private readonly HttpUpscalerService _httpUpscalerService;
        private readonly ILibraryMonitor _libraryMonitor;

        private readonly FilmUpscaler _filmUpscaler;
        private readonly VideoJobManager _jobManager;

        // Shared state dictionaries
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ProcessingJob> _activeJobs = new();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, CancellationTokenSource> _jobCancellationTokens = new();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _pausedJobs = new();

        // Processing queue for concurrent streams
        private readonly SemaphoreSlim _processingSemaphore;

        internal Func<PluginConfiguration> Settings { get; set; } = () => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        public VideoProcessor(
            ILogger<VideoProcessor> logger,
            IMediaEncoder mediaEncoder,
            UpscalerCore upscalerCore,
            HttpUpscalerService httpUpscalerService,
            ILibraryMonitor libraryMonitor,
            IHttpClientFactory httpClientFactory)
        {
            _logger = logger;
            _mediaEncoder = mediaEncoder;
            _upscalerCore = upscalerCore;
            _httpUpscalerService = httpUpscalerService;
            _libraryMonitor = libraryMonitor;

            // Limit concurrent processing based on hardware
            _processingSemaphore = new SemaphoreSlim(Math.Max(1, Settings().MaxConcurrentStreams));

            _filmUpscaler = new FilmUpscaler(_logger, upscalerCore, httpClientFactory);
            _jobManager = new VideoJobManager(_logger, _activeJobs, _jobCancellationTokens, _pausedJobs);
        }

        /// <summary>
        /// Jellyfin starts plugins before it has looked for ffmpeg, so jobs restored from the last run
        /// have to wait for it.
        /// </summary>
        internal bool ServerKnowsFFmpeg =>
            !string.IsNullOrEmpty(_mediaEncoder.EncoderPath) && !string.IsNullOrEmpty(_mediaEncoder.ProbePath);

        /// <summary>Where a preview takes its frame: behind the opening, but always inside the film.</summary>
        public static TimeSpan PreviewPosition(long? runTimeTicks) => TimeSpan.FromTicks((runTimeTicks ?? 0) / 10);

        /// <summary>One frame of a film as PNG, optionally with ffmpeg filters applied.</summary>
        public Task<byte[]> ExtractSingleFrameAsync(string videoPath, TimeSpan position, string? filter, CancellationToken cancellationToken)
        {
            // -ss before -i jumps to the nearest key frame instead of decoding everything before it.
            var args = new List<string> { "-nostdin", "-v", "error", "-ss", position.TotalSeconds.ToString("F2", CultureInfo.InvariantCulture), "-i", videoPath, "-map", "0:V:0", "-frames:v", "1" };
            if (!string.IsNullOrWhiteSpace(filter)) args.AddRange(new[] { "-vf", filter });
            args.AddRange(new[] { "-f", "image2pipe", "-c:v", "png", "-" });
            return FFmpegProcess.ReadAsync(_mediaEncoder.EncoderPath, args, cancellationToken);
        }

        /// <summary>Upscales one film. Every outcome, also a failure, is in the result.</summary>
        public async Task<VideoProcessingResult> ProcessVideoAsync(
            string inputPath,
            string outputPath,
            VideoProcessingOptions options,
            CancellationToken cancellationToken = default)
        {
            var jobId = Guid.NewGuid().ToString();
            var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _jobCancellationTokens[jobId] = cts;
            _pausedJobs[jobId] = false;

            var job = new ProcessingJob
            {
                Id = jobId,
                InputPath = inputPath,
                OutputPath = outputPath,
                Options = options,
                StartTime = DateTime.UtcNow,
                Status = ProcessingStatus.Starting
            };

            _activeJobs[jobId] = job;

            var partialPath = PartialOutput.PathFor(outputPath);
            var semaphoreAcquired = false;
            VideoProcessingResult result;
            try
            {
                // No time limit: the film ahead of this one can take hours, and giving up after
                // 30 minutes failed every job that was started during the nightly scan.
                job.Phase = "Waiting for the job before it";
                await _processingSemaphore.WaitAsync(cts.Token);
                semaphoreAcquired = true;
                job.Phase = "";
                _logger.LogInformation("Starting video processing: {FileName}", Path.GetFileName(inputPath));

                if (File.Exists(outputPath) && File.GetLastWriteTimeUtc(outputPath) > job.StartTime)
                {
                    // The job before this one was the same film: the nightly scan and the queue can meet.
                    _logger.LogInformation("{FileName} was finished while this job waited", Path.GetFileName(outputPath));
                    job.Status = ProcessingStatus.Completed;
                    return new VideoProcessingResult { Success = true, OutputPath = outputPath };
                }

                if (PartialOutput.SamePath(inputPath, outputPath))
                    throw new InvalidOperationException("The output must not be the source file.");
                PartialOutput.SweepAbandoned(Path.GetDirectoryName(outputPath));

                var info = await VideoAnalyzer.AnalyzeAsync(_mediaEncoder.ProbePath, inputPath, cts.Token);
                job.InputInfo = info;
                HdrFrameContract.ValidateInput(info);
                _logger.LogInformation("{File}: {Width}x{Height}, {Fps:F3} fps, {Length}, HDR: {Hdr}, interlaced: {Interlaced}",
                    Path.GetFileName(inputPath), info.Width, info.Height, info.FrameRate, info.Duration, info.IsHDR, info.IsInterlaced);

                var config = Settings();
                job.OptimizedOptions = new VideoProcessingOptions(options);
                if (ModelAvailability.IsAuto(options.Model))
                {
                    await _upscalerCore.RefreshHardwareAsync(cts.Token);
                    var pick = _upscalerCore.ResolveModelForVideoDetailed(options.Genres, info.Width, info.Height, isBatch: true, forceAuto: true);
                    job.OptimizedOptions.Model = pick.Model;
                    // Nobody watches a nightly run, so the log has to say why episode 7 got another model.
                    _logger.LogInformation("Automatic mode picked {Model}: {Reason} {Substitution}", pick.Model, pick.Reason, pick.SubstitutionReason);
                }

                var chain = ModelAvailability.Chain(job.OptimizedOptions.Model, config.ModelFallbackChain);
                var (model, modelError) = await _httpUpscalerService.EnsureAnyModelAsync(chain, cts.Token);
                // Without a model every /upscale is refused, so the job could never complete (#70/#72).
                if (model == null) throw new InvalidOperationException($"No AI model could be loaded ({modelError})");
                if (!info.IsHDR && await _httpUpscalerService.PrepareFaceModelAsync(cts.Token) is { } faceError)
                    throw new InvalidOperationException($"The model for faces could not be loaded ({faceError})");
                job.OptimizedOptions.Model = model;
                ModelScale.ApplyNativeScale(job.OptimizedOptions);

                job.Status = ProcessingStatus.Processing;
                job.Phase = "Upscaling";
                await _filmUpscaler.RunAsync(_mediaEncoder.EncoderPath, job, partialPath, () => _pausedJobs.GetValueOrDefault(jobId), config, cts.Token);
                PartialOutput.Commit(partialPath, outputPath);
                job.Status = ProcessingStatus.Completed;
                result = new VideoProcessingResult { Success = true, OutputPath = outputPath, ProcessingTime = DateTime.UtcNow - job.StartTime };
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Video processing cancelled: {JobId}", jobId);
                job.Status = ProcessingStatus.Cancelled;
                result = new VideoProcessingResult { Success = false, Error = "Processing cancelled" };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Video processing failed: {JobId}", jobId);
                job.Status = ProcessingStatus.Failed;
                result = new VideoProcessingResult { Success = false, Error = ex.Message };
            }
            finally
            {
                PartialOutput.Discard(partialPath);
                if (semaphoreAcquired)
                {
                    // v1.8.3.25 - seen on a live server during shutdown: Dispose() disposes
                    // the semaphore while a job is still in flight, this Release throws
                    // ObjectDisposedException, and because it is the FIRST statement in the
                    // finally block everything below it is skipped - the job stays in
                    // _activeJobs, its CTS is never disposed and the progress caches are
                    // never cleared. A shutdown then looks like a processing failure.
                    // Dispose() already swallows exactly this exception elsewhere.
                    try
                    {
                        _processingSemaphore.Release();
                    }
                    catch (ObjectDisposedException)
                    {
                        // Shutting down; nothing is waiting on the permit any more.
                    }
                }
                _activeJobs.TryRemove(jobId, out _);
                if (_jobCancellationTokens.TryRemove(jobId, out var removedCts))
                {
                    removedCts.Dispose();
                }
                _pausedJobs.TryRemove(jobId, out _);
                JobProgress.Clear(jobId);
            }

            await FinishAsync(job, result);
            return result;
        }

        /// <summary>Every way a job can end leads here, so none is missing from the list.</summary>
        internal async Task FinishAsync(ProcessingJob job, VideoProcessingResult result)
        {
            job.EndTime = DateTime.UtcNow;
            var name = Path.GetFileName(job.InputPath);
            _jobManager.Finish(name, job.Status, result.Success ? null : result.Error, job.OptimizedOptions.Model, job.ProcessingDuration);
            _logger.LogInformation("Video job {Status} after {Duration}s: {FileName}",
                job.Status, job.ProcessingDuration.TotalSeconds.ToString("F1"), name);
            if (job.Status == ProcessingStatus.Cancelled) return;

            _ = _upscalerCore.SendWebhookAsync(result.Success ? "complete" : "failure", name, result.Success, result.Success ? null : result.Error)
                .ContinueWith(t => _logger.LogWarning(t.Exception, "Webhook notification failed"), TaskContinuationOptions.OnlyOnFaulted);

            // Libraries without real-time monitoring, and many network shares, never notice the
            // new file on their own.
            if (result.Success) _libraryMonitor.ReportFileSystemChanged(job.OutputPath);
        }

        /// <summary>A queued job that failed before it reached <see cref="ProcessVideoAsync"/>.</summary>
        internal void ReportNotStarted(QueuedJob job, string error) =>
            _jobManager.Finish(job.ItemName, ProcessingStatus.Failed, error, null, TimeSpan.Zero);

        /// <summary>The last jobs that ended, newest first.</summary>
        public IReadOnlyList<object> GetFinishedJobs() => _jobManager.GetFinishedJobs();

        /// <summary>
        /// Get all active processing jobs
        /// </summary>
        public List<object> GetActiveJobs() => _jobManager.GetActiveJobs();

        /// <summary>How many jobs ended since the server started, and when the last one did.</summary>
        public object GetCompletionSummary() => _jobManager.GetCompletionSummary();

        /// <summary>
        /// Pause a running job
        /// </summary>
        public bool PauseJob(string jobId) => _jobManager.PauseJob(jobId);

        /// <summary>
        /// Resume a paused job
        /// </summary>
        public bool ResumeJob(string jobId) => _jobManager.ResumeJob(jobId);

        /// <summary>
        /// Cancel a running job
        /// </summary>
        public bool CancelJob(string jobId) => _jobManager.CancelJob(jobId);

        /// <summary>
        /// Dispose resources
        /// </summary>
        public void Dispose()
        {
            foreach (var kvp in _jobCancellationTokens)
            {
                try { kvp.Value?.Cancel(); }
                catch (ObjectDisposedException) { /* Already disposed */ }
            }

            foreach (var kvp in _jobCancellationTokens)
            {
                try { kvp.Value?.Dispose(); }
                catch (ObjectDisposedException) { /* Already disposed */ }
            }
            _jobCancellationTokens.Clear();
            _processingSemaphore?.Dispose();
        }
    }
}
