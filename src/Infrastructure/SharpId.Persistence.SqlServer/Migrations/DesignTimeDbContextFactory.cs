using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using SharpId.Persistence.Context;
using SharpId.Persistence.Encryption;

namespace SharpId.Persistence.SqlServer.Migrations;

/// <summary>Lets `dotnet ef` build the model; the connection string is never opened.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<SharpIdDbContext>
{
    public SharpIdDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<SharpIdDbContext>()
            .UseSqlServer("Server=localhost", provider => provider.MigrationsAssembly(typeof(AssemblyMarker).Assembly.GetName().Name))
            .Options;

        return new SharpIdDbContext(options, DesignTimeFieldEncryptor.Instance);
    }
}
