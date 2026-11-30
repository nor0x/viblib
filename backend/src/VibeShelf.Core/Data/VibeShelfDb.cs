using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace VibeShelf.Core.Data;

public class VibeShelfDb(DbContextOptions<VibeShelfDb> options) : DbContext(options)
{
    public DbSet<Post> Posts => Set<Post>();
    public DbSet<PostImage> PostImages => Set<PostImage>();
    public DbSet<Comment> Comments => Set<Comment>();
    public DbSet<Book> Books => Set<Book>();
    public DbSet<Recommendation> Recommendations => Set<Recommendation>();
    public DbSet<BookLookup> BookLookups => Set<BookLookup>();
    public DbSet<LlmUsage> LlmUsage => Set<LlmUsage>();

    public static DbContextOptions<VibeShelfDb> SqliteOptions(string databasePath) =>
        new DbContextOptionsBuilder<VibeShelfDb>().UseSqlite($"Data Source={databasePath}").Options;

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // SQLite can't ORDER BY DateTimeOffset natively; store as unix milliseconds.
        builder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToUnixMsConverter>();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Post>(e =>
        {
            e.HasIndex(p => p.CreatedUtc);
            e.HasIndex(p => p.Score);
            e.HasIndex(p => p.Flair);
            e.HasMany(p => p.Images).WithOne(i => i.Post).HasForeignKey(i => i.PostId);
            e.HasMany(p => p.Comments).WithOne(c => c.Post).HasForeignKey(c => c.PostId);
            e.HasMany(p => p.Recommendations).WithOne(r => r.Post).HasForeignKey(r => r.PostId);
        });
        b.Entity<PostImage>().HasIndex(i => new { i.PostId, i.Position }).IsUnique();
        b.Entity<Comment>(e =>
        {
            e.HasIndex(c => c.PostId);
            e.Ignore(c => c.IsTopLevel);
        });
        b.Entity<Book>(e =>
        {
            e.HasIndex(x => x.NormalizedKey).IsUnique();
            e.HasIndex(x => x.OpenLibraryKey);
            e.HasIndex(x => x.TitleKey);
            e.HasMany(x => x.Recommendations).WithOne(r => r.Book).HasForeignKey(r => r.BookId);
        });
        b.Entity<Recommendation>(e =>
        {
            e.HasIndex(r => new { r.PostId, r.BookId, r.CommentId }).IsUnique();
            e.HasOne(r => r.Comment).WithMany().HasForeignKey(r => r.CommentId);
        });
        b.Entity<BookLookup>().HasKey(l => l.Key);
    }

    private sealed class DateTimeOffsetToUnixMsConverter() : ValueConverter<DateTimeOffset, long>(
        v => v.ToUnixTimeMilliseconds(),
        v => DateTimeOffset.FromUnixTimeMilliseconds(v));
}
