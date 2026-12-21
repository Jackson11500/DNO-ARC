using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace DnoCoop.Il2Cpp
{
    // Check one unpacked v112 MessagePack value without
    // constructing a world. Directory, identity and gameplay checks remain
    // separate. Even zero opaque values does not authorize a native reader.
    internal static class WorldSchemaCheck
    {
        internal struct Report
        {
            internal int Records, Arrays, EnumValues;
            internal int OpaqueTypes, OpaqueRoots, OpaqueValues;
            internal string Formatters;
            internal int FirstBinaryLength;
            internal bool DecodeAuthorized { get { return false; } }
        }

        // Stable v112 IDs in Shapes and Formatters. Types 1-7, 9 and 10
        // belong to Unity.Mathematics. These names never enter the report.
        // 0 Door407.DOTS.Core.Runtime.Components.ObjectId
        // 1 float2, 2 bool4, 3 float3, 4 float4, 5 int2, 6 int4, 7 float2x3
        // 8 Unity.Collections.FixedString64Bytes, 9 quaternion, 10 int3
        const int FormatterCount = 11, ItemLimit = 80;

        // Recompute and compare with TestWorldSchemaCheck.ps1 -Allowlist <audit directory>.
        // Anonymous key shapes from the 1.0.223_r metadata, postorder with
        // identical rows folded. Last row is the root. This is a conservative
        // candidate layout, not evidence of actual wire format or defaults.
        // # = record, ! = custom formatter, ? = nullable/class, a = array/list,
        // e = enum storage, i/u/s = Int32/Byte/Int16, b/f/t = Boolean/Single/String.
        internal const string Shapes =
            "b f;" +
            "i f f ai ai b;" +
            "!0 i i i i;" +
            "i i i #2;" +
            "eu f f i;" +
            "i i i i i i;" +
            "eu i;" +
            "f f f f f f f;" +
            "i i b b b b !1 u f i #4 f #5 i #6 i i !1 !1 b b b i b #7 i f b b b f i f f f i f b b b !2 i;" +
            "i eu;" +
            "!5;" +
            "f i;" +
            "f !3 f;" +
            "!3 !3 f;" +
            "f f f f;" +
            "#14;" +
            "i i b !3 !4 i i i f f f f f i i b #10 i i u i !6 !1 ei ei ei ei !7 !1 !1 !1 !1 !1 f f f f !3 ?#11 !3 !3 !5 !3 b f f #12 f f ei ei f b f f !1 i #13 b b i !1 f b b b f !3 f i !3 !3 i b b i f !1 b b i i !1 f #15 b b !8 b f;" +
            "i i !3 !4 i i i f b b b i f f f f f i !5 i i f b f f #13 b f b b i !3;" +
            "i i !1 !4 i;" +
            "b f f f !3;" +
            "f f f f eu eu b;" +
            "f;" +
            "i i i;" +
            "i #22;" +
            "#22;" +
            "i #23 #23 #23 #23 #23 #23 #24 #24 #24 i;" +
            "i i i !1 b b;" +
            "i;" +
            "i !1 eu;" +
            "i !3 !4 i;" +
            "i !3 !4 i i f;" +
            "i i !3 !4 f;" +
            "!1 !4 !1 !4 i i i i;" +
            "eu;" +
            "a#27 a#27;" +
            "ei f i i i !4 !6 !6;" +
            "#35;" +
            "a#36 a#27;" +
            "i i i f f;" +
            "!3 !9 !3 f;" +
            "eu i eu i;" +
            "#40;" +
            "?#21 ?#39 ?#41 #21 !3 !4 b f f #40 b b b;" +
            "i !1 !4 !10;" +
            "i !4;" +
            "b;" +
            "!1 f;" +
            "!3 !4 i #46;" +
            "!1 !1;" +
            "!3 !4 i #48 f;" +
            "i i !1 !4 i i;" +
            "i i b b b b;" +
            "f i f i i;" +
            "eu i i i f;" +
            "i i f;" +
            "f b;" +
            "#55 i i i f i b a#54;" +
            "#53 i i eu i b i i i b a#54 a?#56;" +
            "?#52 i eu f eu f eu eu i f b eu i i i f eu i i f i b a?#57;" +
            "a!1;" +
            "a?#59 a?#59 a?#59 a?#59;" +
            "b eu !1 a?#58 ?#60;" +
            "i i a!1;" +
            "i !1 i ei ei !1;" +
            "i a#63;" +
            "i i i i i i i i;" +
            "i i i i i i i i i i;" +
            "#66 #66;" +
            "i !5 f;" +
            "!5 f a#68;" +
            "i !1 !4 f i;" +
            "b b b b b b b b b b b b;" +
            "i i i i i i i i i i i;" +
            "f f f !5 !5 !5 !5 !5 b b b !5 !5;" +
            "i !0;" +
            "#71 b i #72 #73 !1 f ei a#74 a#74;" +
            "i i !1 u;" +
            "i !1 eu !5;" +
            "i !3 !4 i i i f;" +
            "i !3 !4 i i f f;" +
            "b eu f f f !4;" +
            "a?#80;" +
            "eu i f;" +
            "i #46;" +
            "!0 i f;" +
            "i eu a#84;" +
            "i f eu f eu i a#85;" +
            "aei i i i;" +
            "#86 ?#87;" +
            "a#88 b f ?#88 i;" +
            "f f aes aes;" +
            "ei b b b b;" +
            "i i b b i i ai #91;" +
            "!0 !5 f f !0 b !3;" +
            "b ei f i a#93 f b b f eu;" +
            "f f i;" +
            "f f f;" +
            "i i i i i i i i i i i i i f f;" +
            "i i i i i;" +
            "i f;" +
            "b b;" +
            "b b b f f;" +
            "?#94 ?#95 ?#54 ?#96 ?#97 ?#98 ?#27 ?#99 ?#27 ?#27 ?#27 ?#27 ?#27 ?#14 ?#96 ?#100 ?#101;" +
            "i ?#102;" +
            "!1 i i f;" +
            "b i f #104 eu !1 !1;" +
            "i i i i b aei aei af a#0 ai ai #1 a#3 a#8 a#9 a#16 a#17 a#18 a#19 #20 #21 #21 #23 #23 #23 #23 #23 #23 a#25 ?#26 #27 a#28 a#29 a#30 a#31 a#32 a#33 #34 #37 a#38 ?#42 a#43 a#44 #45 a#47 a#49 a#50 a#51 ?#61 a#62 a#64 #65 a#22 #67 #69 a#50 a#70 a#18 ?#75 ?#45 a#76 a#77 a#78 a#79 #27 ?#81 ?#82 ?#6 ?#6 a#83 a!3 #24 #24 ?#89 ?#90 ?#92 t a#103 #24 a#35 ai a!5 ?#105";

        sealed class Rule
        {
            internal readonly char Code;
            internal readonly int Index;
            internal readonly Rule Element;

            internal Rule(string token)
            {
                Code = token[0];
                if (Code == '#' || Code == '!')
                    Index = int.Parse(token.Substring(1),CultureInfo.InvariantCulture);
                else if (Code == '?' || Code == 'a' || Code == 'e')
                    Element = new Rule(token.Substring(1));
            }
        }

        static readonly Rule[][] Rows = Expand();

        static Rule[][] Expand()
        {
            string[] shapes = Shapes.Split(';');
            var rows = new Rule[shapes.Length][];
            for (int r = 0; r < shapes.Length; ++r)
                rows[r] = Array.ConvertAll(shapes[r].Split(' '),token => new Rule(token));
            return rows;
        }

        // Inspect is only for locally generated diagnostic samples. A valid
        // first shape says nothing about the rest of an array or other keys.
        internal static Report Inspect(byte[] plain) { return Scan(plain,false); }

        // Verify every occurrence. Never use diagnostic signatures to decide
        // acceptance, or emit them for values received from another player.
        internal static Report Verify(byte[] plain) { return Scan(plain,true); }

        internal static Report VerifyLocalSample(byte[] plain) { return Scan(plain,true,true); }

        static Report Scan(byte[] plain, bool verify, bool localSample=false)
        {
            if (plain == null || plain.Length == 0 || plain.Length > WorldPackLimits.MaxBytes)
                throw new InvalidDataException("Invalid v112 MessagePack size");
            var scan = new Check(new WorldPackLimits.Scanner(plain,0,plain.Length),verify,localSample);
            return scan.Run();
        }

        // Only the static schema controls recursion between rules. For every
        // actual wire node use the common scanner's byte/node/depth limits.
        sealed class Check
        {
            readonly WorldPackLimits.Scanner input;
            readonly string[] signatures;
            readonly bool verify,localSample;
            Report result;

            internal Check(WorldPackLimits.Scanner input, bool verify, bool localSample)
            {
                this.input = input;
                this.verify = verify;
                this.localSample = localSample;
                if (!verify) signatures = new string[FormatterCount];
                result.FirstBinaryLength = -1;
                result.Formatters = string.Empty;
            }

            internal Report Run()
            {
                Record(Rows[Rows.Length-1],1);
                input.Finish();
                if (verify) return result;
                var seen = new StringBuilder();
                foreach (string item in signatures)
                {
                    if (item == null) continue;
                    if (seen.Length != 0) seen.Append('|');
                    seen.Append(item);
                }
                result.Formatters = seen.ToString(); // <= 11*80 + 10 separators
                return result;
            }

            // Sample the first value of each custom type during the diagnostic
            // scan. Never stringify a raw tag (fixints carry data), map key,
            // string or payload. Only array arities enter the signature.
            // '+' marks omitted children, '~' marks the per-item character cap.
            void Formatter(int id, int depth)
            {
                if (signatures[id] == null)
                {
                    var item = new StringBuilder(ItemLimit);
                    item.Append(id.ToString(CultureInfo.InvariantCulture)).Append('=');
                    int tag = input.PeekTag();
                    if (id == 8 && tag >= 0xc4 && tag <= 0xc6)
                    {
                        result.FirstBinaryLength = input.BinaryLength(depth,WorldPackLimits.MaxBinaryBytes);
                        item.Append('x');
                    }
                    else Signature(item,depth,1);
                    if (item.Length > ItemLimit)
                    {
                        item.Length = ItemLimit - 1;
                        item.Append('~');
                    }
                    signatures[id] = item.ToString();
                    ++result.OpaqueTypes;
                }
                else input.Skip(depth);
                ++result.OpaqueValues;
            }

            void Width(int depth, int width)
            {
                if (input.ArrayLength(depth,width) != width)
                    throw new InvalidDataException("Unexpected v112 tuple width");
            }

            void Singles(int depth, int width)
            {
                Width(depth,width);
                for (int i = 0; i < width; ++i) input.Single(depth+1);
            }

            // Observed on the 1.0.223_r writer using local synthetic records.
            // Enforce the nested layout, primitive widths and finite floats.
            void VerifyFormatter(int id, int depth)
            {
                switch (id)
                {
                    case 0: input.Integer(depth); return;
                    case 1: Singles(depth,2); return;
                    case 2:
                        Width(depth,4);
                        for (int i = 0; i < 4; ++i) input.Boolean(depth+1);
                        return;
                    case 3: Singles(depth,3); return;
                    case 4: Singles(depth,4); return;
                    case 5: case 6: case 10:
                        int width = id == 5 ? 2 : id == 6 ? 4 : 3;
                        Width(depth,width);
                        for (int i = 0; i < width; ++i) input.Integer(depth+1);
                        return;
                    case 7:
                        Width(depth,3);
                        for (int i = 0; i < 3; ++i) Singles(depth+1,2);
                        return;
                    case 8:
                        // Unit key 87: FixedString64Bytes has 61 UTF-8 bytes
                        // of capacity. The custom wire representation for
                        // nonempty names is unverified. Accept empty bin only.
                        if(localSample) input.EmptyFixedSample(depth);
                        else input.BinaryLength(depth,0);
                        return;
                    case 9:
                        Width(depth,1);
                        Singles(depth+1,4);
                        return;
                    default: throw new InvalidDataException("Unverified v112 formatter");
                }
            }

            void Signature(StringBuilder item, int depth, int level)
            {
                int tag = input.PeekTag();
                if ((tag >= 0x90 && tag <= 0x9f) || tag == 0xdc || tag == 0xdd)
                {
                    int count = input.ArrayLength(depth,WorldPackLimits.MaxArrayItems);
                    item.Append('a').Append(count.ToString(CultureInfo.InvariantCulture)).Append('[');
                    int show = level < 3 ? Math.Min(8,count) : 0;
                    for (int i = 0; i < show; ++i)
                    {
                        if (i != 0) item.Append(',');
                        Signature(item,depth+1,level+1);
                    }
                    if (show < count) item.Append(show == 0 ? "+" : ",+");
                    item.Append(']');
                    for (int i = show; i < count; ++i) input.Skip(depth+1);
                    return;
                }

                input.Skip(depth); // Includes map validation and extension rejection.
                if (tag <= 0x7f || tag >= 0xe0 || (tag >= 0xcc && tag <= 0xd3)) item.Append('i');
                else if (tag <= 0x8f || tag == 0xde || tag == 0xdf) item.Append('m');
                else if (tag <= 0xbf || (tag >= 0xd9 && tag <= 0xdb)) item.Append('t');
                else if (tag == 0xc0) item.Append('n');
                else if (tag == 0xc2 || tag == 0xc3) item.Append('b');
                else if (tag >= 0xc4 && tag <= 0xc6) item.Append('x');
                else if (tag == 0xca || tag == 0xcb) item.Append(tag == 0xca ? 'f' : 'd');
                else throw new InvalidDataException("Unknown v112 formatter tag");
            }

            void Record(Rule[] row, int depth)
            {
                if (input.ArrayLength(depth,row.Length) != row.Length)
                    throw new InvalidDataException("Unexpected v112 record width");
                ++result.Records;
                foreach (Rule field in row)
                {
                    int before = result.OpaqueValues;
                    Value(field,depth+1);
                    if (depth == 1 && before != result.OpaqueValues) ++result.OpaqueRoots;
                }
            }

            void Value(Rule rule, int depth)
            {
                switch (rule.Code)
                {
                    case '?':
                        if (!input.Nil(depth)) Value(rule.Element,depth);
                        return;
                    case 'a':
                        if (input.Nil(depth)) return;
                        int count = input.ArrayLength(depth,WorldPackLimits.MaxArrayItems);
                        ++result.Arrays;
                        for (int i = 0; i < count; ++i) Value(rule.Element,depth+1);
                        return;
                    case '#':
                        Record(Rows[rule.Index],depth);
                        return;
                    case '!':
                        if (verify) VerifyFormatter(rule.Index,depth);
                        else Formatter(rule.Index,depth);
                        return;
                    case 'e':
                        // Storage range only. Defined values/flags are unknown.
                        ++result.EnumValues;
                        Value(rule.Element,depth);
                        return;
                    case 'b':
                        input.Boolean(depth);
                        return;
                    case 'i':
                        input.Integer(depth);
                        return;
                    case 'u':
                        int u = input.Integer(depth);
                        if (u < 0 || u > byte.MaxValue)
                            throw new InvalidDataException("Byte outside v112 range");
                        return;
                    case 's':
                        int s = input.Integer(depth);
                        if (s < short.MinValue || s > short.MaxValue)
                            throw new InvalidDataException("Int16 outside v112 range");
                        return;
                    case 'f':
                        if (input.PeekTag() != 0xca)
                            throw new InvalidDataException("Expected v112 Single");
                        input.Skip(depth);
                        return;
                    case 't':
                        if (input.Nil(depth)) return;
                        int tag = input.PeekTag();
                        if (!(tag >= 0xa0 && tag <= 0xbf || tag >= 0xd9 && tag <= 0xdb))
                            throw new InvalidDataException("Expected v112 String");
                        input.Skip(depth);
                        return;
                    default: throw new InvalidDataException("Unsupported v112 field rule");
                }
            }
        }
    }
}
