using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using RichardSzalay.MockHttp;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services
{
    /// <summary>
    /// Unit tests for HttpUpscalerService.
    /// Uses MockHttp to avoid real HTTP calls and Moq for ILogger.
    /// </summary>
    public class HttpUpscalerServiceTests : IDisposable
    {
        private readonly Mock<ILogger<JellyfinUpscalerPlugin.Services.HttpUpscalerService>> _loggerMock;

        public HttpUpscalerServiceTests()
        {
            _loggerMock = new Mock<ILogger<JellyfinUpscalerPlugin.Services.HttpUpscalerService>>();
        }

        // Helper: create a service backed by the provided HttpClient via an IHttpClientFactory mock
        private JellyfinUpscalerPlugin.Services.HttpUpscalerService CreateService(HttpClient? httpClient = null)
        {
            if (httpClient == null)
            {
                return new JellyfinUpscalerPlugin.Services.HttpUpscalerService(_loggerMock.Object);
            }

            var factoryMock = new Mock<IHttpClientFactory>();
            factoryMock.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(httpClient);
            return new JellyfinUpscalerPlugin.Services.HttpUpscalerService(_loggerMock.Object, factoryMock.Object);
        }

        // ── GetServiceUrl (tested indirectly) ─────────────────────────────────────

        [Theory]
        [InlineData(HttpStatusCode.OK, true)]
        [InlineData(HttpStatusCode.ServiceUnavailable, false)]
        public async Task IsServiceAvailableAsync_UsesDefaultUrl_WhenPluginInstanceIsNull(
            HttpStatusCode status, bool expected)
        {
            // Verify the default URL without depending on services running on the test host.
            using var mockHttp = new MockHttpMessageHandler();
            var matcher = mockHttp.When(HttpMethod.Get, "http://localhost:5000/health")
                .Respond(status);
            using var client = mockHttp.ToHttpClient();
            using var service = CreateService(client);

            var result = await service.IsServiceAvailableAsync();

            result.Should().Be(expected);
            mockHttp.GetMatchCount(matcher).Should().Be(1);
        }

        // ── UpscaleImageAsync ──────────────────────────────────────────────────────

        [Fact]
        public async Task UpscaleImageAsync_ReturnsNull_WhenImageDataIsEmpty()
        {
            using var service = CreateService();

            var result = await service.UpscaleImageAsync(Array.Empty<byte>());

            result.Should().BeNull();
        }

        [Fact]
        public async Task UpscaleImageAsync_ReturnsNull_WhenImageDataIsNull()
        {
            using var service = CreateService();

#pragma warning disable CS8625 // intentional null for test
            var result = await service.UpscaleImageAsync(null!);
#pragma warning restore CS8625

            result.Should().BeNull();
        }

        [Fact]
        public async Task UpscaleImageAsync_RetriesOnHttpRequestException_AndMakesThreeAttempts()
        {
            // maxRetries = 2, so total attempts = 3 (attempt 0, 1, 2)
            var mockHttp = new MockHttpMessageHandler();
            var matcher = mockHttp.When("http://localhost:5000/upscale")
                                  .Throw(new HttpRequestException("Connection refused"));

            using var httpClient = mockHttp.ToHttpClient();
            using var service = CreateService(httpClient);
            service.DelayAsync = (_, _) => Task.CompletedTask;

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var imageData = new byte[] { 0xFF, 0xD8, 0xFF };

            var result = await service.UpscaleImageAsync(imageData, 2, cts.Token);

            result.Should().BeNull("all retries exhausted with HttpRequestException");
            mockHttp.GetMatchCount(matcher).Should().Be(3);
        }

        [Fact]
        public async Task UpscaleImageAsync_DoesNotRetry_WhenCancelled()
        {
            var mockHttp = new MockHttpMessageHandler();
            var matcher = mockHttp.When("http://localhost:5000/upscale")
                                  .Throw(new TaskCanceledException("cancelled"));

            using var httpClient = mockHttp.ToHttpClient();
            using var service = CreateService(httpClient);

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var imageData = new byte[] { 0x01, 0x02, 0x03 };

            var result = await service.UpscaleImageAsync(imageData, 2, cts.Token);

            result.Should().BeNull();
            // TaskCanceledException breaks out of the retry loop immediately
            mockHttp.GetMatchCount(matcher).Should().Be(1);
        }

        // ── DownloadModelAsync ─────────────────────────────────────────────────────

        [Fact]
        public async Task UpscaleImageAsync_StrictModePreservesHttpStatusAndErrorDetail()
        {
            using var mockHttp = new MockHttpMessageHandler();
            var matcher = mockHttp.When("http://localhost:5000/upscale")
                .Respond(HttpStatusCode.TooManyRequests, "application/json", "{\"detail\":\"GPU queue is full\"}");
            using var client = mockHttp.ToHttpClient();
            using var service = CreateService(client);

            service.DelayAsync = (_, _) => Task.CompletedTask; // do not really wait out the busy retries

            var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
                service.UpscaleImageAsync(new byte[] { 1 }, requireSuccess: true));

            // A service that stays busy past the bounded retries still surfaces its status and detail.
            Assert.Equal(HttpStatusCode.TooManyRequests, error.StatusCode);
            Assert.Contains("GPU queue is full", error.Message);
            Assert.Equal(1 + JellyfinUpscalerPlugin.Services.HttpUpscalerService.MaxBusyRetries, mockHttp.GetMatchCount(matcher));
        }

        // -- Busy service (HTTP 429 / 503) must be waited out, not turned into a failed frame --
        // Library jobs abort on the FIRST frame the AI service rejects (no local-resize fallback any
        // more). A 429 only means "every slot is taken right now" and a 503 "circuit breaker cooling
        // down" (Retry-After: 10): both pass, so one of them must not cost the whole movie.

        [Theory]
        [InlineData(HttpStatusCode.TooManyRequests)]
        [InlineData(HttpStatusCode.ServiceUnavailable)]
        public async Task UpscaleImageAsync_WaitsOutABusyService_AndSucceeds(HttpStatusCode busy)
        {
            var upscaled = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
            int calls = 0;
            using var mockHttp = new MockHttpMessageHandler();
            mockHttp.When("http://localhost:5000/upscale").Respond(_ =>
                ++calls <= 3
                    ? new HttpResponseMessage(busy) { Content = new StringContent("busy") }
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(upscaled) });
            using var client = mockHttp.ToHttpClient();
            using var service = CreateService(client);
            var waits = new System.Collections.Generic.List<TimeSpan>();
            service.DelayAsync = (d, _) => { waits.Add(d); return Task.CompletedTask; };

            var result = await service.UpscaleImageAsync(new byte[] { 1 }, requireSuccess: true);

            Assert.Equal(upscaled, result);
            Assert.Equal(4, calls);
            Assert.Equal(3, waits.Count);
            Assert.All(waits, w => Assert.InRange(w, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(15)));
        }

        [Fact]
        public async Task UpscaleImageAsync_HonoursRetryAfterFromABusyService()
        {
            int calls = 0;
            using var mockHttp = new MockHttpMessageHandler();
            mockHttp.When("http://localhost:5000/upscale").Respond(_ =>
            {
                if (++calls > 1)
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 1 }) };
                var r = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(10));
                return r;
            });
            using var client = mockHttp.ToHttpClient();
            using var service = CreateService(client);
            var waits = new System.Collections.Generic.List<TimeSpan>();
            service.DelayAsync = (d, _) => { waits.Add(d); return Task.CompletedTask; };

            await service.UpscaleImageAsync(new byte[] { 1 }, requireSuccess: true);

            // The circuit breaker cools down for 10s: waiting the default 1s would burn a retry for nothing.
            Assert.Equal(new[] { TimeSpan.FromSeconds(10) }, waits);
        }

        [Fact]
        public async Task UpscaleImageAsync_CapsAnAbsurdRetryAfter()
        {
            int calls = 0;
            using var mockHttp = new MockHttpMessageHandler();
            mockHttp.When("http://localhost:5000/upscale").Respond(_ =>
            {
                if (++calls > 1)
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 1 }) };
                var r = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromHours(6));
                return r;
            });
            using var client = mockHttp.ToHttpClient();
            using var service = CreateService(client);
            var waits = new System.Collections.Generic.List<TimeSpan>();
            service.DelayAsync = (d, _) => { waits.Add(d); return Task.CompletedTask; };

            await service.UpscaleImageAsync(new byte[] { 1 }, requireSuccess: true);

            Assert.Equal(TimeSpan.FromSeconds(15), Assert.Single(waits));
        }

        [Fact]
        public async Task UpscaleImageAsync_BusyWaitsDoNotConsumeTheErrorRetryBudget()
        {
            // Busy a few times, then a genuine 500 must still get its own normal retries.
            var sequence = new System.Collections.Generic.Queue<HttpStatusCode>(new[]
            {
                HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests,
                HttpStatusCode.InternalServerError, HttpStatusCode.InternalServerError, HttpStatusCode.InternalServerError,
            });
            using var mockHttp = new MockHttpMessageHandler();
            var matcher = mockHttp.When("http://localhost:5000/upscale").Respond(_ =>
                new HttpResponseMessage(sequence.Count > 0 ? sequence.Dequeue() : HttpStatusCode.InternalServerError));
            using var client = mockHttp.ToHttpClient();
            using var service = CreateService(client);
            service.DelayAsync = (_, _) => Task.CompletedTask;

            await Assert.ThrowsAsync<HttpRequestException>(() =>
                service.UpscaleImageAsync(new byte[] { 1 }, requireSuccess: true));

            Assert.Equal(2 + 3, mockHttp.GetMatchCount(matcher)); // 2 busy + (1 + 2 error retries)
        }

        [Fact]
        public async Task UpscaleImageAsync_RealClientErrorsAreStillNotRetried()
        {
            using var mockHttp = new MockHttpMessageHandler();
            var matcher = mockHttp.When("http://localhost:5000/upscale")
                .Respond(HttpStatusCode.BadRequest, "application/json", "{\"detail\":\"No model loaded\"}");
            using var client = mockHttp.ToHttpClient();
            using var service = CreateService(client);
            service.DelayAsync = (_, _) => Task.CompletedTask;

            var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
                service.UpscaleImageAsync(new byte[] { 1 }, requireSuccess: true));

            Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
            Assert.Equal(1, mockHttp.GetMatchCount(matcher));
        }

        [Fact]
        public async Task UpscaleImageAsync_CancellationDuringABusyWaitStopsTheJob()
        {
            using var cts = new CancellationTokenSource();
            using var mockHttp = new MockHttpMessageHandler();
            var matcher = mockHttp.When("http://localhost:5000/upscale").Respond(HttpStatusCode.TooManyRequests);
            using var client = mockHttp.ToHttpClient();
            using var service = CreateService(client);
            service.DelayAsync = (_, ct) => { cts.Cancel(); ct.ThrowIfCancellationRequested(); return Task.CompletedTask; };

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                service.UpscaleImageAsync(new byte[] { 1 }, cancellationToken: cts.Token));

            Assert.Equal(1, mockHttp.GetMatchCount(matcher));
        }

        [Fact]
        public async Task UpscaleImageAsync_StrictModeRejectsEmptySuccessResponse()
        {
            using var mockHttp = new MockHttpMessageHandler();
            mockHttp.When("http://localhost:5000/upscale").Respond(HttpStatusCode.OK);
            using var client = mockHttp.ToHttpClient();
            using var service = CreateService(client);

            await Assert.ThrowsAsync<System.IO.InvalidDataException>(() =>
                service.UpscaleImageAsync(new byte[] { 1 }, requireSuccess: true));
        }

        [Fact]
        public async Task UpscaleImageAsync_UserCancellationPropagatesWithoutRetryOrFallback()
        {
            using var cancelled = new CancellationTokenSource();
            using var mockHttp = new MockHttpMessageHandler();
            var matcher = mockHttp.When("http://localhost:5000/upscale").Respond(_ =>
            {
                cancelled.Cancel();
                throw new TaskCanceledException("user stopped job");
            });
            using var client = mockHttp.ToHttpClient();
            using var service = CreateService(client);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                service.UpscaleImageAsync(new byte[] { 1 }, cancellationToken: cancelled.Token));

            Assert.Equal(1, mockHttp.GetMatchCount(matcher));
        }

        [Fact]
        public async Task DownloadModelAsync_SaysWhy_AfterAllRetriesExhausted()
        {
            // maxRetries = 1 → 2 total attempts
            var mockHttp = new MockHttpMessageHandler();
            var matcher = mockHttp.When("http://localhost:5000/models/download")
                                  .Throw(new HttpRequestException("Network unreachable"));

            using var httpClient = mockHttp.ToHttpClient();
            using var service = CreateService(httpClient);
            service.DelayAsync = (_, _) => Task.CompletedTask;

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var error = await service.DownloadModelAsync("realesrgan-x4", cts.Token);

            error.Should().Be("Network unreachable");
            mockHttp.GetMatchCount(matcher).Should().Be(2);
        }

        [Fact]
        public async Task DownloadModelAsync_ReportsAClientError_WithoutRetry()
        {
            // 4xx client error → no retry, reported after 1 call
            var mockHttp = new MockHttpMessageHandler();
            var matcher = mockHttp.When("http://localhost:5000/models/download")
                                  .Respond(HttpStatusCode.BadRequest);

            using var httpClient = mockHttp.ToHttpClient();
            using var service = CreateService(httpClient);

            var error = await service.DownloadModelAsync("nonexistent-model");

            error.Should().Be("HTTP 400");
            mockHttp.GetMatchCount(matcher).Should().Be(1);
        }

        [Fact]
        public async Task EnsureModelLoadedAsync_ReloadsAfterServiceRestart_OnlyWhenNeeded()
        {
            using var mockHttp = new MockHttpMessageHandler();
            const string url = "http://localhost:5000";
            const string model = "realesrgan-x4";
            const string active = """{"current_model":"realesrgan-x4"}""";
            mockHttp.Expect(HttpMethod.Get, url + "/status").Respond("application/json", active);
            mockHttp.Expect(HttpMethod.Get, url + "/status")
                .Respond("application/json", """{"current_model":"fsrcnn-x2"}""");
            mockHttp.Expect(HttpMethod.Post, url + "/models/download").Respond(HttpStatusCode.OK);
            var load = mockHttp.Expect(HttpMethod.Post, url + "/models/load").Respond(HttpStatusCode.OK);
            mockHttp.Expect(HttpMethod.Get, url + "/status").Respond("application/json", active);
            using var client = mockHttp.ToHttpClient();
            using var service = CreateService(client);

            (await service.EnsureModelLoadedAsync(model)).Should().BeTrue();
            (await service.EnsureModelLoadedAsync(model)).Should().BeTrue();
            (await service.EnsureModelLoadedAsync(model)).Should().BeTrue();

            mockHttp.GetMatchCount(load).Should().Be(1);
            mockHttp.VerifyNoOutstandingExpectation();
        }

        [Theory]
        [InlineData(HttpStatusCode.Forbidden, """{"detail":"Invalid or missing API token"}""", "HTTP 403: Invalid or missing API token")]
        [InlineData(HttpStatusCode.NotFound, "", "HTTP 404")]
        [InlineData(HttpStatusCode.BadGateway, "<h1>Bad gateway</h1>", "HTTP 502: <h1>Bad gateway</h1>")]
        public async Task EnsureModelAsync_PassesOnWhatTheServiceSaid(HttpStatusCode status, string body, string expected)
        {
            // Users saw "could not load model" for a wrong token and had nowhere to look.
            using var mockHttp = new MockHttpMessageHandler();
            mockHttp.When("http://localhost:5000/status").Respond("application/json", "{}");
            mockHttp.When("http://localhost:5000/models/*").Respond(status, "application/json", body);
            using var client = mockHttp.ToHttpClient();
            using var service = CreateService(client);
            service.DelayAsync = (_, _) => Task.CompletedTask;

            (await service.EnsureModelAsync("fsrcnn-x2")).Should().Be(expected);
            (await service.EnsureModelLoadedAsync("fsrcnn-x2")).Should().BeFalse();
        }

        // ── LoadModelAsync ─────────────────────────────────────────────────────────

        [Fact]
        public async Task LoadModelAsync_SaysWhy_OnNetworkError()
        {
            var mockHttp = new MockHttpMessageHandler();
            mockHttp.When("http://localhost:5000/models/load")
                    .Throw(new HttpRequestException("Connection refused"));

            using var httpClient = mockHttp.ToHttpClient();
            using var service = CreateService(httpClient);
            service.DelayAsync = (_, _) => Task.CompletedTask;

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var error = await service.LoadModelAsync("realesrgan-x4", true, 0, cts.Token);

            error.Should().Be("Connection refused");
        }

        [Fact]
        public async Task LoadModelAsync_ReportsNothing_OnSuccess()
        {
            var mockHttp = new MockHttpMessageHandler();
            mockHttp.When("http://localhost:5000/models/load")
                    .Respond(HttpStatusCode.OK);

            using var httpClient = mockHttp.ToHttpClient();
            using var service = CreateService(httpClient);

            var error = await service.LoadModelAsync("realesrgan-x4", true, 0);

            error.Should().BeNull();
        }

        // ── IsServiceAvailableAsync — health caching ───────────────────────────────

        [Fact]
        public async Task IsServiceAvailableAsync_ReturnsCachedResult_WithinTtl()
        {
            var mockHttp = new MockHttpMessageHandler();
            var matcher = mockHttp.When("http://localhost:5000/health")
                                  .Respond(HttpStatusCode.OK);

            using var httpClient = mockHttp.ToHttpClient();
            using var service = CreateService(httpClient);

            var first = await service.IsServiceAvailableAsync();
            var second = await service.IsServiceAvailableAsync(); // should use cached result

            first.Should().BeTrue();
            second.Should().BeTrue();
            // Only one real HTTP call despite two invocations
            mockHttp.GetMatchCount(matcher).Should().Be(1);
        }

        [Fact]
        public async Task InvalidateHealthCache_ForcesFreshCheck_OnNextCall()
        {
            var mockHttp = new MockHttpMessageHandler();
            var matcher = mockHttp.When("http://localhost:5000/health")
                                  .Respond(HttpStatusCode.OK);

            using var httpClient = mockHttp.ToHttpClient();
            using var service = CreateService(httpClient);

            // Prime the cache
            await service.IsServiceAvailableAsync();

            // Invalidate — next call must re-hit the network
            service.InvalidateHealthCache();

            await service.IsServiceAvailableAsync();

            mockHttp.GetMatchCount(matcher).Should().Be(2);
        }

        public void Dispose() { }
    }
}
