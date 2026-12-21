using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DnoCoop.GameAdapter
{
    // Each capture owns its pages. Only the exact length byte[] escapes into
    // PreparedCheckpoint. Never retain a large scratch buffer between saves.
    internal sealed class CheckpointEncoding : Stream
    {
        const int PageSize = 32768;
        const int MaxBytes = 67108864;
        readonly List<byte[]> pages = new List<byte[]>();
        readonly string limitError;
        int length;

        CheckpointEncoding(string error) { limitError = error; }

        // Match Json.NET's invariant StringWriter and Encoding.UTF8.GetBytes:
        // replacement fallback, no preamble, one encoder across write boundaries.
        sealed class Utf8Writer : StreamWriter
        {
            internal Utf8Writer(Stream stream) : base(stream, new UTF8Encoding(false, false), 4096) { }
            public override IFormatProvider FormatProvider { get { return CultureInfo.InvariantCulture; } }
        }

        internal static byte[] Bootstrap(JObject root)
        {
            using (var output = new CheckpointEncoding("Bootstrap exceeds limit"))
            {
                using (var text = new Utf8Writer(output))
                using (var json = new JsonTextWriter(text))
                {
                    json.Formatting = Formatting.None;
                    root.WriteTo(json);
                }
                return output.Finish();
            }
        }

        // The default array writer enumerates Int32 values as objects. Keep the
        // ordinary JsonWriter tokens but load each fog cell as a signed Int32.
        sealed class FogCells : JsonConverter
        {
            readonly ReplicaBaseline replica;

            internal FogCells(ReplicaBaseline value) { replica = value; }
            public override bool CanConvert(Type type) { return type == typeof(int[]); }
            public override bool CanRead { get { return false; } }
            public override object ReadJson(JsonReader reader, Type type, object current, JsonSerializer serializer)
            {
                throw new NotSupportedException();
            }

            public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
            {
                var cells = value as int[];
                if (cells == null || (cells != replica.Explored && cells != replica.Visible))
                {
                    // No converter on this fallback serializer. Even a future
                    // unrelated integer array keeps the default Json.NET path.
                    JsonSerializer.Create().Serialize(writer, value, null);
                    return;
                }
                writer.WriteStartArray();
                for (int i = 0; i < cells.Length; i++) writer.WriteValue(cells[i]);
                writer.WriteEndArray();
            }
        }

        internal static byte[] Replica(object baseline)
        {
            // A configured default factory, even one returning null, must run
            // exactly as it would under JsonConvert.SerializeObject(object).
            var replica = baseline as ReplicaBaseline;
            JsonSerializer serializer;
            if (replica != null && JsonConvert.DefaultSettings == null)
            {
                serializer = JsonSerializer.Create();
                serializer.Converters.Add(new FogCells(replica));
            }
            else serializer = JsonSerializer.CreateDefault();
            using (var output = new CheckpointEncoding("Replica byte limit"))
            {
                using (var text = new Utf8Writer(output))
                using (var json = new JsonTextWriter(text))
                {
                    json.Formatting = serializer.Formatting;
                    serializer.Serialize(json, baseline, null);
                }
                return output.Finish();
            }
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (buffer == null) throw new ArgumentNullException("buffer");
            if (offset < 0 || count < 0 || offset > buffer.Length - count)
                throw new ArgumentOutOfRangeException();
            if (count > MaxBytes - length) throw new InvalidDataException(limitError);
            while (count > 0)
            {
                int within = length % PageSize;
                if (within == 0) pages.Add(new byte[PageSize]);
                int n = Math.Min(PageSize - within, count);
                Buffer.BlockCopy(buffer, offset, pages[pages.Count - 1], within, n);
                length += n;
                offset += n;
                count -= n;
            }
        }

        byte[] Finish()
        {
            var bytes = new byte[length];
            for (int i = 0; i < pages.Count; i++)
            {
                int offset = i * PageSize;
                Buffer.BlockCopy(pages[i], 0, bytes, offset, Math.Min(PageSize, length - offset));
            }
            return bytes;
        }

        public override bool CanWrite { get { return true; } }
        public override bool CanRead { get { return false; } }
        public override bool CanSeek { get { return false; } }
        public override long Length { get { return length; } }
        public override long Position { get { return length; } set { throw new NotSupportedException(); } }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
        public override void SetLength(long value) { throw new NotSupportedException(); }
    }
}
