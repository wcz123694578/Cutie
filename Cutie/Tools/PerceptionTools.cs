using Cutie.Contracts;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Cutie.Tools
{
    [McpServerToolType]
    public sealed class PerceptionTools
    {
        private static readonly SemaphoreSlim Slot = new SemaphoreSlim(1, 1);

        [McpServerTool, ToolExecution(ToolKind.Control)]
        [Description("Return one composited timeline PNG at atMs (milliseconds), up to 2 MiB. Standalone only.")]
        public Task<object> GetPreviewFrame(int atMs)
        {
            if (atMs < 0) throw new ArgumentOutOfRangeException(nameof(atMs));
            return Capture(".png", path =>
            {
                if (atMs > VegasToolSupport.Project.Length.ToMilliseconds())
                    throw new ArgumentOutOfRangeException(nameof(atMs));
                new ProjectOutputTools().SavePreviewSnapshot(path, "PNG", atMs);
                if (!File.Exists(path)) throw new IOException("VEGAS did not save a preview frame.");
                return null;
            }, (_, path) => new PreviewResult(path, "image/png", new { source = "timeline", atMs }));
        }

        [McpServerTool, ToolExecution(ToolKind.Control)]
        [Description("Extract original project media, not timeline effects. kind: av (WAV + timestamped JPEG samples, requires both streams; frameCount 1-24 default 6, maxWidth 160-1280 default 640 bounds both dimensions, 2 MiB total), audio (WAV), video (MP4 resource), storyboard (PNG, six bin midpoints, row-major 3x2) or spectrum (PNG, time left to right, frequency bottom to top 0-4000 Hz). Source milliseconds, lengthMs 1-10000. Requires FFmpeg. Standalone only.")]
        public Task<object> GetMediaSegment(uint mediaId, string kind, int startMs = 0, int lengthMs = 5000,
            int frameCount = 6, int maxWidth = 640)
        {
            if (kind != "av" && kind != "audio" && kind != "video" && kind != "storyboard" && kind != "spectrum")
                throw new ArgumentException("Expected av, audio, video, storyboard or spectrum.", nameof(kind));
            if (frameCount < 1 || frameCount > 24) throw new ArgumentOutOfRangeException(nameof(frameCount));
            if (maxWidth < 160 || maxWidth > 1280) throw new ArgumentOutOfRangeException(nameof(maxWidth));
            if (startMs < 0) throw new ArgumentOutOfRangeException(nameof(startMs));
            if (lengthMs < 1 || lengthMs > 10000) throw new ArgumentOutOfRangeException(nameof(lengthMs));
            string extension = kind == "audio" ? ".wav" : kind == "video" ? ".mp4" : ".png";
            string mime = kind == "audio" ? "audio/wav" : kind == "video" ? "video/mp4" : "image/png";
            return Capture(extension, _ =>
                {
                    var media = VegasToolSupport.FindMedia(mediaId);
                    if (media == null) throw new ArgumentException("Project media ID not found.", nameof(mediaId));
                    // VEGAS may report offline and zero duration while the source is still readable.
                    // Validate the file and requested stream in the encoder outside the VEGAS gate.
                    return media.FilePath ?? throw new InvalidOperationException("Media is not file-backed.");
                }, (input, output) =>
                {
                    if (kind == "av")
                        return PreviewEncoder.EncodeAv(input, mediaId, startMs, lengthMs, frameCount, maxWidth);
                    PreviewEncoder.Encode(input, output, startMs, lengthMs, kind);
                    return new PreviewResult(output, mime,
                        new { source = "media", mediaId, kind, startMs, requestedLengthMs = lengthMs });
                });
        }

        private static async Task<object> Capture(string extension, Func<string, string> prepare,
            Func<string, string, PreviewResult> finish)
        {
            string output = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + extension);
            if (!Slot.Wait(0)) throw new InvalidOperationException("Preview busy. Retry after the current preview finishes.");
            try
            {
                string input;
                await ToolExecutor.Gate.WaitAsync().ConfigureAwait(false);
                try { input = await VegasContext.InvokeAsync(() => prepare(output)).ConfigureAwait(false); }
                finally { ToolExecutor.Gate.Release(); }

                return finish(input, output);
            }
            finally
            {
                Slot.Release();
                File.Delete(output);
            }
        }
    }
}
