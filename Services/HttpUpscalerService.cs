using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>
    /// HTTP-based upscaler service that communicates with the AI Upscaler Docker container.
    /// v1.5.5.7 - Health caching, retry logic for all endpoints, multi-GPU support.
    /// </summary>
    public class HttpUpscalerService : IDisposable
    {
        private readonly IHttpClientFactory? _httpClientFactory;
        private readonly HttpClient _fallbackClient;
        private readonly ILogger<HttpUpscalerService> _logger;
        private volatile bool _disposed;

        // Health check cache (30 seconds) with thread-safety lock
        private bool? _cachedHealthResult;
        private DateTime _healthCacheExpiry = DateTime.MinValue;
        private static readonly TimeSpan HealthCacheDuration = TimeSpan.FromSeconds(30);
        private readonly object _healthLock = new();

        /// <summary>
        /// How often a BUSY AI service (HTTP 429 / 503) is waited out per frame. Separate from the
        /// error retries: "every slot is taken right now" and "circuit breaker cooling down for 10s"
        /// are not failures, and a library job aborts on the first frame the service rejects.
        /// </summary>
        internal const int MaxBusyRetries = 6;
        private static readonly TimeSpan MinBusyWait = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan MaxBusyWait = TimeSpan.FromSeconds(15);

        /// <summary>Seam for the retry waits so tests do not sleep for real.</summary>
        internal Func<TimeSpan, CancellationToken, Task> DelayAsync { get; set; } = Task.Delay;

        private static bool IsBusy(System.Net.HttpStatusCode status) =>
            status == System.Net.HttpStatusCode.TooManyRequests || status == System.Net.HttpStatusCode.ServiceUnavailable;

        /// <summary>
        /// How long to wait before retrying a busy service: the service's own Retry-After (the
        /// circuit breaker sends 10) clamped to 1-15s, else 1, 2, 4, 8, 8, 8s.
        /// </summary>
        internal static TimeSpan BusyWait(HttpResponseMessage response, int busyRetry)
        {
            var retryAfter = response.Headers.RetryAfter;
            TimeSpan? requested = retryAfter?.Delta
                ?? (retryAfter?.Date is { } at ? at - DateTimeOffset.UtcNow : null);
            var wait = requested ?? TimeSpan.FromSeconds(Math.Min(8, 1 << Math.Max(0, busyRetry - 1)));
            return wait < MinBusyWait ? MinBusyWait : wait > MaxBusyWait ? MaxBusyWait : wait;
        }

        /// <summary>
        /// Send one frame, waiting out a busy service like <see cref="UpscaleImageAsync"/> does. The
        /// HDR, multi-frame and piped paths post on their own, and a single 429 used to abort a film
        /// hours into the job. The request is built per attempt; a client timeout is reported as
        /// one instead of looking like the user cancelled.
        /// </summary>
        internal static async Task<HttpResponseMessage> PostWhenFreeAsync(
            HttpClient client, string url, Func<HttpContent> createContent, ILogger logger,
            CancellationToken cancellationToken, Func<TimeSpan, CancellationToken, Task>? delay = null)
        {
            for (var busyRetry = 1; ; busyRetry++)
            {
                HttpResponseMessage response;
                try
                {
                    using var content = createContent();
                    response = await client.PostAsync(url, content, cancellationToken);
                }
                catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new TimeoutException("The AI service did not answer in time.", ex);
                }

                if (!IsBusy(response.StatusCode) || busyRetry > MaxBusyRetries) return response;
                var wait = BusyWait(response, busyRetry);
                logger.LogWarning("AI service is busy (HTTP {StatusCode}); waiting {Wait:F0}s before retry {Retry}/{Max}",
                    (int)response.StatusCode, wait.TotalSeconds, busyRetry, MaxBusyRetries);
                response.Dispose();
                await (delay ?? Task.Delay)(wait, cancellationToken);
            }
        }

        /// <summary>
        /// Invalidate the health check cache so the next call does a fresh check.
        /// Call this when the AI Service URL changes or before explicit Test Connection.
        /// </summary>
        public void InvalidateHealthCache()
        {
            lock (_healthLock)
            {
                _cachedHealthResult = null;
                _healthCacheExpiry = DateTime.MinValue;
            }
            _logger.LogDebug("Health cache invalidated");
        }

        public HttpUpscalerService(ILogger<HttpUpscalerService> logger, IHttpClientFactory? httpClientFactory = null)
        {
            _logger = logger;
            _httpClientFactory = httpClientFactory;

            // Fallback HttpClient if IHttpClientFactory is not available
            _fallbackClient = new HttpClient(new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(5), // DNS refresh
                MaxConnectionsPerServer = 10
            })
            {
                Timeout = TimeSpan.FromMinutes(5)
            };

            _logger.LogInformation("HttpUpscalerService v{Version} initialized", Plugin.BuildVersion);
        }

        private HttpClient GetClient()
        {
            if (_httpClientFactory != null)
            {
                return _httpClientFactory.CreateClient("AiUpscaler");
            }
            return _fallbackClient;
        }

        /// <summary>
        /// v1.8.3.22 - the 570s client registered for model downloads in v1.8.2 and then
        /// never used. /models/download is synchronous server-side and a first download runs
        /// to ~380 MB, so the 120s default aborted with a TaskCanceledException - which the
        /// retry loop reads as a cancellation and breaks on without retrying. Larger models
        /// could therefore never be fetched for the first time at all.
        /// </summary>
        private HttpClient GetDownloadClient()
        {
            if (_httpClientFactory != null)
            {
                return _httpClientFactory.CreateClient("AiUpscalerDownload");
            }
            return _fallbackClient;
        }

        private string GetServiceUrl()
        {
            var config = Plugin.Instance?.Configuration;
            var url = config?.AiServiceUrl ?? "http://localhost:5000";
            if (url.Contains('\n') || url.Contains('\r') || url.Contains('\t') ||
                !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (uri.Scheme != "http" && uri.Scheme != "https"))
            {
                _logger.LogWarning("Invalid AiServiceUrl in config, falling back to default");
                return "http://localhost:5000";
            }

            // Note: localhost/private IPs are intentionally ALLOWED for AiServiceUrl
            // because the Docker AI service typically runs on the same host or LAN.
            // This is different from webhooks which are user-supplied external URLs.
            return url.TrimEnd('/');
        }

        /// <summary>
        /// Check if the AI service is available and healthy.
        /// </summary>
        public async Task<bool> IsServiceAvailableAsync(CancellationToken cancellationToken = default)
        {
            // Return cached result if still valid (thread-safe read)
            lock (_healthLock)
            {
                if (_cachedHealthResult.HasValue && DateTime.UtcNow < _healthCacheExpiry)
                {
                    return _cachedHealthResult.Value;
                }
            }

            var baseUrl = GetServiceUrl();
            bool result = false;
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(TimeSpan.FromSeconds(10));
                using var response = await GetClient().GetAsync($"{baseUrl}/health", cts.Token);
                if (response.IsSuccessStatusCode)
                {
                    _logger.LogDebug("AI Service health check OK at {Url}", baseUrl);
                    result = true;
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug("AI Service health check failed at {Url}: {Message}", baseUrl, ex.Message);
            }

            lock (_healthLock)
            {
                _cachedHealthResult = result;
                _healthCacheExpiry = DateTime.UtcNow + HealthCacheDuration;
            }
            return result;
        }

        /// <summary>
        /// Get the current status of the AI service.
        /// </summary>
        public async Task<ServiceStatus?> GetServiceStatusAsync(CancellationToken cancellationToken = default)
        {
            var baseUrl = GetServiceUrl();
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(TimeSpan.FromSeconds(10));
                using var response = await GetClient().GetAsync($"{baseUrl}/status", cts.Token);
                if (response.IsSuccessStatusCode)
                {
                    var content = await response.Content.ReadAsStringAsync(cts.Token);
                    return JsonSerializer.Deserialize<ServiceStatus>(content, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to get AI service status from {Url}", baseUrl);
            }
            return null;
        }

        private readonly SemaphoreSlim _modelLoadSemaphore = new(1, 1);
        // The model last seen active, and when. Guarded by _modelLoadSemaphore.
        private string? _confirmedModel;
        private DateTime _confirmedAt;
        private static readonly TimeSpan ConfirmedModelGrace = TimeSpan.FromMinutes(2);

        private bool Confirm(string model)
        {
            _confirmedModel = model;
            _confirmedAt = DateTime.UtcNow;
            return true;
        }

        /// <summary>
        /// Ensure the specified model is downloaded and loaded on the AI service.
        /// Skips if the model is already the active model. Thread-safe via SemaphoreSlim.
        /// </summary>
        public async Task<bool> EnsureModelLoadedAsync(string modelName, CancellationToken cancellationToken = default)
        {
            await _modelLoadSemaphore.WaitAsync(cancellationToken);
            try
            {
                // A restart or another client can change the active model between calls.
                // Recheck inside the lock so queued callers see any preceding load.
                var status = await GetServiceStatusAsync(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (status?.CurrentModel == modelName)
                {
                    return Confirm(modelName);
                }
                if (status == null && _confirmedModel == modelName &&
                    DateTime.UtcNow - _confirmedAt < ConfirmedModelGrace)
                {
                    // No answer is not "another model": a busy service misses a status call, and
                    // reloading then rebuilds the session under every frame still in flight. If the
                    // model really is gone, the upscale request itself says so.
                    return true;
                }

                _logger.LogInformation("Switching AI model to: {Model}", modelName);

                // Download model if needed (idempotent — skips if already downloaded)
                var downloaded = await DownloadModelAsync(modelName, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (!downloaded)
                {
                    _logger.LogWarning("Failed to download model {Model}, attempting load anyway", modelName);
                }

                // Load the model
                var config = Plugin.Instance?.Configuration;
                var useGpu = config?.HardwareAcceleration ?? true;
                var gpuDeviceId = config?.GpuDeviceIndex ?? 0;

                var loaded = await LoadModelAsync(modelName, useGpu, gpuDeviceId, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (loaded)
                {
                    _logger.LogInformation("Model {Model} loaded successfully", modelName);
                    Confirm(modelName);
                }
                else
                {
                    _logger.LogError("Failed to load model {Model}", modelName);
                }

                return loaded;
            }
            finally
            {
                _modelLoadSemaphore.Release();
            }
        }

        /// <summary>
        /// Upscale an image using the AI service.
        /// </summary>
        public async Task<byte[]?> UpscaleImageAsync(byte[] imageData, int scale = 2, CancellationToken cancellationToken = default,
            bool requireSuccess = false)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (imageData == null || imageData.Length == 0)
            {
                _logger.LogWarning("UpscaleImageAsync called with empty image data");
                return null;
            }

            var baseUrl = GetServiceUrl();
            const int maxRetries = 2;
            Exception? lastFailure = null;
            int busyRetries = 0;

            for (int attempt = 0; attempt <= maxRetries; attempt++)
            {
                try
                {
                    using var content = new MultipartFormDataContent();

                    using var imageContent = new ByteArrayContent(imageData);
                    imageContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
                    content.Add(imageContent, "file", "frame.png");
                    content.Add(new StringContent(scale.ToString()), "scale");

                    if (attempt == 0)
                    {
                        _logger.LogDebug("Sending image ({Size} bytes) to AI service for {Scale}x upscaling", imageData.Length, scale);
                    }
                    else
                    {
                        _logger.LogDebug("Retry {Attempt}/{MaxRetries} for upscaling", attempt, maxRetries);
                    }

                    using var response = await GetClient().PostAsync($"{baseUrl}/upscale", content, cancellationToken);

                    if (response.IsSuccessStatusCode)
                    {
                        var result = await response.Content.ReadAsByteArrayAsync(cancellationToken);
                        if (result.Length == 0)
                            throw new InvalidDataException("Docker AI service returned an empty image (HTTP 200).");
                        _logger.LogDebug("Received upscaled image ({Size} bytes)", result.Length);
                        return result;
                    }
                    else
                    {
                        var error = await response.Content.ReadAsStringAsync(cancellationToken);
                        lastFailure = new HttpRequestException(
                            $"Docker AI service rejected upscaling (HTTP {(int)response.StatusCode}): {error}",
                            null, response.StatusCode);
                        if (IsBusy(response.StatusCode) && busyRetries < MaxBusyRetries)
                        {
                            // Busy / cooling down, not broken: wait it out. Does not use up the error retries.
                            busyRetries++;
                            var wait = BusyWait(response, busyRetries);
                            _logger.LogWarning(
                                "AI service is busy (HTTP {StatusCode}); waiting {Wait:F0}s before retry {Retry}/{Max}",
                                (int)response.StatusCode, wait.TotalSeconds, busyRetries, MaxBusyRetries);
                            await DelayAsync(wait, cancellationToken);
                            attempt--;
                            continue;
                        }
                        _logger.LogError("AI service upscaling failed: {StatusCode} - {Error}", response.StatusCode, error);
                        // Don't retry on 4xx client errors
                        if ((int)response.StatusCode < 500) break;
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException ex)
                {
                    lastFailure = new TimeoutException("Docker AI service upscaling request timed out.", ex);
                    _logger.LogWarning("Upscaling request was cancelled");
                    break; // Don't retry on cancellation
                }
                catch (HttpRequestException ex)
                {
                    lastFailure = ex;
                    _logger.LogError(ex, "HTTP error communicating with AI service at {Url} (attempt {Attempt})", baseUrl, attempt + 1);
                }
                catch (Exception ex)
                {
                    lastFailure = ex;
                    _logger.LogError(ex, "Unexpected error during upscaling");
                    break;
                }

                if (attempt < maxRetries)
                {
                    // Exponential backoff: 1s, 2s
                    await DelayAsync(TimeSpan.FromSeconds(1 << attempt), cancellationToken);
                }
            }

            if (requireSuccess)
                throw lastFailure ?? new InvalidDataException("Docker AI service returned no image.");
            return null;
        }

        /// <summary>
        /// Request the AI service to download a model.
        /// Retries once on transient network errors with a 2-second back-off.
        /// </summary>
        public async Task<bool> DownloadModelAsync(string modelName, CancellationToken cancellationToken = default)
        {
            var baseUrl = GetServiceUrl();
            const int maxRetries = 1;
            for (int attempt = 0; attempt <= maxRetries; attempt++)
            {
                try
                {
                    using var content = new MultipartFormDataContent();
                    content.Add(new StringContent(modelName), "model_name");
                    using var response = await GetDownloadClient()
                        .PostAsync($"{baseUrl}/models/download", content, cancellationToken);
                    if (response.IsSuccessStatusCode) return true;
                    // Don't retry on 4xx client errors
                    if ((int)response.StatusCode < 500) return false;
                }
                catch (TaskCanceledException)
                {
                    break;
                }
                catch (HttpRequestException ex)
                {
                    _logger.LogWarning(ex, "Transient error downloading model {Model} (attempt {Attempt})", modelName, attempt + 1);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to download model {Model}", modelName);
                    return false;
                }

                if (attempt < maxRetries)
                    await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }

            _logger.LogError("All attempts to download model {Model} failed", modelName);
            return false;
        }

        /// <summary>
        /// Request the AI service to load a model.
        /// Retries once on transient network errors with a 2-second back-off.
        /// </summary>
        public async Task<bool> LoadModelAsync(string modelName, bool useGpu = true, int gpuDeviceId = 0, CancellationToken cancellationToken = default)
        {
            var baseUrl = GetServiceUrl();
            const int maxRetries = 1;
            for (int attempt = 0; attempt <= maxRetries; attempt++)
            {
                try
                {
                    using var content = new MultipartFormDataContent();
                    content.Add(new StringContent(modelName), "model_name");
                    content.Add(new StringContent(useGpu.ToString().ToLower()), "use_gpu");
                    content.Add(new StringContent(gpuDeviceId.ToString()), "gpu_device_id");
                    using var response = await GetClient().PostAsync($"{baseUrl}/models/load", content, cancellationToken);
                    if (response.IsSuccessStatusCode) return true;
                    if ((int)response.StatusCode < 500) return false;
                }
                catch (TaskCanceledException)
                {
                    break;
                }
                catch (HttpRequestException ex)
                {
                    _logger.LogWarning(ex, "Transient error loading model {Model} (attempt {Attempt})", modelName, attempt + 1);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to load model {Model}", modelName);
                    return false;
                }

                if (attempt < maxRetries)
                    await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }

            _logger.LogError("All attempts to load model {Model} failed", modelName);
            return false;
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _fallbackClient?.Dispose();
                _modelLoadSemaphore?.Dispose();
                _disposed = true;
            }
            GC.SuppressFinalize(this);
        }
    }

    /// <summary>
    /// AI service status response model.
    /// </summary>
    public class ServiceStatus
    {
        public string Status { get; set; } = string.Empty;
        [JsonPropertyName("current_model")]
        public string? CurrentModel { get; set; }
        [JsonPropertyName("available_providers")]
        public string[] AvailableProviders { get; set; } = Array.Empty<string>();

        [JsonPropertyName("using_gpu")]
        public bool UsingGpu { get; set; }

        [JsonPropertyName("loaded_models")]
        public string[] LoadedModels { get; set; } = Array.Empty<string>();

        [JsonPropertyName("processing_count")]
        public int ProcessingCount { get; set; }

        [JsonPropertyName("max_concurrent")]
        public int MaxConcurrent { get; set; }

        [JsonPropertyName("input_frames")]
        public int InputFrames { get; set; } = 1;
    }
}
