using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.Entities;
using Jellyfin.Data.Enums;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;
using JellyfinUpscalerPlugin.Services;
using JellyfinUpscalerPlugin.Models;

namespace JellyfinUpscalerPlugin.ScheduledTasks
{
    /// <summary>
    /// Scheduled task that scans the library for low-resolution media
    /// and processes them through the AI upscaling pipeline.
    /// Appears in Jellyfin Dashboard → Scheduled Tasks → AI Upscaler category.
    /// </summary>
    public class LibraryUpscaleScanTask : IScheduledTask
    {
        private readonly ILogger<LibraryUpscaleScanTask> _logger;
        private readonly ILibraryManager _libraryManager;
        private readonly HttpUpscalerService _httpUpscalerService;
        private readonly VideoProcessor _videoProcessor;
        private readonly ISessionManager _sessions;
        private readonly IUserManagerAdapter _userManagerAdapter;

        public LibraryUpscaleScanTask(
            ILogger<LibraryUpscaleScanTask> logger,
            ILibraryManager libraryManager,
            HttpUpscalerService httpUpscalerService,
            VideoProcessor videoProcessor,
            ISessionManager sessions,
            IUserManagerAdapter userManagerAdapter)
        {
            _logger = logger;
            _libraryManager = libraryManager;
            _httpUpscalerService = httpUpscalerService;
            _videoProcessor = videoProcessor;
            _sessions = sessions;
            _userManagerAdapter = userManagerAdapter;
        }

        public string Name => "Scan & Upscale Library";
        public string Key => "AIUpscalerLibraryScan";
        public string Category => "AI Upscaler";
        public string Description =>
            "Scans media library for content below the configured resolution threshold " +
            "and upscales matching items using the Docker AI service. " +
            "Upscaled files are saved alongside originals with '_upscaled' suffix.";

        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            return new[]
            {
                new TaskTriggerInfo
                {
                    Type = TaskTriggerInfoType.DailyTrigger,
                    TimeOfDayTicks = TimeSpan.FromHours(3).Ticks // 3 AM daily
                }
            };
        }

        private bool IsBusy() =>
            _videoProcessor.GetActiveJobs().Count > 0 || _sessions.Sessions.Any(s => s.NowPlayingItem != null && s.PlayState?.IsPaused != true);

