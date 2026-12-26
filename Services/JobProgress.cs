using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>What a running job last reported about its frames.</summary>
    /// <param name="CurrentFrame">Frames finished so far.</param>
    /// <param name="TotalFrames">All frames, calculated from the length of the film; 0 when that is unknown.</param>
    /// <param name="Fps">Frames per second over the job so far.</param>
    /// <param name="EtaSeconds">Seconds remaining, or null when the total is unknown.</param>
    public record FrameStats(int CurrentFrame, int TotalFrames, double Fps, double? EtaSeconds)
    {
        /// <summary>100 is reserved for the finished file.</summary>
        public double Percent => TotalFrames > 0 ? Math.Min(99.0, 100.0 * CurrentFrame / TotalFrames) : 0;
    }

    /// <summary>The latest progress of every running job. The job list is polled and reads it here.</summary>
    public static class JobProgress
    {
        private static readonly ConcurrentDictionary<string, FrameStats> Jobs = new();

        /// <summary>Null until the first frame is done.</summary>
        public static FrameStats? Get(string jobId) => Jobs.GetValueOrDefault(jobId);

        public static void Report(string jobId, int done, int total, double fps) =>
            Jobs[jobId] = new FrameStats(done, total, fps, total > 0 && fps > 0 ? Math.Max(0, total - done) / fps : null);

        public static void Clear(string jobId) => Jobs.TryRemove(jobId, out _);
    }
}
