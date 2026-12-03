using KnowledgeBaseAPI.Application.Exceptions;
using KnowledgeBaseAPI.Application.Helpers;
using KnowledgeBaseAPI.Application.Interfaces;
using KnowledgeBaseAPI.Domain.Entities;
using KnowledgeBaseAPI.Infrastructure.Data;
using KnowledgeBaseAPI.Infrastructure.Embeddings;
using KnowledgeBaseAPI.Infrastructure.Settings;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeBaseAPI.Test.Embeddings;

public class ChunkEmbeddingServiceTests
{
    // ---------- test doubles and helpers ----------

    /// <summary>
    /// A real database engine (SQLite, in memory) that enforces unique indexes and foreign keys,
    /// unlike EF's "InMemory" provider. The connection must stay open or the database vanishes.
    /// </summary>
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

    /// <summary>Stands in for Gemini. Records every call and can be told to fail.</summary>
    private sealed class FakeEmbeddingService : IEmbeddingService
    {
        public string ModelName => "fake-model";
        public int Dimensions => 4;

        public List<IReadOnlyList<string>> Calls { get; } = new();
        public List<string?> Titles { get; } = new();

        /// <summary>Gets the 1-based call number; return an exception to make that call fail.</summary>
        public Func<int, Exception?>? FailOnCall { get; set; }

        /// <summary>Runs a side effect at the start of a call (used to simulate a concurrent run).</summary>
        public Action<int>? OnCall { get; set; }

        public Task<IReadOnlyList<float[]>> EmbedDocumentsAsync(
            IReadOnlyList<string> texts, string? documentTitle = null, CancellationToken cancellationToken = default)
        {
            Calls.Add(texts);
            Titles.Add(documentTitle);
            var callNumber = Calls.Count;

            OnCall?.Invoke(callNumber);

            var failure = FailOnCall?.Invoke(callNumber);
            if (failure is not null)
                throw failure;

            // The first value of each vector is the text length, so tests can tell chunks apart.
            IReadOnlyList<float[]> vectors = texts.Select(t => new float[] { t.Length, 1, 2, 3 }).ToList();
            return Task.FromResult(vectors);
        }

        public Task<float[]> EmbedQueryAsync(string query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private static ChunkEmbeddingService CreateService(
        AppDbContext context, FakeEmbeddingService fake, int batchSize = 2, int maxRetries = 2)
    {
        var settings = new EmbeddingSettings
        {
            Model = "fake-model",
            Dimensions = 4,
            BatchSize = batchSize,
            MaxRetries = maxRetries,
            RetryBaseDelayMilliseconds = 0 // no real waiting in tests
        };
        return new ChunkEmbeddingService(
            context, fake, Options.Create(settings), NullLogger<ChunkEmbeddingService>.Instance);
    }

    private static int SeedUser(TestDb db, string email)
    {
        using var context = db.NewContext();
        var user = new User { Name = "Test User", Email = email, PasswordHash = "hash" };
        context.Users.Add(user);
        context.SaveChanges();
        return user.Id;
    }

    /// <summary>Chunk i has text of length i + 1, so the chunks are easy to tell apart.</summary>
    private static int SeedDocument(TestDb db, int userId, int chunkCount, string title = "My Doc")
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

        for (var i = 0; i < chunkCount; i++)
        {
            context.DocumentChunks.Add(new DocumentChunk
            {
                DocumentId = document.Id,
                ChunkIndex = i,
                Text = new string('x', i + 1),
                StartOffset = i * 10,
                EndOffset = i * 10 + i + 1,
                CharacterCount = i + 1
            });
        }
        context.SaveChanges();

        return document.Id;
    }

    private static EmbeddingServiceException Failure(int status) => new("simulated failure", status);

    // ---------- the happy path ----------

    [Fact]
    public async Task Embeds_AllChunks_InBatches_AndStoresVectors()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");
        var documentId = SeedDocument(db, userId, chunkCount: 5);
        var fake = new FakeEmbeddingService();

        using (var context = db.NewContext())
        {
            var result = await CreateService(context, fake).EmbedDocumentAsync(userId, documentId);

            Assert.NotNull(result);
            Assert.True(result!.Completed);
            Assert.Equal(5, result.TotalChunks);
            Assert.Equal(0, result.AlreadyEmbedded);
            Assert.Equal(5, result.NewlyEmbedded);
            Assert.Equal(0, result.Remaining);
        }

