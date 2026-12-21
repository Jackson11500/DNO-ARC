using System;
using System.IO;

namespace DnoCoop.Il2Cpp
{
    // One observed dno_1.0.223_r framing. Do not search for magic, select a
    // fallback codec or dispatch an extension through the game's serializer.
    // A structural pass is not permission to materialize native objects.
    internal static class WorldEnvelope
    {
        const int MaxBytes = WorldPackLimits.MaxBytes;
        internal const int MaxBlocks = 16384; // scanner policy, not a game constant
        const int Fields = 83;
        static readonly byte[] Header = { 0x44, 0x4e, 0x4f, 0x53, 0x41, 0x56, 0x45, 0, 1, 1 };

        static void Require(bool ok, string reason)
        {
            if (!ok) throw new InvalidDataException("World envelope: " + reason);
        }

        // A bounded slice of the outer frame, extension or one LZ4 block.
        struct Cursor
        {
            readonly byte[] data;
            readonly int end;
            int at;

            internal Cursor(byte[] data, int start, int length)
            {
                this.data = data;
                at = start;
                end = start + length;
            }

            internal int Remaining { get { return end - at; } }

            internal Cursor Slice(int count)
            {
                Require(count >= 0 && count <= Remaining, "truncated slice");
                var child = new Cursor(data, at, count);
                at += count;
                return child;
            }

            internal int Byte()
            {
                Require(at < end, "truncated field");
                return data[at++];
            }

            // All MessagePack framing lengths are unsigned, big endian.
            internal int Number(int width, int minimum, int limit)
            {
                uint value = 0;
                for (int i = 0; i < width; ++i) value = (value << 8) | (uint)Byte();
                Require(value >= minimum && value <= limit, "noncanonical or excessive length");
                return (int)value;
            }

            internal int BlockCount()
            {
                int tag = Byte();
                if (tag >= 0x92 && tag <= 0x9f) return tag - 0x91;
                Require(tag == 0xdc, "expected a bounded flat block array");
                return Number(2, 16, MaxBlocks + 1) - 1;
            }

            // MessagePack-CSharp Lz4BlockArray emits a single ext(98)
            // containing one shortest positive integer per independent bin32.
            internal Cursor Sizes(int count)
            {
                int tag = Byte(), size;
                if (tag >= 0xd4 && tag <= 0xd8) size = 1 << (tag - 0xd4);
                else
                {
                    Require(tag >= 0xc7 && tag <= 0xc9, "missing block sizes");
                    size = Number(1 << (tag - 0xc7), tag == 0xc7 ? 1 : tag == 0xc8 ? 256 : 65536, count * 5);
                    Require(size > 16 || (size & (size - 1)) != 0, "expected fixed extension");
                }
                Require(size >= count && size <= count * 5 && Byte() == 98, "invalid block descriptor");
                return Slice(size);
            }

            internal int OutputLength()
            {
                int tag = Byte();
                if (tag >= 1 && tag <= 127) return tag;
                Require(tag >= 0xcc && tag <= 0xce, "invalid size type");
                return Number(1 << (tag - 0xcc), tag == 0xcc ? 128 : tag == 0xcd ? 256 : 65536, MaxBytes);
            }

            int Run(int nibble, int available)
            {
                Require(nibble <= available, "overlong LZ4 run");
                if (nibble != 15) return nibble;
                int n = nibble, more;
                do
                {
                    more = Byte();
                    Require(more <= available - n, "overlong LZ4 extension");
                    n += more;
                }
                while (more == 255);
                return n;
            }

            internal void Decode(byte[] output, int start, int size)
            {
                int written = 0;
                while (true)
                {
                    int token = Byte();
                    int literals = Run(token >> 4, size - written);
                    Require(literals <= Remaining, "truncated LZ4 literals");
                    if (output != null && literals != 0)
                        Buffer.BlockCopy(data, at, output, start + written, literals);
                    at += literals;
                    written += literals;
                    if (at == end)
                    {
                        // Accept only the writer's literal-only final token.
                        Require((token & 15) == 0 && written == size && literals >= Math.Min(5, size),
                            "invalid LZ4 ending or output length");
                        return;
                    }

                    Require(size - written >= 12, "late LZ4 match");
                    int offset = Byte() | (Byte() << 8);
                    Require(offset != 0 && offset <= written, "invalid LZ4 offset");
                    int match = 4 + Run(token & 15, size - written - 4 - 5);
                    if (output != null)
                    {
                        // A match may repeat its own prefix. Each copy reads
                        // only bytes already produced within this block.
                        int source = start + written - offset;
                        for (int copied = 0; copied < match; )
                        {
                            int n = Math.Min(offset + copied, match - copied);
                            Buffer.BlockCopy(output, source, output, start + written + copied, n);
                            copied += n;
                        }
                    }
                    written += match;
                }
            }
        }

        // Pass cursors by value so both passes use the same boundaries.
        static int Blocks(Cursor input, Cursor sizes, int count, byte[] output)
        {
            int total = 0;
            int limit = output == null ? MaxBytes : output.Length;
            for (int i = 0; i < count; ++i)
            {
                int size = sizes.OutputLength();
                Require(size <= limit - total, "output budget");
                Require(input.Byte() == 0xc6, "expected bin32");
                int bytes = input.Number(4, 2, size + size / 255 + 16);
                var block = input.Slice(bytes);
                block.Decode(output, total, size);
                total += size;
            }
            Require(sizes.Remaining == 0 && input.Remaining == 0, "trailing size or block data");
            return total;
        }

        // Input is caller-owned and must remain unchanged during both passes.
        // The returned buffer is private. No native decoder is invoked.
        internal static byte[] Unpack(byte[] sample)
        {
            Require(sample != null && sample.Length <= MaxBytes, "input budget");
            var input = new Cursor(sample, 0, sample.Length);
            foreach (byte expected in Header) Require(input.Byte() == expected, "unsupported header");
            int count = input.BlockCount();
            var sizes = input.Sizes(count);
            // Validate all expansion lengths, offsets and final sequences
            // before allocating based on any length from the envelope.
            int length = Blocks(input, sizes, count, null);
            Require(length >= 3 + Fields, "short container");
            byte[] plain = new byte[length];
            Require(Blocks(input, sizes, count, plain) == length, "inconsistent size");
            Require(plain[0] == 0xdc && plain[1] == 0 && plain[2] == Fields, "unexpected container shape");
            WorldPackLimits.Inspect(plain);
            return plain;
        }
    }
}
