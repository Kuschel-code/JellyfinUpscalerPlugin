using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CliWrap;
using CliWrap.Buffered;
using JellyfinUpscalerPlugin.Models;
using SixLabors.ImageSharp;

namespace JellyfinUpscalerPlugin.Services;

/// <summary>Short, silent SDR samples. Never writes to the media library.</summary>
internal static class VideoPreview
{
    internal static bool IsSdr(JsonElement probe)
    {
        if (!probe.TryGetProperty("frames", out var frames) || frames.GetArrayLength() == 0) return false;
        foreach (var group in new[] { probe.GetProperty("streams"), frames })
        {
            foreach (var element in group.EnumerateArray())
            {
                var info = new VideoInfo();
                if (element.TryGetProperty("color_transfer", out var t)) info.ColorTransfer = t.GetString() ?? "";
                if (element.TryGetProperty("color_primaries", out var p)) info.ColorPrimaries = p.GetString() ?? "";
                // ffprobe returns side-data types only. Do not parse absent HDR payload fields.
                if (element.TryGetProperty("side_data_list", out var sideData))
                {
                    foreach (var side in sideData.EnumerateArray())
                    {
                        if (!side.TryGetProperty("side_data_type", out var type)) continue;
                        if (type.GetString() is "Mastering display metadata" or "Content light level metadata") return false;
                        HdrFrameContract.ReadMetadata(side, info);
                    }
                }
                if (HdrFrameContract.IsHdr(info)) return false;
            }
        }
        return true;
    }

    internal static async Task<byte[]> RenderAsync(string path, string encoder, string probe,
        HttpUpscalerService service, string model, int scale, CancellationToken token)
    {
        var metadata = await Cli.Wrap(probe).WithArguments(new[] {
            "-v", "error", "-select_streams", "V:0", "-read_intervals", "%+10", "-show_entries",
            "stream=color_transfer,color_primaries:frame=color_transfer,color_primaries:frame_side_data=side_data_type:stream_side_data=side_data_type",
            "-of", "json", path }).ExecuteBufferedAsync(token);
        using var doc = JsonDocument.Parse(metadata.StandardOutput);
        if (!IsSdr(doc.RootElement)) throw new NotSupportedException();

        var dir = Directory.CreateTempSubdirectory("jellyfin-preview-");
        string Temp(string file) => Path.Combine(dir.FullName, file);
        try
        {
            await Cli.Wrap(encoder).WithArguments(new[] {
                "-nostdin", "-v", "error", "-threads", "2", "-i", path, "-map", "0:V:0", "-t", "10",
                "-vf", "fps=5,scale=w='min(iw,320)':h='min(ih,180)':force_original_aspect_ratio=decrease:force_divisible_by=2,setsar=1",
                "-frames:v", "50", "-threads", "1", Temp("in%03d.png") }).ExecuteAsync(token);

            // Use the explicitly chosen model. The normal image pipeline can silently
            // substitute another model, which would invalidate a labelled comparison.
            var status = await service.GetServiceStatusAsync(token);
            if (status == null || status.ProcessingCount > 0) throw new InvalidOperationException();
            if (status.CurrentModel != model && !await service.EnsureModelLoadedAsync(model, token))
                throw new InvalidOperationException();
            for (int i = 1; i <= 50; i++)
            {
                token.ThrowIfCancellationRequested();
                string input = Temp($"in{i:000}.png");
                if (!File.Exists(input)) break;
                var loaded = await service.GetServiceStatusAsync(token);
                if (loaded?.CurrentModel != model || loaded.InputFrames != 1) throw new InvalidOperationException();
                var bytes = await File.ReadAllBytesAsync(input, token);
                var result = await service.UpscaleImageAsync(bytes, scale, token, requireSuccess: true);
                if (result == null) throw new InvalidDataException();
                var source = Image.Identify(bytes);
                var output = Image.Identify(result);
                if (output.Width != source.Width * scale || output.Height != source.Height * scale)
                    throw new InvalidDataException();
                await File.WriteAllBytesAsync(Temp($"ai{i:000}.png"), result, token);
            }
            if ((await service.GetServiceStatusAsync(token))?.CurrentModel != model) throw new InvalidOperationException();
            var dest = Temp("sample.mp4");
            await Cli.Wrap(encoder).WithArguments(new[] {
                "-nostdin", "-v", "error", "-framerate", "5", "-i", Temp("in%03d.png"),
                "-framerate", "5", "-i", Temp("ai%03d.png"), "-filter_complex",
                $"[0:v]scale=iw*{scale}:ih*{scale}:flags=neighbor,setsar=1[left];[1:v]setsar=1[right];[left][right]hstack=inputs=2,format=yuv420p",
                "-c:v", "libx264", "-threads", "2", "-preset", "veryfast", "-crf", "18",
                "-movflags", "+faststart", dest }).ExecuteAsync(token);
            if (new FileInfo(dest).Length > 16 * 1024 * 1024) throw new InvalidDataException();
            return await File.ReadAllBytesAsync(dest, token);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
