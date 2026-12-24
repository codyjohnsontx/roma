using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Roma.Storage;

/// <summary>Used only by <c>dotnet ef</c> to add migrations. It never opens the real database.</summary>
internal sealed class RomaDbContextFactory : IDesignTimeDbContextFactory<RomaDbContext>
{
    public RomaDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<RomaDbContext>().UseSqlite("Data Source=:memory:").Options, Guid.Empty, TimeProvider.System);
}
