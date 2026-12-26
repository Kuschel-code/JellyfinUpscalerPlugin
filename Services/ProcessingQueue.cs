using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using JellyfinUpscalerPlugin.Models;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>
    /// Priority-based processing queue for upscaling jobs.
    /// Supports pause/resume, priority adjustment, and optional persistence.
    /// </summary>
    public class ProcessingQueue
    {
        private readonly ILogger<ProcessingQueue> _logger;
        private readonly SortedSet<QueuedJob> _queue;
        private readonly ConcurrentDictionary<string, QueuedJob> _jobLookup = new();
        private readonly ConcurrentDictionary<string, QueuedJob> _activeJobs = new();
        private readonly ConcurrentDictionary<string, QueuedJob> _completedJobs = new();
        private readonly object _queueLock = new();
        private readonly SemaphoreSlim _signal = new(0);
        private volatile bool _paused;
        private int _maxQueueSize = 100;
        private string? _persistPath;

        // v1.7.0 - debounced async persist. Replaces sync File.WriteAllText that ran on every
        // Enqueue/Dequeue/Complete/Cancel/SetPriority -- worst case Dequeue: inside lock(_queueLock),
        // serializing every dequeue behind a disk write. Now: each call resets a 500ms timer;
        // when it fires, one async persist runs. _persistGate prevents overlapping writes.
        private readonly System.Threading.Timer _persistTimer;
        private readonly SemaphoreSlim _persistGate = new(1, 1);
        private const int PERSIST_DEBOUNCE_MS = 500;
        // A job that takes the server down with it must not do so on every start.
        private const int MaxRestarts = 3;

        private PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        public ProcessingQueue(ILogger<ProcessingQueue> logger)
        {
            _logger = logger;
            _queue = new SortedSet<QueuedJob>(new JobPriorityComparer());
            _persistTimer = new System.Threading.Timer(
                async _ => await PersistDebouncedAsync().ConfigureAwait(false),
                null,
                System.Threading.Timeout.Infinite,
                System.Threading.Timeout.Infinite);
        }

        /// <summary>
        /// Initialize queue settings from config.
        /// </summary>
        public void Initialize(string? dataPath = null)
        {
            _maxQueueSize = Config.MaxQueueSize > 0 ? Config.MaxQueueSize : 100;

            if (Config.PersistQueueAcrossRestarts && !string.IsNullOrEmpty(dataPath))
            {
                _persistPath = Path.Combine(dataPath, "upscaler_queue.json");
                LoadPersistedQueue();
            }

            _logger.LogInformation("ProcessingQueue initialized: maxSize={Max}, persist={Persist}, paused={Paused}",
                _maxQueueSize, _persistPath != null, _paused);
        }

        /// <summary>
        /// Queue a film and return its job. A film that already waits or runs keeps the job it
        /// has; null means the queue is full.
        /// </summary>
        public QueuedJob? Enqueue(string jobId, string inputPath, string outputPath,
            VideoProcessingOptions options, int priority = 5, string? itemName = null)
        {
            QueuedJob job;
            lock (_queueLock)
            {
                if (Known(outputPath) is { } known) return known;

                if (_queue.Count >= _maxQueueSize)
                {
                    _logger.LogWarning("Queue full ({Count}/{Max}), rejecting job {JobId}", _queue.Count, _maxQueueSize, jobId);
                    return null;
                }

                job = new QueuedJob
                {
                    JobId = jobId,
                    InputPath = inputPath,
                    OutputPath = outputPath,
                    Options = options,
                    Priority = priority,
                    ItemName = itemName ?? Path.GetFileNameWithoutExtension(inputPath),
                    EnqueuedAt = DateTime.UtcNow,
                    Status = QueueJobStatus.Pending
                };

                _queue.Add(job);
                _jobLookup[jobId] = job;
            }

            _signal.Release();
            RequestPersist();
            _logger.LogInformation("Job {JobId} enqueued: {Name} (priority={Priority}, queue size={Size})",
                jobId, itemName, priority, QueueSize);
            return job;
        }

        /// <summary>The job that already makes this file. Two of them would encode the film twice and
        /// write to the same output. Call it with the queue locked.</summary>
        private QueuedJob? Known(string outputPath) => _queue.Concat(_activeJobs.Values).FirstOrDefault(j =>
            !j.Cancellation.IsCancellationRequested && PartialOutput.SamePath(j.OutputPath, outputPath));

        /// <summary>
        /// Dequeue the highest-priority job. Blocks until a job is available or cancelled.
        /// </summary>
        public async Task<QueuedJob?> DequeueAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                // Wait while paused — don't consume the semaphore signal during pause
                if (_paused)
                {
                    await Task.Delay(500, ct);
                    continue;
                }

                await _signal.WaitAsync(ct);

                // Re-check pause after waking: if paused while waiting, restore signal and loop
                if (_paused)
                {
                    _signal.Release();
                    continue;
                }

                lock (_queueLock)
                {
                    if (_queue.Count == 0)
                    {
                        // v1.8.3.22 - this used to Release() the permit back "to prevent
                        // deadlock", which turned a surplus permit into a 100%-CPU spin:
                        // Wait succeeds instantly, the queue is still empty, release, loop.
                        //
                        // Dropping it cannot deadlock. Enqueue adds to _queue INSIDE this
                        // same lock and releases its permit afterwards, so a job that
                        // arrives while we hold the lock still brings its own permit. An
                        // empty queue means the permit we just consumed was surplus by
                        // definition - the only correct thing to do with it is nothing.
                        continue;
                    }

                    var job = _queue.Min!;
                    _queue.Remove(job);
                    job.Status = QueueJobStatus.Processing;
                    job.StartedAt = DateTime.UtcNow;
                    _activeJobs[job.JobId] = job;
                    _jobLookup.TryRemove(job.JobId, out _);
                    RequestPersist();
                    return job;
                }
            }

            return null;
        }

        /// <summary>
        /// Mark a job as completed.
        /// </summary>
        public void Complete(string jobId, bool success, string? error = null)
        {
            if (_activeJobs.TryRemove(jobId, out var job))
            {
                job.Status = success ? QueueJobStatus.Completed
                    : job.Cancellation.IsCancellationRequested ? QueueJobStatus.Cancelled
                    : QueueJobStatus.Failed;
                job.WaitingFor = null;
                job.CompletedAt = DateTime.UtcNow;
                job.Error = error;
                _completedJobs[jobId] = job;

                // Keep completed jobs bounded with hysteresis to avoid O(n log n) sort on every call
                if (_completedJobs.Count >= 150)
                {
                    var toRemove = _completedJobs.Values
                        .OrderBy(j => j.CompletedAt)
                        .Take(_completedJobs.Count - 100)
                        .ToList();
                    foreach (var old in toRemove)
                    {
                        _completedJobs.TryRemove(old.JobId, out _);
                    }
                }

                RequestPersist();
                _logger.LogInformation("Job {JobId} completed: success={Success}", jobId, success);
            }
        }

        /// <summary>
        /// Cancel a job, whether it still waits in the queue or was already taken out of it.
        /// </summary>
        public bool Cancel(string jobId)
        {
            lock (_queueLock)
            {
                if (_jobLookup.TryRemove(jobId, out var job))
                {
                    var wasPending = _queue.Remove(job);
                    // v1.8.3.22 - a pending job owns one permit (released by Enqueue).
                    // Removing the job without consuming it left the permit behind, and the
                    // worker then spun on an empty queue. Wait(0) takes it back without
                    // blocking; false simply means the worker had already claimed it.
                    if (wasPending) _signal.Wait(0);
                    job.Status = QueueJobStatus.Cancelled;
                    job.CompletedAt = DateTime.UtcNow;
                    _completedJobs[jobId] = job;
                    RequestPersist();
                    _logger.LogInformation("Job {JobId} cancelled", jobId);
                    return true;
                }
            }
            if (!_activeJobs.TryGetValue(jobId, out var running)) return false;
            running.Cancellation.Cancel();
            return true;
        }

        /// <summary>
        /// Change priority of a pending job.
        /// </summary>
        public bool SetPriority(string jobId, int newPriority)
        {
            lock (_queueLock)
            {
                if (_jobLookup.TryGetValue(jobId, out var job))
                {
                    _queue.Remove(job);
                    job.Priority = Math.Clamp(newPriority, 1, 10);
                    _queue.Add(job);
                    RequestPersist();
                    _logger.LogDebug("Job {JobId} priority changed to {Priority}", jobId, newPriority);
                    return true;
                }
            }
            return false;
        }

        public void Pause()
        {
            lock (_queueLock)
            {
                _paused = true;
            }
            _logger.LogInformation("Processing queue paused");
        }

        public void Resume()
        {
            lock (_queueLock)
            {
                _paused = false;
                // v1.8.3.22 - no Release() here. Enqueue already released exactly one
                // permit per queued job, so adding another handed the loop a permit with
                // no job behind it - one of the two sources of the empty-queue spin. The
                // worker wakes on its own: the pause branch polls every 500 ms.
            }
            _logger.LogInformation("Processing queue resumed");
        }

        public bool IsPaused => _paused;
        public int QueueSize { get { lock (_queueLock) { return _queue.Count; } } }
        public int ActiveCount => _activeJobs.Count;

        /// <summary>What has not started yet, in the order it will: a job that was taken out of the
        /// queue but waits for playback, ffmpeg or the AI service comes first.</summary>
        public IReadOnlyList<object> Waiting()
        {
            lock (_queueLock)
            {
                return _activeJobs.Values.Where(j => j.WaitingFor != null).Concat(_queue).Select(j => (object)new
                {
                    jobId = j.JobId, name = j.ItemName, priority = j.Priority, enqueuedAt = j.EnqueuedAt, waitingFor = j.WaitingFor
                }).ToList();
            }
        }

        /// <summary>
        /// Get current queue status for API response.
        /// </summary>
        public object GetStatus()
        {
            List<object> pendingList;
            lock (_queueLock)
            {
                pendingList = _queue.Select(j => new
                {
                    j.JobId, j.ItemName, j.Priority, j.EnqueuedAt, status = j.Status.ToString()
                }).Cast<object>().ToList();
            }

            return new
            {
                paused = _paused,
                pending_count = QueueSize,
                active_count = ActiveCount,
                completed_count = _completedJobs.Count,
                max_queue_size = _maxQueueSize,
                pending = pendingList,
                active = _activeJobs.Values.Select(j => new
                {
                    j.JobId, j.ItemName, j.Priority, j.StartedAt,
                    duration_seconds = j.StartedAt.HasValue ? (DateTime.UtcNow - j.StartedAt.Value).TotalSeconds : 0
                }),
                recent_completed = _completedJobs.Values
                    .OrderByDescending(j => j.CompletedAt)
                    .Take(20)
                    .Select(j => new
                    {
                        j.JobId, j.ItemName, status = j.Status.ToString(),
                        j.CompletedAt, j.Error
                    })
            };
        }

        // v1.7.0 - replaced sync PersistQueue() with debounced-async pair below.
        // Callers now invoke RequestPersist() which is non-blocking and never holds _queueLock.

        /// <summary>
        /// Schedules a queue persist to disk after a 500ms quiet window. Multiple calls
        /// within the window coalesce into a single write. Non-blocking: returns immediately.
        /// </summary>
        private void RequestPersist()
        {
            if (_persistPath == null) return;
            try
            {
                _persistTimer.Change(PERSIST_DEBOUNCE_MS, System.Threading.Timeout.Infinite);
            }
            catch (ObjectDisposedException)
            {
                // Timer disposed during shutdown - benign.
            }
        }

        private async Task PersistDebouncedAsync()
        {
            if (_persistPath == null) return;
            // Single in-flight writer at a time.
            if (!await _persistGate.WaitAsync(0).ConfigureAwait(false))
            {
                // The running writer took its snapshot before this change, so write again after it.
                RequestPersist();
                return;
            }
            try
            {
                // The running job belongs in the file as well: it leaves the queue when it starts,
                // and a restart during a film that takes hours used to forget it.
                List<QueuedJob> snapshot;
                lock (_queueLock) { snapshot = _activeJobs.Values.Concat(_queue).ToList(); }

                var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true });
                var temp = _persistPath + ".tmp";
                // Jellyfin only names a plugin's data folder, it does not create it. On a normal
                // installation every write failed here and the queue was never saved.
                Directory.CreateDirectory(Path.GetDirectoryName(_persistPath)!);
                await File.WriteAllTextAsync(temp, json).ConfigureAwait(false);
                File.Move(temp, _persistPath, overwrite: true);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to persist queue (non-critical)");
            }
            finally
            {
                _persistGate.Release();
            }
        }

        /// <summary>Write the queue now. The debounce timer does not get to run during a shutdown.</summary>
        public Task FlushAsync()
        {
            _persistTimer.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
            return PersistDebouncedAsync();
        }

        private void LoadPersistedQueue()
        {
            if (_persistPath == null || !File.Exists(_persistPath)) return;
            try
            {
                var json = File.ReadAllText(_persistPath);
                var jobs = JsonSerializer.Deserialize<List<QueuedJob>>(json);
                if (jobs != null)
                {
                    var restored = 0;
                    lock (_queueLock)
                    {
                        foreach (var job in jobs)
                        {
                            if (job.Status == QueueJobStatus.Processing)
                            {
                                if (++job.Restarts > MaxRestarts)
                                {
                                    _logger.LogError("Queued job {Name} was interrupted {Count} times by a restart; giving up on it",
                                        job.ItemName, MaxRestarts);
                                    continue;
                                }
                                job.Status = QueueJobStatus.Pending;
                                job.StartedAt = null;
                            }
                            if (job.Status != QueueJobStatus.Pending || Known(job.OutputPath) != null || !_queue.Add(job)) continue;
                            _jobLookup[job.JobId] = job;
                            restored++;
                        }
                    }
                    // Signal for each restored job
                    if (restored > 0) _signal.Release(restored);

                    _logger.LogInformation("Restored {Count} queued jobs from disk", _queue.Count);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to load persisted queue, starting fresh");
            }
        }
    }

    /// <summary>
    /// A job in the processing queue.
    /// </summary>
    public class QueuedJob
    {
        public string JobId { get; set; } = "";
        public string InputPath { get; set; } = "";
        public string OutputPath { get; set; } = "";
        public VideoProcessingOptions Options { get; set; } = new();
        public int Priority { get; set; } = 5; // 1 = highest, 10 = lowest
        public string ItemName { get; set; } = "";
        public DateTime EnqueuedAt { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? CompletedAt { get; set; }
        public QueueJobStatus Status { get; set; }
        public string? Error { get; set; }
        /// <summary>How often a server restart interrupted this job.</summary>
        public int Restarts { get; set; }
        /// <summary>What a job that already left the queue still waits for: playback, ffmpeg or service.</summary>
        [JsonIgnore] public string? WaitingFor { get; set; }
        [JsonIgnore] public CancellationTokenSource Cancellation { get; } = new();
    }

    public enum QueueJobStatus
    {
        Pending,
        Processing,
        Completed,
        Failed,
        Cancelled
    }

    /// <summary>
    /// Compares jobs by priority (lower number = higher priority), then by enqueue time.
    /// </summary>
    internal class JobPriorityComparer : IComparer<QueuedJob>
    {
        public int Compare(QueuedJob? x, QueuedJob? y)
        {
            if (x == null && y == null) return 0;
            if (x == null) return -1;
            if (y == null) return 1;

            int priorityCompare = x.Priority.CompareTo(y.Priority);
            if (priorityCompare != 0) return priorityCompare;

            int timeCompare = x.EnqueuedAt.CompareTo(y.EnqueuedAt);
            if (timeCompare != 0) return timeCompare;

            return string.Compare(x.JobId, y.JobId, StringComparison.Ordinal);
        }
    }
}
