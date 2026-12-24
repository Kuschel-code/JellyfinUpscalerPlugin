using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using FFMpegCore;
using JellyfinUpscalerPlugin.Models;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>
    /// Video processing orchestrator — delegates analysis, strategy selection, frame processing,
    /// method execution, and job management to focused sub-services.
    /// </summary>
    public class VideoProcessor : IDisposable
    {
        private readonly ILogger<VideoProcessor> _logger;
        private readonly IMediaEncoder _mediaEncoder;
        private readonly UpscalerCore _upscalerCore;
        private readonly HttpUpscalerService _httpUpscalerService;
        private readonly ILibraryMonitor _libraryMonitor;
        private readonly UpscalerProgressHub _progressHub;

        // Sub-services
        private readonly VideoAnalyzer _videoAnalyzer;
        private readonly ProcessingStrategySelector _strategySelector;
        private readonly VideoFrameProcessor _frameProcessor;
        private readonly ProcessingMethodExecutor _methodExecutor;
        private readonly VideoJobManager _jobManager;

        // Shared state dictionaries
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ProcessingJob> _activeJobs = new();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, CancellationTokenSource> _jobCancellationTokens = new();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _pausedJobs = new();

        // Processing queue for concurrent streams
        private readonly SemaphoreSlim _processingSemaphore;

        private string _ffmpegPath = string.Empty;
        private string _ffprobePath = string.Empty;

        private PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        public VideoProcessor(
            ILogger<VideoProcessor> logger,
            IMediaEncoder mediaEncoder,
            UpscalerCore upscalerCore,
            HttpUpscalerService httpUpscalerService,
            UpscalerProgressHub progressHub,
            ILibraryMonitor libraryMonitor,
            IHttpClientFactory httpClientFactory)
        {
            _logger = logger;
            _mediaEncoder = mediaEncoder;
            _upscalerCore = upscalerCore;
            _httpUpscalerService = httpUpscalerService;
            _libraryMonitor = libraryMonitor;
            _progressHub = progressHub;

            // Limit concurrent processing based on hardware
            _processingSemaphore = new SemaphoreSlim(Math.Max(1, Config.MaxConcurrentStreams));

            // Initialize FFmpeg (paths may still be empty here; EnsureFFmpegReady re-resolves on demand)
            EnsureFFmpegReady();

            // Construct sub-services (shared state passed by reference)
            _videoAnalyzer = new VideoAnalyzer(_logger, _ffprobePath);

            _strategySelector = new ProcessingStrategySelector(_logger);

            _frameProcessor = new VideoFrameProcessor(
                _logger,
                _ffmpegPath,
                upscalerCore,
                progressHub,
                httpClientFactory,
                _pausedJobs);

            _methodExecutor = new ProcessingMethodExecutor(
                _logger,
                _ffmpegPath,
                progressHub,
                httpClientFactory,
                _frameProcessor,
                _pausedJobs);

            _jobManager = new VideoJobManager(
                _logger,
                _activeJobs,
                _jobCancellationTokens,
                _pausedJobs,
                _strategySelector);

            _logger.LogInformation("VideoProcessor initialized with FFmpeg integration");
        }


        internal bool ServerKnowsFFmpeg =>
            !string.IsNullOrEmpty(_mediaEncoder.EncoderPath) && !string.IsNullOrEmpty(_mediaEncoder.ProbePath);

        /// <summary>
        /// Re-resolve FFmpeg + FFprobe paths from the MediaEncoder and reconfigure FFMpegCore.
        /// Idempotent: returns immediately when both paths are already known.
        /// Needed because Jellyfin sometimes constructs plugin singletons before MediaEncoder
        /// has finished resolving its probe/encoder paths, which leaves VideoAnalyzer pointing
        /// at an empty string (seen as "File not found: ffprobe" during LibraryUpscaleScanTask).
        /// </summary>
        private void EnsureFFmpegReady()
        {
            if (!string.IsNullOrEmpty(_ffmpegPath) && !string.IsNullOrEmpty(_ffprobePath))
            {
                return;
            }

            try
            {
                if (string.IsNullOrEmpty(_ffmpegPath))
                {
                    _ffmpegPath = _mediaEncoder.EncoderPath ?? string.Empty;
                }
                if (string.IsNullOrEmpty(_ffprobePath))
                {
                    _ffprobePath = _mediaEncoder.ProbePath ?? string.Empty;
                }

                if (string.IsNullOrEmpty(_ffmpegPath) || string.IsNullOrEmpty(_ffprobePath))
                {
                    _logger.LogWarning("FFmpeg/FFprobe path still unresolved after MediaEncoder query (ffmpeg='{FFmpeg}', ffprobe='{FFprobe}')",
                        _ffmpegPath, _ffprobePath);
                    return;
                }

                GlobalFFOptions.Configure(new FFOptions
                {
                    BinaryFolder = Path.GetDirectoryName(_ffmpegPath) ?? string.Empty,
                    TemporaryFilesFolder = Path.GetTempPath()
                });

                _videoAnalyzer?.UpdateFFprobePath(_ffprobePath);
                _frameProcessor?.UpdateFFmpegPath(_ffmpegPath);
                _methodExecutor?.UpdateFFmpegPath(_ffmpegPath);

                _logger.LogInformation("FFmpeg ready: ffmpeg={FFmpeg}, ffprobe={FFprobe}", _ffmpegPath, _ffprobePath);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to resolve FFmpeg paths from MediaEncoder");
            }
        }

        /// <summary>
        /// Extract a single frame from a video at the given position, returned as PNG bytes.
        /// </summary>
        public Task<byte[]> ExtractSingleFrameAsync(string videoPath, TimeSpan position, CancellationToken cancellationToken = default)
        {
            EnsureFFmpegReady();
            return _frameProcessor.ExtractSingleFrameAsync(videoPath, position, cancellationToken, _ffmpegPath);
        }

        /// <summary>
        /// Extract a single frame and apply an FFmpeg filter chain in one pass.
        /// Used for live filter preview in the config UI.
        /// </summary>
        public Task<byte[]> ExtractSingleFrameWithFiltersAsync(string videoPath, TimeSpan position, string? filterChain, CancellationToken cancellationToken = default)
        {
            EnsureFFmpegReady();
            return _frameProcessor.ExtractSingleFrameWithFiltersAsync(videoPath, position, filterChain, cancellationToken, _ffmpegPath);
        }

        /// <summary>
        /// Process video with AI upscaling
        /// </summary>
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

                // Late-resolve FFmpeg/FFprobe in case MediaEncoder wasn't ready at plugin-singleton construction.
                EnsureFFmpegReady();

                if (PartialOutput.SamePath(inputPath, outputPath))
                    throw new InvalidOperationException("The output must not be the source file.");
                PartialOutput.SweepAbandoned(Path.GetDirectoryName(outputPath));

                // 1. Analyze input video
                var inputInfo = await _videoAnalyzer.AnalyzeVideoAsync(inputPath, cts.Token);
                job.InputInfo = inputInfo;
                HdrFrameContract.ValidateInput(inputInfo);
                if (HdrFrameContract.IsHdr(inputInfo)) inputInfo.IsHDR = true;

                // 2. Detect hardware capabilities
                var hardwareProfile = await _upscalerCore.DetectHardwareAsync();
                job.HardwareProfile = hardwareProfile;

                // 3. Optimize processing options
                var optimizedOptions = _strategySelector.OptimizeProcessingOptions(options, inputInfo, hardwareProfile);
                job.OptimizedOptions = optimizedOptions;

                // 3b. Model fallback chain: try primary model, fall back to alternatives
                var modelChain = _strategySelector.BuildVideoModelChain(optimizedOptions.Model);
                var (model, modelError) = await _httpUpscalerService.EnsureAnyModelAsync(modelChain, cts.Token);
                // Without a model every /upscale is refused, so the job could never complete (#70/#72).
                if (model == null) throw new InvalidOperationException($"No AI model could be loaded ({modelError})");
                if (model != optimizedOptions.Model)
                {
                    _logger.LogInformation("Model fallback: {Original} -> {Fallback}", optimizedOptions.Model, model);
                    optimizedOptions.Model = model;
                }

                // A loaded fallback may have a different scale from the original choice.
                ModelScale.ApplyNativeScale(optimizedOptions);

                // 4. Check multi-frame model support
                var serviceStatus = await _upscalerCore.GetServiceStatusAsync();
                int inputFrames = serviceStatus?.InputFrames ?? 1;

                // 5. Choose processing method
                var processingMethod = _strategySelector.DetermineProcessingMethod(inputInfo, hardwareProfile, optimizedOptions, inputFrames);
                job.ProcessingMethod = processingMethod;

                // 6. Execute processing
                job.Status = ProcessingStatus.Processing;
                result = await _methodExecutor.ExecuteProcessingAsync(inputPath, partialPath, job, inputFrames, cts.Token); // v1.8.3.1: job's linked cancel token (cts), not the bare param, so jobs/{id}/cancel actually reaches the pipeline

                if (result.Success) PartialOutput.Commit(partialPath, outputPath);
                result.OutputPath = outputPath;

                job.Status = result.Success ? ProcessingStatus.Completed : ProcessingStatus.Failed;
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
                UpscalerProgressHub.ClearFrameProgress(jobId); // v1.7.10 - clean frame-progress cache on every terminal path (cancel/exception too)
                UpscalerProgressHub.ClearExtractionProgress(jobId); // v1.7.11 - same for the extraction-phase cache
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

            await _progressHub.SendJobCompleted(job.Id, name, result.Success, result.Error);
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
