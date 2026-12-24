using System;
using FluentAssertions;
using JellyfinUpscalerPlugin.Models;
using JellyfinUpscalerPlugin.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services
{
    /// <summary>The bar once stood at 95 % for hours because it showed a time estimate instead of the frames.</summary>
    public sealed class FrameProgressTests : IDisposable
    {
        private readonly string _id = Guid.NewGuid().ToString();

        public void Dispose() => JobProgress.Clear(_id);

        /// <summary>A one-minute film running for an hour: the time estimate alone says 95 %.</summary>
        private double Percent(double minutes = 1) => new ProcessingStrategySelector(NullLogger.Instance).CalculateJobProgress(new()
        {
            Id = _id,
            Status = ProcessingStatus.Processing,
            StartTime = DateTime.UtcNow.AddHours(-1),
            InputInfo = new() { Width = 1920, Height = 1080, FrameRate = 30, Duration = TimeSpan.FromMinutes(minutes) }
        });

        [Fact]
        public void FramesCountMoreThanTheTimeEstimate()
        {
            Percent().Should().Be(95);
            JobProgress.ReportFrames(_id, 50, 200, 4);
            Percent().Should().Be(25);
            JobProgress.GetFrames(_id).Should().Be(new FrameStats(50, 200, 4, 37.5));
        }

        [Fact]
        public void AnUnknownTotalIsNeitherZeroNorNegative()
        {
            JobProgress.ReportFrames(_id, 1200, -1, 4);
            Percent(minutes: 0).Should().Be(10, "that is the value for a job nobody can estimate");
            JobProgress.GetFrames(_id).Should().Be(new FrameStats(1200, 0, 4, null));

            JobProgress.ReportExtraction(_id, 999, 0);
            JobProgress.GetExtraction(_id).Should().BeNull();
        }

        [Fact]
        public void TheBarOnlyRisesFromExtractionToUpscaling()
        {
            JobProgress.ReportExtraction(_id, 50, 100);
            Percent().Should().Be(7.5);
            JobProgress.ReportExtraction(_id, 100, 100);
            Percent().Should().Be(15);
            JobProgress.ReportFrames(_id, 1, 100, 4);
            Percent().Should().BeApproximately(15.84, 0.001);
            JobProgress.ReportFrames(_id, 50, 100, 4);
            Percent().Should().Be(57);
            // The total is an estimate; there can be a few frames more.
            JobProgress.ReportFrames(_id, 103, 100, 4);
            Percent().Should().Be(99);
            JobProgress.GetFrames(_id)!.EtaSeconds.Should().Be(0);
        }
    }
}
