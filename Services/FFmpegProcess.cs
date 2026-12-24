using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>One run of ffmpeg or ffprobe. Disposing it stops a program that still runs.</summary>
    internal sealed class FFmpegProcess : IDisposable
    {
        private readonly Process _process;
        private readonly StringBuilder _messages = new();

        /// <param name="takesInput">True to write to the program, false to read what it prints.</param>
        public FFmpegProcess(string program, IEnumerable<string> arguments, bool takesInput = false)
        {
            _process = new Process
            {
                StartInfo = new ProcessStartInfo(program, arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardInput = takesInput,
                    RedirectStandardOutput = !takesInput
                }
            };
            _process.ErrorDataReceived += (_, line) =>
            {
                if (line.Data != null && _messages.Length < 1000) _messages.AppendLine(line.Data);
            };
            _process.Start();
            _process.BeginErrorReadLine();
        }

        public Stream Input => _process.StandardInput.BaseStream;
        public Stream Output => _process.StandardOutput.BaseStream;

        /// <summary>Waits for the end. A failure is reported in the program's own words.</summary>
        public async Task FinishAsync(CancellationToken cancellationToken)
        {
            if (_process.StartInfo.RedirectStandardInput) _process.StandardInput.Close();
            await _process.WaitForExitAsync(cancellationToken);
            if (_process.ExitCode != 0)
                throw new InvalidOperationException(
                    $"{Path.GetFileNameWithoutExtension(_process.StartInfo.FileName)} failed (exit code {_process.ExitCode}): {_messages.ToString().Trim()}");
        }

        /// <summary>Everything the program prints.</summary>
        public static async Task<byte[]> ReadAsync(string program, IEnumerable<string> arguments, CancellationToken cancellationToken)
        {
            using var process = new FFmpegProcess(program, arguments);
            using var output = new MemoryStream();
            await process.Output.CopyToAsync(output, cancellationToken);
            await process.FinishAsync(cancellationToken);
            return output.ToArray();
        }

        public void Dispose()
        {
            try
            {
                if (!_process.HasExited) _process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                // It ended by itself in the meantime.
            }
            _process.Dispose();
        }
    }
}
