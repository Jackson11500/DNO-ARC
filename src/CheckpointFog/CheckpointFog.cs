using System;

namespace DnoCoop.GameAdapter
{
    // The commit path discards Parse's result. Loading, bootstrap pairing and
    // storage must always use the original bytes and full arrays.
    internal static class CheckpointFog
    {
        static bool Take(byte[] source, ref int offset, string literal)
        {
            if (source.Length - offset < literal.Length) return false;
            for (int i = 0; i < literal.Length; ++i)
                if (source[offset++] != literal[i]) return false;
            return true;
        }

        // Only recognize the local writer's canonical 0/1 arrays. Consume and
        // validate every integer AND separator. Noncanonical encodings, other
        // Int32 values and malformed inputs go through the full original parser.
        static int BinaryCells(byte[] source, ref int offset)
        {
            int count = 0;
            while (offset + 1 < source.Length && count < ReplicaWireValidator.MaxFogCells)
            {
                byte cell = source[offset++];
                if (cell != '0' && cell != '1') return 0;
                count++;
                byte separator = source[offset++];
                if (separator == ']') return count;
                if (separator != ',') return 0;
            }
            return 0;
        }

        static byte[] ValidationView(byte[] bytes)
        {
            if (bytes.Length < 4096 || bytes.Length > ReplicaWireValidator.MaxBytes) return bytes;
            int p = 0;
            if (!Take(bytes, ref p, "{\"Format\":5,\"BootstrapHash\":\"")) return bytes;
            for (int i = 0; i < 64; ++i)
            {
                byte v = bytes[p++];
                if ((v < '0' || v > '9') && (v < 'A' || v > 'F')) return bytes;
            }
            if (!Take(bytes, ref p, "\",\"Explored\":[")) return bytes;
            int first = p;
            int explored = BinaryCells(bytes, ref p);
            int firstEnd = p - 1;
            if (explored < 2 || !Take(bytes, ref p, ",\"Visible\":[")) return bytes;
            int second = p;
            int visible = BinaryCells(bytes, ref p);
            int secondEnd = p - 1;
            if (visible != explored || !Take(bytes, ref p, ",\"Objects\":[")) return bytes;

            // Numeric type, Int32 range, full dimensions and equality are now
            // proven. Retain the real first cell of each array so that the
            // existing schema, duplicate-key, hash and object checks still
            // run over every other original byte. Never return this view to
            // a caller that stores, hashes, restores or transfers a snapshot.
            int prefix = first + 1;
            int middle = second + 1 - firstEnd;
            int suffix = bytes.Length - secondEnd;
            var view = new byte[prefix + middle + suffix];
            Buffer.BlockCopy(bytes, 0, view, 0, prefix);
            Buffer.BlockCopy(bytes, firstEnd, view, prefix, middle);
            Buffer.BlockCopy(bytes, secondEnd, view, prefix + middle, suffix);
            return view;
        }

        internal static void ValidateCommit(byte[] bytes, string bootstrapHash)
        {
            ReplicaWireValidator.Parse(ValidationView(bytes), bootstrapHash);
        }
    }
}
