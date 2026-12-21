using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;

// Offline reader for the compact table widths observed in Unity 6000.7.0f1
// (metadata 112). Other index widths are rejected, never inferred silently.
internal sealed class Metadata112
{
    internal sealed class Definition
    {
        public int Id;
        public string Assembly, Name, FullName;
        public int Fields, FieldCount, Methods, MethodCount;
        public string Key { get { return Assembly + ":" + FullName; } }
    }

    struct Table
    {
        public int Offset, Size, Count, Width;
        public int Row(int index)
        {
            Require(index >= 0 && index < Count, "row index out of range");
            return Offset + Width * index;
        }
    }

    readonly byte[] data;
    readonly Table strings, signatures, methods, parameters, fields, nested, types, images;
    readonly Dictionary<int, Definition> byValue = new Dictionary<int, Definition>();
    readonly HashSet<int> starts = new HashSet<int>();
    static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    internal readonly Definition[] Definitions;
    internal int ImageCount { get { return images.Count; } }
    internal int MethodCount { get { return methods.Count; } }
    internal int FieldCount { get { return fields.Count; } }
    internal int SignatureCount { get { return starts.Count; } }

    static void Require(bool ok, string what)
    {
        if (!ok) throw new InvalidDataException("Unsupported or invalid metadata v112 layout: " + what);
    }

    int I32(int pos) { return BitConverter.ToInt32(data, pos); }
    int U16(int pos) { return BitConverter.ToUInt16(data, pos); }

    Table ReadTable(int id, int width)
    {
        int p = 8 + 12 * id;
        var table = new Table { Offset = I32(p), Size = I32(p+4), Count = I32(p+8), Width = width };
        Require(table.Offset >= 548 && table.Size >= 0 && table.Count > 0 &&
            table.Size <= data.Length - table.Offset &&
            (width == 0 ? table.Count <= table.Size : (long)table.Count * width == table.Size),
            "table " + id);
        return table;
    }

    string Text(int row)
    {
        int pos = I32(row);
        Require(pos >= 0 && pos < strings.Size, "string index");
        int start = strings.Offset + pos;
        int end = Array.IndexOf(data, (byte)0, start, strings.Size - pos);
        Require(end >= start && end - start <= 65535, "string terminator");
        return Utf8.GetString(data, start, end - start);
    }

    internal Metadata112(byte[] input)
    {
        data = input;
        Require(BitConverter.IsLittleEndian && data.Length >= 548 &&
            BitConverter.ToUInt32(data,0) == 0xFAB11BAFu && I32(4) == 112 && I32(8) == 548,
            "expected little-endian Unity metadata 112 with 45 table descriptors");
        for (int p = 8; p < 548; p += 12)
        {
            int offset = I32(p), length = I32(p+4);
            Require(offset >= 0 && length >= 0 && offset <= data.Length - length, "section bounds");
        }
        strings = ReadTable(2,0);
        signatures = ReadTable(5,0);
        methods = ReadTable(6,22);
        parameters = ReadTable(11,4);
        fields = ReadTable(12,8);
        nested = ReadTable(16,4);
        types = ReadTable(20,68);
        images = ReadTable(23,70);
        Require(types.Count < 65535, "type index width");

        int cursor = 0;
        while (cursor < signatures.Size)
        {
            Require(signatures.Size - cursor >= 5, "signature header");
            starts.Add(cursor);
            cursor += 5 + data[signatures.Offset + cursor + 4] * 4;
        }
        Require(cursor == signatures.Size && starts.Count == signatures.Count, "signature table");

        Definitions = new Definition[types.Count];
        int[] parent = Enumerable.Repeat(-1,types.Count).ToArray();
        int typeIndex = 0, methodIndex = 0, fieldIndex = 0;
        for (int i = 0; i < images.Count; ++i)
        {
            int image = images.Row(i);
            string assembly = Path.GetFileNameWithoutExtension(Text(image));
            int start = U16(image+8), count = I32(image+10);
            Require(start == typeIndex && count >= 0 && count <= types.Count - start, "image type range");
            for (int limit = start + count; typeIndex < limit; ++typeIndex)
            {
                int p = types.Row(typeIndex);
                string name = Text(p), ns = Text(p+4);
                int owner = parent[typeIndex];
                Require(owner < 0 ? I32(p+12) == -1 :
                    owner >= start && I32(p+12) == I32(types.Row(owner)+8), "declaring type");
                var t = new Definition {
                    Id = typeIndex, Assembly = assembly, Name = name,
                    FullName = owner >= 0 ? Definitions[owner].FullName + "/" + name :
                        String.IsNullOrEmpty(ns) ? name : ns + "." + name,
                    Fields = I32(p+26), FieldCount = U16(p+52),
                    Methods = methodIndex, MethodCount = U16(p+48)
                };
                Definitions[typeIndex] = t;
                byValue.Add(I32(p+8), t);
                for (int k = 0; k < U16(p+56); ++k)
                {
                    int child = I32(nested.Row(U16(p+38)+k));
                    Require(child > typeIndex && child < limit && parent[child] == -1, "nested type");
                    parent[child] = typeIndex;
                }
                if (t.FieldCount != 0)
                {
                    Require(t.Fields == fieldIndex && t.FieldCount <= fields.Count - fieldIndex, "field range");
                    fieldIndex += t.FieldCount;
                }
                // Synthetic IL2CPP COM types have methodStart=-1 even with methods.
                // For every method independently check the declaring type index.
                Require(t.MethodCount == 0 || I32(p+30) == methodIndex || I32(p+30) == -1, "method start");
                for (int k = 0; k < t.MethodCount; ++k)
                {
                    int m = methods.Row(methodIndex++);
                    Require(U16(m+4) == typeIndex && starts.Contains(I32(m+18)), "method owner/signature");
                    int arity = data[signatures.Offset + I32(m+18) + 4];
                    Require(arity == 0 || (I32(m+6) >= 0 && I32(m+6) <= parameters.Count - arity), "parameters");
                }
            }
        }
        Require(typeIndex == types.Count && fieldIndex == fields.Count && methodIndex == methods.Count, "table totals");
    }

    // Metadata stores runtime type indices, not TypeDef numbers. Generic,
    // byref, array and attributed variants can need native registration data.
    internal Func<int,string> AdditionalTypeHint { get; set; }
    string TypeHint(int index)
    {
        Definition t;
        if (byValue.TryGetValue(index, out t)) return t.FullName;
        string hint = AdditionalTypeHint == null ? null : AdditionalTypeHint(index);
        return hint ?? "#" + index;
    }

    internal IEnumerable<string[]> Members(Definition t)
    {
        for (int i = 0; i < t.FieldCount; ++i)
        {
            int f = fields.Row(t.Fields + i);
            yield return new[]{t.Assembly, t.FullName, "field", Text(f), "", TypeHint(I32(f+4)), ""};
        }
        for (int i = 0; i < t.MethodCount; ++i)
        {
            int m = methods.Row(t.Methods + i);
            int sig = signatures.Offset + I32(m+18);
            int argc = data[sig+4];
            var args = new string[argc];
            for (int j = 0; j < argc; ++j)
                args[j] = TypeHint(I32(sig+5+4*j)) + " " + Text(parameters.Row(I32(m+6)+j));
            yield return new[]{t.Assembly, t.FullName, (U16(m+12)&16)!=0 ? "static method" : "method",
                Text(m), argc.ToString(), TypeHint(I32(sig)), String.Join(", ", args)};
        }
    }
}
