using System.Buffers.Binary;

namespace KnowledgeBaseAPI.Application.Helpers;

/// <summary>
/// Converts embedding vectors to and from the raw bytes stored in the database.
/// Format: each float as 4 bytes (float32), little-endian, no header.
/// Little-endian is fixed explicitly, so stored data never depends on the machine's CPU.
/// </summary>
public static class VectorSerializer
{
    public static byte[] ToBytes(ReadOnlySpan<float> vector)
    {
        var bytes = new byte[vector.Length * sizeof(float)];
        for (var i = 0; i < vector.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(
                bytes.AsSpan(i * sizeof(float), sizeof(float)), vector[i]);
        }

        return bytes;
    }

    public static float[] ToFloats(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length % sizeof(float) != 0)
            throw new ArgumentException(
                $"Byte length {bytes.Length} is not a multiple of {sizeof(float)}.", nameof(bytes));

        var vector = new float[bytes.Length / sizeof(float)];
        for (var i = 0; i < vector.Length; i++)
        {
            vector[i] = BinaryPrimitives.ReadSingleLittleEndian(
                bytes.Slice(i * sizeof(float), sizeof(float)));
        }

        return vector;
    }
}