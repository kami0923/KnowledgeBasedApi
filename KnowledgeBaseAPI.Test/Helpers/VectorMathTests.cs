using KnowledgeBaseAPI.Application.Helpers;
using Xunit;

namespace KnowledgeBaseAPI.Test.Helpers;

public class VectorMathTests
{
    [Fact]
    public void Identical_vectors_have_similarity_one()
    {
        var vector = new float[] { 0.2f, -0.5f, 0.9f, 0.1f };

        Assert.Equal(1.0, VectorMath.CosineSimilarity(vector, vector), 6);
    }

    [Fact]
    public void Opposite_vectors_have_similarity_minus_one()
    {
        var a = new float[] { 1, 2, 3 };
        var b = new float[] { -1, -2, -3 };

        Assert.Equal(-1.0, VectorMath.CosineSimilarity(a, b), 6);
    }

    [Fact]
    public void Perpendicular_vectors_have_similarity_zero()
    {
        var a = new float[] { 1, 0 };
        var b = new float[] { 0, 1 };

        Assert.Equal(0.0, VectorMath.CosineSimilarity(a, b), 6);
    }

    [Fact]
    public void Length_does_not_matter_only_direction()
    {
        var a = new float[] { 1, 2, 3 };
        var tenTimesLonger = new float[] { 10, 20, 30 };

        Assert.Equal(1.0, VectorMath.CosineSimilarity(a, tenTimesLonger), 6);
    }

    [Fact]
    public void A_hand_calculated_example_matches()
    {
        // dot = 1*4 + 2*5 + 3*6 = 32; |a| = sqrt(14); |b| = sqrt(77); 32 / (sqrt(14) * sqrt(77)) = 0.97463...
        var a = new float[] { 1, 2, 3 };
        var b = new float[] { 4, 5, 6 };

        Assert.Equal(0.974632, VectorMath.CosineSimilarity(a, b), 5);
    }

    [Fact]
    public void The_order_of_the_two_vectors_does_not_matter()
    {
        var a = new float[] { 0.3f, 0.8f, -0.2f };
        var b = new float[] { -0.1f, 0.4f, 0.7f };

        Assert.Equal(VectorMath.CosineSimilarity(a, b), VectorMath.CosineSimilarity(b, a), 12);
    }

    [Fact]
    public void A_zero_vector_gives_zero_not_NaN()
    {
        var zero = new float[] { 0, 0, 0 };
        var other = new float[] { 1, 2, 3 };

        Assert.Equal(0.0, VectorMath.CosineSimilarity(zero, other), 6);
        Assert.Equal(0.0, VectorMath.CosineSimilarity(other, zero), 6);
    }

    [Fact]
    public void Vectors_of_different_length_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => { VectorMath.CosineSimilarity(new float[] { 1, 2 }, new float[] { 1, 2, 3 }); });
    }

    [Fact]
    public void Norm_is_the_length_of_the_vector()
    {
        // The classic 3-4-5 triangle.
        Assert.Equal(5.0, VectorMath.Norm(new float[] { 3, 4 }), 6);
    }

    [Fact]
    public void Similarity_always_stays_between_minus_one_and_one()
    {
        var random = new Random(9);

        for (var run = 0; run < 500; run++)
        {
            var a = new float[768];
            var b = new float[768];
            for (var i = 0; i < a.Length; i++)
            {
                a[i] = (float)(random.NextDouble() * 2 - 1);
                b[i] = (float)(random.NextDouble() * 2 - 1);
            }

            var similarity = VectorMath.CosineSimilarity(a, b);

            Assert.InRange(similarity, -1.0, 1.0);
        }
    }
}