using System;
using System.Collections.Generic;
using MediaBrowser.Model.Plugins;

namespace JellyfinUpscalerPlugin
{
    /// <summary>
    /// Plugin configuration with validated defaults and documented properties.
    /// </summary>
    public class PluginConfiguration : BasePluginConfiguration
    {
        // ── Default Constants ────────────────────────────────────────────
        // v1.8.3.22 - was "realesrgan-x4". A shipped value in an override field is
        // indistinguishable from a user's choice, and the nightly scan gates on
        // (EnableAutoModelSelection && Model is empty or "auto") - so with the shipped
        // defaults that gate was ALWAYS false. Auto mode has been the documented default
        // since v1.8.3.12 while every batch run silently used realesrgan-x4 at 4x,
        // skipping the hardware cap and the 8K guard built in v1.8.3.14-.17.
        // Same bug class as PreferredAnimeModel in v1.8.3.15: an override default must
        // be empty. Existing installs keep their persisted value.
        private const string DefaultModel = "";
        private const int DefaultScaleFactor = 2;
        private const string DefaultQualityLevel = "medium";
        private const int DefaultMaxConcurrentStreams = 1;
        private const int DefaultMaxQueueSize = 100;
        private const int DefaultMinResolutionWidth = 1920;
        private const int DefaultMinResolutionHeight = 1080;
        private const int DefaultRealtimeCaptureWidth = 480;

        // ── Backing Fields (validated properties) ────────────────────────
        private int _scaleFactor = DefaultScaleFactor;
        private int _maxConcurrentStreams = DefaultMaxConcurrentStreams;
        private int _gpuDeviceIndex;
        private int _minResolutionWidth = DefaultMinResolutionWidth;
        private int _minResolutionHeight = DefaultMinResolutionHeight;
        private int _maxItemsPerScan;
        private int _realtimeCaptureWidth = DefaultRealtimeCaptureWidth;
        private int _maxQueueSize = DefaultMaxQueueSize;

        // ── Basic Settings ───────────────────────────────────────────────

        /// <summary>Master switch to enable/disable the upscaler plugin.</summary>
        public bool EnablePlugin { get; set; } = true;

        /// <summary>The model of custom mode, see <see cref="EnableAutoModelSelection"/>.</summary>
        public string Model { get; set; } = DefaultModel;

        /// <summary>
        /// v1.8.3.7 - comma-separated model ids the user pinned (imports are
        /// auto-pinned) - rendered as a "★ Favorites" group at the top of the
        /// model dropdown on the config page.
        /// </summary>
        public string FavoriteModels { get; set; } = string.Empty;

        /// <summary>Upscaling factor (1-8x). Clamped to valid range.</summary>
        public int ScaleFactor
        {
            get => _scaleFactor;
            set => _scaleFactor = Math.Clamp(value, 1, 8);
        }

        /// <summary>How well finished films are encoded: "low", "medium" or "high".</summary>
        public string QualityLevel { get; set; } = DefaultQualityLevel;

        /// <summary>Enable GPU hardware acceleration for inference.</summary>
        public bool HardwareAcceleration { get; set; } = true;

        // ── Performance Settings ─────────────────────────────────────────

        /// <summary>Maximum concurrent upscaling streams (minimum 1).</summary>
        public int MaxConcurrentStreams
        {
            get => _maxConcurrentStreams;
            set => _maxConcurrentStreams = Math.Clamp(value, 1, 16); // v1.7.2 - DoS upper-clamp (UI max=8)
        }

        // ── UI Settings ──────────────────────────────────────────────────

        /// <summary>Player button position: "left" or "right".</summary>
        public string ButtonPosition { get; set; } = "right";

        // ── AI Service Configuration (Docker) ────────────────────────────

        /// <summary>Base URL of the Docker AI upscaler service.</summary>
        public string AiServiceUrl { get; set; } = "http://localhost:5000";

        /// <summary>Bearer/X-Api-Token shared secret used to authenticate to the Docker AI service. Must match the API_TOKEN env var on the container.</summary>
        public string AiServiceApiToken { get; set; } = string.Empty;

        /// <summary>GPU device index for multi-GPU systems (0-based).</summary>
        public int GpuDeviceIndex
        {
            get => _gpuDeviceIndex;
            set => _gpuDeviceIndex = Math.Clamp(value, 0, 64); // v1.7.2 - sane upper-cap (no realistic 64+ GPU systems)
        }

