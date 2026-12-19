using System;
using System.Threading;
using System.Threading.Tasks;
using JellyfinUpscalerPlugin.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services;

public class SmartNightModeTests
{
    private readonly PluginConfiguration _enabled = new() { EnableSmartNightMode = true };

    [Theory]
    [InlineData(22, 6, 21, false)]
    [InlineData(22, 6, 22, true)]
    [InlineData(22, 6, 0, true)]
    [InlineData(22, 6, 5, true)]
    [InlineData(22, 6, 6, false)]
    [InlineData(0, 3, 0, true)]
    [InlineData(0, 3, 3, false)]
    [InlineData(3, 3, 3, false)]
    [InlineData(-1, 6, 3, false)]
    [InlineData(22, 24, 23, false)]
    public void OnlyValidWindowsAllowJobs(int start, int end, int hour, bool allowed)
    {
        _enabled.NightStartHour = start;
        _enabled.NightEndHour = end;
        Assert.Equal(allowed, SmartNightMode.InWindow(_enabled, hour));
    }

    [Fact]
    public async Task DisabledOrOutsideWindowNeverWaitsOrPolls()
    {
        async Task<bool> Check(PluginConfiguration settings) => await SmartNightMode.WaitForIdleAsync(
            settings, () => throw new Exception(), _ => throw new Exception(),
            NullLogger.Instance, default, () => 14, _ => throw new Exception());
        Assert.True(await Check(new PluginConfiguration()));
        Assert.False(await Check(_enabled));
    }

    [Fact]
    public async Task ResumesOnlyAfterPlaybackAndServiceActivityClear()
    {
        var retries = 0;
        var polls = 0;
        var ready = await SmartNightMode.WaitForIdleAsync(_enabled, () => retries == 0,
            _ =>
            {
                polls++;
                return Task.FromResult<ServiceStatus?>(retries == 1 ? null :
                    new ServiceStatus { ProcessingCount = retries == 2 ? 1 : 0 });
            }, NullLogger.Instance, default, () => 2,
            _ => { Assert.True(++retries <= 3); return Task.CompletedTask; });
        Assert.True(ready);
        Assert.Equal(3, polls);
        Assert.Equal(3, retries);
    }

    [Fact]
    public async Task ClosingWindowDuringStatusRequestPreventsLaunch()
    {
        int hour = 5;
        var ready = await SmartNightMode.WaitForIdleAsync(_enabled, () => false,
            _ => { hour = 6; return Task.FromResult<ServiceStatus?>(new ServiceStatus()); },
            NullLogger.Instance, default, () => hour, _ => throw new Exception());
        Assert.False(ready);
    }

    [Fact]
    public async Task PlaybackStartingDuringStatusRequestPausesUntilWindowCloses()
    {
        int hour = 5;
        bool playing = false;
        var ready = await SmartNightMode.WaitForIdleAsync(_enabled, () => playing,
            _ => { playing = true; return Task.FromResult<ServiceStatus?>(new ServiceStatus()); },
            NullLogger.Instance, default, () => hour,
            _ => { hour = 6; return Task.CompletedTask; });
        Assert.False(ready);
    }

    [Fact]
    public async Task CancellationInterruptsTheActualRetryDelay()
    {
        using var cts = new CancellationTokenSource();
        var wait = SmartNightMode.WaitForIdleAsync(_enabled, () => true,
            _ => throw new Exception(), NullLogger.Instance, cts.Token, () => 1);
        Assert.False(wait.IsCompleted);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait.WaitAsync(TimeSpan.FromSeconds(2)));
    }
}