        Assert.Equal(new[] { 2, 2, 1 }, fake.Calls.Select(c => c.Count).ToArray()); // BatchSize 2
        Assert.All(fake.Titles, t => Assert.Equal("My Doc", t));

        using var verify = db.NewContext();
        var rows = verify.ChunkEmbeddings.Include(e => e.Chunk).OrderBy(e => e.Chunk.ChunkIndex).ToList();
        Assert.Equal(5, rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            var vector = VectorSerializer.ToFloats(rows[i].Vector);
            Assert.Equal(4, vector.Length);
            Assert.Equal((float)(i + 1), vector[0]); // the right vector is attached to the right chunk
            Assert.Equal("fake-model", rows[i].Model);
            Assert.Equal(4, rows[i].Dimensions);
        }
    }

    [Fact]
    public async Task SecondRun_DoesNothing()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");
        var documentId = SeedDocument(db, userId, chunkCount: 5);
        var fake = new FakeEmbeddingService();

        using (var first = db.NewContext())
            await CreateService(first, fake).EmbedDocumentAsync(userId, documentId);
        var callsAfterFirstRun = fake.Calls.Count;

        using var second = db.NewContext();
        var result = await CreateService(second, fake).EmbedDocumentAsync(userId, documentId);

        Assert.True(result!.Completed);
        Assert.Equal(5, result.AlreadyEmbedded);
        Assert.Equal(0, result.NewlyEmbedded);
        Assert.Equal(callsAfterFirstRun, fake.Calls.Count); // no new provider calls
    }

    // ---------- failure and resume ----------

    [Fact]
    public async Task Resumes_AfterFailure_WithoutRepeatingFinishedChunks()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");
        var documentId = SeedDocument(db, userId, chunkCount: 5);
        var fake = new FakeEmbeddingService { FailOnCall = n => n == 2 ? Failure(400) : null };

        using (var context = db.NewContext())
        {
            var failed = await CreateService(context, fake).EmbedDocumentAsync(userId, documentId);

            Assert.False(failed!.Completed);
            Assert.Equal(400, failed.FailureStatusCode);
            Assert.Equal(2, failed.NewlyEmbedded); // the first batch was kept
            Assert.Equal(3, failed.Remaining);
        }

        using (var check = db.NewContext())
            Assert.Equal(2, check.ChunkEmbeddings.Count());

        // The provider recovers; run the same request again.
        fake.FailOnCall = null;
        var callsBefore = fake.Calls.Count;

        using (var context = db.NewContext())
        {
            var resumed = await CreateService(context, fake).EmbedDocumentAsync(userId, documentId);

            Assert.True(resumed!.Completed);
            Assert.Equal(2, resumed.AlreadyEmbedded);
            Assert.Equal(3, resumed.NewlyEmbedded);
        }

        // Only chunks 3, 4 and 5 (text lengths 3, 4, 5) were sent again; the first two were not.
        var resentLengths = fake.Calls.Skip(callsBefore).SelectMany(c => c).Select(t => t.Length).ToArray();
        Assert.Equal(new[] { 3, 4, 5 }, resentLengths);

        using var verify = db.NewContext();
        Assert.Equal(5, verify.ChunkEmbeddings.Count());
    }

    [Fact]
    public async Task TransientFailure_IsRetried_ThenSucceeds()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");
        var documentId = SeedDocument(db, userId, chunkCount: 2); // one batch
        var fake = new FakeEmbeddingService { FailOnCall = n => n <= 2 ? Failure(429) : null };

        using var context = db.NewContext();
        var result = await CreateService(context, fake, maxRetries: 2).EmbedDocumentAsync(userId, documentId);

        Assert.True(result!.Completed);
        Assert.Equal(2, result.NewlyEmbedded);
        Assert.Equal(3, fake.Calls.Count); // 1 attempt + 2 retries
    }

    [Fact]
    public async Task TransientFailure_GivesUpAfterMaxRetries()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");
        var documentId = SeedDocument(db, userId, chunkCount: 2);
        var fake = new FakeEmbeddingService { FailOnCall = _ => Failure(429) };

        using var context = db.NewContext();
        var result = await CreateService(context, fake, maxRetries: 2).EmbedDocumentAsync(userId, documentId);

        Assert.False(result!.Completed);
        Assert.Equal(429, result.FailureStatusCode);
        Assert.Equal(0, result.NewlyEmbedded);
        Assert.Equal(3, fake.Calls.Count); // 1 attempt + 2 retries, then it stops
    }

    [Fact]
    public async Task NonTransientFailure_IsNotRetried()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");
        var documentId = SeedDocument(db, userId, chunkCount: 2);
        var fake = new FakeEmbeddingService { FailOnCall = _ => Failure(400) };

        using var context = db.NewContext();
        var result = await CreateService(context, fake, maxRetries: 2).EmbedDocumentAsync(userId, documentId);

        Assert.False(result!.Completed);
        Assert.Equal(400, result.FailureStatusCode);
        Assert.Single(fake.Calls); // a 400 would fail again, so there is no retry
    }

    [Fact]
    public async Task ConcurrentRun_UniqueIndexConflict_Returns409()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");
        var documentId = SeedDocument(db, userId, chunkCount: 2);

        // While our run is waiting for the provider, "another run" saves the same chunk's vector first.
        var fake = new FakeEmbeddingService
        {
            OnCall = _ =>
            {
                using var other = db.NewContext();
                var firstChunkId = other.DocumentChunks
                    .Where(c => c.DocumentId == documentId)
                    .OrderBy(c => c.ChunkIndex)
                    .Select(c => c.Id)
                    .First();
                other.ChunkEmbeddings.Add(new ChunkEmbedding
                {
                    DocumentChunkId = firstChunkId,
                    Model = "fake-model",
                    Dimensions = 4,
                    Vector = new byte[16],
                    CreatedAt = DateTime.UtcNow
                });
                other.SaveChanges();
            }
        };

        using var context = db.NewContext();
        var result = await CreateService(context, fake).EmbedDocumentAsync(userId, documentId);

        Assert.False(result!.Completed);
        Assert.Equal(409, result.FailureStatusCode);
        Assert.Equal(0, result.NewlyEmbedded);
    }

    // ---------- security and edge cases ----------

    [Fact]
    public async Task UnknownDocument_ReturnsNull()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");
        var fake = new FakeEmbeddingService();

        using var context = db.NewContext();
        var result = await CreateService(context, fake).EmbedDocumentAsync(userId, 9999);

        Assert.Null(result);
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public async Task AnotherUsersDocument_ReturnsNull_AndMakesNoProviderCall()
    {
        using var db = new TestDb();
        var owner = SeedUser(db, "owner@test.com");
        var stranger = SeedUser(db, "stranger@test.com");
        var documentId = SeedDocument(db, owner, chunkCount: 3);
        var fake = new FakeEmbeddingService();

        using var context = db.NewContext();
        var result = await CreateService(context, fake).EmbedDocumentAsync(stranger, documentId);

        Assert.Null(result); // looks exactly like "not found", so ids cannot be probed
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public async Task DocumentWithNoChunks_CompletesWithMessage()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");
        var documentId = SeedDocument(db, userId, chunkCount: 0);
        var fake = new FakeEmbeddingService();

        using var context = db.NewContext();
        var result = await CreateService(context, fake).EmbedDocumentAsync(userId, documentId);

        Assert.True(result!.Completed);
        Assert.Equal(0, result.TotalChunks);
        Assert.NotNull(result.Message);
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public async Task VectorsOfAnotherModel_DoNotCount()
    {
        using var db = new TestDb();
        var userId = SeedUser(db, "a@test.com");
        var documentId = SeedDocument(db, userId, chunkCount: 3);

        // Chunks already have vectors, but from a different model.
        using (var seed = db.NewContext())
        {
            foreach (var chunkId in seed.DocumentChunks.Where(c => c.DocumentId == documentId).Select(c => c.Id).ToList())
            {
                seed.ChunkEmbeddings.Add(new ChunkEmbedding
                {
                    DocumentChunkId = chunkId,
                    Model = "old-model",
                    Dimensions = 4,
                    Vector = new byte[16],
                    CreatedAt = DateTime.UtcNow
                });
            }
            seed.SaveChanges();
        }

        var fake = new FakeEmbeddingService();
        using (var context = db.NewContext())
        {
            var result = await CreateService(context, fake).EmbedDocumentAsync(userId, documentId);

            Assert.True(result!.Completed);
            Assert.Equal(0, result.AlreadyEmbedded);
            Assert.Equal(3, result.NewlyEmbedded);
        }

        using var verify = db.NewContext();
        Assert.Equal(6, verify.ChunkEmbeddings.Count()); // 3 old-model + 3 new-model, side by side
    }
}