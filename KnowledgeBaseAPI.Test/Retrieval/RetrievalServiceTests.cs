using KnowledgeBaseAPI.Application.Exceptions;
using KnowledgeBaseAPI.Application.Helpers;
using KnowledgeBaseAPI.Application.Interfaces;
using KnowledgeBaseAPI.Domain.Entities;
using KnowledgeBaseAPI.Infrastructure.Data;
using KnowledgeBaseAPI.Infrastructure.Retrieval;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeBaseAPI.Test.Retrieval;

public class RetrievalServiceTests
{
    // The query vector is always [1, 0, 0, 0]. Each stored vector below has length 1, so its
    // cosine similarity with the query is simply its first value. That makes every score predictable.
    private static readonly float[] A = { 1f, 0f, 0f, 0f };       // score 1.0
    private static readonly float[] B = { 0.8f, 0.6f, 0f, 0f };   // score 0.8
    private static readonly float[] C = { 0.6f, 0.8f, 0f, 0f };   // score 0.6
    private static readonly float[] D = { 0f, 1f, 0f, 0f };       // score 0.0

    // ---------- test doubles and helpers ----------

    /// <summary>A real relational engine in memory (SQLite): it enforces foreign keys and unique indexes.</summary>
    private sealed class TestDb : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly DbContextOptions<AppDbContext> _options;

        public TestDb()
        {
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();
            _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;

            using var context = NewContext();
            context.Database.EnsureCreated();
        }

        public AppDbContext NewContext() => new(_options);

