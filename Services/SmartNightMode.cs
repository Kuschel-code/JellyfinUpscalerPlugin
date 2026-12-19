using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>Only gates new jobs. Running encodes finish normally and the next scan picks up skipped files.</summary>
    internal static class SmartNightMode
    {
        public static bool InWindow(PluginConfiguration config, int hour)
        {
            if (!config.EnableSmartNightMode) return true;
            int start = config.NightStartHour, end = config.NightEndHour;
            if (start is < 0 or > 23 || end is < 0 or > 23 || start == end) return false;
            return start < end ? hour >= start && hour < end : hour >= start || hour < end;
        }

        public static async Task<bool> WaitForIdleAsync(
            PluginConfiguration config, Func<bool> localBusy,
            Func<CancellationToken, Task<ServiceStatus?>> getStatus, ILogger logger,
            CancellationToken token, Func<int>? localHour = null, Func<CancellationToken, Task>? retry = null)
        {
            token.ThrowIfCancellationRequested();
            if (!config.EnableSmartNightMode) return true;

            localHour ??= () => DateTime.Now.Hour;
            retry ??= ct => Task.Delay(TimeSpan.FromSeconds(30), ct);
            bool waiting = false;
            while (InWindow(config, localHour()))
            {
                token.ThrowIfCancellationRequested();
                // Missing status is not proof of idleness. Avoid polling Docker during playback.
                if (!localBusy())
                {
                    var status = await getStatus(token);
                    token.ThrowIfCancellationRequested();
                    if (status?.ProcessingCount == 0 && !localBusy() && InWindow(config, localHour()))
                    {
                        if (waiting) logger.LogInformation("Smart Night Mode: idle, resuming library scan");
                        return true;
                    }
                }
                if (!InWindow(config, localHour())) break;
                if (!waiting)
                {
                    logger.LogInformation("Smart Night Mode: waiting for playback and AI jobs to clear or service status to recover");
                    waiting = true;
                }
                await retry(token);
                token.ThrowIfCancellationRequested();
            }

            return false;
        }
    }
}
