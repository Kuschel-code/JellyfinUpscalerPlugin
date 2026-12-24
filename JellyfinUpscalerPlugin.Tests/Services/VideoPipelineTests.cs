using System;
using System.Collections.Generic;
using System.Globalization;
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

    // ---- analysis

    private static VideoInfo Read(string video, string rest = "") => VideoAnalyzer.Read(JsonDocument.Parse(
        "{\"streams\":[{\"codec_type\":\"video\",\"width\":720,\"height\":576," + video + "}" + rest + "],\"format\":{\"duration\":\"6.5\"}}").RootElement);

    [Fact]
    public void One_probe_tells_everything_about_a_film()
    {
        var info = VideoAnalyzer.Read(JsonDocument.Parse("""
            {"streams":[
              {"codec_type":"video","codec_name":"mjpeg","width":600,"height":900,"disposition":{"attached_pic":1}},
              {"codec_type":"audio","codec_name":"dts"},
              {"codec_type":"video","codec_name":"mpeg2video","width":720,"height":576,"pix_fmt":"yuv420p","field_order":"tt",
               "sample_aspect_ratio":"64:45","r_frame_rate":"50/1","avg_frame_rate":"25/1","color_space":"bt470bg","color_primaries":"bt470bg",
               "disposition":{"attached_pic":0}},
              {"codec_type":"subtitle","codec_name":"dvd_subtitle"},{"codec_type":"subtitle","codec_name":"subrip"}],
             "format":{"duration":"5400.040000"}}
            """).RootElement);
        Assert.Equal((720, 576, 25, 8), (info.Width, info.Height, info.FrameRate, info.BitDepth));
        Assert.Equal(TimeSpan.FromSeconds(5400.04), info.Duration);
        Assert.Equal(("64/45", true, "bt470bg", ""), (info.SampleAspectRatio, info.IsInterlaced, info.ColorSpace, info.ColorTransfer));
        Assert.Equal("dts dvd_subtitle subrip", string.Join(' ', info.AudioCodecs.Concat(info.SubtitleCodecs)));
    }

    [Theory]
    [InlineData("\"pix_fmt\":\"yuv420p\"", 8)]
    [InlineData("\"pix_fmt\":\"yuv420p\",\"bits_per_raw_sample\":\"8\"", 8)]
    [InlineData("\"pix_fmt\":\"yuv420p10le\"", 10)]
    [InlineData("\"pix_fmt\":\"p010le\"", 10)]
    [InlineData("\"pix_fmt\":\"yuv444p12be\"", 12)]
    [InlineData("\"pix_fmt\":\"rgb48le\"", 16)]
    public void The_bit_depth_comes_from_the_stream_or_its_pixel_format(string stream, int expected) =>
        Assert.Equal(expected, Read(stream).BitDepth);

    [Fact]
    public void A_file_without_video_says_so() => Assert.Contains("no video", Assert.Throws<InvalidDataException>(() =>
        VideoAnalyzer.Read(JsonDocument.Parse("""{"streams":[{"codec_type":"audio"}]}""").RootElement)).Message);

    [Fact]
    public void Colour_tags_and_dynamic_metadata_are_also_found_on_the_frames()
    {
        var info = Read("\"pix_fmt\":\"yuv420p10le\"");
        Assert.False(HdrFrameContract.IsHdr(info));
        VideoAnalyzer.ReadFrames(JsonDocument.Parse("""
            {"frames":[{},{"color_transfer":"smpte2084","color_primaries":"bt2020","side_data_list":[{"side_data_type":"HDR Dynamic Metadata SMPTE2094-40 (HDR10+)"}]}]}
            """).RootElement, info);
        Assert.Equal(("smpte2084", "bt2020", true), (info.ColorTransfer, info.ColorPrimaries, info.HasDynamicHDR));
    }

    [Fact]
    public void Square_pixels_need_no_correction()
    {
        Assert.Null(Read("\"sample_aspect_ratio\":\"1:1\"").SampleAspectRatio);
        Assert.Null(Read("\"sample_aspect_ratio\":\"0:1\"").SampleAspectRatio);
        Assert.Null(Read("\"index\":0").SampleAspectRatio);
    }

    [Theory]
    [InlineData(90)]
    [InlineData(-90)]
    [InlineData(270)]
    public void A_rotated_phone_video_is_measured_as_ffmpeg_decodes_it(int rotation)
    {
        var info = Read("\"sample_aspect_ratio\":\"4:3\",\"side_data_list\":[{\"rotation\":" + rotation + "}]");
        Assert.Equal((576, 720, "3/4"), (info.Width, info.Height, info.SampleAspectRatio));
    }

    [Theory]
    [InlineData("\"avg_frame_rate\":\"24000/1001\",\"r_frame_rate\":\"24/1\"", 24000.0 / 1001)]
    [InlineData("\"avg_frame_rate\":\"0/0\",\"r_frame_rate\":\"10/1\"", 10)]
    [InlineData("\"index\":0", 0)]
    public void The_average_rate_counts_when_there_is_one(string stream, double expected) =>
        Assert.Equal(expected, Read(stream).FrameRate);

    // ---- what ffmpeg is told

    private static readonly PluginConfiguration Plain = new();
    private static VideoInfo Film(string transfer = "bt709") => new()
    {
        Width = 1920, Height = 1080, FrameRate = 24000.0 / 1001, ColorSpace = "bt709", ColorTransfer = transfer, BitDepth = 10,
        ColorPrimaries = transfer == "smpte2084" ? "bt2020" : "bt709", SubtitleCodecs = new[] { "subrip" }
    };
    private static List<string> Encode(string output, VideoInfo info, string codec = "libx264", string quality = "medium") =>
        FFmpegArguments.Encoder("source film.mkv", output, info, codec, quality).ToList();
    private static string After(IReadOnlyList<string> args, string option) => args[args.ToList().IndexOf(option) + 1];

    [Fact]
    public void Paths_stay_one_argument_and_only_the_picture_is_new()
    {
        var args = Encode("new film.mkv", Film());
        Assert.Equal(new[] { "-", "source film.mkv" }, args.Where((_, i) => i > 0 && args[i - 1] == "-i"));
        Assert.Equal("new film.mkv", args[^1]);
        Assert.Equal(new[] { "0:v:0", "1:a?", "1:t?", "1:s:0" }, args.Where((_, i) => i > 0 && args[i - 1] == "-map"));
        Assert.Equal(("copy", "copy", "1", "1"), (After(args, "-c:a"), After(args, "-c:s"), After(args, "-map_metadata"), After(args, "-map_chapters")));
    }

    [Fact]
    public void Both_sides_count_with_the_same_frame_rate()
    {
        var info = Film();
        info.IsInterlaced = true;
        var decode = FFmpegArguments.Decoder("in.mkv", info, Plain);
        Assert.Equal("bwdif=mode=send_frame:parity=auto:deint=all,fps=23.976023976023978", After(decode, "-vf"));
        Assert.Equal(("0:V:0", "bmp", "bgr24", "-"), (After(decode, "-map"), After(decode, "-c:v"), After(decode, "-pix_fmt"), decode[^1]));
        var encode = Encode("out.mkv", info);
        Assert.Equal(("23.976023976023978", "23.976023976023978"), (After(encode, "-framerate"), After(encode, "-r")));
    }

    // A comma separates filters: "fps=23,976" ended in "No such filter: '976'".
    [Fact]
    public void A_german_server_writes_numbers_the_way_ffmpeg_reads_them()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        try
        {
            var config = new PluginConfiguration { EnableDenoisePrefilter = true, EnableVideoFilters = true, ActiveFilterPreset = "custom", FilterGamma = 1.25, FilterSharpness = 0.5 };
            var all = FFmpegArguments.Decoder("in.mkv", Film(), config).Concat(Encode("out.mkv", Film()));
            Assert.Equal("1,5", 1.5.ToString());
            Assert.All(all, arg => Assert.DoesNotMatch(@"\d,\d", arg));
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void Hdr_travels_in_16_bit_and_keeps_its_tags()
    {
        var info = Film("smpte2084");
        var decode = FFmpegArguments.Decoder("in.mkv", info, Plain);
        Assert.Equal(("png", "rgb48be"), (After(decode, "-c:v"), After(decode, "-pix_fmt")));
        Assert.EndsWith("scale=in_color_matrix=bt2020:out_range=pc,format=rgb48be", After(decode, "-vf"));
        var encode = Encode("out.mkv", info, "libx265");
        Assert.Equal(("yuv420p10le", "bt2020nc", "smpte2084"), (After(encode, "-pix_fmt"), After(encode, "-colorspace"), After(encode, "-color_trc")));
        Assert.StartsWith("hdr10=1", After(encode, "-x265-params"));
        Assert.Throws<NotSupportedException>(() => FFmpegArguments.DecodeFilter(info, new() { EnableDenoisePrefilter = true }));
    }

    [Fact]
    public void Frames_are_encoded_as_bt709_and_tagged_so()
    {
        var args = Encode("out.mkv", new() { ColorPrimaries = "smpte170m", ColorTransfer = "unknown", SampleAspectRatio = "64/45" });
        Assert.Equal("crop=trunc(iw/2)*2:trunc(ih/2)*2,setsar=64/45,scale=out_color_matrix=bt709:out_range=tv,format=yuv420p", After(args, "-vf"));
        Assert.Equal(("bt709", "smpte170m"), (After(args, "-colorspace"), After(args, "-color_primaries")));
        Assert.DoesNotContain("-color_trc", args);
    }

    [Theory]
    [InlineData("", 1920, 1080, true)]
    [InlineData("unknown", 1280, 720, true)]
    [InlineData("", 720, 576, false)]
    [InlineData("bt709", 1920, 1080, false)]
    [InlineData("smpte170m", 1920, 1080, false)]
    public void Only_untagged_hd_is_declared_bt709(string matrix, int width, int height, bool declared) => Assert.Equal(declared,
        FFmpegArguments.DecodeFilter(new() { ColorSpace = matrix, Width = width, Height = height }, Plain).Contains("setparams=colorspace=bt709"));

    // The quality setting had no effect, and hardware encoders fell back to 2 Mbit/s for a 4K film.
    [Theory]
    [InlineData("libx264", "medium", "-c:v libx264 -preset medium -crf 23")]
    [InlineData("libx265", "high", "-c:v libx265 -preset medium -crf 21")]
    [InlineData("h264_nvenc", "low", "-c:v h264_nvenc -preset p4 -tune hq -b:v 0 -cq 28")]
    [InlineData("HEVC_QSV", "HIGH", "-c:v hevc_qsv -preset slow -global_quality 20")]
    [InlineData("copy", "medium", "-c:v libx264 -preset medium -crf 23")]
    [InlineData("libaom-av1", "medium", "-c:v libsvtav1 -preset 6 -crf 30")]
    [InlineData(null, null, "-c:v libx264 -preset medium -crf 23")]
    public void Codec_and_quality_reach_the_encoder(string? codec, string? quality, string expected) =>
        Assert.Equal(expected, string.Join(' ', CodecRegistry.Options(codec, quality)));

    // ---- subtitles

    private static IReadOnlyList<string> Tracks(string output, string[] audio, params string[] subtitles) =>
        FFmpegArguments.StreamMapping(output, new() { AudioCodecs = audio, SubtitleCodecs = subtitles });

    [Fact]
    public void Mp4_leaves_out_picture_subtitles_and_keeps_the_text_ones()
    {
        var args = Tracks("a.MP4", new[] { "aac" }, "hdmv_pgs_subtitle", "subrip", "dvd_subtitle");
        Assert.Equal(new[] { "0:v:0", "1:a?", "1:s:1" }, args.Where((_, i) => i > 0 && args[i - 1] == "-map"));
        Assert.Equal("mov_text", After(args, "-c:s"));
    }

    // Teletext from a TV recording cannot be stored, and the text of an MP4 needs another form.
    [Fact]
    public void Matroska_takes_every_subtitle_it_knows()
    {
        var args = Tracks("a.mkv", new[] { "aac" }, "dvb_teletext", "hdmv_pgs_subtitle", "mov_text");
        Assert.Equal(new[] { "0:v:0", "1:a?", "1:t?", "1:s:1", "1:s:2" }, args.Where((_, i) => i > 0 && args[i - 1] == "-map"));
        Assert.Equal(("copy", "srt"), (After(args, "-c:s"), After(args, "-c:s:1")));
        Assert.DoesNotContain("-c:s:0", args);
    }

    [Fact]
    public void Sound_that_matroska_does_not_know_is_kept_without_loss()
    {
        var args = Tracks("a.mkv", new[] { "dts", "pcm_bluray", "ac3" });
        Assert.Equal(("copy", "flac"), (After(args, "-c:a"), After(args, "-c:a:1")));
        Assert.DoesNotContain("-c:a:0", args);
        Assert.DoesNotContain("-c:a:2", args);
    }

    // ---- filters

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
        var film = Touch("film.webm");
        Assert.False(UpscaledFile.ExistsFor(film));
        Assert.True(UpscaledFile.IsCopy(Touch("film_upscaled.mkv")));
        Assert.True(UpscaledFile.ExistsFor(film));
        Assert.False(UpscaledFile.IsCopy(film));
        Assert.False(UpscaledFile.IsCopy(Touch("other_upscaled.mkv")));
        Touch("other.nfo");
        Assert.False(UpscaledFile.IsCopy(Path.Combine(_dir, "other_upscaled.mkv")));
        Touch("old_upscaled.avi"); // written by an older version
        Assert.True(UpscaledFile.ExistsFor(Touch("old.avi")));
    }

    [Theory]
    [InlineData("film.mkv", "film_upscaled.mkv")]
    [InlineData("a.film.MP4", "a.film_upscaled.MP4")]
    [InlineData("film.webm", "film_upscaled.mkv")]
    [InlineData("film.m2ts", "film_upscaled.mkv")]
    [InlineData("film.avi", "film_upscaled.mkv")]
    public void Formats_that_cannot_hold_every_codec_become_matroska(string film, string expected) =>
        Assert.Equal(Path.Combine("/films", expected), UpscaledFile.PathFor(Path.Combine("/films", film)));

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
