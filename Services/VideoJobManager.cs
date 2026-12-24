using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Extensions.Logging;
using JellyfinUpscalerPlugin.Models;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>
    /// Manages active processing jobs: listing, pausing, resuming, cancelling, and remembering how they ended.
    /// </summary>
    public class VideoJobManager
    {
        private readonly ILogger _logger;
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ProcessingJob> _activeJobs;
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, CancellationTokenSource> _jobCancellationTokens;
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _pausedJobs;
        private const int FinishedJobsKept = 20;
        private readonly Queue<FinishedJob> _finished = new();
        private int _completed;
        private int _failed;
        private readonly ProcessingStrategySelector _strategySelector;

        public VideoJobManager(
            ILogger logger,
            System.Collections.Concurrent.ConcurrentDictionary<string, ProcessingJob> activeJobs,
            System.Collections.Concurrent.ConcurrentDictionary<string, CancellationTokenSource> jobCancellationTokens,
            System.Collections.Concurrent.ConcurrentDictionary<string, bool> pausedJobs,
            ProcessingStrategySelector strategySelector)
        {
            _logger = logger;
            _activeJobs = activeJobs;
            _jobCancellationTokens = jobCancellationTokens;
            _pausedJobs = pausedJobs;
            _strategySelector = strategySelector;
        }

        /// <summary>
        /// Get all active processing jobs
        /// </summary>
        public List<object> GetActiveJobs()
        {
            return _activeJobs.Values.Select(job =>
            {
                // One lookup per job: four separate reads would be four dictionary hits
                // and could in principle straddle an update mid-projection.
                var stats = UpscalerProgressHub.GetFrameStats(job.Id);
                return (object)new
                {
                jobId = job.Id,
                inputPath = Path.GetFileName(job.InputPath),
                outputPath = Path.GetFileName(job.OutputPath),
                status = job.Status.ToString(),
                progress = _strategySelector.CalculateJobProgress(job),
                phase = job.Phase,
                startTime = job.StartTime,
                duration = job.ProcessingDuration.TotalSeconds,
                method = job.ProcessingMethod.ToString(),
                // v1.8.3.13 - the dashboard activity strip shows which model is
                // actually running; OptimizedOptions wins because that is what the
                // pipeline uses after auto-selection.
                model = !string.IsNullOrWhiteSpace(job.OptimizedOptions?.Model) && job.OptimizedOptions.Model != "auto"
                    ? job.OptimizedOptions.Model
                    : job.Options?.Model ?? "",
                isPaused = _pausedJobs.GetValueOrDefault(job.Id, false),
                // v1.8.3.20 - counters the pipeline already produced. All four are null when
                // no frame has been reported yet (extraction phase, or a method that does not
                // go frame-by-frame); the UI omits them rather than printing zeroes.
                currentFrame = stats?.CurrentFrame,
                totalFrames = stats?.TotalFrames,
                fps = stats?.Fps,
                etaSeconds = stats?.EtaSeconds
                };
            }).ToList();
        }

        /// <summary>
        /// Pause a running job
        /// </summary>
        public bool PauseJob(string jobId)
        {
            if (!_activeJobs.ContainsKey(jobId))
            {
                return false;
            }

            _pausedJobs[jobId] = true;
            _logger.LogInformation("Job {JobId} paused", jobId);
            return true;
        }

        /// <summary>
        /// Resume a paused job
        /// </summary>
        public bool ResumeJob(string jobId)
        {
            if (!_activeJobs.ContainsKey(jobId))
            {
                return false;
            }

            _pausedJobs[jobId] = false;
            _logger.LogInformation("Job {JobId} resumed", jobId);
            return true;
        }

        /// <summary>
        /// Cancel a running job
        /// </summary>
        public bool CancelJob(string jobId)
        {
            if (!_jobCancellationTokens.TryGetValue(jobId, out var cts))
            {
                return false;
            }

            cts.Cancel();
            _logger.LogInformation("Job {JobId} cancelled", jobId);
            return true;
        }

        /// <summary>
        /// Remember how a job ended. A running job leaves the active list the moment it ends, so
        /// without this a failed film simply vanished from the Jobs tab.
        /// </summary>
        public void Finish(string name, ProcessingStatus status, string? error, string? model, TimeSpan duration)
        {
            lock (_finished)
            {
                if (status == ProcessingStatus.Completed) _completed++;
                if (status == ProcessingStatus.Failed) _failed++;
                _finished.Enqueue(new FinishedJob(name, status, error, model, duration, DateTime.UtcNow));
                if (_finished.Count > FinishedJobsKept) _finished.Dequeue();
            }
        }

        /// <summary>The last jobs that ended, newest first.</summary>
        public IReadOnlyList<object> GetFinishedJobs()
        {
            lock (_finished)
            {
                return _finished.Reverse().Select(job => (object)new
                {
                    name = job.Name,
                    status = job.Status.ToString(),
                    error = job.Error,
                    model = job.Model,
                    seconds = Math.Round(job.Duration.TotalSeconds),
                    // UTC on the wire; the browser renders it in local time.
                    finishedUtc = job.FinishedUtc
                }).ToList();
            }
        }

        /// <summary>Counts since the server started, for the dashboard.</summary>
        public object GetCompletionSummary()
        {
            lock (_finished)
            {
                return new { completed = _completed, failed = _failed, lastFinishedUtc = _finished.LastOrDefault()?.FinishedUtc };
            }
        }

        private sealed record FinishedJob(string Name, ProcessingStatus Status, string? Error, string? Model, TimeSpan Duration, DateTime FinishedUtc);
    }
}
