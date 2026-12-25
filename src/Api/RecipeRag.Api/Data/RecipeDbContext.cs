using Microsoft.EntityFrameworkCore;
using Pgvector;

namespace RecipeRag.Api.Data;

public sealed class RecipeDbContext(DbContextOptions<RecipeDbContext> options) : DbContext(options)
{
    public DbSet<RecipeRecord> Recipes => Set<RecipeRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("vector");
        var recipe = modelBuilder.Entity<RecipeRecord>();
        recipe.HasKey(x => x.Id);
        recipe.Property(x => x.Name).HasMaxLength(200).IsRequired();
        recipe.Property(x => x.Cuisine).HasMaxLength(100).IsRequired();
        recipe.Property(x => x.Description).HasMaxLength(2000).IsRequired();
        recipe.Property(x => x.Ingredients).HasColumnType("text[]").IsRequired();
        recipe.Property(x => x.Instructions).HasColumnType("text[]").IsRequired();
        recipe.Property(x => x.SourceName).HasMaxLength(200).IsRequired();
        recipe.Property(x => x.SourceUrl).HasMaxLength(2000);
        recipe.Property(x => x.CanonicalSourceUrl).HasMaxLength(2000);
        recipe.Property(x => x.ContentHash).HasMaxLength(64);
        recipe.Property(x => x.LicenseInfo).HasMaxLength(1000);
        recipe.Property(x => x.ParserName).HasMaxLength(100);
        recipe.Property(x => x.ReviewStatus).HasMaxLength(32).IsRequired().HasDefaultValue("Published");
        recipe.HasIndex(x => x.CanonicalSourceUrl).IsUnique().HasFilter("\"CanonicalSourceUrl\" IS NOT NULL");
        recipe.HasIndex(x => x.ContentHash).IsUnique().HasFilter("\"ContentHash\" IS NOT NULL");
        recipe.HasIndex(x => x.Cuisine);
        recipe.HasIndex(x => x.Name);
        recipe.Property(x => x.Embedding).HasColumnType("vector(1536)");
    }
}

public sealed class RecipeRecord
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Cuisine { get; set; } = "";
    public string Description { get; set; } = "";
    public int PrepMinutes { get; set; }
    public int CookMinutes { get; set; }
    public int Servings { get; set; }
    public string[] Ingredients { get; set; } = [];
    public string[] Instructions { get; set; } = [];
    public string SourceName { get; set; } = "";
    public string? SourceUrl { get; set; }
    public string? CanonicalSourceUrl { get; set; }
    public string? ContentHash { get; set; }
    public string? LicenseInfo { get; set; }
    public string? ParserName { get; set; }
    public DateTimeOffset? RetrievedAt { get; set; }
    public string ReviewStatus { get; set; } = "Published";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Vector? Embedding { get; set; }
}