        public void Dispose() => _connection.Dispose();
    }

    private sealed class FakeEmbeddingService : IEmbeddingService
    {
        public string ModelName => "fake-model";
        public int Dimensions => 4;

        public float[] QueryVector { get; set; } = { 1f, 0f, 0f, 0f };
        public List<string> Queries { get; } = new();
        public Exception? FailWith { get; set; }

        public Task<float[]> EmbedQueryAsync(string query, CancellationToken cancellationToken = default)
        {
            Queries.Add(query);
            if (FailWith is not null)
                throw FailWith;
            return Task.FromResult(QueryVector);
        }

        public Task<IReadOnlyList<float[]>> EmbedDocumentsAsync(
            IReadOnlyList<string> texts, string? documentTitle = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private static RetrievalService CreateService(AppDbContext context, FakeEmbeddingService fake) =>
        new(context, fake, NullLogger<RetrievalService>.Instance);

    private static int SeedUser(TestDb db, string email)
    {
        using var context = db.NewContext();
        var user = new User { Name = "Test User", Email = email, PasswordHash = "hash" };
        context.Users.Add(user);
        context.SaveChanges();
        return user.Id;
    }

    private static int SeedDocument(TestDb db, int userId, string title = "Doc One")
    {
        using var context = db.NewContext();
        var document = new Document
        {
            UserId = userId,
            Title = title,
            OriginalFileName = "file.txt",
            StoredFileName = "stored.txt",
            ContentType = "text/plain"
        };
        context.Documents.Add(document);
        context.SaveChanges();
        return document.Id;
    }

    /// <summary>Adds a chunk and, if a vector is given, its embedding. Returns the chunk id.</summary>
    private static int SeedChunk(
        TestDb db, int documentId, int chunkIndex, float[]? vector,
        string model = "fake-model", int declaredDimensions = 4)
    {
        using var context = db.NewContext();
        var chunk = new DocumentChunk
        {
            DocumentId = documentId,
            ChunkIndex = chunkIndex,
            Text = $"chunk-{chunkIndex}",
            StartOffset = chunkIndex * 100,
            EndOffset = chunkIndex * 100 + 50,
            CharacterCount = 50
        };
        context.DocumentChunks.Add(chunk);
        context.SaveChanges();

        if (vector is not null)
        {
            context.ChunkEmbeddings.Add(new ChunkEmbedding
            {
                DocumentChunkId = chunk.Id,
                Model = model,
                Dimensions = declaredDimensions,
                Vector = VectorSerializer.ToBytes(vector),
                CreatedAt = DateTime.UtcNow
            });
            context.SaveChanges();
        }

        return chunk.Id;
    }

    // ---------- ranking ----------

    [Fact]
    public async Task Results_AreOrderedByScore_AndCarryTextAndLocation()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");
        var documentId = SeedDocument(db, userId, "Doc One");
        SeedChunk(db, documentId, 0, C);
        SeedChunk(db, documentId, 1, A);
        SeedChunk(db, documentId, 2, D);
        SeedChunk(db, documentId, 3, B);
        var fake = new FakeEmbeddingService();

        using var context = db.NewContext();
        var result = await CreateService(context, fake).SearchAsync(userId, "What is it?", 10, 0, null);

        Assert.NotNull(result);
        Assert.Equal("fake-model", result!.Model);
        Assert.Equal(4, result.Dimensions);
        Assert.Equal(4, result.ChunksSearched);
        Assert.Equal(new[] { 1, 3, 0, 2 }, result.Chunks.Select(c => c.ChunkIndex).ToArray());

        var expectedScores = new[] { 1.0, 0.8, 0.6, 0.0 };
        for (var i = 0; i < expectedScores.Length; i++)
            Assert.Equal(expectedScores[i], result.Chunks[i].Score, 3);

        var best = result.Chunks[0];
        Assert.Equal("Doc One", best.DocumentTitle);
        Assert.Equal(documentId, best.DocumentId);
        Assert.Equal("chunk-1", best.Text);
        Assert.Equal(100, best.StartOffset);
        Assert.Equal(150, best.EndOffset);

        Assert.Equal("What is it?", Assert.Single(fake.Queries)); // the question was embedded exactly once
    }

    [Fact]
    public async Task TopK_LimitsTheNumberOfResults()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");
        var documentId = SeedDocument(db, userId);
        SeedChunk(db, documentId, 0, C);
        SeedChunk(db, documentId, 1, A);
        SeedChunk(db, documentId, 2, D);
        SeedChunk(db, documentId, 3, B);

        using var context = db.NewContext();
        var result = await CreateService(context, new FakeEmbeddingService())
            .SearchAsync(userId, "q", topK: 2, minScore: 0, documentId: null);

        Assert.Equal(new[] { 1, 3 }, result!.Chunks.Select(c => c.ChunkIndex).ToArray());
        Assert.Equal(4, result.ChunksSearched); // all four were scored, only two returned
    }

    [Fact]
    public async Task MinScore_DropsWeakMatches()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");
        var documentId = SeedDocument(db, userId);
        SeedChunk(db, documentId, 0, C);
        SeedChunk(db, documentId, 1, A);
        SeedChunk(db, documentId, 2, D);
        SeedChunk(db, documentId, 3, B);

        using var context = db.NewContext();
        var service = CreateService(context, new FakeEmbeddingService());

        var result = await service.SearchAsync(userId, "q", 10, minScore: 0.7, documentId: null);

        Assert.Equal(new[] { 1, 3 }, result!.Chunks.Select(c => c.ChunkIndex).ToArray()); // 1.0 and 0.8 only
    }

    [Fact]
    public async Task EqualScores_AreOrderedByChunkId()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");
        var documentId = SeedDocument(db, userId);
        var first = SeedChunk(db, documentId, 0, A);
        var second = SeedChunk(db, documentId, 1, A); // identical vector, identical score

        using var context = db.NewContext();
        var result = await CreateService(context, new FakeEmbeddingService())
            .SearchAsync(userId, "q", 10, 0, null);

        Assert.Equal(new[] { first, second }, result!.Chunks.Select(c => c.ChunkId).ToArray()); // repeatable order
    }

    // ---------- scope: documents, users, models ----------

    [Fact]
    public async Task DocumentFilter_SearchesOnlyThatDocument()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");
        var docOne = SeedDocument(db, userId, "One");
        var docTwo = SeedDocument(db, userId, "Two");
        SeedChunk(db, docOne, 0, A);
        SeedChunk(db, docTwo, 0, B);

        using var context = db.NewContext();
        var result = await CreateService(context, new FakeEmbeddingService())
            .SearchAsync(userId, "q", 10, 0, documentId: docTwo);

        Assert.Equal(1, result!.ChunksSearched);
        Assert.Equal("Two", Assert.Single(result.Chunks).DocumentTitle);
    }

    [Fact]
    public async Task OtherUsersChunks_AreNeverSearched()
    {
        using var db = new TestDb();
        var me = SeedUser(db, "me@test.com");
        var other = SeedUser(db, "other@test.com");
        var myDoc = SeedDocument(db, me, "Mine");
        var theirDoc = SeedDocument(db, other, "Theirs");
        SeedChunk(db, myDoc, 0, B);
        SeedChunk(db, theirDoc, 0, A); // a perfect match, but it belongs to someone else

        using var context = db.NewContext();
        var result = await CreateService(context, new FakeEmbeddingService())
            .SearchAsync(me, "q", 10, 0, null);

        Assert.Equal(1, result!.ChunksSearched);
        Assert.Equal("Mine", Assert.Single(result.Chunks).DocumentTitle);
    }

    [Fact]
    public async Task AnotherUsersDocumentId_ReturnsNull_AndMakesNoProviderCall()
    {
        using var db = new TestDb();
        var owner = SeedUser(db, "owner@test.com");
        var stranger = SeedUser(db, "stranger@test.com");
        var documentId = SeedDocument(db, owner);
        SeedChunk(db, documentId, 0, A);
        var fake = new FakeEmbeddingService();

        using var context = db.NewContext();
        var result = await CreateService(context, fake).SearchAsync(stranger, "q", 10, 0, documentId);

        Assert.Null(result);
        Assert.Empty(fake.Queries);
    }

    [Fact]
    public async Task UnknownDocumentId_ReturnsNull()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");
        var fake = new FakeEmbeddingService();

        using var context = db.NewContext();
        var result = await CreateService(context, fake).SearchAsync(userId, "q", 10, 0, documentId: 9999);

        Assert.Null(result);
        Assert.Empty(fake.Queries);
    }

    [Fact]
    public async Task NoVectors_ReturnsEmpty_AndMakesNoProviderCall()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");
        var documentId = SeedDocument(db, userId);
        SeedChunk(db, documentId, 0, vector: null); // a chunk that was never embedded
        var fake = new FakeEmbeddingService();

        using var context = db.NewContext();
        var result = await CreateService(context, fake).SearchAsync(userId, "q", 10, 0, null);

        Assert.Equal(0, result!.ChunksSearched);
        Assert.Empty(result.Chunks);
        Assert.Empty(fake.Queries); // no quota spent
    }

    [Fact]
    public async Task VectorsOfAnotherModel_AreIgnored()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");
        var documentId = SeedDocument(db, userId);
        SeedChunk(db, documentId, 0, A, model: "old-model");  // a perfect match, but from another model
        SeedChunk(db, documentId, 1, C, model: "fake-model");

        using var context = db.NewContext();
        var result = await CreateService(context, new FakeEmbeddingService())
            .SearchAsync(userId, "q", 10, 0, null);

        Assert.Equal(1, result!.ChunksSearched);
        Assert.Equal(1, Assert.Single(result.Chunks).ChunkIndex);
    }

    [Fact]
    public async Task StoredVectorOfWrongSize_IsSkipped_NotFatal()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");
        var documentId = SeedDocument(db, userId);
        SeedChunk(db, documentId, 0, A);
        SeedChunk(db, documentId, 1, new float[] { 1f, 0f, 0f }); // 3 values, although the row claims 4

        using var context = db.NewContext();
        var result = await CreateService(context, new FakeEmbeddingService())
            .SearchAsync(userId, "q", 10, 0, null);

        Assert.Equal(0, Assert.Single(result!.Chunks).ChunkIndex); // the corrupt row is skipped, no exception
    }

    // ---------- input checks and failures ----------

    [Fact]
    public async Task BlankQuestion_Throws()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");

        using var context = db.NewContext();
        await Assert.ThrowsAsync<ArgumentException>(
            () => CreateService(context, new FakeEmbeddingService()).SearchAsync(userId, "   ", 10, 0, null));
    }

    [Fact]
    public async Task TopKOfZero_Throws()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");

        using var context = db.NewContext();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => CreateService(context, new FakeEmbeddingService()).SearchAsync(userId, "q", 0, 0, null));
    }

    [Fact]
    public async Task ProviderFailure_PropagatesAsEmbeddingServiceException()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");
        var documentId = SeedDocument(db, userId);
        SeedChunk(db, documentId, 0, A);
        var fake = new FakeEmbeddingService { FailWith = new EmbeddingServiceException("rate limit", 429) };

        using var context = db.NewContext();
        var ex = await Assert.ThrowsAsync<EmbeddingServiceException>(
            () => CreateService(context, fake).SearchAsync(userId, "q", 10, 0, null));

        Assert.Equal(429, ex.StatusCode); // the controller turns this into a 429 response
    }
}