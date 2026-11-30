using KnowledgeBaseAPI.Application.Models;

namespace KnowledgeBaseAPI.Application.Interfaces;

public interface ITextChunker
{
    /// <summary>Splits a document's text into ordered, slightly overlapping chunks.</summary>
    IReadOnlyList<TextChunk> Chunk(string text);
}