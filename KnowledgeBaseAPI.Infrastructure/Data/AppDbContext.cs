using KnowledgeBaseAPI.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace KnowledgeBaseAPI.Infrastructure.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<DocumentChunk> DocumentChunks => Set<DocumentChunk>();
    public DbSet<ChunkEmbedding> ChunkEmbeddings => Set<ChunkEmbedding>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(u => u.Id);
            entity.Property(u => u.Name).IsRequired().HasMaxLength(100);
            entity.Property(u => u.Email).IsRequired().HasMaxLength(256);
            entity.HasIndex(u => u.Email).IsUnique();
            entity.Property(u => u.PasswordHash).IsRequired();
        });

        modelBuilder.Entity<Document>(entity =>
        {
            entity.HasKey(d => d.Id);
            entity.HasOne(d => d.User)
                  .WithMany(u => u.Documents)
                  .HasForeignKey(d => d.UserId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DocumentChunk>(entity =>
        {
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Text).IsRequired();

            // A document can't have two chunks with the same index,
            // and this index also makes "all chunks of document X, in order" fast.
            entity.HasIndex(c => new { c.DocumentId, c.ChunkIndex }).IsUnique();

            entity.HasOne(c => c.Document)
                  .WithMany()
                  .HasForeignKey(c => c.DocumentId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ChunkEmbedding>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Model).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Vector).IsRequired(); // varbinary(max)

            // One vector per chunk per model per size. This makes "embed this document"
            // safe to repeat or resume: a chunk that already has its vector is skipped.
            entity.HasIndex(e => new { e.DocumentChunkId, e.Model, e.Dimensions }).IsUnique();

            // Deleting or re-chunking a document deletes its chunks, and the database
            // then deletes their vectors too (cascade), so no stale vectors are left behind.
            entity.HasOne(e => e.Chunk)
                  .WithMany()
                  .HasForeignKey(e => e.DocumentChunkId)
                  .OnDelete(DeleteBehavior.Cascade);
        });
    }
}