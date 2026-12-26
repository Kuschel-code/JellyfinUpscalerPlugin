using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JellyfinUpscalerPlugin.Services;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services;

/// <summary>The frames of a film on their way through the AI service.</summary>
public class FrameStreamTests
{
    private static byte[] Bmp(int width, int height, byte mark)
    {
        var image = new byte[54 + (width * 3 + 3) / 4 * 4 * height];
        image[0] = (byte)'B';
        image[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(2), image.Length);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(18), width);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(22), height);
        image[^1] = mark;
        return image;
    }

    private static byte[] Png(int width, int height)
    {
        using var image = new Image<Rgb48>(width, height, new Rgb48(1000, 40000, 65535));
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        return stream.ToArray();
    }

    private static MemoryStream Film(int frames) =>
        new(Enumerable.Range(1, frames).SelectMany(i => Bmp(5, 4, (byte)i)).ToArray());

    private static Task<int> Run(Stream source, Stream target, int parallel,
        Func<byte[], CancellationToken, Task<byte[]>> upscale, CancellationToken token = default) =>
        FrameStream.RunAsync(source, target, parallel, upscale, _ => Task.CompletedTask, (_, _) => { }, token);

    [Fact]
    public async Task Frames_are_written_in_order_whichever_the_service_finishes_first()
    {
        int running = 0, most = 0;
        var target = new MemoryStream();
        var seen = new List<(int, int)>();

        var written = await FrameStream.RunAsync(Film(9), target, 3, async (frame, token) =>
        {
            most = Math.Max(most, Interlocked.Increment(ref running));
            await Task.Delay(frame[^1] % 3 == 1 ? 40 : 1, token); // every third frame takes much longer
            Interlocked.Decrement(ref running);
            return Bmp(10, 8, frame[^1]);
        }, _ => Task.CompletedTask, (done, scale) => seen.Add((done, scale)), CancellationToken.None);

        Assert.Equal(9, written);
        Assert.Equal(3, most);
        Assert.Equal(Enumerable.Range(1, 9).Select(i => (i, 2)), seen);
        target.Position = 0;
        for (var i = 1; i <= 9; i++) Assert.Equal(i, (await FrameStream.ReadImageAsync(target, default))![^1]);
        Assert.Null(await FrameStream.ReadImageAsync(target, default));
    }

    [Fact]
    public async Task One_failed_frame_ends_the_film_and_leaves_no_request_behind()
    {
        int calls = 0, open = 0;
        var error = await Assert.ThrowsAsync<AiUpscalingUnavailableException>(() => Run(Film(30), new MemoryStream(), 2, async (frame, token) =>
        {
            calls++;
            if (frame[^1] == 1) { await Task.Delay(20, token); throw new AiUpscalingUnavailableException("service is gone"); }
            Interlocked.Increment(ref open);
            try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
            finally { Interlocked.Decrement(ref open); }
            return frame;
        }));
        Assert.Equal("service is gone", error.Message);
        Assert.Equal((2, 0), (calls, open));
    }

    [Fact]
    public async Task A_paused_job_sends_nothing()
    {
        using var stop = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FrameStream.RunAsync(Film(3), new MemoryStream(), 1,
            (_, _) => throw new InvalidOperationException("must wait"),
            token => Task.Delay(Timeout.InfiniteTimeSpan, token), (_, _) => { }, stop.Token));
    }

    [Fact]
    public async Task The_scale_must_not_change_within_a_film() =>
        Assert.Contains("mixed", (await Assert.ThrowsAsync<InvalidDataException>(() => Run(Film(3), new MemoryStream(), 1,
            (frame, _) => Task.FromResult(frame[^1] == 3 ? Bmp(15, 12, 3) : Bmp(10, 8, 1))))).Message);

    [Theory]
    [InlineData(10, 8, 2)]
    [InlineData(5, 4, 1)]
    [InlineData(40, 32, 8)]
    [InlineData(10, 4, 0)]
    [InlineData(45, 36, 0)]
    [InlineData(4, 4, 0)]
    public void Only_a_whole_factor_is_a_scale(int width, int height, int expected)
    {
        if (expected > 0) Assert.Equal(expected, FrameStream.ScaleOf((5, 4), Bmp(width, height, 0)));
        else Assert.Throws<InvalidDataException>(() => FrameStream.ScaleOf((5, 4), Bmp(width, height, 0)));
    }

    // Services from before 1.8.3.44 answer with PNG, and HDR films always travel as 16-bit PNG.
    [Fact]
    public async Task Png_frames_are_told_apart_as_well()
    {
        byte[] first = Png(7, 3), second = Png(12, 9);
        var stream = new MemoryStream(first.Concat(second).ToArray());
        Assert.Equal(first, await FrameStream.ReadImageAsync(stream, default));
        Assert.Equal(second, await FrameStream.ReadImageAsync(stream, default));
        Assert.Null(await FrameStream.ReadImageAsync(stream, default));
        Assert.Equal((12, 9), FrameStream.SizeOf(second));
    }

    [Fact]
    public async Task Incomplete_or_foreign_data_is_never_taken_for_a_frame()
    {
        foreach (var broken in new[] { Png(7, 3)[..^3], Bmp(5, 4, 1)[..^3], Encoding.UTF8.GetBytes("<html>502 Bad Gateway</html>"), Array.Empty<byte>() })
            Assert.Throws<InvalidDataException>(() => FrameStream.SizeOf(broken));
        await Assert.ThrowsAsync<EndOfStreamException>(() => FrameStream.ReadImageAsync(new MemoryStream(Bmp(5, 4, 1)[..^3]), default));
        await Assert.ThrowsAsync<InvalidDataException>(() => FrameStream.ReadImageAsync(new MemoryStream(new byte[64]), default));
    }
}
