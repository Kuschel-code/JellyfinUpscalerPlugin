using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using JellyfinUpscalerPlugin.Controllers;
using JellyfinUpscalerPlugin.Models;
using JellyfinUpscalerPlugin.Services;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Session;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RichardSzalay.MockHttp;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services;

/// <summary>
/// The Jobs tab only knew jobs that were running at that moment: a waiting film was invisible and
/// a failed one vanished without a word.
/// </summary>
public sealed class JobListTests : IDisposable
{
    private readonly MockHttpMessageHandler _http = new();
    private readonly List<SessionInfo> _sessions = new();
    private readonly Mock<ISessionManager> _sessionManager = new();
    private readonly Mock<ILibraryMonitor> _library = new();
    private readonly ProcessingQueue _queue = new(NullLogger<ProcessingQueue>.Instance);
    private readonly HttpClient _client;
    private readonly HttpUpscalerService _ai;
    private readonly UpscalerCore _core;
    private readonly VideoProcessor _processor;
    private readonly UpscalerService _worker;
    private readonly Mock<IHttpClientFactory> _factory = new();

    public JobListTests()
    {
        _client = _http.ToHttpClient();
        _factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(_client);
        _sessionManager.Setup(s => s.Sessions).Returns(() => _sessions.ToArray());
        var encoder = new Mock<IMediaEncoder>();
        encoder.Setup(e => e.EncoderPath).Returns("ffmpeg");
        encoder.Setup(e => e.ProbePath).Returns("ffprobe");
        _ai = new HttpUpscalerService(NullLogger<HttpUpscalerService>.Instance, _factory.Object)
        {
            DelayAsync = (_, _) => Task.CompletedTask
        };
        _core = new UpscalerCore(NullLogger<UpscalerCore>.Instance, encoder.Object,
            new Mock<IFileSystem>().Object, new Mock<IApplicationPaths>().Object, _ai);
        _processor = new VideoProcessor(NullLogger<VideoProcessor>.Instance, encoder.Object, _core, _ai,
            new UpscalerProgressHub(NullLogger<UpscalerProgressHub>.Instance, _sessionManager.Object),
            _library.Object, _factory.Object);
        _worker = new UpscalerService(NullLogger<UpscalerService>.Instance, _sessionManager.Object, _queue, _processor, _ai)
        {
            Settings = () => new PluginConfiguration(),
            DelayAsync = (_, _) => Task.CompletedTask
        };
    }

    public void Dispose()
    {
        _worker.Dispose();
        _processor.Dispose();
        _core.Dispose();
        _ai.Dispose();
        _client.Dispose();
        _http.Dispose();
    }

    private JsonElement Jobs()
    {
        var controller = new UpscalerController(NullLogger<UpscalerController>.Instance,
            null!, null!, null!, null!, null!, _core, _processor, null!, _queue, _factory.Object, null!);
        var answer = Assert.IsType<OkObjectResult>(controller.GetActiveJobs().Result);
        return JsonDocument.Parse(JsonSerializer.Serialize(answer.Value)).RootElement;
    }

    private void Play() => _sessions.Add(new SessionInfo(_sessionManager.Object, NullLogger.Instance)
    {
        PlayState = new PlayerStateInfo { PlayMethod = PlayMethod.DirectPlay },
        NowPlayingItem = new BaseItemDto { Type = BaseItemKind.Movie }
    });

    private async Task<QueuedJob> Dequeued(string name = "a")
    {
        _queue.Enqueue(name, $"/films/{name}.mkv", $"/films/{name}_upscaled.mkv", new VideoProcessingOptions());
        return (await _queue.DequeueAsync(CancellationToken.None))!;
    }

