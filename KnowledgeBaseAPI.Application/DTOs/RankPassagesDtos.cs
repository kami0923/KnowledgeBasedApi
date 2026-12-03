namespace KnowledgeBaseAPI.Application.DTOs;

/// <summary>Request body for the embedding demo: a question and some passages to rank.</summary>
public class RankPassagesRequest
{
    public string Question { get; set; } = string.Empty;
    public List<string> Passages { get; set; } = new();
}

public record RankedPassage(int Index, string Text, double Score, double Norm);

public record RankPassagesResponse(
    string Model,
    int Dimensions,
    double QueryNorm,
    long ElapsedMilliseconds,
    IReadOnlyList<RankedPassage> Ranking);