        // ── Scheduled Task: Library Scan ─────────────────────────────────

        /// <summary>Minimum video width to skip upscaling (videos wider are considered high-res).</summary>
        public int MinResolutionWidth
        {
            get => _minResolutionWidth;
            set => _minResolutionWidth = Math.Clamp(value, 0, 7680); // v1.7.2 - 8K upper-cap matching UI max
        }

        /// <summary>Minimum video height to skip upscaling (videos taller are considered high-res).</summary>
        public int MinResolutionHeight
        {
            get => _minResolutionHeight;
            set => _minResolutionHeight = Math.Clamp(value, 0, 4320); // v1.7.2 - 8K upper-cap matching UI max
        }

        /// <summary>Maximum items to process per scan run (0 = unlimited).</summary>
        public int MaxItemsPerScan
        {
            get => _maxItemsPerScan;
            set => _maxItemsPerScan = Math.Clamp(value, 0, 100000); // v1.7.2 - DoS upper-clamp (no library 100k+ realistic)
        }

        /// <summary>
        /// Comma-separated library IDs (Jellyfin virtual folder item IDs) that the scheduled
        /// scan should process. Empty = all libraries (legacy behavior).
        /// </summary>
        public string EnabledLibraryIds { get; set; } = "";

        /// <summary>Libraries with a model or quality of their own.</summary>
        public LibraryScanProfile[] LibraryScanProfiles { get; set; } = Array.Empty<LibraryScanProfile>();

        /// <summary>The scan starts films only between these server-local hours and while nobody watches one.</summary>
        public bool EnableSmartNightMode { get; set; } = false;

        public int NightStartHour
        {
            get => _nightStartHour;
            set => _nightStartHour = Math.Clamp(value, 0, 23);
        }
        private int _nightStartHour = 22;

        public int NightEndHour
        {
            get => _nightEndHour;
            set => _nightEndHour = Math.Clamp(value, 0, 23);
        }
        private int _nightEndHour = 6;

        // ── Real-Time Upscaling ──────────────────────────────────────────

        /// <summary>Enable real-time upscaling during video playback.</summary>
        public bool EnableRealtimeUpscaling { get; set; } = true;

        /// <summary>How the player enlarges videos; see RealtimeModeRegistry.</summary>
        public string RealtimeMode { get; set; } = "auto";

        /// <summary>Disable plugin upscaling when the playback device already upscales in its driver.</summary>
        public bool ClientDriverUpscalingActive { get; set; } = false;

        /// <summary>Capture width for real-time server-side upscaling.</summary>
        public int RealtimeCaptureWidth
        {
            get => _realtimeCaptureWidth;
            set => _realtimeCaptureWidth = Math.Clamp(value, 160, 1920); // v1.7.2 - fix lower-bound drift (UI min=160 max=1920)
        }

        // ── Auto Model Selection ─────────────────────────────────────────

        /// <summary>
        /// Pick the model per film from its content, its size and the hardware, in the player and for
        /// library films. <see cref="Model"/> only counts when this is off.
        /// </summary>
        public bool EnableAutoModelSelection { get; set; } = true;

        /// <summary>Comma-separated fallback models if primary fails (e.g. "realesrgan-x4,span-x4").</summary>
        public string ModelFallbackChain { get; set; } = "";

        /// <summary>Override model for anime content (empty = auto-select).
        ///
        /// v1.8.3.15: this used to default to anime-compact-x4, which was harmful: a shipped
        /// default is indistinguishable from a
        /// deliberate user override, so EVERY anime pick took the override path, skipping
        /// both the hardware budget and the scale logic. A CPU-only box was handed a 4x
        /// model on 1080p (7680x4320) with no way for auto-mode to intervene.
        /// Existing installs keep their persisted value; only fresh ones get the heuristic.</summary>
        public string PreferredAnimeModel { get; set; } = "";

        /// <summary>Override model for live-action content (empty = auto-select).</summary>
        public string PreferredLiveActionModel { get; set; } = "";

        // ── Output Settings ──────────────────────────────────────────────

        /// <summary>Video output encoder; see CodecRegistry.OutputCodecs.</summary>
        public string OutputCodec { get; set; } = "libx264";

        // ── Processing Queue ─────────────────────────────────────────────

