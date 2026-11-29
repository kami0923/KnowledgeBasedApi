namespace KnowledgeBaseAPI.Infrastructure.Settings;

public class DocumentQaSettings
{
    public const string SectionName = "DocumentQa";

    // Safety limit for "context stuffing", in characters (about 4 characters per token).
    public int MaxContextCharacters { get; set; } = 400_000;

    public int MaxQuestionLength { get; set; } = 1000;
}