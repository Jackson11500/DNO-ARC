using System.IO;

namespace DnoCoop.Core
{
    // The streams are created per encode. No pool, shared state or returned
    // array can be reused by a later call, including concurrent encodes.
    internal static class PacketBuffers
    {
        const int FogHeader = 28;
        const int ChunkHeader = 18;

        internal static MemoryStream ForPacket(Packet packet)
        {
            // Don't inspect the cells ahead of the original validation/scan.
            return packet.Kind == MessageKind.Fog
                ? new MemoryStream(FogHeader + (FogRecord.CellsPerRegion + 3) / 4)
                : new MemoryStream();
        }

        internal static MemoryStream ForBootstrap(BootstrapPacket packet)
        {
            if (packet.Kind == BootstrapMessage.Chunk)
            {
                byte[] data = packet.Data;
                if (data != null && data.Length > 0 && data.Length <= BootstrapWire.ChunkBytes)
                    return new MemoryStream(ChunkHeader + data.Length);
            }
            // Leave malformed input to the original checks in their original order.
            return new MemoryStream();
        }

        // Called only on the raw branch after FogRecord.Validate. At this point
        // only the common header has been written and the count byte is next.
        internal static void ReserveRaw(BinaryWriter writer, int cells)
        {
            var stream = writer.BaseStream as MemoryStream;
            if (stream != null && stream.Length == FogHeader - 1)
                stream.Capacity = FogHeader + cells * 2 * sizeof(int);
        }

        static byte[] Finish(MemoryStream stream, bool eligible)
        {
            if (eligible && stream.Length == stream.Capacity)
            {
                byte[] bytes = stream.GetBuffer();
                if (bytes.Length == stream.Length) return bytes;
            }
            // Short packed tail or any unrelated message.
            return stream.ToArray();
        }

        internal static byte[] PacketBytes(MemoryStream stream, Packet packet)
        {
            return Finish(stream, packet.Kind == MessageKind.Fog);
        }

        internal static byte[] BootstrapBytes(MemoryStream stream, BootstrapPacket packet)
        {
            return Finish(stream, packet.Kind == BootstrapMessage.Chunk);
        }
    }
}
