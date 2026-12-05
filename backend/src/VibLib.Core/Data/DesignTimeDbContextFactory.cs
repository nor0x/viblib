using Microsoft.EntityFrameworkCore.Design;

namespace VibLib.Core.Data;

/// <summary>Lets <c>dotnet ef migrations add</c> build the context without starting an app.</summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<VibLibDb>
{
    public VibLibDb CreateDbContext(string[] args) => new(VibLibDb.SqliteOptions("design-time.db"));
}
