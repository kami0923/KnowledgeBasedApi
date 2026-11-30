using KnowledgeBaseAPI.Application.Interfaces;
using KnowledgeBaseAPI.Application.Models;
using KnowledgeBaseAPI.Infrastructure.Settings;
using Microsoft.Extensions.Options;

namespace KnowledgeBaseAPI.Infrastructure.Chunking;

/// <summary>
/// Splits text at the most natural boundary that keeps pieces under the size limit:
/// paragraph breaks first, then lines, then sentences, then words, and only as a last
/// resort at an arbitrary character position. Neighbouring chunks overlap a little.
/// </summary>
public class RecursiveTextChunker : ITextChunker
{
    // Tried in this order. A separator stays attached to the END of the piece before it.
    private static readonly string[] Separators = { "\n\n", "\n", ". ", " " };

    private readonly int _chunkSize;
    private readonly int _chunkOverlap;

    public RecursiveTextChunker(IOptions<ChunkingSettings> options)
    {
        var settings = options.Value;

        if (settings.ChunkSize < 20)
            throw new ArgumentException("Chunking:ChunkSize must be at least 20.");

        if (settings.ChunkOverlap < 0 || settings.ChunkOverlap >= settings.ChunkSize / 2)
            throw new ArgumentException(
                "Chunking:ChunkOverlap must be 0 or more and less than half of Chunking:ChunkSize.");

        _chunkSize = settings.ChunkSize;
        _chunkOverlap = settings.ChunkOverlap;
    }

    public IReadOnlyList<TextChunk> Chunk(string text)
    {
        var chunks = new List<TextChunk>();
        if (string.IsNullOrWhiteSpace(text))
            return chunks;

        // Phase 1: cut the text into small, contiguous pieces, each at most _chunkSize long.
        var pieces = new List<(int Start, int End)>();
        SplitRange(text, 0, text.Length, 0, pieces);

        // Phase 2: trim whitespace off every piece and drop the empty ones. After this, each
        // "atom" starts and ends with a real character, and only whitespace lies between atoms.
        var atoms = new List<(int Start, int End)>(pieces.Count);
        foreach (var (pieceStart, pieceEnd) in pieces)
        {
            var start = pieceStart;
            var end = pieceEnd;
            while (start < end && char.IsWhiteSpace(text[start])) start++;
            while (end > start && char.IsWhiteSpace(text[end - 1])) end--;

            if (end > start)
                atoms.Add((start, end));
        }

        // Phase 3: merge atoms into chunks, stepping back a little for the overlap.
        var i = 0;
        while (i < atoms.Count)
        {
            // Take as many atoms as fit. Every atom is <= _chunkSize, so at least one always fits.
            var j = i + 1;
            while (j < atoms.Count && atoms[j].End - atoms[i].Start <= _chunkSize)
                j++;

            var chunkStart = atoms[i].Start;
            var chunkEnd = atoms[j - 1].End;
            chunks.Add(new TextChunk(
                chunks.Count, text.Substring(chunkStart, chunkEnd - chunkStart), chunkStart, chunkEnd));

            if (j >= atoms.Count)
                break;

            // The next chunk starts a few atoms back, but only while:
            //  - the shared part stays within the overlap limit, and
            //  - the next new atom (j) still fits in the chunk. Otherwise the chunk would add
            //    nothing new and just repeat the previous one.
            // k - 1 > i also guarantees the start always moves forward.
            var k = j;
            while (k - 1 > i
                   && atoms[j - 1].End - atoms[k - 1].Start <= _chunkOverlap
                   && atoms[j].End - atoms[k - 1].Start <= _chunkSize)
            {
                k--;
            }

            i = k;
        }

        return chunks;
    }

    private void SplitRange(string text, int start, int end, int level, List<(int Start, int End)> atoms)
    {
        if (end - start <= _chunkSize)
        {
            atoms.Add((start, end));
            return;
        }

        for (var l = level; l < Separators.Length; l++)
        {
            var separator = Separators[l];
            var pieces = new List<(int Start, int End)>();
            var pieceStart = start;
            var position = start;

            while (true)
            {
                var index = text.IndexOf(separator, position, end - position, StringComparison.Ordinal);
                if (index < 0)
                    break;

                var pieceEnd = index + separator.Length;
                pieces.Add((pieceStart, pieceEnd));
                pieceStart = pieceEnd;
                position = pieceEnd;
            }

            if (pieces.Count == 0)
                continue; // this separator doesn't occur here, try a finer one

            if (pieceStart < end)
                pieces.Add((pieceStart, end)); // whatever follows the last separator

            foreach (var piece in pieces)
                SplitRange(text, piece.Start, piece.End, l + 1, atoms);

            return;
        }

        HardSplit(text, start, end, atoms);
    }

    // Last resort for text with no separators at all (for example a very long unbroken string).
    private void HardSplit(string text, int start, int end, List<(int Start, int End)> atoms)
    {
        var position = start;
        while (position < end)
        {
            var cut = Math.Min(position + _chunkSize, end);

            // Never cut an emoji (a surrogate pair) in half.
            if (cut < end && char.IsLowSurrogate(text[cut]) && char.IsHighSurrogate(text[cut - 1]))
                cut--;

            atoms.Add((position, cut));
            position = cut;
        }
    }
}