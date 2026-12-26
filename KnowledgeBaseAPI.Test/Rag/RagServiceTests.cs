using KnowledgeBaseAPI.Application.DTOs;
using KnowledgeBaseAPI.Application.Exceptions;
using KnowledgeBaseAPI.Application.Helpers;
using KnowledgeBaseAPI.Application.Interfaces;
using KnowledgeBaseAPI.Infrastructure.Rag;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeBaseAPI.Test.Rag;

public class RagServiceTests
{
    // ---------- test doubles and helpers ----------

    private sealed class FakeRetrievalService : IRetrievalService
    {
        public RetrievalResult? Result { get; set; }
        public Exception? FailWith { get; set; }
        public List<(int UserId, string Question, int TopK, double MinScore, int? DocumentId)> Calls { get; } = new();

        public Task<RetrievalResult?> SearchAsync(
            int userId, string question, int topK, double minScore, int? documentId,
            CancellationToken cancellationToken = default)
        {
            Calls.Add((userId, question, topK, minScore, documentId));
            if (FailWith is not null)
                throw FailWith;
            return Task.FromResult(Result);
        }
    }

    private sealed class FakeAiService : IAiService
    {
        public string Text { get; set; } = "Answer.";
        public Exception? FailWith { get; set; }
        public List<(string Prompt, string? SystemInstruction)> Calls { get; } = new();

        public Task<AiResponseDto> GenerateAsync(
            string prompt, string? systemInstruction = null, CancellationToken cancellationToken = default)
        {
            Calls.Add((prompt, systemInstruction));
            if (FailWith is not null)
                throw FailWith;

            return Task.FromResult(new AiResponseDto
            {
                Text = Text,
                Model = "fake-ai",
                PromptTokens = 123,
                ResponseTokens = 7,
                TotalTokens = 130
            });
        }
    }

    private static RetrievedChunk Chunk(int index, string text = "some text") =>
        new(ChunkId: 100 + index, DocumentId: 5, DocumentTitle: "Doc Five", ChunkIndex: index,
            StartOffset: index * 100, EndOffset: index * 100 + 50, Score: 0.9 - index * 0.1, Text: text);

    private static RetrievalResult Retrieval(int chunksSearched, params RetrievedChunk[] chunks) =>
        new("fake-model", 4, chunksSearched, 5, 0, 12, chunks);

    private static RagService CreateService(FakeRetrievalService retrieval, FakeAiService ai) =>
        new(retrieval, ai, NullLogger<RagService>.Instance);

    // ---------- the normal path ----------

    [Fact]
    public async Task WithChunks_CallsModelOnce_WithTheBuiltPromptAndInstruction()
    {
        var chunks = new[] { Chunk(0, "alpha"), Chunk(1, "beta") };
        var retrieval = new FakeRetrievalService { Result = Retrieval(40, chunks) };
        var ai = new FakeAiService { Text = "It is alpha [1]." };

        var result = await CreateService(retrieval, ai).AskAsync(1, "What is it?", 5, 0, null);

        var call = Assert.Single(ai.Calls);
        var expectedPrompt = RagPromptBuilder.BuildPrompt("What is it?", chunks);
        Assert.Equal(expectedPrompt, call.Prompt);
        Assert.Equal(RagPromptBuilder.SystemInstruction, call.SystemInstruction);

        Assert.NotNull(result);
        Assert.Equal("It is alpha [1].", result!.Answer);
        Assert.True(result.ModelCalled);
        Assert.Equal("fake-ai", result.Model);
        Assert.Equal(40, result.ChunksSearched);
        Assert.Equal(expectedPrompt.Length, result.PromptCharacters);
        Assert.Equal(123, result.PromptTokens);
        Assert.Equal(7, result.ResponseTokens);
        Assert.Equal(130, result.TotalTokens);
    }

    [Fact]
    public async Task Sources_AreNumbered_MappedFromChunks_AndMarkedCited()
    {
        var retrieval = new FakeRetrievalService { Result = Retrieval(10, Chunk(0), Chunk(1), Chunk(2)) };
        var ai = new FakeAiService { Text = "The answer is in the second one [2]." };

        var result = await CreateService(retrieval, ai).AskAsync(1, "q", 5, 0, null);

        Assert.Equal(new[] { 1, 2, 3 }, result!.Sources.Select(s => s.Number).ToArray());
        Assert.Equal(new[] { false, true, false }, result.Sources.Select(s => s.Cited).ToArray());

        var second = result.Sources[1];
        Assert.Equal(101, second.ChunkId);
        Assert.Equal(5, second.DocumentId);
        Assert.Equal("Doc Five", second.DocumentTitle);
        Assert.Equal(1, second.ChunkIndex);
        Assert.Equal(100, second.StartOffset);
        Assert.Equal(150, second.EndOffset);
    }

