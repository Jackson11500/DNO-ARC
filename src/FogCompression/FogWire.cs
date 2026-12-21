using System.IO;

namespace DnoCoop.Core
{
    // Called only inside the existing MessageKind.Fog case. Headers, version
    // tracking, region validation and the reliable transport remain unchanged.
    internal static class FogWire
    {
        const int Packed = 0x80;

        internal static void WriteCells(BinaryWriter writer, FogRecord region)
        {
            int n = region.Explored.Length;
            // Both layers really are Int32. Any non-binary value, including a
            // negative or a mask, requires an exact legacy payload.
            for (int i = 0; i < n; ++i)
            {
                if (((region.Explored[i] | region.Visible[i]) & ~1) == 0) continue;
                writer.Write((byte)n);
                for (int j = 0; j < n; ++j)
                {
                    writer.Write(region.Explored[j]);
                    writer.Write(region.Visible[j]);
                }
                return;
            }

            // Count is 1..112, so bit 7 is unused by all valid legacy counts.
            // Pack four cells per byte, in cell order, explored then visible
            // from the least significant bit. Every packet is self-contained.
            writer.Write((byte)(Packed | n));
            for (int i = 0; i < n; i += 4)
            {
                int bits = 0;
                for (int k = 0; k < 4 && i + k < n; ++k)
                    bits |= (region.Explored[i + k] | region.Visible[i + k] << 1) << (k * 2);
                writer.Write((byte)bits);
            }
        }

        internal static void ReadCells(BinaryReader reader, FogRecord region)
        {
            int tag = reader.ReadByte();
            bool packed = (tag & Packed) != 0;
            int n = tag & ~Packed;
            if (n == 0 || n > FogRecord.CellsPerRegion)
                throw new InvalidDataException("Invalid fog cell count");
            int bytes = packed ? (n + 3) / 4 : n * 8;
            if (reader.BaseStream.Length - reader.BaseStream.Position != bytes)
                throw new InvalidDataException("Invalid fog payload length");

            region.Explored = new int[n];
            region.Visible = new int[n];
            if (!packed)
            {
                for (int i = 0; i < n; ++i)
                {
                    region.Explored[i] = reader.ReadInt32();
                    region.Visible[i] = reader.ReadInt32();
                }
                return;
            }
            for (int i = 0; i < n; i += 4)
            {
                int bits = reader.ReadByte();
                for (int k = 0; k < 4 && i + k < n; ++k)
                {
                    region.Explored[i + k] = bits & 1;
                    region.Visible[i + k] = (bits >> 1) & 1;
                    bits >>= 2;
                }
                if (bits != 0) throw new InvalidDataException("Invalid fog padding");
            }
        }
    }
}