        /// <summary>Maximum number of pending jobs in the queue (minimum 1).</summary>
        public int MaxQueueSize
        {
            get => _maxQueueSize;
            set => _maxQueueSize = Math.Clamp(value, 1, 10000); // v1.7.2 - matches UI max
        }

        /// <summary>Pause batch processing when a user is actively streaming.</summary>
        public bool PauseQueueDuringPlayback { get; set; } = true;

        /// <summary>Persist queue state to disk so jobs survive plugin restarts.</summary>
        public bool PersistQueueAcrossRestarts { get; set; } = false;

        // ── Notifications and Webhooks ───────────────────────────────────

        /// <summary>Webhook URL to POST job events (empty = disabled, must be http/https).</summary>
        public string WebhookUrl { get; set; } = "";

        /// <summary>Fire webhook on successful job completion.</summary>
        public bool WebhookOnComplete { get; set; } = true;

        /// <summary>Fire webhook on job failure.</summary>
        public bool WebhookOnFailure { get; set; } = true;

        // ── Scan Filtering ───────────────────────────────────────────────

        /// <summary>Only upscale unwatched content during library scans.</summary>
        public bool RestrictToUnwatchedContent { get; set; } = false;

        /// <summary>Skip items that already have an _upscaled version on rescan.</summary>
        public bool SkipUpscaledOnRescan { get; set; } = true;

        /// <summary>Leave out file copies ("Copy of film.mkv", "film (1).mkv") during library scans.</summary>
        public bool SkipDuplicatesAndCopies { get; set; } = false;

        // ── Video Filters (Camera-Style) ────────────────────────────────

        /// <summary>Master switch to enable camera-style video filters.</summary>
        public bool EnableVideoFilters { get; set; } = false;

        /// <summary>Active filter preset: "none","cinematic","vintage","vivid","noir","warm","cool","hdr-pop","sepia","pastel","cyberpunk","drama","soft-glow","sharp-hd","retrogame","teal-orange","custom".</summary>
        public string ActiveFilterPreset { get; set; } = "none";

        /// <summary>Brightness adjustment (-1.0 dark to 1.0 bright). Only used when preset is "custom".</summary>
        public double FilterBrightness
        {
            get => _filterBrightness;
            set => _filterBrightness = Math.Clamp(value, -1.0, 1.0);
        }
        private double _filterBrightness = 0.0;

        /// <summary>Contrast multiplier (0.0 flat to 3.0 extreme). Only used when preset is "custom".</summary>
        public double FilterContrast
        {
            get => _filterContrast;
            set => _filterContrast = Math.Clamp(value, 0.0, 3.0);
        }
        private double _filterContrast = 1.0;

        /// <summary>Saturation multiplier (0.0 grayscale to 3.0 vivid). Only used when preset is "custom".</summary>
        public double FilterSaturation
        {
            get => _filterSaturation;
            set => _filterSaturation = Math.Clamp(value, 0.0, 3.0);
        }
        private double _filterSaturation = 1.0;

        /// <summary>Gamma correction (0.1 dark to 10.0 bright). Only used when preset is "custom".</summary>
        public double FilterGamma
        {
            get => _filterGamma;
            set => _filterGamma = Math.Clamp(value, 0.1, 10.0);
        }
        private double _filterGamma = 1.0;

        /// <summary>Sharpness amount for unsharp mask (0.0 off to 5.0 extreme). Only used when preset is "custom".</summary>
        public double FilterSharpness
        {
            get => _filterSharpness;
            set => _filterSharpness = Math.Clamp(value, 0.0, 5.0);
        }
        private double _filterSharpness = 0.0;

        /// <summary>Color temperature in Kelvin (1000 warm to 15000 cool). Only used when preset is "custom".</summary>
        public int FilterColorTemperature
        {
            get => _filterColorTemperature;
            set => _filterColorTemperature = Math.Clamp(value, 1000, 15000);
        }
        private int _filterColorTemperature = 6500;

        /// <summary>Vignette strength (0.0 off to 5.0 heavy). Only used when preset is "custom".</summary>
        public double FilterVignette
        {
            get => _filterVignette;
            set => _filterVignette = Math.Clamp(value, 0.0, 5.0);
        }
        private double _filterVignette = 0.0;

        /// <summary>Film grain noise amount (0 off to 100 heavy). Only used when preset is "custom".</summary>
        public int FilterFilmGrain
        {
            get => _filterFilmGrain;
            set => _filterFilmGrain = Math.Clamp(value, 0, 100);
        }
        private int _filterFilmGrain = 0;

