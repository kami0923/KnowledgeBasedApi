using KnowledgeBaseAPI.Application.Helpers;

namespace KnowledgeBaseAPI.Test.Helpers;

public class VectorSerializerTests
{
    [Fact]
    public void RoundTrip_PreservesKnownValues()
    {
        var original = new[] { 0f, 1f, -1f, 0.5f, -0.123456f, float.MaxValue, float.MinValue, float.Epsilon };

        var restored = VectorSerializer.ToFloats(VectorSerializer.ToBytes(original));

        Assert.Equal(original, restored); // exact, bit-for-bit equality
    }

    [Fact]
    public void ToBytes_768Floats_Gives3072Bytes()
    {
        var bytes = VectorSerializer.ToBytes(new float[768]);

        Assert.Equal(768 * 4, bytes.Length);
    }

    [Fact]
    public void Empty_RoundTripsToEmpty()
    {
        Assert.Empty(VectorSerializer.ToBytes(Array.Empty<float>()));
        Assert.Empty(VectorSerializer.ToFloats(Array.Empty<byte>()));
    }

    [Fact]
    public void ToBytes_UsesLittleEndianFloat32()
    {
        // 1.0f is 0x3F800000, so little-endian puts the lowest byte first.
        var bytes = VectorSerializer.ToBytes(new[] { 1f });

        Assert.Equal(new byte[] { 0x00, 0x00, 0x80, 0x3F }, bytes);
    }

    [Fact]
    public void ToFloats_LengthNotMultipleOfFour_Throws()
    {
        Assert.Throws<ArgumentException>(() => VectorSerializer.ToFloats(new byte[5]));
    }

    [Fact]
    public void RoundTrip_RandomVectors_AreExact()
    {
        var random = new Random(12345); // fixed seed: the test is repeatable

        for (var n = 0; n < 100; n++)
        {
            var vector = new float[768];
            for (var i = 0; i < vector.Length; i++)
                vector[i] = (float)(random.NextDouble() * 2 - 1);

            var restored = VectorSerializer.ToFloats(VectorSerializer.ToBytes(vector));

            Assert.Equal(vector, restored);
        }
    }
}