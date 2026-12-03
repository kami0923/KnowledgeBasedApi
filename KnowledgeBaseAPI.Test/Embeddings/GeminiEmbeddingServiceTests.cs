using System.Net;
using System.Text;
using System.Text.Json;
using KnowledgeBaseAPI.Application.Exceptions;
using KnowledgeBaseAPI.Infrastructure.Embeddings;
using KnowledgeBaseAPI.Infrastructure.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeBaseAPI.Test.Embeddings;

public class GeminiEmbeddingServiceTests
{
    private const int Dims = 4;
    private const string DocPrefixNoTitle = "title: none | text: ";

    // ---------- test doubles and helpers ----------

    private sealed record Call(string Url, string Body);

    /// <summary>A fake network layer: records every request and returns what the test decides.</summary>
    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<string, HttpResponseMessage> _respond;
        public List<Call> Calls { get; } = new();

        public FakeHandler(Func<string, HttpResponseMessage> respond) => _respond = respond;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? ""
                : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add(new Call(request.RequestUri!.ToString(), body));
            return _respond(body);
        }
    }

    private static GeminiEmbeddingService CreateService(FakeHandler handler, int batchSize = 32)
    {
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/v1beta/") };
        var options = Options.Create(new EmbeddingSettings
        {
            Model = "gemini-embedding-2",
            Dimensions = Dims,
            BatchSize = batchSize
        });
        return new GeminiEmbeddingService(http, options, NullLogger<GeminiEmbeddingService>.Instance);
    }

    private static string[] SentTexts(string body)
    {
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("requests").EnumerateArray()
            .Select(r => r.GetProperty("content").GetProperty("parts")[0].GetProperty("text").GetString()!)
            .ToArray();
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    /// <summary>Builds a success response with one vector per request. Every value in a vector
    /// equals the length of the text that was sent, so tests can check the ORDER of results.</summary>
    private static HttpResponseMessage EchoLengths(string body, int dims = Dims, int? countOverride = null)
    {
        var texts = SentTexts(body);
        var count = countOverride ?? texts.Length;
        var embeddings = Enumerable.Range(0, count).Select(i =>
        {
            var length = i < texts.Length ? texts[i].Length : 0;
            return new { values = Enumerable.Repeat((float)length, dims).ToArray() };
        });
        return Json(JsonSerializer.Serialize(new { embeddings }));
    }

    // ---------- queries ----------

    [Fact]
    public async Task Query_SendsPrefixedText_ToBatchEndpoint_AndReturnsVector()
    {
        var handler = new FakeHandler(body => EchoLengths(body));
        var service = CreateService(handler);

        var vector = await service.EmbedQueryAsync("hello");

        var call = Assert.Single(handler.Calls);
        Assert.Equal("https://example.test/v1beta/models/gemini-embedding-2:batchEmbedContents", call.Url);

        var text = Assert.Single(SentTexts(call.Body));
        Assert.Equal("task: question answering | query: hello", text);

        using var doc = JsonDocument.Parse(call.Body);
        var request = doc.RootElement.GetProperty("requests")[0];
        Assert.Equal("models/gemini-embedding-2", request.GetProperty("model").GetString());
        Assert.Equal(Dims, request.GetProperty("outputDimensionality").GetInt32());

        Assert.Equal(Dims, vector.Length);
        Assert.All(vector, v => Assert.Equal(text.Length, v));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Query_Blank_Throws(string query)
    {
        var handler = new FakeHandler(body => EchoLengths(body));
        var service = CreateService(handler);

        await Assert.ThrowsAsync<ArgumentException>(() => service.EmbedQueryAsync(query));
        Assert.Empty(handler.Calls);
    }

    // ---------- documents ----------

    [Fact]
    public async Task Documents_UseTitlePrefix_AndSendOneRequestPerChunk()
    {
        var handler = new FakeHandler(body => EchoLengths(body));
        var service = CreateService(handler);

        var vectors = await service.EmbedDocumentsAsync(new[] { "first", "second" }, "My Policy");

        var call = Assert.Single(handler.Calls);
        var sent = SentTexts(call.Body);
        Assert.Equal(2, sent.Length); // two chunks = two separate requests, never merged into one
        Assert.Equal("title: My Policy | text: first", sent[0]);
        Assert.Equal("title: My Policy | text: second", sent[1]);
        Assert.Equal(2, vectors.Count);
    }

    [Fact]
    public async Task Documents_WithoutTitle_UsesNone()
    {
        var handler = new FakeHandler(body => EchoLengths(body));
        var service = CreateService(handler);

        await service.EmbedDocumentsAsync(new[] { "chunk" }, documentTitle: "  ");

        Assert.Equal("title: none | text: chunk", Assert.Single(SentTexts(handler.Calls[0].Body)));
    }

    [Fact]
    public async Task Documents_AreSplitIntoBatches_AndOrderIsPreserved()
    {
        var handler = new FakeHandler(body => EchoLengths(body));
        var service = CreateService(handler, batchSize: 2);
        var texts = new[] { "a", "bb", "ccc", "dddd", "eeeee" };

        var vectors = await service.EmbedDocumentsAsync(texts);

        Assert.Equal(3, handler.Calls.Count); // 2 + 2 + 1
        Assert.Equal(new[] { 2, 2, 1 }, handler.Calls.Select(c => SentTexts(c.Body).Length).ToArray());

        Assert.Equal(5, vectors.Count);
        for (var i = 0; i < texts.Length; i++)
            Assert.Equal(DocPrefixNoTitle.Length + texts[i].Length, vectors[i][0]);
    }

    [Fact]
    public async Task Documents_EmptyList_MakesNoHttpCall()
    {
        var handler = new FakeHandler(body => EchoLengths(body));
        var service = CreateService(handler);

        var vectors = await service.EmbedDocumentsAsync(Array.Empty<string>());

        Assert.Empty(vectors);
        Assert.Empty(handler.Calls);
    }

    [Fact]
    public async Task Documents_BlankItem_Throws()
    {
        var handler = new FakeHandler(body => EchoLengths(body));
        var service = CreateService(handler);

        await Assert.ThrowsAsync<ArgumentException>(
            () => service.EmbedDocumentsAsync(new[] { "ok", "  " }));
        Assert.Empty(handler.Calls);
    }

    // ---------- response validation ----------

    [Fact]
    public async Task Response_WrongVectorSize_Throws()
    {
        // The provider ignores our dimension request and returns 6 values instead of 4.
        var handler = new FakeHandler(body => EchoLengths(body, dims: 6));
        var service = CreateService(handler);

        var ex = await Assert.ThrowsAsync<EmbeddingServiceException>(() => service.EmbedQueryAsync("q"));
        Assert.Equal(502, ex.StatusCode);
    }

    [Fact]
    public async Task Response_WrongVectorCount_Throws()
    {
        var handler = new FakeHandler(body => EchoLengths(body, countOverride: 1));
        var service = CreateService(handler);

        var ex = await Assert.ThrowsAsync<EmbeddingServiceException>(
            () => service.EmbedDocumentsAsync(new[] { "one", "two" }));
        Assert.Equal(502, ex.StatusCode);
    }

    // ---------- error mapping ----------

    [Fact]
    public async Task RateLimit_429_ThrowsWithStatusCode()
    {
        var handler = new FakeHandler(_ => Json("{}", HttpStatusCode.TooManyRequests));
        var service = CreateService(handler);

        var ex = await Assert.ThrowsAsync<EmbeddingServiceException>(() => service.EmbedQueryAsync("q"));
        Assert.Equal(429, ex.StatusCode);
    }

    [Fact]
    public async Task ServerError_DoesNotLeakProviderBody()
    {
        var handler = new FakeHandler(_ => Json("SECRET-INTERNAL-DETAIL", HttpStatusCode.InternalServerError));
        var service = CreateService(handler);

        var ex = await Assert.ThrowsAsync<EmbeddingServiceException>(() => service.EmbedQueryAsync("q"));
        Assert.Equal(500, ex.StatusCode);
        Assert.DoesNotContain("SECRET-INTERNAL-DETAIL", ex.Message);
    }

    [Fact]
    public async Task InvalidJson_Throws502()
    {
        var handler = new FakeHandler(_ => Json("this is not json"));
        var service = CreateService(handler);

        var ex = await Assert.ThrowsAsync<EmbeddingServiceException>(() => service.EmbedQueryAsync("q"));
        Assert.Equal(502, ex.StatusCode);
    }

    [Fact]
    public async Task NetworkFailure_ThrowsEmbeddingException()
    {
        var handler = new FakeHandler(_ => throw new HttpRequestException("connection refused"));
        var service = CreateService(handler);

        var ex = await Assert.ThrowsAsync<EmbeddingServiceException>(() => service.EmbedQueryAsync("q"));
        Assert.IsType<HttpRequestException>(ex.InnerException);
    }

    [Fact]
    public async Task Timeout_Throws504()
    {
        // A timeout surfaces as TaskCanceledException even though the caller did not cancel.
        var handler = new FakeHandler(_ => throw new TaskCanceledException("timed out"));
        var service = CreateService(handler);

        var ex = await Assert.ThrowsAsync<EmbeddingServiceException>(() => service.EmbedQueryAsync("q"));
        Assert.Equal(504, ex.StatusCode);
    }

    [Fact]
    public async Task CallerCancellation_PropagatesOperationCanceled()
    {
        var handler = new FakeHandler(body => EchoLengths(body));
        var service = CreateService(handler);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.EmbedQueryAsync("q", cts.Token));
    }
}