        /// <summary>Denoise strength via hqdn3d (0.0 off to 25.0 heavy). Only used when preset is "custom".</summary>
        public double FilterDenoise
        {
            get => _filterDenoise;
            set => _filterDenoise = Math.Clamp(value, 0.0, 25.0);
        }
        private double _filterDenoise = 0.0;

        /// <summary>Path to a .cube LUT file for color grading (empty = disabled). Only used when preset is "custom".</summary>
        public string FilterLutPath { get; set; } = "";

        // ── Denoise prefilter (v1.8.2 — Netflix lesson: denoise before encode/upscale) ──

        /// <summary>
        /// Enable a dedicated denoise pass on the source BEFORE upscaling/encoding.
        /// Independent of <see cref="EnableVideoFilters"/> (the camera-style system):
        /// cleaning compression artifacts first improves SR reconstruction and lowers
        /// the output bitrate (you don't spend bits encoding noise).
        /// </summary>
        public bool EnableDenoisePrefilter { get; set; } = false;

        /// <summary>Denoise engine: "hqdn3d" (fast, default) or "nlmeans" (higher quality, much slower).</summary>
        public string DenoisePrefilterMethod { get; set; } = "hqdn3d";

        /// <summary>Denoise strength (0.0 off … 10.0 heavy). Mapped to hqdn3d / nlmeans parameters.</summary>
        public double DenoisePrefilterStrength
        {
            get => _denoisePrefilterStrength;
            set => _denoisePrefilterStrength = Math.Clamp(value, 0.0, 10.0);
        }
        private double _denoisePrefilterStrength = 3.0;

        // ── Face Restoration (v1.6.1.7 — GFPGAN / CodeFormer) ────────────

        /// <summary>Enable AI face restoration for low-quality / old content.</summary>
        public bool EnableFaceRestore { get; set; } = false;

        /// <summary>Face-restore model ID: "gfpgan-v1.4" or "codeformer".</summary>
        public string FaceRestoreModel { get; set; } = "gfpgan-v1.4";

        // ── Object Masking (discussion #11) ──────────────────────────────
        //
        // Covers detected objects during playback. Requested so a dog stops reacting to
        // dogs and cats on screen, which is why the defaults name the animal group and a
        // filled box rather than something subtler.

        /// <summary>Cover detected objects during real-time playback. Off by default: it needs a detection model the user imports themselves.</summary>
        public bool EnableObjectMasking { get; set; } = false;

        /// <summary>
        /// Detection model id, imported through the normal model path. Empty by default,
        /// because none is bundled - every catalog entry carries a verified sha256 pin and
        /// inventing one for an unhashed model would break that guarantee.
        /// </summary>
        public string ObjectMaskModel { get; set; } = "";

        /// <summary>Comma-separated COCO class names, or "animals" for the whole group.</summary>
        public string ObjectMaskClasses { get; set; } = "animals";

        /// <summary>"box" fills the region with a solid colour; "blur" obscures it while keeping motion.</summary>
        public string ObjectMaskMode { get; set; } = "box";

        /// <summary>
        /// Pixels added around each detection. Not cosmetic: a detector's box hugs the
        /// animal, and the ears and tail sticking out of a tight box set a dog off just as
        /// well as the whole animal.
        /// </summary>
        public int ObjectMaskPadding
        {
            get => _objectMaskPadding;
            set => _objectMaskPadding = Math.Clamp(value, 0, 200);
        }
        private int _objectMaskPadding = 12;

        /// <summary>Minimum detection score (0.05-0.95). Lower catches more and false-positives more.</summary>
        public double ObjectMaskConfidence
        {
            get => _objectMaskConfidence;
            set => _objectMaskConfidence = Math.Clamp(value, 0.05, 0.95);
        }
        private double _objectMaskConfidence = 0.35;

        // ── Version Tracking ─────────────────────────────────────────────

        /// <summary>Current plugin version string for webhook payloads and diagnostics.</summary>
        public string PluginVersion { get; set; } = "1.8.3.44";
    }

    /// <summary>Empty fields use the general setting; the model "auto" picks one per film.</summary>
    public sealed class LibraryScanProfile
    {
        public string LibraryId { get; set; } = "";
        public string Model { get; set; } = "";
        public string QualityLevel { get; set; } = "";
    }
}
