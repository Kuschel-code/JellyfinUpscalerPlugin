using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>What a running job last reported about its frames.</summary>
    /// <param name="CurrentFrame">Frames finished so far.</param>
    /// <param name="TotalFrames">All frames, or 0 when the pipeline could not determine them.</param>
    /// <param name="Fps">Frames per second over the job so far.</param>
    /// <param name="EtaSeconds">Seconds remaining, or null when the total or the rate is unknown.</param>
    public record FrameStats(int CurrentFrame, int TotalFrames, double Fps, double? EtaSeconds);

    /// <summary>The latest progress of every running job. The job list is polled and reads it here.</summary>
    public static class JobProgress
    {
        private static readonly ConcurrentDictionary<string, FrameStats> Frames = new();
        private static readonly ConcurrentDictionary<string, double> Extraction = new();

        /// <summary>Null until the first frame is upscaled.</summary>
        public static FrameStats? GetFrames(string jobId) => Frames.GetValueOrDefault(jobId);

        /// <summary>Percent of the frames taken out of the film; null when the job has no such phase.</summary>
        public static double? GetExtraction(string jobId) =>
            Extraction.TryGetValue(jobId, out var percent) ? percent : null;

        public static void ReportFrames(string jobId, int done, int total, double fps) =>
            Frames[jobId] = new FrameStats(done, Math.Max(0, total), fps,
                total > 0 && fps > 0 ? Math.Max(0, total - done) / fps : null);

        /// <summary>Without a known total there is nothing to report.</summary>
        public static void ReportExtraction(string jobId, int done, int total)
        {
            if (total > 0) Extraction[jobId] = Math.Min(100.0, done * 100.0 / total);
        }

        /// <summary>Only for jobs that ended. After the extraction alone the bar would jump back.</summary>
        public static void Clear(string jobId)
        {
            Frames.TryRemove(jobId, out _);
            Extraction.TryRemove(jobId, out _);
        }
    }
}
