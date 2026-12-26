using System;
using System.Collections.Generic;
using System.Globalization;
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
        /// HDR and piped paths post on their own, and a single 429 used to abort a film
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

        internal Func<PluginConfiguration> Settings { get; set; } = () => Plugin.Instance?.Configuration ?? new PluginConfiguration();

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

        private (string Key, string? State, DateTime Until)? _tokenState;

        /// <summary>
        /// Whether the service accepts the plugin's token: "ok", "unset" (the service has none and
        /// refuses everyone), "missing" (none in the plugin settings), "wrong", or null when the
        /// service did not say. /health answers without a token and proves nothing.
        /// </summary>
        public async Task<string?> GetTokenStateAsync(CancellationToken cancellationToken = default)
        {
            var token = Plugin.Instance?.Configuration?.AiServiceApiToken;
            var url = GetServiceUrl();
            var key = url + "\n" + token;
            // The dashboard asks every few seconds; a changed address or token is checked at once.
            if (_tokenState is { } known && known.Key == key && DateTime.UtcNow < known.Until) return known.State;

            string? state = null;
            try
            {
                using var response = await GetClient().GetAsync(url + "/auth/tokens", cancellationToken);
                if (response.IsSuccessStatusCode) state = "ok";
                else if (response.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized)
                    state = DescribeTokenRefusal(await ServiceReply.DetailAsync(response, cancellationToken), token);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
                _logger.LogDebug("Token check failed: {Message}", ex.Message);
            }
            _tokenState = (key, state, DateTime.UtcNow.AddSeconds(15));
            return state;
        }

        internal static string DescribeTokenRefusal(string? detail, string? token) =>
            detail?.StartsWith("API_TOKEN not configured", StringComparison.Ordinal) == true ? "unset"
            : string.IsNullOrWhiteSpace(token) ? "missing" : "wrong";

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

        /// <summary>The service's own choice for its hardware as JSON, or null without an answer.</summary>
        public async Task<string?> GetRecommendationAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                return await GetClient().GetStringAsync($"{GetServiceUrl()}/recommend", timeout.Token);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                _logger.LogDebug("The AI service gave no recommendation: {Message}", ex.Message);
                return null;
            }
        }

        private readonly SemaphoreSlim _modelLoadSemaphore = new(1, 1);
        // The model last seen active, and when. Guarded by _modelLoadSemaphore.
        private string? _confirmedModel;
        private DateTime _confirmedAt;
        private static readonly TimeSpan ConfirmedModelGrace = TimeSpan.FromMinutes(2);

        private void Confirm(string model)
        {
            _confirmedModel = model;
            _confirmedAt = DateTime.UtcNow;
        }

        /// <summary>
        /// Download the model if needed and make it the active one. Thread-safe via SemaphoreSlim.
        /// Returns null when it is active, otherwise the reason: a refused token used to reach the
        /// user as "could not load model".
        /// </summary>
        public async Task<string?> EnsureModelAsync(string modelName, CancellationToken cancellationToken = default)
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
                    Confirm(modelName);
                    return null;
                }
                if (status == null && _confirmedModel == modelName &&
                    DateTime.UtcNow - _confirmedAt < ConfirmedModelGrace)
                {
                    // No answer is not "another model": a busy service misses a status call, and
                    // reloading then rebuilds the session under every frame still in flight. If the
                    // model really is gone, the upscale request itself says so.
                    return null;
                }

                _logger.LogInformation("Switching AI model to: {Model}", modelName);

                // Download model if needed (idempotent — skips if already downloaded)
                var downloadError = await DownloadModelAsync(modelName, cancellationToken);
                if (downloadError != null)
                {
                    _logger.LogWarning("Failed to download model {Model} ({Error}), attempting load anyway", modelName, downloadError);
                }

                // Load the model
                var config = Plugin.Instance?.Configuration;
                var useGpu = config?.HardwareAcceleration ?? true;
                var gpuDeviceId = config?.GpuDeviceIndex ?? 0;

                var loadError = await LoadModelAsync(modelName, useGpu, gpuDeviceId, cancellationToken);
                if (loadError == null)
                {
                    _logger.LogInformation("Model {Model} loaded successfully", modelName);
                    Confirm(modelName);
                    return null;
                }

                _logger.LogError("Failed to load model {Model}: {Error}", modelName, loadError);
                // Without the file the load only reports that it is missing; the download knows why.
                return downloadError ?? loadError;
            }
            finally
            {
                _modelLoadSemaphore.Release();
            }
        }

        /// <summary>The first of the models that can be made active, or the reason why none can.</summary>
        public async Task<(string? Model, string? Error)> EnsureAnyModelAsync(IEnumerable<string> models, CancellationToken cancellationToken)
        {
            string? firstError = null;
            foreach (var model in models)
            {
                string? error;
                try { error = await EnsureModelAsync(model, cancellationToken); }
                catch (Exception ex) when (ex is not OperationCanceledException) { error = ex.Message; }
                if (error == null) return (model, null);
                _logger.LogWarning("Model {Model} could not be loaded: {Error}", model, error);
                firstError ??= $"{model}: {error}";
            }
            return (null, firstError ?? "no usable model is selected");
        }

        /// <summary>
        /// Upscale an image using the AI service.
        /// </summary>
        public async Task<byte[]?> UpscaleImageAsync(byte[] imageData, int scale = 2, CancellationToken cancellationToken = default,
            bool requireSuccess = false, bool unpacked = false)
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
                    // Only the frames of a film come unpacked. The service loads the face model by itself.
                    var config = Settings();
                    if (unpacked && config.EnableFaceRestore) content.Add(new StringContent(config.FaceRestoreModel), "faces");

                    if (attempt == 0)
                    {
                        _logger.LogDebug("Sending image ({Size} bytes) to AI service for {Scale}x upscaling", imageData.Length, scale);
                    }
                    else
                    {
                        _logger.LogDebug("Retry {Attempt}/{MaxRetries} for upscaling", attempt, maxRetries);
                    }

                    using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/upscale") { Content = content };
                    if (unpacked) request.Headers.Accept.ParseAdd("image/bmp, image/png");
                    using var response = await GetClient().SendAsync(request, cancellationToken);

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

        /// <summary>Let the AI service download a model. Returns null, or what went wrong.</summary>
        public Task<string?> DownloadModelAsync(string modelName, CancellationToken cancellationToken = default)
            => PostModelRequestAsync(GetDownloadClient(), "/models/download", cancellationToken, ("model_name", modelName));

        /// <summary>Let the AI service load a model. Returns null, or what went wrong.</summary>
        public Task<string?> LoadModelAsync(string modelName, bool useGpu = true, int gpuDeviceId = 0, CancellationToken cancellationToken = default)
            => PostModelRequestAsync(GetClient(), "/models/load", cancellationToken, ("model_name", modelName),
                ("use_gpu", useGpu ? "true" : "false"), ("gpu_device_id", gpuDeviceId.ToString(CultureInfo.InvariantCulture)));

        /// <summary>
        /// Download the face model before a film needs it: a frame may take two minutes, the first
        /// download of 340 MB can take longer. Returns null when it is there or not wanted.
        /// </summary>
        public async Task<string?> PrepareFaceModelAsync(CancellationToken cancellationToken)
        {
            var config = Settings();
            return config.EnableFaceRestore ? await DownloadModelAsync(config.FaceRestoreModel, cancellationToken) : null;
        }

        /// <summary>Post a model request and repeat it once after a transient error.</summary>
        private async Task<string?> PostModelRequestAsync(HttpClient client, string path, CancellationToken cancellationToken,
            params (string Name, string Value)[] fields)
        {
            var url = GetServiceUrl() + path;
            for (var attempt = 1; ; attempt++)
            {
                string error;
                try
                {
                    using var content = new MultipartFormDataContent();
                    foreach (var (name, value) in fields) content.Add(new StringContent(value), name);
                    using var response = await client.PostAsync(url, content, cancellationToken);
                    if (response.IsSuccessStatusCode) return null;
                    error = await ServiceReply.DescribeAsync(response, cancellationToken);
                    // Asking again does not change a 4xx answer.
                    if ((int)response.StatusCode < 500) return error;
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    return "the AI service did not answer in time";
                }
                catch (HttpRequestException ex)
                {
                    error = ex.Message;
                }

                _logger.LogWarning("AI service request {Path} failed (attempt {Attempt}): {Error}", path, attempt, error);
                if (attempt == 2) return error;
                await DelayAsync(TimeSpan.FromSeconds(2), cancellationToken);
            }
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

        [JsonPropertyName("processing_count")]
        public int ProcessingCount { get; set; }

        [JsonPropertyName("max_concurrent")]
        public int MaxConcurrent { get; set; }

    }
}
