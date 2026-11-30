using KnowledgeBaseAPI.Application.Models;
using KnowledgeBaseAPI.Infrastructure.Chunking;
using KnowledgeBaseAPI.Infrastructure.Settings;
using Microsoft.Extensions.Options;
using Xunit;

namespace KnowledgeBaseAPI.Test.Chunking;

public class RecursiveTextChunkerTests
{
    private static RecursiveTextChunker CreateChunker(int chunkSize, int chunkOverlap) =>
        new(Options.Create(new ChunkingSettings { ChunkSize = chunkSize, ChunkOverlap = chunkOverlap }));

    // Rules that must hold for ANY input. Used by several tests, including the random one.
    private static void AssertInvariants(string text, IReadOnlyList<TextChunk> chunks, int chunkSize, int chunkOverlap)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            Assert.Empty(chunks);
            return;
        }

        Assert.NotEmpty(chunks);

        for (var n = 0; n < chunks.Count; n++)
        {
            var chunk = chunks[n];

            Assert.Equal(n, chunk.Index);
            Assert.True(chunk.StartOffset >= 0 && chunk.EndOffset <= text.Length && chunk.StartOffset < chunk.EndOffset,
                $"chunk {n} has invalid offsets {chunk.StartOffset}-{chunk.EndOffset}");

            // The offsets really do point at this chunk's text.
            Assert.Equal(text.Substring(chunk.StartOffset, chunk.EndOffset - chunk.StartOffset), chunk.Text);

            Assert.True(chunk.Text.Length <= chunkSize, $"chunk {n} is {chunk.Text.Length} long, limit {chunkSize}");
            Assert.False(char.IsWhiteSpace(chunk.Text[0]) || char.IsWhiteSpace(chunk.Text[^1]), $"chunk {n} is not trimmed");
            Assert.False(char.IsLowSurrogate(chunk.Text[0]), $"chunk {n} starts inside an emoji");
            Assert.False(char.IsHighSurrogate(chunk.Text[^1]), $"chunk {n} ends inside an emoji");

            if (n == 0)
                continue;

            var previous = chunks[n - 1];
            Assert.True(chunk.StartOffset > previous.StartOffset, $"chunk {n} does not start after chunk {n - 1}");
            Assert.True(chunk.EndOffset > previous.EndOffset, $"chunk {n} adds no new text");

            if (chunk.StartOffset > previous.EndOffset)
            {
                var gap = text.Substring(previous.EndOffset, chunk.StartOffset - previous.EndOffset);
                Assert.True(string.IsNullOrWhiteSpace(gap), $"text was lost between chunk {n - 1} and {n}");
            }
            else
            {
                Assert.True(previous.EndOffset - chunk.StartOffset <= chunkOverlap,
                    $"chunks {n - 1} and {n} overlap by more than {chunkOverlap}");
            }
        }

        // Nothing at either end of the document was dropped.
        Assert.Equal(text.TakeWhile(char.IsWhiteSpace).Count(), chunks[0].StartOffset);
        Assert.Equal(text.TrimEnd().Length, chunks[^1].EndOffset);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\n\n\t \n")]
    public void Blank_text_gives_no_chunks(string text)
    {
        var chunks = CreateChunker(100, 20).Chunk(text);

        Assert.Empty(chunks);
    }

    [Fact]
    public void Short_text_becomes_a_single_chunk()
    {
        var chunks = CreateChunker(1500, 200).Chunk("Hello world.");

        var chunk = Assert.Single(chunks);
        Assert.Equal("Hello world.", chunk.Text);
        Assert.Equal(0, chunk.StartOffset);
        Assert.Equal(12, chunk.EndOffset);
    }

    [Fact]
    public void Surrounding_whitespace_is_trimmed_and_offsets_follow()
    {
        var chunks = CreateChunker(1500, 200).Chunk("\n\n  Hello world.  \n\n");

        var chunk = Assert.Single(chunks);
        Assert.Equal("Hello world.", chunk.Text);
        Assert.Equal(4, chunk.StartOffset);
        Assert.Equal(16, chunk.EndOffset);
    }

    [Fact]
    public void Splits_at_paragraph_boundaries_when_it_can()
    {
        var first = new string('a', 40);
        var second = new string('b', 40);
        var third = new string('c', 40);
        var text = first + "\n\n" + second + "\n\n" + third;

        var chunks = CreateChunker(100, 0).Chunk(text);

        Assert.Equal(2, chunks.Count);
        Assert.Equal(first + "\n\n" + second, chunks[0].Text);
        Assert.Equal(third, chunks[1].Text);
    }

    [Fact]
    public void Never_cuts_a_word_in_half_when_spaces_exist()
    {
        var text = string.Join(" ", Enumerable.Range(1, 300).Select(n => $"word{n}"));

        var chunks = CreateChunker(100, 20).Chunk(text);

        Assert.True(chunks.Count > 5);
        foreach (var chunk in chunks)
        {
            var startsAtWordStart = chunk.StartOffset == 0 || char.IsWhiteSpace(text[chunk.StartOffset - 1]);
            var endsAtWordEnd = chunk.EndOffset == text.Length || char.IsWhiteSpace(text[chunk.EndOffset]);
            Assert.True(startsAtWordStart && endsAtWordEnd, $"chunk {chunk.Index} cuts a word in half");
        }
        AssertInvariants(text, chunks, 100, 20);
    }

    [Fact]
    public void Neighbouring_chunks_share_whole_sentences_when_overlap_is_set()
    {
        var text = string.Join(" ", Enumerable.Range(1, 60).Select(n => $"Sentence {n} is here."));

        var chunks = CreateChunker(300, 80).Chunk(text);

        Assert.True(chunks.Count > 3);
        for (var n = 1; n < chunks.Count; n++)
        {
            Assert.True(chunks[n].StartOffset < chunks[n - 1].EndOffset, $"chunks {n - 1} and {n} do not overlap");
            Assert.True(chunks[n].Text.StartsWith("Sentence"), $"chunk {n} does not start at a sentence");
        }
        AssertInvariants(text, chunks, 300, 80);
    }

    [Fact]
    public void Zero_overlap_means_chunks_do_not_share_text()
    {
        var text = string.Join(" ", Enumerable.Range(1, 60).Select(n => $"Sentence {n} is here."));

        var chunks = CreateChunker(300, 0).Chunk(text);

        for (var n = 1; n < chunks.Count; n++)
            Assert.True(chunks[n].StartOffset >= chunks[n - 1].EndOffset, $"chunks {n - 1} and {n} overlap");
        AssertInvariants(text, chunks, 300, 0);
    }

    [Fact]
    public void Text_without_any_separator_is_cut_at_the_size_limit()
    {
        var text = new string('a', 5000);

        var chunks = CreateChunker(1000, 0).Chunk(text);

        Assert.Equal(5, chunks.Count);
        foreach (var chunk in chunks)
            Assert.Equal(1000, chunk.Text.Length);
        Assert.Equal(text, string.Concat(chunks.Select(c => c.Text)));
    }

    [Fact]
    public void An_emoji_is_never_cut_in_half()
    {
        // Each emoji is two UTF-16 characters. An odd chunk size would split one in two.
        var text = string.Concat(Enumerable.Repeat("😀", 500));

        var chunks = CreateChunker(101, 0).Chunk(text);

        AssertInvariants(text, chunks, 101, 0);
        Assert.Equal(text, string.Concat(chunks.Select(c => c.Text)));
    }

    [Fact]
    public void A_short_fact_always_stays_whole_inside_one_chunk()
    {
        const string fact = "The launch code for Project Heron is BLUE-FALCON-4471.";
        var paragraphs = Enumerable.Range(1, 400)
            .Select(n => $"Paragraph {n} covers routine business and nothing else of interest to anyone.")
            .ToList();
        paragraphs.Insert(200, fact);
        var text = string.Join("\n\n", paragraphs);

        var chunks = CreateChunker(1500, 200).Chunk(text);

        Assert.Contains(chunks, c => c.Text.Contains(fact));
        AssertInvariants(text, chunks, 1500, 200);
    }

    [Fact]
    public void The_same_text_always_gives_the_same_chunks()
    {
        var text = string.Join("\n\n", Enumerable.Range(1, 80).Select(n => $"Paragraph {n}. It has two sentences."));
        var chunker = CreateChunker(300, 60);

        var first = chunker.Chunk(text);
        var second = chunker.Chunk(text);

        Assert.True(first.SequenceEqual(second));
    }

    [Fact]
    public void A_two_million_character_document_is_handled()
    {
        var paragraph = "This sentence is repeated to make a very large document. " + new string('x', 700);
        var text = string.Join("\n\n", Enumerable.Repeat(paragraph, 2_000_000 / paragraph.Length));

        var chunks = CreateChunker(1500, 200).Chunk(text);

        Assert.True(chunks.Count > 1000);
        AssertInvariants(text, chunks, 1500, 200);
    }

    [Fact]
    public void Rules_hold_for_thousands_of_random_texts()
    {
        var random = new Random(2026);
        var pieces = new[] { "a", "b", "word", "The", "42", ".", ". ", ", ", " ", "  ", "\n", "\n\n", "\t", "é", "😀", "-" };

        for (var run = 0; run < 1500; run++)
        {
            var builder = new System.Text.StringBuilder();
            var targetLength = random.Next(0, 10000);
            while (builder.Length < targetLength)
                builder.Append(pieces[random.Next(pieces.Length)]);

            var text = builder.ToString();
            var size = random.Next(20, 1500);
            var overlap = random.Next(0, size / 2);

            var chunks = CreateChunker(size, overlap).Chunk(text);

            AssertInvariants(text, chunks, size, overlap);
        }
    }

    [Theory]
    [InlineData(10, 0)]    // chunk size too small
    [InlineData(100, -1)]  // negative overlap
    [InlineData(100, 50)]  // overlap must be less than half the chunk size
    [InlineData(100, 80)]
    public void Invalid_settings_are_rejected(int chunkSize, int chunkOverlap)
    {
        Assert.Throws<ArgumentException>(() => { CreateChunker(chunkSize, chunkOverlap); });
    }
}