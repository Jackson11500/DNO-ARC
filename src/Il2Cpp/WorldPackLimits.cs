using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DnoCoop.Il2Cpp
{
    // Bounded structural preflight. This neither deserializes objects
    // nor authorizes any decoder. The caller owns the buffer and must keep it
    // unchanged while scanning. A binary value is opaque, never a nested file.
    internal static class WorldPackLimits
    {
        // p103 BootstrapWire.MaxFileBytes and the native fog grid ceiling.
        // The remaining limits are conservative scanner policy, not game ABI.
        internal const int MaxBytes = 64 * 1024 * 1024;
        internal const int MaxArrayItems = 4 * 1024 * 1024;
        internal const int MaxNodes = 16 * 1024 * 1024;
        internal const int MaxDepth = 32;
        internal const int MaxStringBytes = 1024 * 1024;
        internal const int MaxBinaryBytes = 16 * 1024 * 1024;
        internal const int MaxMapPairs = 16384;
        internal const int MaxTotalPairs = 262144;
        internal const int MaxKeyBytes = 256;
        internal const int MaxTotalKeyBytes = 8 * 1024 * 1024;

        internal enum Kind { Nil, Boolean, Integer, Float, String, Binary, Array, Map }

        // No raw tags (a fixint could itself be data), keys, decoded text,
        // retained input or native type names in the result.
        internal struct Summary
        {
            internal Kind Root;
            internal int Bytes, Nodes, Depth;
            internal int Arrays, Maps, Pairs, Strings, Binaries;
            internal int KeyBytes, StringBytes, BinaryBytes;
            internal int LargestArray, LargestMap, LargestString, LargestBinary;
        }

        internal static Summary Inspect(byte[] data)
        {
            return Inspect(data, 0, data == null ? 0 : data.Length);
        }

        // Only caller-established framing is accepted. Do not guess a header,
        // scan forward for a plausible prefix or accept a second root.
        internal static Summary Inspect(byte[] data, int offset, int count)
        {
            if (data == null || offset < 0 || count < 1 || count > MaxBytes || offset > data.Length - count)
                throw new InvalidDataException("Invalid MessagePack slice or byte budget");
            return new Scanner(data, offset, count).Run();
        }

        internal struct Key
        {
            internal int Start, Length;
        }

        internal sealed class Scanner : IComparer<Key>
        {
            static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
            readonly byte[] data;
            readonly int start, end;
            int position;
            Summary summary;

            internal Scanner(byte[] data, int offset, int count)
            {
                this.data = data;
                position = start = offset;
                end = offset + count;
                summary.Bytes = count;
            }

            internal Summary Run()
            {
                summary.Root = Value(1);
                if (position != end) throw Invalid("trailing bytes");
                return summary;
            }

            // The directory reader consumes a fixed local schema using the
            // same bounds as the general structural pass. All other fields
            // are still walked, including nested maps, arrays and keys.
            internal int Offset { get { return position - start; } }

            internal int PeekTag()
            {
                if (position >= end) throw Invalid("missing value");
                return data[position];
            }

            internal void Skip(int depth) { Value(depth); }

            internal void Finish()
            {
                if (position != end) throw Invalid("trailing bytes");
            }

            internal bool Nil(int depth)
            {
                if (position >= end || data[position] != 0xc0) return false;
                Node(depth);
                return true;
            }

            internal bool Boolean(int depth)
            {
                int tag = Node(depth);
                if (tag != 0xc2 && tag != 0xc3) throw Invalid("expected Boolean");
                return tag == 0xc3;
            }

            // Shared with .NET Framework test harnesses that lack
            // BitConverter.Int32BitsToSingle. Word has already converted the
            // wire byte order. Reinterpret its bits without a per-value array.
            [StructLayout(LayoutKind.Explicit)]
            struct SingleValue
            {
                [FieldOffset(0)] internal uint Bits;
                [FieldOffset(0)] internal float Value;
            }

            internal float Single(int depth)
            {
                if (Node(depth) != 0xca) throw Invalid("expected Single");
                return new SingleValue { Bits = SingleBits() }.Value;
            }

            uint SingleBits()
            {
                uint bits = Word(4);
                if ((bits & 0x7f800000u) == 0x7f800000u) throw Invalid("non-finite float");
                return bits;
            }

            // Consume only a non-nil string. Nullable callers must check Nil
            // first. Text checks the UTF-8 and byte budget before allocation.
            internal string String(int depth, int max)
            {
                if (max < 0) throw Invalid("negative string budget");
                Key text = Text(Node(depth),Math.Min(max,MaxStringBytes));
                return Utf8.GetString(data,text.Start,text.Length);
            }

            // Consume the whole binary value without exposing any bytes.
            internal int BinaryLength(int depth, int max)
            {
                if (max < 0) throw Invalid("negative binary budget");
                return Binary(Node(depth),Math.Min(max,MaxBinaryBytes));
            }

            // Only a zero-initialized *local* FixedString sample may use
            // the alternate storage-sized representation. Re-encoding must
            // reproduce every byte before it counts as an observation.
            internal void EmptyFixedSample(int depth)
            {
                int length=BinaryLength(depth,64);
                if(length!=0 && length!=64)throw Invalid("unexpected sample length");
                for(int i=position-length;i<position;i++)
                    if(data[i]!=0)throw Invalid("nonzero fixed sample");
            }

            int Binary(byte tag, int max)
            {
                if (tag < 0xc4 || tag > 0xc6) throw Invalid("expected binary");
                int length = Limit(Word(1 << (tag - 0xc4)),max,"binary limit");
                Take(length);
                ++summary.Binaries;
                summary.BinaryBytes += length;
                summary.LargestBinary = Math.Max(summary.LargestBinary,length);
                return length;
            }

            internal int Integer(int depth)
            {
                int tag = Node(depth);
                if (tag <= 127) return tag;
                if (tag >= 0xe0) return tag - 256;
                if (tag < 0xcc || tag > 0xd3) throw Invalid("expected Int32");
                bool signed = tag >= 0xd0;
                int width = 1 << (tag & 3);
                uint hi = width == 8 ? Word(4) : 0;
                uint lo = Word(Math.Min(width,4));
                if (width == 8)
                {
                    uint extension = signed && lo > int.MaxValue ? uint.MaxValue : 0;
                    if (hi != extension) throw Invalid("Int64 outside Int32");
                }
                if (!signed && lo > int.MaxValue) throw Invalid("UInt32 outside Int32");
                if (signed && width == 1) return unchecked((sbyte)lo);
                if (signed && width == 2) return unchecked((short)lo);
                return unchecked((int)lo);
            }

            internal int ArrayLength(int depth, int max)
            {
                int tag = Node(depth);
                uint length;
                if (tag >= 0x90 && tag < 0xa0) length = (uint)(tag & 15);
                else if (tag == 0xdc || tag == 0xdd) length = Word(tag == 0xdc ? 2 : 4);
                else throw Invalid("expected array");
                int count = Limit(length,Math.Min(max,MaxArrayItems),"array limit");
                Children(count,depth);
                return count;
            }

            InvalidDataException Invalid(string reason)
            {
                return new InvalidDataException("MessagePack " + reason + " at byte " + (position - start));
            }

            int Take(int length)
            {
                if (length < 0 || length > end - position) throw Invalid("truncated value");
                int first = position;
                position += length;
                return first;
            }

            // Unsigned, big-endian lengths are bounded before narrowing.
            uint Word(int width)
            {
                int first = Take(width);
                uint value = 0;
                for (int i = 0; i < width; ++i) value = (value << 8) | data[first + i];
                return value;
            }

            int Limit(uint size, int max, string label)
            {
                if (size > max) throw Invalid(label);
                return (int)size;
            }

            byte Node(int depth)
            {
                if (depth > MaxDepth) throw Invalid("depth limit");
                if (++summary.Nodes > MaxNodes) throw Invalid("node limit");
                if (depth > summary.Depth) summary.Depth = depth;
                return data[Take(1)];
            }

            // Reject impossible counts before looping or constructing a key
            // set. Every immediate child needs at least one byte and one node.
            void Children(int count, int depth)
            {
                if (count > MaxNodes - summary.Nodes) throw Invalid("node limit");
                if (count > end - position) throw Invalid("truncated container");
                if (count != 0 && depth == MaxDepth) throw Invalid("depth limit");
            }

            Kind ArrayValue(uint size, int depth)
            {
                int count = Limit(size, MaxArrayItems, "array limit");
                Children(count, depth);
                ++summary.Arrays;
                summary.LargestArray = Math.Max(summary.LargestArray, count);
                for (int i = 0; i < count; ++i) Value(depth + 1);
                return Kind.Array;
            }

            // A balanced tree bounds lookup even for adversarial keys. Compare
            // validated UTF-8 byte ranges ordinally within each map, without
            // allocating a string per key or applying culture/normalization.
            public int Compare(Key a, Key b)
            {
                int n = Math.Min(a.Length, b.Length);
                for (int i = 0; i < n; ++i)
                {
                    int delta = data[a.Start + i] - data[b.Start + i];
                    if (delta != 0) return delta;
                }
                return a.Length - b.Length;
            }

            bool Reserved(Key key)
            {
                // Reserve serializer metadata keys, including $type/$ref and
                // __type. Ordinary strings are never interpreted as type names.
                if (key.Length == 0 || data[key.Start] == '$') return true;
                const string marker = "__type";
                bool type = key.Length >= marker.Length;
                for (int i = 0; i < key.Length; ++i)
                {
                    int b = data[key.Start + i];
                    if (b < 32 || b == 127) return true;
                    if (type && i < marker.Length)
                    {
                        if (b >= 'A' && b <= 'Z') b += 'a' - 'A';
                        if (b != marker[i]) type = false;
                    }
                }
                return type;
            }

            Kind MapValue(uint size, int depth)
            {
                int count = Limit(size, MaxMapPairs, "map limit");
                if (count > MaxTotalPairs - summary.Pairs) throw Invalid("total pair limit");
                Children(2 * count, depth);
                ++summary.Maps;
                summary.Pairs += count;
                summary.LargestMap = Math.Max(summary.LargestMap, count);
                SortedSet<Key> keys = count > 1 ? new SortedSet<Key>(this) : null;
                for (int i = 0; i < count; ++i)
                {
                    Key key = Text(Node(depth + 1), MaxKeyBytes);
                    if (key.Length > MaxTotalKeyBytes - summary.KeyBytes) throw Invalid("key byte budget");
                    summary.KeyBytes += key.Length;
                    if (Reserved(key)) throw Invalid("reserved map key");
                    if (keys != null && !keys.Add(key)) throw Invalid("duplicate map key");
                    Value(depth + 1);
                }
                return Kind.Map;
            }

            Key Text(byte tag, int max)
            {
                uint size;
                if (tag >= 0xa0 && tag <= 0xbf) size = (uint)(tag & 31);
                else if (tag >= 0xd9 && tag <= 0xdb) size = Word(1 << (tag - 0xd9));
                else throw Invalid("non-string map key");
                int length = Limit(size, max, "string limit");
                int first = Take(length);
                try { Utf8.GetCharCount(data, first, length); }
                catch (DecoderFallbackException) { throw Invalid("malformed UTF-8"); }
                ++summary.Strings; // Includes map keys, as does Nodes.
                summary.StringBytes += length;
                summary.LargestString = Math.Max(summary.LargestString, length);
                return new Key { Start = first, Length = length };
            }

            Kind Value(int depth)
            {
                byte tag = Node(depth);
                if (tag <= 0x7f || tag >= 0xe0) return Kind.Integer;
                if (tag <= 0x8f) return MapValue((uint)(tag & 15), depth);
                if (tag <= 0x9f) return ArrayValue((uint)(tag & 15), depth);
                if (tag <= 0xbf || (tag >= 0xd9 && tag <= 0xdb))
                {
                    Text(tag, MaxStringBytes);
                    return Kind.String;
                }
                switch (tag)
                {
                    case 0xc0: return Kind.Nil;
                    case 0xc2: case 0xc3: return Kind.Boolean;
                    case 0xc4: case 0xc5: case 0xc6:
                        Binary(tag,MaxBinaryBytes);
                        return Kind.Binary;
                    case 0xca:
                        SingleBits();
                        return Kind.Float;
                    case 0xcb:
                        uint high = Word(4);
                        Take(4);
                        if ((high & 0x7ff00000u) == 0x7ff00000u) throw Invalid("non-finite float");
                        return Kind.Float;
                    case 0xcc: case 0xcd: case 0xce: case 0xcf:
                    case 0xd0: case 0xd1: case 0xd2: case 0xd3:
                        Take(1 << (tag & 3));
                        return Kind.Integer;
                    case 0xdc: case 0xdd: return ArrayValue(Word(tag == 0xdc ? 2 : 4), depth);
                    case 0xde: case 0xdf: return MapValue(Word(tag == 0xde ? 2 : 4), depth);
                    case 0xc1: throw Invalid("reserved code");
                    // All ext and fixext forms, including timestamps, typeless
                    // objects and compression. Never dispatch an extension.
                    default: throw Invalid("extensions disabled");
                }
            }
        }
    }
}
