using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using JellyfinUpscalerPlugin.Models;
using JellyfinUpscalerPlugin.Services;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services;

/// <summary>Whole films through the real ffmpeg. Only the AI is a stand-in that doubles every pixel.</summary>
public sealed class WholeFilmTests : IDisposable
{
    private static string? Tool(string name) => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
        .Select(dir => Path.Combine(dir, OperatingSystem.IsWindows() ? name + ".exe" : name)).FirstOrDefault(File.Exists);

    private sealed class FilmFactAttribute : FactAttribute
    {
        public FilmFactAttribute() { if (Tool("ffmpeg") == null) Skip = "ffmpeg is not installed"; }
    }

    private sealed class DoublingAi : HttpMessageHandler
    {
        private string _model = "none";
        public int Frames;
        public Action<int> OnFrame = _ => { };

        private static HttpResponseMessage Json(string text, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/models/load") _model = Regex.Match(await request.Content!.ReadAsStringAsync(token), "[a-z0-9-]+-x[234]").Value;
            if (!path.StartsWith("/upscale")) return Json($$"""{"current_model":"{{_model}}","max_concurrent":3}""");

            var frame = await ((MultipartFormDataContent)request.Content!).First().ReadAsByteArrayAsync(token);
            try { OnFrame(Interlocked.Increment(ref Frames)); }
            catch (InvalidOperationException ex) { return Json(JsonSerializer.Serialize(new { detail = ex.Message }), HttpStatusCode.InternalServerError); }
            return new HttpResponseMessage { Content = new ByteArrayContent(path == "/upscale-hdr" ? DoublePng(frame) : DoubleBmp(frame)) };
        }

        private static byte[] DoublePng(byte[] frame)
        {
            using var image = Image.Load<Rgb48>(frame);
            image.Mutate(x => x.Resize(image.Width * 2, image.Height * 2, KnownResamplers.NearestNeighbor));
            using var stream = new MemoryStream();
            image.SaveAsPng(stream, new PngEncoder { BitDepth = PngBitDepth.Bit16, ColorType = PngColorType.Rgb });
            return stream.ToArray();
        }

        private static byte[] DoubleBmp(byte[] frame)
        {
            static int Stride(int width) => (width * 3 + 3) / 4 * 4;
            var (width, height) = FrameStream.SizeOf(frame);
            var doubled = new byte[54 + Stride(width * 2) * height * 2];
            frame.AsSpan(0, 54).CopyTo(doubled);
            BinaryPrimitives.WriteInt32LittleEndian(doubled.AsSpan(2), doubled.Length);
            BinaryPrimitives.WriteInt32LittleEndian(doubled.AsSpan(18), width * 2);
            BinaryPrimitives.WriteInt32LittleEndian(doubled.AsSpan(22), height * 2);
            for (var y = 0; y < height * 2; y++)
                for (var x = 0; x < width * 2; x++)
                    frame.AsSpan(54 + y / 2 * Stride(width) + x / 2 * 3, 3).CopyTo(doubled.AsSpan(54 + y * Stride(width * 2) + x * 3));
            return doubled;
        }
    }

    private readonly string _dir = Directory.CreateTempSubdirectory("whole-film-").FullName;
    private readonly DoublingAi _ai = new();
    private readonly Mock<ILibraryMonitor> _library = new();
    private readonly HttpUpscalerService _service;
    private readonly VideoProcessor _processor;
    private readonly PluginConfiguration _config = new();

