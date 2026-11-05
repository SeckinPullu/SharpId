using SharpId.Persistence.Context;

namespace SharpId.Persistence.PostgreSql.Migrations;

internal sealed class FixtureMigration
{
    public object Create() => new SharpIdDbContext();
}
