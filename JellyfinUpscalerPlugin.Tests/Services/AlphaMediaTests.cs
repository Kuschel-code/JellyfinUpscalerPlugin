using System.Linq;
using System.Text.Json;
using JellyfinUpscalerPlugin.Models;
using JellyfinUpscalerPlugin.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services;

public class AlphaMediaTests
{
    [Theory]
    [InlineData("5/1", 5)]
    [InlineData("24000/1001", 24000.0 / 1001)]
    [InlineData("0/0", 10)]
    [InlineData(null, 10)]
    public void UsesAverageRateWhenAvailable(string? ratio, double expected) =>
        Assert.Equal(expected, VideoAnalyzer.AverageFrameRate(ratio, 10));

    [Fact]
    public void PqCanBeReportedOnlyOnDecodedFrames()
    {
        var video = new VideoInfo { BitDepth = 10, ColorTransfer = "unknown" };
        using var sample = JsonDocument.Parse("""[{},{"color_primaries":"bt2020","color_transfer":"smpte2084"}]""");
        HdrFrameContract.FillMissingColor(sample.RootElement, video);
        Assert.True(HdrFrameContract.IsHdr(video));
        HdrFrameContract.ValidateInput(video);
        video.ColorTransfer = "bt709";
        HdrFrameContract.FillMissingColor(sample.RootElement, video);
        Assert.False(HdrFrameContract.IsHdr(video));
    }

    [Fact]
    public void UntaggedMasteringDataCannotSilentlyEnterTheSdrPipeline()
    {
        var video = new VideoInfo { BitDepth = 10, ContentLightMetadata = "1000,400" };
        Assert.Throws<System.NotSupportedException>(() => HdrFrameContract.ValidateInput(video));
    }

    [Fact]
    public void RealTimePathsRemainSingleArgumentsAndMatroskaKeepsTracks()
    {
        var executor = new ProcessingMethodExecutor(NullLogger.Instance, "ffmpeg", null!, null!, null!, new());
        var args = executor.BuildFFmpegCommand("source film.mkv", "new film.mkv", new(), new());
        Assert.Equal("source film.mkv", args[args.IndexOf("-i") + 1]);
        Assert.Equal("new film.mkv", args.Last());
        Assert.Contains("0:a?", args);
        Assert.Contains("0:s?", args);
        Assert.Contains("0:t?", args);
        var remux = VideoFrameProcessor.StreamMapping("new.MKV", 1);
        Assert.Contains("1:a?", remux);
        Assert.Contains("1:s?", remux);
        Assert.DoesNotContain("1:v", remux);
    }

    [Fact]
    public void FeaturedModelsResolveToUniquePinnedDirectImportsAtTheirNativeScale()
    {
        var models = ImportCatalogService.Featured;
        Assert.Contains(models, m => m.ScaleInt == 1);
        Assert.Contains(models, m => m.ScaleInt == 2);
        Assert.Equal(models.Length, models.Select(m => ImportCatalogService.ToModelName(m.Id)).Distinct().Count());
        foreach (var m in models)
        {
            Assert.True(ImportCatalogService.IsDirectlyImportable(m.DownloadUrl));
            Assert.Matches("^[a-f0-9]{64}$", m.Sha256!);
            Assert.Equal(m.ScaleInt, ModelScale.NativeScaleOf(ImportCatalogService.ToModelName(m.Id)));
            Assert.False(string.IsNullOrEmpty(m.License));
        }
    }
}