    public WholeFilmTests()
    {
        var clients = new Mock<IHttpClientFactory>();
        clients.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(_ai, disposeHandler: false));
        var encoder = new Mock<IMediaEncoder>();
        encoder.Setup(e => e.EncoderPath).Returns(Tool("ffmpeg")!);
        encoder.Setup(e => e.ProbePath).Returns(Tool("ffprobe")!);
        _service = new HttpUpscalerService(NullLogger<HttpUpscalerService>.Instance, clients.Object) { DelayAsync = (_, _) => Task.CompletedTask };
        _processor = new VideoProcessor(NullLogger<VideoProcessor>.Instance, encoder.Object,
            new UpscalerCore(NullLogger<UpscalerCore>.Instance, _service), _service, _library.Object, clients.Object) { Settings = () => _config };
    }

    public void Dispose()
    {
        _processor.Dispose();
        _service.Dispose();
        Directory.Delete(_dir, true);
    }

    private static async Task<string> Run(string tool, string arguments) =>
        Encoding.UTF8.GetString(await FFmpegProcess.ReadAsync(Tool(tool)!, arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries), default));

    /// <summary>Makes a short film with the given ffmpeg arguments.</summary>
    private async Task<string> Film(string name, string arguments)
    {
        await Run("ffmpeg", $"-nostdin -v error {arguments} {Path.Combine(_dir, name)}");
        return Path.Combine(_dir, name);
    }

    private static async Task<JsonElement> Probe(string film) => JsonDocument.Parse(
        await Run("ffprobe", $"-v error -count_frames -show_streams -show_chapters -of json {film}")).RootElement;

    private static List<string> Of(JsonElement probe, string name) => probe.GetProperty("streams").EnumerateArray()
        .Select(s => s.TryGetProperty(name, out var value) ? value.ToString() : "").ToList();

    [FilmFact]
    public async Task A_film_keeps_its_picture_sound_subtitles_and_chapters()
    {
        File.WriteAllText(Path.Combine(_dir, "s.srt"), "1\n00:00:00,200 --> 00:00:01,000\nHello\n");
        File.WriteAllText(Path.Combine(_dir, "m.txt"), ";FFMETADATA1\n[CHAPTER]\nTIMEBASE=1/1\nSTART=0\nEND=1\ntitle=One\n[CHAPTER]\nTIMEBASE=1/1\nSTART=1\nEND=2\ntitle=Two\n");
        var film = await Film("film.mkv", "-f lavfi -i testsrc2=s=322x182:r=24000/1001:d=2 -f lavfi -i sine=d=2 -f lavfi -i sine=f=880:d=2 " +
            $"-i {_dir}/s.srt -i {_dir}/m.txt -map 0 -map 1 -map 2 -map 3 -map_metadata 4 -c:v libx264 -crf 10 -c:a aac -c:s srt -metadata:s:a:0 language=ger -metadata:s:a:1 language=eng");
        File.Delete(Path.Combine(_dir, "s.srt"));
        File.Delete(Path.Combine(_dir, "m.txt"));

        var result = await _processor.ProcessVideoAsync(film, UpscaledFile.PathFor(film), new() { Model = "", QualityLevel = "high" });

        Assert.True(result.Success, result.Error);
        Assert.Equal(new[] { "film.mkv", "film_upscaled.mkv" }, Directory.GetFiles(_dir).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        var probe = await Probe(result.OutputPath);
        Assert.Equal(new[] { "h264", "aac", "aac", "subrip" }, Of(probe, "codec_name"));
        Assert.Equal(("644", "364", $"{_ai.Frames}", "bt709"), (Of(probe, "width")[0], Of(probe, "height")[0], Of(probe, "nb_read_frames")[0], Of(probe, "color_space")[0]));
        Assert.InRange(_ai.Frames, 48, 49); // ffmpeg 6 repeats the first frame
        Assert.Equal(new[] { "ger", "eng" }, probe.GetProperty("streams").EnumerateArray().Skip(1).Take(2).Select(s => s.GetProperty("tags").GetProperty("language").GetString()));
        Assert.Equal(2, probe.GetProperty("chapters").GetArrayLength());

        // The same picture: right way up, in the right order and with the right colours.
        var compared = await Run("ffmpeg", $"-nostdin -v error -i {result.OutputPath} -i {film} -lavfi [0:v]format=gbrp,scale=322:182[a];[1:v]format=gbrp[b];[a][b]psnr=stats_file=- -f null -");
        var quality = Regex.Matches(compared, @"psnr_avg:([\d.]+|inf)").Select(m => double.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out var db) ? db : 100).ToList();
        Assert.InRange(quality.Count, 48, 49);
        Assert.InRange(quality.Min(), 36, 100); // 34.6 with the matrix of the wrong standard

        Assert.Contains("Completed", JsonSerializer.Serialize(_processor.GetFinishedJobs()));
        _library.Verify(l => l.ReportFileSystemChanged(result.OutputPath), Times.Once);
    }

    [FilmFact]
    public async Task An_interlaced_anamorphic_dvd_becomes_a_matroska_film_of_the_same_shape()
    {
        var film = await Film("dvd.vob", "-f lavfi -i testsrc2=s=720x576:r=50:d=1,interlace,setsar=64/45 -f lavfi -i sine=d=1 " +
            "-c:v mpeg2video -b:v 8M -flags +ilme+ildct -c:a pcm_dvd -ar 48000 -ac 2");

        var result = await _processor.ProcessVideoAsync(film, UpscaledFile.PathFor(film), new() { Model = "fsrcnn-x2" });

        Assert.True(result.Success, result.Error);
        Assert.EndsWith("dvd_upscaled.mkv", result.OutputPath);
        var probe = await Probe(result.OutputPath);
        Assert.Equal(("1440", "1152", "64:45", "progressive"), (Of(probe, "width")[0], Of(probe, "height")[0], Of(probe, "sample_aspect_ratio")[0], Of(probe, "field_order")[0]));
        Assert.Equal(new[] { "h264", "flac" }, Of(probe, "codec_name"));
        Assert.Equal(_ai.Frames.ToString(), Of(probe, "nb_read_frames")[0]);
        Assert.InRange(_ai.Frames, 24, 26);
    }

    [FilmFact]
    public async Task An_hdr_film_stays_hdr()
    {
        const string master = "G(13250,34500)B(7500,3000)R(34000,16000)WP(15635,16450)L(10000000,50)";
        var film = await Film("hdr.mkv", "-f lavfi -i testsrc2=s=256x144:r=24:d=0.5,format=yuv420p10le -c:v libx265 -x265-params " +
            $"log-level=error:hdr10=1:colorprim=bt2020:transfer=smpte2084:colormatrix=bt2020nc:master-display={master}:max-cll=1000,400");
        _config.OutputCodec = "libx265";

        var result = await _processor.ProcessVideoAsync(film, UpscaledFile.PathFor(film), new() { Model = "fsrcnn-x2" });

        Assert.True(result.Success, result.Error);
        var info = await VideoAnalyzer.AnalyzeAsync(Tool("ffprobe")!, result.OutputPath, default);
        Assert.Equal((512, 288, 10, true), (info.Width, info.Height, info.BitDepth, info.IsHDR));
        Assert.Equal(("smpte2084", "bt2020", master, "1000,400"), (info.ColorTransfer, info.ColorPrimaries, info.MasteringDisplayMetadata, info.ContentLightMetadata));
    }

    [FilmFact]
    public async Task A_failing_ai_ends_the_job_with_its_reason_and_leaves_nothing_behind()
    {
        var film = await Film("film.mkv", "-f lavfi -i testsrc2=s=64x64:r=24:d=4");
        _ai.OnFrame = frame => { if (frame >= 20) throw new InvalidOperationException("CUDA out of memory"); };

        var result = await _processor.ProcessVideoAsync(film, UpscaledFile.PathFor(film), new() { Model = "fsrcnn-x2" });

        Assert.False(result.Success);
        Assert.Contains("CUDA out of memory", result.Error);
        Assert.Equal(film, Assert.Single(Directory.GetFiles(_dir)));
    }

    [FilmFact]
    public async Task What_ffmpeg_refuses_is_reported_in_its_own_words()
    {
        var film = await Film("film.mkv", "-f lavfi -i testsrc2=s=64x64:r=24:d=4");
        var result = await _processor.ProcessVideoAsync(film, Path.Combine(_dir, "film.nonsense"), new() { Model = "fsrcnn-x2" });
        Assert.Contains("Unable to choose an output format", result.Error);

        File.WriteAllText(film, "this is no film");
        result = await _processor.ProcessVideoAsync(film, UpscaledFile.PathFor(film), new() { Model = "fsrcnn-x2" });
        Assert.Contains("ffprobe failed", result.Error);
        Assert.Contains("Invalid data", result.Error);
    }

    [FilmFact]
    public async Task A_cancelled_job_stops_at_once()
    {
        var film = await Film("film.mkv", "-f lavfi -i testsrc2=s=64x64:r=24:d=60");
        using var stop = new CancellationTokenSource();
        _ai.OnFrame = frame => { if (frame == 5) stop.Cancel(); };
        var clock = Stopwatch.StartNew();

        var result = await _processor.ProcessVideoAsync(film, UpscaledFile.PathFor(film), new() { Model = "fsrcnn-x2" }, stop.Token);

        Assert.Equal("Processing cancelled", result.Error);
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(10));
        Assert.Equal(film, Assert.Single(Directory.GetFiles(_dir)));
    }

    [FilmFact]
    public async Task A_preview_shows_the_original_beside_the_upscaled_picture()
    {
        var film = await Film("film.mkv", "-f lavfi -i testsrc2=s=720x576:r=25:d=20");
        var clip = Path.Combine(_dir, "clip.mp4");

        _ai.OnFrame = _ => Thread.Sleep(5);
        var (bytes, wholeFilm) = await VideoPreview.RenderAsync(film, Tool("ffmpeg")!, Tool("ffprobe")!, _service, "fsrcnn-x2", 2, default);

        await File.WriteAllBytesAsync(clip, bytes);
        // 500 frames of 7.2 times the size, each pixel as slow as in the preview (5 ms per frame and more).
        Assert.InRange(wholeFilm, TimeSpan.FromSeconds(500 * 7.2 * 0.005), TimeSpan.FromMinutes(10));
        var probe = await Probe(clip);
        Assert.Equal(("1280", "360", "50"), (Of(probe, "width")[0], Of(probe, "height")[0], Of(probe, "nb_read_frames")[0]));
        // The stand-in only doubles pixels, so both halves are the same section of the same moment.
        var compared = await Run("ffmpeg", $"-nostdin -v error -i {clip} -lavfi split[a][b];[a]crop=iw/2:ih:0:0[l];[b]crop=iw/2:ih:iw/2:0[r];[l][r]psnr=stats_file=- -f null -");
        var quality = Regex.Matches(compared, @"psnr_avg:([\d.]+|inf)").Select(m => double.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out var db) ? db : 100).ToList();
        Assert.Equal(50, quality.Count);
        Assert.InRange(quality.Min(), 30, 100); // 32.4 with the ffmpeg 8 build for Windows
        await Assert.ThrowsAsync<InvalidDataException>(() => VideoPreview.RenderAsync(film, Tool("ffmpeg")!, Tool("ffprobe")!, _service, "span-x4", 4, default));
    }

    // The nightly scan works on a film that somebody also puts into the queue.
    [FilmFact]
    public async Task A_film_asked_for_twice_at_once_is_upscaled_once()
    {
        var film = await Film("film.mkv", "-f lavfi -i testsrc2=s=64x48:r=10:d=1");
        Task<VideoProcessingResult> Upscale() => _processor.ProcessVideoAsync(film, UpscaledFile.PathFor(film), new() { Model = "fsrcnn-x2" });

        var both = await Task.WhenAll(Upscale(), Upscale());

        Assert.All(both, r => Assert.True(r.Success, r.Error));
        Assert.InRange(_ai.Frames, 10, 11);
        // Asking again later is a wish for a new one.
        Assert.True((await Upscale()).Success);
        Assert.InRange(_ai.Frames, 20, 22);
    }

    [FilmFact]
    public async Task A_preview_of_a_film_of_a_few_seconds_has_a_picture()
    {
        // Ten seconds into a film of two seconds there is nothing, and the comparison answered "Internal server error".
        var film = await Film("film.mkv", "-f lavfi -i color=red:s=64x48:d=2");
        foreach (var length in new long?[] { TimeSpan.FromSeconds(2).Ticks, null })
        {
            using var frame = Image.Load<Rgb24>(await _processor.ExtractSingleFrameAsync(film, VideoProcessor.PreviewPosition(length), null, default));
            Assert.Equal(64, frame.Width);
        }
    }

    [FilmFact]
    public async Task One_frame_can_be_taken_out_with_a_filter()
    {
        var film = await Film("film.mkv", "-f lavfi -i color=red:s=64x48:d=2");
        using var plain = Image.Load<Rgb24>(await _processor.ExtractSingleFrameAsync(film, TimeSpan.FromSeconds(1.5), null, default));
        using var grey = Image.Load<Rgb24>(await _processor.ExtractSingleFrameAsync(film, TimeSpan.FromSeconds(1), "hue=s=0", default));
        Assert.Equal((64, 48), (plain.Width, plain.Height));
        Assert.True(plain[5, 5].R > 200 && plain[5, 5].G < 60);
        Assert.InRange(grey[5, 5].R - grey[5, 5].G, -3, 3);
    }
}