    private static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "nothing happened within ten seconds");
            await Task.Delay(20);
        }
    }

    // ---- the reason a model could not be loaded

    [Fact]
    public async Task The_reason_the_service_gives_is_kept_when_no_model_can_be_loaded()
    {
        _http.When("*/status").Respond("application/json", "{}");
        _http.When("*/models/*").Respond(HttpStatusCode.Forbidden, "application/json", """{"detail":"Invalid or missing API token"}""");

        var (model, error) = await _ai.EnsureAnyModelAsync(new[] { "first-x2", "second-x2" }, CancellationToken.None);

        Assert.Null(model);
        Assert.Equal("first-x2: HTTP 403: Invalid or missing API token", error);
    }

    [Fact]
    public async Task The_next_model_is_taken_when_the_first_one_fails()
    {
        _http.When("*/status").Respond("application/json", """{"current_model":"second-x2"}""");
        _http.When("*/models/*").Respond(HttpStatusCode.NotFound, "application/json", """{"detail":"Unknown model"}""");

        Assert.Equal(("second-x2", null), await _ai.EnsureAnyModelAsync(new[] { "first-x2", "second-x2" }, CancellationToken.None));
    }

    // ---- what became of a job

    [Fact]
    public async Task A_failed_job_stays_visible_with_its_reason()
    {
        var result = await _processor.ProcessVideoAsync("/films/missing.mkv", "/films/missing_upscaled.mkv", new VideoProcessingOptions());

        Assert.False(result.Success);
        var jobs = Jobs();
        Assert.Empty(jobs.GetProperty("jobs").EnumerateArray());
        var entry = Assert.Single(jobs.GetProperty("finished").EnumerateArray());
        Assert.Equal("missing.mkv", entry.GetProperty("name").GetString());
        Assert.Equal("Failed", entry.GetProperty("status").GetString());
        Assert.Equal(result.Error, entry.GetProperty("error").GetString());
        Assert.NotEqual("", result.Error);
        Assert.Equal(1, jobs.GetProperty("history").GetProperty("failed").GetInt32());
        _library.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task A_cancelled_job_is_not_counted_as_a_failure()
    {
        await _processor.ProcessVideoAsync("/films/a.mkv", "/films/a_upscaled.mkv", new VideoProcessingOptions(), new CancellationToken(true));

        var jobs = Jobs();
        Assert.Equal("Cancelled", Assert.Single(jobs.GetProperty("finished").EnumerateArray()).GetProperty("status").GetString());
        Assert.Equal(0, jobs.GetProperty("history").GetProperty("failed").GetInt32());
    }

    [Fact]
    public async Task Jellyfin_is_told_about_a_finished_film()
    {
        var job = new ProcessingJob
        {
            InputPath = "/films/a.mkv", OutputPath = "/films/a_upscaled.mkv", Status = ProcessingStatus.Completed,
            OptimizedOptions = new VideoProcessingOptions { Model = "span-x2" }
        };

        await _processor.FinishAsync(job, new VideoProcessingResult { Success = true });

        _library.Verify(l => l.ReportFileSystemChanged("/films/a_upscaled.mkv"), Times.Once);
        var entry = Assert.Single(Jobs().GetProperty("finished").EnumerateArray());
        Assert.Equal("Completed", entry.GetProperty("status").GetString());
        Assert.Equal("span-x2", entry.GetProperty("model").GetString());
    }

    [Fact]
    public async Task Only_the_last_jobs_are_listed_but_all_are_counted()
    {
        for (var i = 0; i < 25; i++)
            await _processor.FinishAsync(new ProcessingJob { InputPath = i + ".mkv", Status = ProcessingStatus.Failed },
                new VideoProcessingResult { Error = "no" });

        var jobs = Jobs();
        Assert.Equal(20, jobs.GetProperty("finished").GetArrayLength());
        Assert.Equal("24.mkv", jobs.GetProperty("finished")[0].GetProperty("name").GetString());
        Assert.Equal(25, jobs.GetProperty("history").GetProperty("failed").GetInt32());
    }

    // ---- jobs that wait

    [Fact]
    public async Task A_queued_film_is_listed_before_it_starts()
    {
        _queue.Pause();
        _queue.Enqueue("later", "/films/b.mkv", "/films/b_upscaled.mkv", new VideoProcessingOptions(), 5, "Film B");
        _queue.Enqueue("first", "/films/a.mkv", "/films/a_upscaled.mkv", new VideoProcessingOptions(), 1, "Film A");

        var jobs = Jobs();
        Assert.True(jobs.GetProperty("queuePaused").GetBoolean());
        Assert.Equal(new[] { "Film A", "Film B" }, jobs.GetProperty("waiting").EnumerateArray().Select(j => j.GetProperty("name").GetString()));
        Assert.Equal("first", jobs.GetProperty("waiting")[0].GetProperty("jobId").GetString());
        await Task.CompletedTask;
    }

    [Fact]
    public async Task A_job_that_waits_for_the_end_of_a_film_says_so()
    {
        _http.When("*/health").Respond("application/json", "{}");
        var job = await Dequeued();
        Play();
        string? reason = null;
        _worker.DelayAsync = (_, _) =>
        {
            reason = Assert.Single(Jobs().GetProperty("waiting").EnumerateArray()).GetProperty("waitingFor").GetString();
            _sessions.Clear();
            return Task.CompletedTask;
        };

        Assert.Null(await _worker.WaitUntilReadyAsync(job, true, CancellationToken.None));

        Assert.Equal("playback", reason);
        Assert.Empty(Jobs().GetProperty("waiting").EnumerateArray());
    }

    [Fact]
    public async Task A_job_waits_ten_minutes_for_the_service_and_then_says_why_it_failed()
    {
        _http.When("*").Throw(new HttpRequestException("Connection refused"));
        var job = await Dequeued();
        var waited = TimeSpan.Zero;
        _worker.DelayAsync = (time, _) =>
        {
            Assert.Equal("service", job.WaitingFor);
            waited += time;
            return Task.CompletedTask;
        };

        Assert.Contains("AI service", await _worker.WaitUntilReadyAsync(job, true, CancellationToken.None));
        Assert.Equal(TimeSpan.FromMinutes(10), waited);
    }

    [Fact]
    public async Task A_job_that_never_started_is_listed_with_its_reason()
    {
        _http.When("*").Throw(new HttpRequestException("Connection refused"));
        await _worker.StartAsync(CancellationToken.None);
        _queue.Enqueue("a", "/films/a.mkv", "/films/a_upscaled.mkv", new VideoProcessingOptions(), 5, "Film A");

        await Until(() => Jobs().GetProperty("finished").GetArrayLength() == 1);

        var entry = Jobs().GetProperty("finished")[0];
        Assert.Equal("Film A", entry.GetProperty("name").GetString());
        Assert.Contains("AI service", entry.GetProperty("error").GetString());
        await _worker.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Cancelling_a_job_that_waits_lets_the_next_one_run()
    {
        _http.When("*/health").Respond("application/json", "{}");
        Play();
        _worker.DelayAsync = (_, ct) => Task.Delay(10, ct);
        await _worker.StartAsync(CancellationToken.None);
        _queue.Enqueue("a", "/films/a.mkv", "/films/a_upscaled.mkv", new VideoProcessingOptions(), 1, "Film A");
        _queue.Enqueue("b", "/films/b.mkv", "/films/b_upscaled.mkv", new VideoProcessingOptions(), 5, "Film B");
        await Until(() => Jobs().GetProperty("waiting")[0].GetProperty("waitingFor").GetString() == "playback");

        Assert.True(_queue.Cancel("a"));
        await Until(() => Jobs().GetProperty("waiting").GetArrayLength() == 1);
        Assert.Equal("Film B", Jobs().GetProperty("waiting")[0].GetProperty("name").GetString());

        _sessions.Clear();
        await Until(() => Jobs().GetProperty("finished").GetArrayLength() == 1);
        Assert.Equal("b.mkv", Jobs().GetProperty("finished")[0].GetProperty("name").GetString());
        await _worker.StopAsync(CancellationToken.None);
    }
}
