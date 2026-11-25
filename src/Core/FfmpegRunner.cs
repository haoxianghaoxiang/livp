using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace LiveAlbum.Core
{
    /// <summary>
    /// Wraps ffmpeg.exe. Arguments are passed as an array and quoted by hand
    /// because net48 has no ProcessStartInfo.ArgumentList. ffmpeg only ever sees
    /// short cache paths and fixed file names, never the photo folder.
    /// </summary>
    public sealed class FfmpegRunner
    {
        private readonly string _exePath;

        public FfmpegRunner(string exePath)
        {
            _exePath = exePath;
        }

        public static FfmpegRunner Discover()
        {
            string beside = Path.Combine(AppPaths.AppFolder, "ffmpeg.exe");
            if (File.Exists(PathEx.ToExtended(beside))) return new FfmpegRunner(beside);

            string inTools = Path.Combine(AppPaths.AppFolder, "tools", "ffmpeg.exe");
            if (File.Exists(PathEx.ToExtended(inTools))) return new FfmpegRunner(inTools);

            return new FfmpegRunner(beside);
        }

        public string ExePath => _exePath;

        public bool IsAvailable => File.Exists(PathEx.ToExtended(_exePath));

        /// <summary>Version banner, only probed from the settings page (kept off the startup path).</summary>
        public string? GetVersion()
        {
            if (!IsAvailable) return null;
            try
            {
                var result = Run(new[] { "-hide_banner", "-version" }, TimeSpan.FromSeconds(10), CancellationToken.None);
                if (result.ExitCode != 0) return null;
                string[] lines = result.Output.Split('\n');
                return lines.Length > 0 ? lines[0].Trim() : null;
            }
            catch
            {
                return null;
            }
        }

        public sealed class RunResult
        {
            public RunResult(int exitCode, string output)
            {
                ExitCode = exitCode;
                Output = output;
            }

            public int ExitCode { get; }
            public string Output { get; }
        }

        public RunResult Run(string[] args, TimeSpan timeout, CancellationToken ct)
        {
            var psi = new ProcessStartInfo
            {
                FileName = _exePath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            psi.Arguments = QuoteAll(args);

            using var process = new Process { StartInfo = psi };
            var output = new StringBuilder();
            var gate = new object();

            DataReceivedEventHandler onData = (_, e) =>
            {
                if (e.Data == null) return;
                lock (gate) output.AppendLine(e.Data);
            };

            process.OutputDataReceived += onData;
            process.ErrorDataReceived += onData;

            if (!process.Start())
                throw new InvalidOperationException("ffmpeg 启动失败");

            try { process.PriorityClass = ProcessPriorityClass.BelowNormal; }
            catch (Exception) { /* not fatal */ }

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            using var timeoutCts = new CancellationTokenSource(timeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
            using var registration = linked.Token.Register(() =>
            {
                try
                {
                    if (!process.HasExited) process.Kill();
                }
                catch (Exception) { }
            });

            process.WaitForExit();

            int exit = -1;
            try { exit = process.ExitCode; } catch (System.InvalidOperationException) { }

            lock (gate)
            {
                if (linked.IsCancellationRequested && exit != 0)
                {
                    // Distinguish cancel from timeout in the returned text only;
                    // callers also hold their own token.
                    output.AppendLine(ct.IsCancellationRequested ? "[cancelled]" : "[timeout]");
                }
                return new RunResult(exit, output.ToString());
            }
        }

        /// <summary>Command-line quoting for Windows/POSIX argv rules used by ffmpeg.</summary>
        public static string Quote(string value)
        {
            if (value.Length > 0 && value.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return value;

            var sb = new StringBuilder("\"");
            int backslashes = 0;
            foreach (char c in value)
            {
                if (c == '\\')
                {
                    backslashes++;
                    continue;
                }
                if (c == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                    backslashes = 0;
                    continue;
                }
                if (backslashes > 0)
                {
                    sb.Append('\\', backslashes);
                    backslashes = 0;
                }
                sb.Append(c);
            }

            if (backslashes > 0) sb.Append('\\', backslashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        private static string QuoteAll(string[] args)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < args.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(Quote(args[i]));
            }
            return sb.ToString();
        }
    }
}