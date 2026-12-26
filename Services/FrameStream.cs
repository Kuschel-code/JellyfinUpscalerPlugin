using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>
    /// The frames of a film on their way from ffmpeg through the AI service into the next ffmpeg.
    /// They never touch the disk: a film taken apart into picture files needs hundreds of gigabytes,
    /// and hours of CPU time before the AI sees the first one.
    /// </summary>
    internal static class FrameStream
    {
        private static ReadOnlySpan<byte> PngSignature => new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 };

        /// <summary>The next BMP or PNG of the stream, or null at its end.</summary>
        internal static async Task<byte[]?> ReadImageAsync(Stream stream, CancellationToken cancellationToken)
        {
            var head = new byte[8];
            var read = await stream.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, cancellationToken);
            if (read == 0) return null;
            if (read == head.Length && head[0] == 'B' && head[1] == 'M')
            {
                var bmp = new byte[BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(2))];
                head.CopyTo(bmp, 0);
                await stream.ReadExactlyAsync(bmp.AsMemory(head.Length), cancellationToken);
                return bmp;
            }
            if (read < head.Length || !PngSignature.SequenceEqual(head))
                throw new InvalidDataException("ffmpeg returned something that is no picture.");

            using var png = new MemoryStream();
            png.Write(head);
            do
            {
                await stream.ReadExactlyAsync(head, cancellationToken); // length and name of the next chunk
                png.Write(head);
                var rest = new byte[checked((int)BinaryPrimitives.ReadUInt32BigEndian(head) + 4)]; // its data and checksum
                await stream.ReadExactlyAsync(rest, cancellationToken);
                png.Write(rest);
            }
            while (!head.AsSpan(4).SequenceEqual("IEND"u8));
            return png.ToArray();
        }

        /// <summary>Width and height of a complete BMP or PNG.</summary>
        internal static (int Width, int Height) SizeOf(ReadOnlySpan<byte> image)
        {
            if (image.Length > 54 && image[0] == 'B' && image[1] == 'M' && BinaryPrimitives.ReadInt32LittleEndian(image[2..]) == image.Length)
                return (BinaryPrimitives.ReadInt32LittleEndian(image[18..]), Math.Abs(BinaryPrimitives.ReadInt32LittleEndian(image[22..])));
            if (image.Length > 45 && image.StartsWith(PngSignature) && image[^8..^4].SequenceEqual("IEND"u8))
                return (BinaryPrimitives.ReadInt32BigEndian(image[16..]), BinaryPrimitives.ReadInt32BigEndian(image[20..]));
            throw new InvalidDataException("The AI service did not return a complete picture.");
        }

        /// <summary>By how much the AI enlarged a frame. Anything but a whole factor is no upscaled frame.</summary>
        internal static int ScaleOf((int Width, int Height) source, ReadOnlySpan<byte> answer)
        {
            var (width, height) = SizeOf(answer);
            var scale = width / source.Width;
            if (scale is < 1 or > 8 || width != source.Width * scale || height != source.Height * scale)
                throw new InvalidDataException($"The AI service returned {width}x{height} for a frame of {source.Width}x{source.Height}.");
            return scale;
        }

        /// <summary>
        /// Sends every frame of <paramref name="source"/> to the AI, <paramref name="parallel"/> at a time,
        /// and writes the answers to <paramref name="target"/> in the original order. Returns their number.
        /// </summary>
        /// <param name="written">Told after each frame: how many are done and by how much they grew.</param>
        internal static async Task<int> RunAsync(Stream source, Stream target, int parallel,
            Func<byte[], CancellationToken, Task<byte[]>> upscale, Func<CancellationToken, Task> waitWhilePaused,
            Action<int, int> written, CancellationToken cancellationToken)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var running = new Queue<((int, int) Size, Task<byte[]> Answer)>();
            int done = 0, scale = 0;

            async Task WriteNextAsync()
            {
                var answer = await running.Peek().Answer;
                var grown = ScaleOf(running.Dequeue().Size, answer);
                if (scale != 0 && grown != scale)
                    throw new InvalidDataException("The AI service changed the scale within the film; mixed models cannot share one file.");
                scale = grown;
                await target.WriteAsync(answer, stop.Token);
                written(++done, scale);
            }

            var next = ReadImageAsync(source, stop.Token);
            try
            {
                while (await next is { } frame)
                {
                    await waitWhilePaused(stop.Token);
                    next = ReadImageAsync(source, stop.Token); // ffmpeg prepares it while the AI works
                    running.Enqueue((SizeOf(frame), upscale(frame, stop.Token)));
                    if (running.Count >= parallel) await WriteNextAsync();
                }
                while (running.Count > 0) await WriteNextAsync();
                return done;
            }
            catch
            {
                // Nothing may still work on this film once it is reported as failed.
                stop.Cancel();
                foreach (var (_, answer) in running) await ((Task)answer).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                _ = next.ContinueWith(read => read.Exception, TaskContinuationOptions.OnlyOnFaulted);
                throw;
            }
        }
    }
}
