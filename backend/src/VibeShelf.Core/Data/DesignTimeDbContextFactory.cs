using Microsoft.EntityFrameworkCore.Design;

namespace VibeShelf.Core.Data;

/// <summary>Lets <c>dotnet ef migrations add</c> build the context without starting an app.</summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<VibeShelfDb>
{
    public VibeShelfDb CreateDbContext(string[] args) => new(VibeShelfDb.SqliteOptions("design-time.db"));
}
