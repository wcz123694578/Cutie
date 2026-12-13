using Newtonsoft.Json;
using System;
using System.IO;
using System.Collections.Generic;

namespace Cutie.Contracts
{
    internal sealed class PreviewResult
    {
        public object[] content { get; }
        public bool isError => false;

        internal PreviewResult(string path, string mimeType, object timing)
        {
            int remaining = MaxBytes;
            content = new[] { Text(timing), ReadMedia(path, mimeType, ref remaining) };
        }

        internal PreviewResult(string wav, string[] frames, object timing, int startMs, int lengthMs, int frameCount)
        {
            if (frames.Length == 0) throw new IOException("No video samples. Try a shorter interval.");
            int remaining = MaxBytes;
            var blocks = new List<object> { Text(timing), ReadMedia(wav, "audio/wav", ref remaining) };
            for (int i = 0; i < frames.Length; i++)
            {
                // Keep the requested grid even when EOF truncates the last bins.
                double offsetMs = (i + 0.5) * lengthMs / frameCount;
                blocks.Add(Text(new { index = i, targetSourceMs = startMs + offsetMs, targetOffsetMs = offsetMs }));
                blocks.Add(ReadMedia(frames[i], "image/jpeg", ref remaining));
            }
            content = blocks.ToArray();
        }

        private const int MaxBytes = 2 * 1024 * 1024;
        private static object Text(object value) =>
            new { type = "text", text = JsonConvert.SerializeObject(value) };

        private static object ReadMedia(string path, string mimeType, ref int remaining)
        {
            byte[] bytes;
            using (var stream = File.OpenRead(path))
            using (var reader = new BinaryReader(stream))
            {
                if (stream.Length == 0 || stream.Length > remaining)
                    throw new IOException("Preview is empty or exceeds 2 MiB total. Reduce lengthMs, frameCount or maxWidth.");
                bytes = reader.ReadBytes((int)stream.Length);
                remaining -= bytes.Length;
            }

            object media;
            if (mimeType == "video/mp4")
                media = new { type = "resource", resource = new {
                    uri = "urn:uuid:" + Guid.NewGuid(), mimeType, blob = bytes } };
            else
                media = new { type = mimeType == "audio/wav" ? "audio" : "image", mimeType, data = bytes };

            return media;
        }
    }
}
