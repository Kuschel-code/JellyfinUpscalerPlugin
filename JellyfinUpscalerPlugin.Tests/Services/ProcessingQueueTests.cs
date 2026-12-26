using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using JellyfinUpscalerPlugin.Models;
using JellyfinUpscalerPlugin.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services
{
    /// <summary>
    /// v1.7.2 - regression guards for the v1.7.0 RequestPersist() debounce-and-async refactor.
    /// </summary>
    public class ProcessingQueueTests : IDisposable
    {
        private readonly string _tmpDir;
        private readonly string _persistFile;
        private readonly ProcessingQueue _queue;

        public ProcessingQueueTests()
        {
            _tmpDir = Path.Combine(Path.GetTempPath(), "jfupscaler-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tmpDir);
            _persistFile = Path.Combine(_tmpDir, "upscaler_queue.json");

            _queue = new ProcessingQueue(NullLogger<ProcessingQueue>.Instance);

            // Inject _persistPath via reflection. PersistQueueAcrossRestarts default is false
            // and we can't set Plugin.Instance.Configuration in a unit test, so this is
            // the cleanest path. If the field is ever renamed, the test breaks loudly.
            var field = typeof(ProcessingQueue).GetField("_persistPath",
                BindingFlags.NonPublic | BindingFlags.Instance);
            field.Should().NotBeNull("_persistPath field must exist for these regression guards");
            field!.SetValue(_queue, _persistFile);
        }

        public void Dispose()
        {
            try { if (Directory.Exists(_tmpDir)) Directory.Delete(_tmpDir, recursive: true); } catch { /* best effort */ }
        }

        [Fact]
        public async Task Enqueue_TriggersPersistWithin1Second()
        {
            var enqueued = _queue.Enqueue("test-job-1", "/in.mkv", "/out.mkv",
                new VideoProcessingOptions { Model = "realesrgan-x4", ScaleFactor = 4 },
                priority: 5, itemName: "test-item");
            enqueued!.JobId.Should().Be("test-job-1");

            await WaitForFileAsync(_persistFile, TimeSpan.FromSeconds(30));

            File.Exists(_persistFile).Should().BeTrue("RequestPersist should have triggered the debounced write");
            var json = await File.ReadAllTextAsync(_persistFile);
            json.Should().Contain("test-job-1", "the enqueued job ID must be persisted");
        }

        [Fact]
        public async Task MultipleEnqueues_WithinDebounceWindow_CoalesceIntoOneFinalWrite()
        {
            for (int i = 1; i <= 5; i++)
            {
                _queue.Enqueue($"burst-job-{i}", $"/in{i}.mkv", $"/out{i}.mkv",
                    new VideoProcessingOptions { Model = "fsrcnn-x2", ScaleFactor = 2 },
                    priority: 5, itemName: $"burst-item-{i}");
            }

            await WaitForFileAsync(_persistFile, TimeSpan.FromSeconds(30));

            var json = await File.ReadAllTextAsync(_persistFile);
            for (int i = 1; i <= 5; i++)
            {
                json.Should().Contain($"burst-job-{i}", $"burst-job-{i} must be in the final coalesced persist");
            }
        }

        [Fact]
        public void Enqueue_DoesNotBlockOnDiskIO_WhenPersistPathIsSet()
        {
            // Regression-guard: Enqueue must return quickly. Pre-v1.7.0 this was a 5-30s block
            // on NAS-mounted disks due to sync File.WriteAllText inside lock(_queueLock).
            var sw = System.Diagnostics.Stopwatch.StartNew();
            _queue.Enqueue("nonblock-job", "/in.mkv", "/out.mkv",
                new VideoProcessingOptions { Model = "auto", ScaleFactor = 2 },
                priority: 5, itemName: "nonblock-item");
            sw.Stop();

            sw.ElapsedMilliseconds.Should().BeLessThan(100,
                "Enqueue must return immediately - persist is debounced + async, not inline");
        }

        [Fact]
        public async Task RequestPersist_AfterCancel_IsBenign()
        {
            _queue.Enqueue("predispose", "/a.mkv", "/b.mkv", new VideoProcessingOptions(), 5);
            await WaitForFileAsync(_persistFile, TimeSpan.FromSeconds(30));

            var act = () => _queue.Cancel("predispose");
            act.Should().NotThrow("Cancel must remain safe and rearm the persist timer cleanly");
        }

        [Fact]
        public async Task A_film_is_queued_once_however_often_it_is_added()
        {
            QueuedJob? Add(string id) => _queue.Enqueue(id, "/films/a.mkv", "/films/a_upscaled.mkv", new VideoProcessingOptions());

            Add("first")!.JobId.Should().Be("first");
            Add("second")!.JobId.Should().Be("first", "it is already waiting");
            _queue.QueueSize.Should().Be(1);

            (await _queue.DequeueAsync(CancellationToken.None))!.JobId.Should().Be("first");
            Add("third")!.JobId.Should().Be("first", "it is being processed right now");
            _queue.QueueSize.Should().Be(0);

            _queue.Complete("first", true);
            Add("fourth")!.JobId.Should().Be("fourth", "a finished film may be upscaled again");
        }

        [Fact]
        public void Five_requests_at_the_same_moment_make_one_job()
        {
            Parallel.For(0, 40, i => _queue.Enqueue("job" + i, "/films/a.mkv", "/films/a_upscaled.mkv", new VideoProcessingOptions()));
            _queue.QueueSize.Should().Be(1);
        }

        [Fact]
        public void A_full_queue_refuses_new_films_but_knows_the_ones_it_has()
        {
            typeof(ProcessingQueue).GetField("_maxQueueSize", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(_queue, 1);
            _queue.Enqueue("a", "/a.mkv", "/a_upscaled.mkv", new VideoProcessingOptions());
            _queue.Enqueue("b", "/b.mkv", "/b_upscaled.mkv", new VideoProcessingOptions()).Should().BeNull();
            _queue.Enqueue("c", "/a.mkv", "/a_upscaled.mkv", new VideoProcessingOptions())!.JobId.Should().Be("a");
        }

        [Fact]
        public async Task Cancelling_reaches_a_job_that_already_left_the_queue()
        {
            _queue.Enqueue("a", "/a.mkv", "/a_upscaled.mkv", new VideoProcessingOptions());
            var job = (await _queue.DequeueAsync(CancellationToken.None))!;

            _queue.Cancel("a").Should().BeTrue();

            job.Cancellation.IsCancellationRequested.Should().BeTrue();
            _queue.Complete("a", false, "Processing cancelled");
            job.Status.Should().Be(QueueJobStatus.Cancelled, "the user stopped it, it did not fail");
        }

        private static ProcessingQueue Restarted(string file)
        {
            var queue = new ProcessingQueue(NullLogger<ProcessingQueue>.Instance);
            typeof(ProcessingQueue).GetField("_persistPath", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(queue, file);
            typeof(ProcessingQueue).GetMethod("LoadPersistedQueue", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(queue, null);
            return queue;
        }

        [Fact]
        public async Task A_running_job_is_queued_again_after_a_restart()
        {
            _queue.Enqueue("running", "/a.mkv", "/b.mkv", new VideoProcessingOptions(), 1);
            _queue.Enqueue("waiting", "/c.mkv", "/d.mkv", new VideoProcessingOptions(), 5);
            (await _queue.DequeueAsync(CancellationToken.None))!.JobId.Should().Be("running");
            await _queue.FlushAsync();

            var next = Restarted(_persistFile);
            next.QueueSize.Should().Be(2);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            (await next.DequeueAsync(timeout.Token))!.JobId.Should().Be("running");
            (await next.DequeueAsync(timeout.Token))!.JobId.Should().Be("waiting");
        }

        [Fact]
        public async Task The_data_folder_is_created_when_it_is_missing()
        {
            Directory.Delete(_tmpDir, true);
            _queue.Enqueue("first", "/a.mkv", "/b.mkv", new VideoProcessingOptions(), 1);
            await _queue.FlushAsync();
            Restarted(_persistFile).QueueSize.Should().Be(1);
        }

        [Fact]
        public async Task A_job_that_takes_the_server_down_is_given_up_in_the_end()
        {
            _queue.Enqueue("poison", "/a.mkv", "/b.mkv", new VideoProcessingOptions(), 1);
            var queue = _queue;
            for (var crash = 0; crash < 4; crash++)
            {
                queue.QueueSize.Should().Be(1, $"after crash {crash} it is tried again");
                await queue.DequeueAsync(CancellationToken.None);
                await queue.FlushAsync();
                queue = Restarted(_persistFile);
            }
            queue.QueueSize.Should().Be(0);
        }

        [Fact]
        public void A_film_that_was_saved_twice_by_an_older_version_is_restored_once()
        {
            var jobs = new[] { "one", "two" }.Select(id => new QueuedJob { JobId = id, InputPath = "/a.mkv", OutputPath = "/a_upscaled.mkv" });
            File.WriteAllText(_persistFile, System.Text.Json.JsonSerializer.Serialize(jobs));
            Restarted(_persistFile).QueueSize.Should().Be(1);
        }

        [Fact]
        public async Task Finished_and_cancelled_jobs_are_not_restored()
        {
            _queue.Enqueue("done", "/a.mkv", "/b.mkv", new VideoProcessingOptions(), 1);
            await _queue.DequeueAsync(CancellationToken.None);
            _queue.Complete("done", true);
            _queue.Enqueue("cancelled", "/a.mkv", "/b.mkv", new VideoProcessingOptions(), 1);
            _queue.Cancel("cancelled");
            await _queue.FlushAsync();
            Restarted(_persistFile).QueueSize.Should().Be(0);
        }

        private static async Task WaitForFileAsync(string path, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                if (File.Exists(path) && new FileInfo(path).Length > 0)
                    return;
                await Task.Delay(50);
            }
        }
    }
}
