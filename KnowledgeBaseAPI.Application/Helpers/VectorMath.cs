namespace KnowledgeBaseAPI.Application.Helpers;

/// <summary>
/// Small, dependency-free maths for comparing embedding vectors.
/// </summary>
public static class VectorMath
{
    /// <summary>
    /// How close two vectors point in the same direction, from -1 (opposite) through 0 (unrelated)
    /// to 1 (identical direction). The length (magnitude) of the vectors does not matter.
    /// </summary>
    public static double CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length != b.Length)
            throw new ArgumentException(
                $"Vectors must have the same length (got {a.Length} and {b.Length}). " +
                "This usually means they came from different embedding settings.");

        // Accumulate in double: adding thousands of small float products loses precision otherwise.
        double dot = 0, sumSquaresA = 0, sumSquaresB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            double x = a[i];
            double y = b[i];
            dot += x * y;
            sumSquaresA += x * x;
            sumSquaresB += y * y;
        }

        // A zero vector has no direction. Return 0 ("unrelated") instead of NaN.
        if (sumSquaresA == 0 || sumSquaresB == 0)
            return 0;

        return dot / (Math.Sqrt(sumSquaresA) * Math.Sqrt(sumSquaresB));
    }

    /// <summary>The length of a vector (its L2 norm). A "normalised" embedding has length 1.</summary>
    public static double Norm(ReadOnlySpan<float> vector)
    {
        double sumSquares = 0;
        foreach (var value in vector)
            sumSquares += (double)value * value;

        return Math.Sqrt(sumSquares);
    }
}