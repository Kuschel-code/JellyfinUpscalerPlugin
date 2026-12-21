using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using JellyfinUpscalerPlugin.Models;
using JellyfinUpscalerPlugin.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services;

/// <summary>What ffmpeg is told, and what is left on disk, for a video job.</summary>
public sealed class VideoPipelineTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("upscaler-pipeline-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string Touch(string name, string text = "x")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static VideoInfo Geometry(string stream, int width = 720, int height = 576)
    {
        var info = new VideoInfo { Width = width, Height = height };
        VideoAnalyzer.ReadGeometry(JsonDocument.Parse(stream).RootElement, info);
        return info;
    }

    // ---- geometry

    [Fact]
    public void Square_pixels_need_no_correction()
    {
        Assert.Null(Geometry("""{"sample_aspect_ratio":"1:1"}""").SampleAspectRatio);
        Assert.Null(Geometry("""{"sample_aspect_ratio":"0:1"}""").SampleAspectRatio);
        Assert.Null(Geometry("{}").SampleAspectRatio);
    }

    [Fact]
    public void An_anamorphic_dvd_keeps_its_pixel_shape()
    {
        var info = Geometry("""{"sample_aspect_ratio":"64:45"}""");
        Assert.Equal("64/45", info.SampleAspectRatio);
        Assert.Equal((720, 576), (info.Width, info.Height));
        Assert.EndsWith("setsar=64/45", VideoFrameProcessor.BuildEncodeFilter(info));
    }

    [Theory]
    [InlineData(90)]
    [InlineData(-90)]
    [InlineData(270)]
    public void A_rotated_phone_video_is_measured_as_ffmpeg_decodes_it(int rotation)
    {
        var info = Geometry("{\"sample_aspect_ratio\":\"4:3\",\"side_data_list\":[{\"rotation\":" + rotation + "}]}");
        Assert.Equal((576, 720), (info.Width, info.Height));
        Assert.Equal("3/4", info.SampleAspectRatio);
    }

    [Fact]
    public void Encoded_frames_always_get_even_dimensions()
        => Assert.Equal("crop=trunc(iw/2)*2:trunc(ih/2)*2", VideoFrameProcessor.BuildEncodeFilter(null));

    [Theory]
    [InlineData("5/1", 5)]
    [InlineData("24000/1001", 24000.0 / 1001)]
    [InlineData("0/0", 10)]
    [InlineData(null, 10)]
    public void UsesAverageRateWhenAvailable(string? ratio, double expected) =>
        Assert.Equal(expected, VideoAnalyzer.AverageFrameRate(ratio, 10));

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

    // ---- colour

    [Fact]
    public void Frames_are_encoded_as_bt709_and_tagged_so()
    {
        var args = VideoFrameProcessor.SdrColorArguments(new VideoInfo { ColorPrimaries = "smpte170m", ColorTransfer = "unknown" }).ToList();
        Assert.Contains("out_color_matrix=bt709:out_range=tv", args[args.IndexOf("-vf") + 1]);
        Assert.Equal("bt709", args[args.IndexOf("-colorspace") + 1]);
        Assert.Equal("smpte170m", args[args.IndexOf("-color_primaries") + 1]);
        Assert.DoesNotContain("-color_trc", args);
    }

    [Theory]
    [InlineData("yuv420p", 1920, 1080, true)]  // untagged: the analyzer leaves the pixel format there
    [InlineData("yuv420p", 720, 576, false)]
    [InlineData("bt709", 1920, 1080, false)]
    [InlineData("smpte170m", 1920, 1080, false)]
    public void Only_untagged_hd_is_declared_bt709(string matrix, int width, int height, bool declared)
    {
        var processor = new VideoFrameProcessor(NullLogger.Instance, "ffmpeg", null!, null!, null!, new());
        var filter = processor.BuildExtractionFilter("in.mkv", 25, false, info: new() { ColorSpace = matrix, Width = width, Height = height });
        Assert.Equal(declared, filter.Contains("setparams=colorspace=bt709"));
    }

    // ---- subtitles

    [Fact]
    public void Mp4_leaves_out_picture_subtitles_and_keeps_the_text_ones()
    {
        var args = VideoFrameProcessor.StreamMapping("a.mp4", 1, new[] { "hdmv_pgs_subtitle", "subrip", "dvd_subtitle" }).ToList();
        Assert.Contains("1:s:1", args);
        Assert.DoesNotContain("1:s:0", args);
        Assert.DoesNotContain("1:s:2", args);
        Assert.DoesNotContain("1:s?", args);
    }

    [Fact]
    public void Matroska_converts_only_the_mp4_text_format()
    {
        var args = VideoFrameProcessor.StreamMapping("a.mkv", 1, new[] { "hdmv_pgs_subtitle", "mov_text" }).ToList();
        Assert.Equal("copy", args[args.IndexOf("-c:s") + 1]);
        Assert.Equal("srt", args[args.IndexOf("-c:s:1") + 1]);
        Assert.DoesNotContain("-c:s:0", args);
    }

    // ---- filters and arguments

    [Fact]
    public void The_piped_decoder_is_told_the_frame_rate_the_encoder_expects()
    {
        var processor = new VideoFrameProcessor(NullLogger.Instance, "ffmpeg", null!, null!, null!, new());
        var filter = processor.BuildExtractionFilter("in.mkv", 23.976, isInterlaced: true);
        Assert.StartsWith("bwdif=", filter);
        Assert.Contains("fps=23.976", filter);

        var args = ProcessingMethodExecutor.PipeDecoderArguments("in.mkv", filter).ToList();
        Assert.Equal(filter, args[args.IndexOf("-vf") + 1]);
        Assert.Equal("-", args[^1]);
    }

    [Theory]
    [InlineData("cuda", "medium")]
    [InlineData("cuda", "high")]
    [InlineData("none", "high")]
    [InlineData("vaapi", "high")]
    public void No_path_asks_ffmpeg_for_a_filter_it_does_not_have(string acceleration, string quality)
    {
        var executor = new ProcessingMethodExecutor(NullLogger.Instance, "ffmpeg", null!, null!, null!, new());
        var args = string.Join(" ", executor.BuildFFmpegCommand("in.mkv", "out.mkv",
            new() { HardwareAcceleration = acceleration, QualityLevel = quality, ScaleFactor = 2, EnableAIUpscaling = true },
            new() { GpuName = "NVIDIA RTX 4090" }));
        Assert.DoesNotContain("unsharp_cuda", args);
        Assert.DoesNotContain("hqdn3d_vaapi", args);
        Assert.DoesNotContain("-c:v copy", args);
    }

    [Theory]
    [InlineData("C:/LUTs/film.cube", @"C\\:/LUTs/film.cube")]
    [InlineData("/a/it's, x.cube", @"/a/it\\\'s\, x.cube")]
    public void A_lut_path_survives_both_ffmpeg_parsers(string path, string expected)
        => Assert.Equal(expected, VideoFilterService.EscapeFilterValue(path));

    [Fact]
    public void Warm_is_below_and_cool_above_neutral()
    {
        var filters = new VideoFilterService();
        static int Kelvin(string? chain) => int.Parse(chain!.Split("=temperature=")[1].Split(',', ':')[0]);
        Assert.True(Kelvin(filters.GetPresetFilters("warm")) < 6500);
        Assert.True(Kelvin(filters.GetPresetFilters("cool")) > 6500);
    }

    [Fact]
    public void The_vignette_grows_with_its_slider()
    {
        static string Chain(double v) => new VideoFilterService().BuildFilterChain(new PluginConfiguration
        {
            EnableVideoFilters = true, ActiveFilterPreset = "custom", FilterVignette = v
        })!;
        Assert.Contains("vignette=PI*0.5/10", Chain(0.5));
        Assert.Contains("vignette=PI*5.0/10", Chain(5));
    }

    // ---- output file

    [Fact]
    public void A_finished_job_replaces_the_old_output_and_leaves_nothing_else()
    {
        var output = Touch("film_upscaled.mkv", "old");
        var partial = PartialOutput.PathFor(output);
        Assert.Equal(".mkv", Path.GetExtension(partial));
        Assert.Equal(_dir, Path.GetDirectoryName(partial));
        File.WriteAllText(partial, "new");

        PartialOutput.Commit(partial, output);

        Assert.Equal("new", File.ReadAllText(output));
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void An_empty_result_does_not_replace_a_good_file()
    {
        var output = Touch("film_upscaled.mkv", "old");
        var partial = PartialOutput.PathFor(output);
        File.WriteAllText(partial, "");
        Assert.Throws<InvalidDataException>(() => PartialOutput.Commit(partial, output));
        Assert.Equal("old", File.ReadAllText(output));
    }

    [Fact]
    public void Only_our_own_old_leftovers_are_swept()
    {
        var old = PartialOutput.PathFor(Path.Combine(_dir, "a.mkv"));
        var running = PartialOutput.PathFor(Path.Combine(_dir, "b.mkv"));
        File.WriteAllText(old, "x");
        File.WriteAllText(running, "x");
        var foreign = Touch(".upscaling-notes.mkv");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-2));
        File.SetLastWriteTimeUtc(foreign, DateTime.UtcNow.AddDays(-2));

        PartialOutput.SweepAbandoned(_dir);

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(running));
        Assert.True(File.Exists(foreign));
    }

    [Fact]
    public void The_source_is_recognised_under_another_spelling()
        => Assert.True(PartialOutput.SamePath(Path.Combine(_dir, "a.mkv"), Path.Combine(_dir, "x", "..", "a.mkv")));

    // ---- library scan

    [Fact]
    public void An_output_beside_its_source_is_never_scanned_as_a_source()
    {
        Touch("film.mkv");
        Assert.True(LibraryScanPlan.IsUpscaledCopy(Touch("film_upscaled.mkv")));
        Assert.False(LibraryScanPlan.IsUpscaledCopy(Path.Combine(_dir, "film.mkv")));
        Assert.False(LibraryScanPlan.IsUpscaledCopy(Touch("other_upscaled.mkv")));
    }

    [Fact]
    public void File_copies_are_told_from_titles()
    {
        Touch("film.mkv");
        Assert.True(LibraryScanPlan.IsFileCopy(Touch("film (1).mkv")));
        Assert.True(LibraryScanPlan.IsFileCopy(Touch("film - Copy (2).mkv")));
        Assert.True(LibraryScanPlan.IsFileCopy(Path.Combine(_dir, "Copy of film.mkv")));
        Assert.True(LibraryScanPlan.IsFileCopy(Path.Combine(_dir, "Bản sao của film.mkv".Normalize(System.Text.NormalizationForm.FormD))));
        Assert.False(LibraryScanPlan.IsFileCopy(Touch("film (1999).mkv")));
        Assert.False(LibraryScanPlan.IsFileCopy(Touch("Part (2).mkv")));
        Assert.False(LibraryScanPlan.IsFileCopy(Path.Combine(_dir, "film.mkv")));
    }

    // ---- busy AI service

    private sealed class Script(params HttpStatusCode[] answers) : HttpMessageHandler
    {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal("frame", await request.Content!.ReadAsStringAsync(token));
            return new HttpResponseMessage(answers[Math.Min(Calls++, answers.Length - 1)]);
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task A_busy_service_is_waited_for_with_a_fresh_body_each_time(HttpStatusCode busy)
    {
        var handler = new Script(busy, busy, HttpStatusCode.OK);
        using var client = new HttpClient(handler);
        using var response = await HttpUpscalerService.PostWhenFreeAsync(client, "http://ai/x",
            () => new StringContent("frame"), NullLogger.Instance, CancellationToken.None, (_, _) => Task.CompletedTask);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, handler.Calls);
    }

    [Fact]
    public async Task Any_other_error_is_returned_at_once()
    {
        var handler = new Script(HttpStatusCode.InternalServerError);
        using var client = new HttpClient(handler);
        using var response = await HttpUpscalerService.PostWhenFreeAsync(client, "http://ai/x",
            () => new StringContent("frame"), NullLogger.Instance, CancellationToken.None, (_, _) => Task.CompletedTask);
        Assert.Equal(1, handler.Calls);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }
}