        public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
        {
            var config = Plugin.Instance?.Configuration;
            if (config == null || !config.EnablePlugin)
            {
                _logger.LogInformation("AI Upscaler: Plugin disabled, skipping library scan");
                return;
            }

            if (!SmartNightMode.InWindow(config, DateTime.Now.Hour))
            {
                _logger.LogInformation("Smart Night Mode: outside {Start}:00-{End}:00, skipping this scan", config.NightStartHour, config.NightEndHour);
                return;
            }

            _logger.LogInformation("AI Upscaler: Starting library scan for low-resolution media...");

            // Check Docker AI service connectivity first
            _logger.LogInformation("AI Upscaler: Checking Docker AI service at {Url}...", config.AiServiceUrl);
            var serviceAvailable = await _httpUpscalerService.IsServiceAvailableAsync(cancellationToken);
            if (!serviceAvailable)
            {
                _logger.LogWarning("AI Upscaler: Docker AI service not reachable at {Url}, aborting scan. " +
                    "Make sure the Docker container is running and the URL is correct in plugin settings.",
                    config.AiServiceUrl);
                return;
            }
            _logger.LogInformation("AI Upscaler: Docker AI service is online");

            var plan = new LibraryScanPlan(config,
                _libraryManager.GetVirtualFolders().Select(f => (f.ItemId ?? "", f.Locations ?? Array.Empty<string>())));

            // Get all video items from the library
            var query = new InternalItemsQuery
            {
                MediaTypes = new[] { MediaType.Video },
                IsVirtualItem = false,
                Recursive = true
            };

            var items = _libraryManager.GetItemList(query);

            var totalItems = items.Count;

            _logger.LogInformation("AI Upscaler: Found {Total} video items to analyze", totalItems);

            var fullSize = LibraryScanPlan.FullSize(config);

            // Phase 1: Scan and collect low-res items
            var lowResVideos = new List<(Video Video, string Size, LibraryScanProfile? Profile)>();
            var scanned = 0;
            var noResolutionCount = 0;
            var alreadyUpscaledCount = 0;
            var highResCount = 0;

            foreach (var item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                scanned++;

                // Use first 30% of progress for scanning
                progress.Report((double)scanned / totalItems * 30);

                if (item is not Video video || string.IsNullOrEmpty(video.Path) || !plan.TryResolve(video.Path, out var profile))
                {
                    continue;
                }

                // v1.6.1.21 - RestrictToUnwatchedContent toggle (P0b). Default: false. When true,
                // skip items any user has already played — avoids compute-waste on shared family
                // libraries where some movies are already seen. Counted under alreadyUpscaledCount
                // for telemetry simplicity (treat "watched" as "no point re-processing").
                if (config.RestrictToUnwatchedContent && _userManagerAdapter.IsAnyUserPlayed(video))
                {
                    alreadyUpscaledCount++;
                    continue;
                }

                // Skip if already upscaled (file has _upscaled suffix)
                // v1.6.1.21 - SkipUpscaledOnRescan toggle (P0b). Default: true. When false, the
                // user has explicitly opted in to re-processing existing _upscaled files (e.g. with
                // another model). Both check-paths (filename suffix and
                // sibling-file-exists) are gated by the same toggle for symmetric behavior.
                var fileName = Path.GetFileNameWithoutExtension(video.Path);
                // An output whose source is still there is never a source itself, whatever the toggle
                // says: re-processing starts from the original, not from film_upscaled_upscaled.mkv.
                if (UpscaledFile.IsCopy(video.Path) ||
                    (config.SkipUpscaledOnRescan && fileName.EndsWith("_upscaled", StringComparison.OrdinalIgnoreCase)))
                {
                    alreadyUpscaledCount++;
                    continue;
                }

                if (config.SkipDuplicatesAndCopies && LibraryScanPlan.IsFileCopy(video.Path))
                {
                    _logger.LogDebug("AI Upscaler: Skipping {Name} - copy of another file", video.Name);
                    continue;
                }

                // Skip if an upscaled version already exists
                if (config.SkipUpscaledOnRescan && UpscaledFile.ExistsFor(video.Path))
                {
                    alreadyUpscaledCount++;
                    continue;
                }

                // Check video resolution via media streams (multiple fallback methods)
                int? detectedWidth = null;
                int? detectedHeight = null;

                // Method 1: MediaStreams from DB
                var mediaStreams = video.GetMediaStreams();
                var videoStream = mediaStreams?.FirstOrDefault(s => s.Type == MediaStreamType.Video);
                if (videoStream?.Width > 0 && videoStream?.Height > 0)
                {
                    detectedWidth = videoStream.Width;
                    detectedHeight = videoStream.Height;
                }

                // Method 2: Direct properties on Video object
                if (detectedWidth == null || detectedHeight == null)
                {
                    if (video.Width > 0 && video.Height > 0)
                    {
                        detectedWidth = video.Width;
                        detectedHeight = video.Height;
                    }
                }

                if (detectedWidth == null || detectedHeight == null)
                {
                    noResolutionCount++;
                    _logger.LogDebug("AI Upscaler: Skipping {Name} — no resolution info available", video.Name);
                    continue;
                }

                if (LibraryScanPlan.IsSmall(detectedWidth.Value, detectedHeight.Value, fullSize))
                {
                    lowResVideos.Add((video, $"{detectedWidth}x{detectedHeight}", profile));
                    _logger.LogDebug("AI Upscaler: Candidate: {Name} ({W}x{H})", video.Name, detectedWidth, detectedHeight);
                }
                else
                {
                    highResCount++;
                }
            }

            _logger.LogInformation(
                "AI Upscaler: Scan complete. {Total} videos: {LowRes} below {Width}x{Height}, " +
                "{HighRes} already high-res, {Upscaled} already upscaled, {NoRes} no resolution info",
                totalItems, lowResVideos.Count, fullSize.Width, fullSize.Height,
                highResCount, alreadyUpscaledCount, noResolutionCount);

            if (lowResVideos.Count == 0)
            {
                progress.Report(100);
                return;
            }

            // Apply MaxItemsPerScan limit
            var maxItems = config.MaxItemsPerScan;
            if (maxItems > 0 && lowResVideos.Count > maxItems)
            {
                _logger.LogInformation("Limiting scan to {Max} items (of {Total} found)", maxItems, lowResVideos.Count);
                lowResVideos = lowResVideos.Take(maxItems).ToList();
            }

            var successCount = 0;
            var failCount = 0;
            for (int i = 0; i < lowResVideos.Count; i++)
            {
                if (!await SmartNightMode.WaitForIdleAsync(config, IsBusy, _httpUpscalerService.GetServiceStatusAsync, _logger, cancellationToken))
                {
                    _logger.LogInformation("Smart Night Mode: the night is over, {Remaining} videos are left for the next scan", lowResVideos.Count - i);
                    break;
                }

                var (video, size, profile) = lowResVideos[i];
                var (model, quality) = LibraryScanPlan.SettingsFor(config, profile);
                progress.Report(30 + (double)i / lowResVideos.Count * 70);
                _logger.LogInformation("AI Upscaler: [{Index}/{Total}] {Name} ({Size}), model: {Model}", i + 1, lowResVideos.Count, video.Name, size, model);

                // Logs the outcome, sends the webhook and leaves nothing behind when it fails. An
                // upscaled file that is already there stays until the new one is complete.
                var result = await _videoProcessor.ProcessVideoAsync(video.Path, UpscaledFile.PathFor(video.Path),
                    new VideoProcessingOptions { Model = model, ScaleFactor = config.ScaleFactor, QualityLevel = quality, Genres = video.Genres },
                    cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (result.Success) successCount++;
                else failCount++;
            }

            _logger.LogInformation(
                "AI Upscaler: Batch processing complete. Success: {Success}, Failed: {Failed}, Total: {Total}",
                successCount, failCount, lowResVideos.Count);

            progress.Report(100);
        }
    }
}
