namespace KnowledgeBaseAPI.Application.Models;

/// <summary>
/// One piece of a document. StartOffset is inclusive, EndOffset is exclusive,
/// and both point into the original (full) document text.
/// </summary>
public sealed record TextChunk(int Index, string Text, int StartOffset, int EndOffset);