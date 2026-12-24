using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>
    /// Lets the library scan start films only at night and while nobody watches one. A film that is
    /// already running is finished; the next scan picks up what is left.
    /// </summary>
    internal static class SmartNightMode
    {
        public static bool InWindow(PluginConfiguration config, int hour)
        {
            if (!config.EnableSmartNightMode) return true;
            int start = config.NightStartHour, end = config.NightEndHour;
            return start < end ? hour >= start && hour < end : start != end && (hour >= start || hour < end);
        }

        /// <summary>Waits for a quiet moment. False when the night ended before there was one.</summary>
        public static async Task<bool> WaitForIdleAsync(
            PluginConfiguration config, Func<bool> localBusy,
            Func<CancellationToken, Task<ServiceStatus?>> getStatus, ILogger logger,
            CancellationToken token, Func<int>? localHour = null, Func<CancellationToken, Task>? retry = null)
        {
            token.ThrowIfCancellationRequested();
            if (!config.EnableSmartNightMode) return true;

            localHour ??= () => DateTime.Now.Hour;
            retry ??= ct => Task.Delay(TimeSpan.FromSeconds(30), ct);
            var waiting = false;
            while (InWindow(config, localHour()))
            {
                token.ThrowIfCancellationRequested();
                // The AI service is only asked while nobody plays, and no answer does not mean idle.
                if (!localBusy())
                {
                    var status = await getStatus(token);
                    if (status?.ProcessingCount == 0 && !localBusy() && InWindow(config, localHour()))
                    {
                        if (waiting) logger.LogInformation("Smart Night Mode: idle again, the library scan goes on");
                        return true;
                    }
                }
                if (!InWindow(config, localHour())) break;
                if (!waiting) logger.LogInformation("Smart Night Mode: waiting until nobody watches a video and the AI service is idle");
                waiting = true;
                await retry(token);
            }
            return false;
        }
    }
}
