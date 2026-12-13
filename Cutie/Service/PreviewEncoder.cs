using System;
using System.Diagnostics;
using System.IO;
using Cutie.Contracts;

namespace Cutie
{
    internal static class PreviewEncoder
    {
        internal static PreviewResult EncodeAv(string input, uint mediaId, int startMs, int lengthMs,
            int frameCount, int maxWidth)
        {
            var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "cutie-" + Guid.NewGuid().ToString("N")));
            try
            {
                string wav = Path.Combine(directory.FullName, "audio.wav");
                string pattern = Path.Combine(directory.FullName, "frame-%03d.jpg");
                string filter = $"fps={1000 * frameCount}/{lengthMs}:start_time=0," +
                    $"scale='min(iw,{maxWidth})':'min(ih,{maxWidth})':force_original_aspect_ratio=decrease";
                Run(input, startMs, lengthMs,
                    $"-map 0:a:0 -af aresample=24000:first_pts=0 -ac 1 -c:a pcm_s16le \"{wav}\" " +
                    $"-map 0:V:0 -vf \"{filter}\" -frames:v {frameCount} -q:v 3 -threads 2 \"{pattern}\"");
                var frames = Directory.GetFiles(directory.FullName, "frame-*.jpg");
                Array.Sort(frames, StringComparer.Ordinal);
                var timing = new { source = "media", mediaId, kind = "av", startMs, requestedLengthMs = lengthMs,
                    requestedFrameCount = frameCount, returnedFrameCount = frames.Length, maxWidth,
                    sampling = "Requested bin midpoints, not exact source PTS. Offsets relative to clip start." };
                return new PreviewResult(wav, frames, timing, startMs, lengthMs, frameCount);
            }
            finally
            {
                foreach (var file in directory.GetFiles()) file.Delete();
                directory.Delete();
            }
        }

        internal static void Encode(string input, string output, int startMs, int lengthMs, string kind)
        {
            string options;
            switch (kind)
            {
                case "audio":
                    options = "-map 0:a:0 -ac 1 -ar 24000 -c:a pcm_s16le";
                    break;
                case "video":
                    options = "-map 0:V:0 -map 0:a:0? -vf \"fps=15,scale=854:480:force_original_aspect_ratio=decrease:force_divisible_by=2\" " +
                  "-c:v libx264 -threads 2 -preset veryfast -pix_fmt yuv420p -b:v 800k -maxrate 1000k -bufsize 1000k -c:a aac -ac 2 -b:a 96k";
                    break;
                case "storyboard":
                    options = $"-map 0:V:0 -vf \"fps=6000/{lengthMs},scale=320:180:force_original_aspect_ratio=decrease,tile=3x2\" -frames:v 1 -update 1";
                    break;
                case "spectrum":
                    options = "-filter_complex \"[0:a:0]aformat=channel_layouts=mono,aresample=8000,showspectrumpic=s=960x384:legend=1[v]\" -map \"[v]\" -frames:v 1 -update 1";
                    break;
                default:
                    throw new ArgumentException("Unknown preview kind.", nameof(kind));
            }
            Run(input, startMs, lengthMs, options + $" \"{output}\"");
        }

        private static void Run(string input, int startMs, int lengthMs, string outputs)
        {
            var exe = Environment.GetEnvironmentVariable("CUTIE_FFMPEG") ??
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FFmpeg", "ffmpeg.exe");
            if (!Path.IsPathRooted(exe) || !File.Exists(exe))
                throw new FileNotFoundException("Set CUTIE_FFMPEG to the absolute ffmpeg.exe path.");
            if (!Path.IsPathRooted(input) || !File.Exists(input))
                throw new FileNotFoundException("Source media file is unavailable.");
            var info = new ProcessStartInfo(exe,
                $"-nostdin -n -v error -abort_on empty_output_stream -protocol_whitelist file -threads 2 -ss {startMs}ms -t {lengthMs}ms -i \"{input}\" " +
                $"-t {lengthMs}ms -map_metadata -1 -map_chapters -1 {outputs}")
            {
                UseShellExecute = false, CreateNoWindow = true
            };
            using (var process = Process.Start(info))
            {
                if (!process.WaitForExit(30000))
                {
                    process.Kill();
                    process.WaitForExit();
                    throw new TimeoutException("FFmpeg preview exceeded 30 seconds.");
                }
                if (process.ExitCode != 0)
                    throw new IOException($"FFmpeg failed (exit {process.ExitCode}). Check the source stream, range and encoder availability.");
            }
        }
    }
}
