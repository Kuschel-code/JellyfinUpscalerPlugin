using System;
using FluentAssertions;
using JellyfinUpscalerPlugin.Services;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services
{
    /// <summary>The bar shows finished frames. It once stood at 95 % for hours because it showed a time estimate.</summary>
    public sealed class FrameProgressTests : IDisposable
    {
        private readonly string _id = Guid.NewGuid().ToString();

        public void Dispose() => JobProgress.Clear(_id);

        [Theory]
        [InlineData(50, 200, 4, 25, 37.5)]
        [InlineData(103, 100, 4, 99, 0.0)] // the total is calculated from the length and can be a little short
        [InlineData(1200, 0, 4, 0, null)] // the film does not say how long it is
        [InlineData(1, 100, 0, 1, null)]
        public void The_bar_counts_finished_frames(int done, int total, double fps, double percent, double? seconds)
        {
            JobProgress.Get(_id).Should().BeNull();
            JobProgress.Report(_id, done, total, fps);
            JobProgress.Get(_id).Should().Be(new FrameStats(done, total, fps, seconds));
            JobProgress.Get(_id)!.Percent.Should().Be(percent);
            JobProgress.Clear(_id);
            JobProgress.Get(_id).Should().BeNull();
        }
    }
}