    [Fact]
    public async Task InventedCitation_MarksNothingAsCited()
    {
        var retrieval = new FakeRetrievalService { Result = Retrieval(10, Chunk(0), Chunk(1)) };
        var ai = new FakeAiService { Text = "Something [9]." }; // there is no source 9

        var result = await CreateService(retrieval, ai).AskAsync(1, "q", 5, 0, null);

        Assert.All(result!.Sources, s => Assert.False(s.Cited));
    }

    [Fact]
    public async Task Excerpt_IsCutAt300Characters_ShortTextIsKept()
    {
        var longText = new string('a', 500);
        var retrieval = new FakeRetrievalService { Result = Retrieval(10, Chunk(0, longText), Chunk(1, "short")) };

        var result = await CreateService(retrieval, new FakeAiService()).AskAsync(1, "q", 5, 0, null);

        Assert.Equal(new string('a', 300) + "...", result!.Sources[0].Excerpt);
        Assert.Equal("short", result.Sources[1].Excerpt);
    }

    // ---------- when there is nothing to answer from ----------

    [Fact]
    public async Task NoChunks_ReturnsNoAnswerMessage_WithoutCallingTheModel()
    {
        var retrieval = new FakeRetrievalService { Result = Retrieval(chunksSearched: 7) }; // searched 7, found none
        var ai = new FakeAiService();

        var result = await CreateService(retrieval, ai).AskAsync(1, "q", 5, 0.9, null);

        Assert.Equal(RagPromptBuilder.NoAnswerMessage, result!.Answer);
        Assert.False(result.ModelCalled);
        Assert.Null(result.Model);
        Assert.Empty(result.Sources);
        Assert.Equal(7, result.ChunksSearched);
        Assert.Empty(ai.Calls); // no tokens spent
    }

    [Fact]
    public async Task DocumentNotFound_ReturnsNull_WithoutCallingTheModel()
    {
        var retrieval = new FakeRetrievalService { Result = null };
        var ai = new FakeAiService();

        var result = await CreateService(retrieval, ai).AskAsync(1, "q", 5, 0, documentId: 99);

        Assert.Null(result);
        Assert.Empty(ai.Calls);
    }

    // ---------- inputs and pass-through ----------

    [Fact]
    public async Task BlankQuestion_Throws_AndNothingIsCalled()
    {
        var retrieval = new FakeRetrievalService { Result = Retrieval(1, Chunk(0)) };
        var ai = new FakeAiService();

        await Assert.ThrowsAsync<ArgumentException>(
            () => CreateService(retrieval, ai).AskAsync(1, "   ", 5, 0, null));

        Assert.Empty(retrieval.Calls);
        Assert.Empty(ai.Calls);
    }

    [Fact]
    public async Task Question_IsTrimmed_BeforeRetrieval()
    {
        var retrieval = new FakeRetrievalService { Result = Retrieval(1, Chunk(0)) };

        var result = await CreateService(retrieval, new FakeAiService()).AskAsync(1, "  hi  ", 5, 0, null);

        Assert.Equal("hi", Assert.Single(retrieval.Calls).Question);
        Assert.Equal("hi", result!.Question);
    }

    [Fact]
    public async Task Parameters_ArePassedToRetrievalUnchanged()
    {
        var retrieval = new FakeRetrievalService { Result = Retrieval(1, Chunk(0)) };

        await CreateService(retrieval, new FakeAiService()).AskAsync(5, "q", topK: 7, minScore: 0.4, documentId: 3);

        var call = Assert.Single(retrieval.Calls);
        Assert.Equal((5, "q", 7, 0.4, (int?)3), (call.UserId, call.Question, call.TopK, call.MinScore, call.DocumentId));
    }

    // ---------- failures are not swallowed ----------

    [Fact]
    public async Task ModelFailure_Propagates()
    {
        var retrieval = new FakeRetrievalService { Result = Retrieval(1, Chunk(0)) };
        var ai = new FakeAiService { FailWith = new InvalidOperationException("model down") };

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateService(retrieval, ai).AskAsync(1, "q", 5, 0, null));
    }

    [Fact]
    public async Task RetrievalFailure_Propagates_WithItsStatusCode_AndTheModelIsNotCalled()
    {
        var retrieval = new FakeRetrievalService { FailWith = new EmbeddingServiceException("rate limit", 429) };
        var ai = new FakeAiService();

        var ex = await Assert.ThrowsAsync<EmbeddingServiceException>(
            () => CreateService(retrieval, ai).AskAsync(1, "q", 5, 0, null));

        Assert.Equal(429, ex.StatusCode);
        Assert.Empty(ai.Calls);
    }
}