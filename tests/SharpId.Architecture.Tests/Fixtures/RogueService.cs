using SharpId.Persistence.Context;

namespace SharpId.Persistence.PostgreSql;

internal sealed class RogueService
{
    public object Create() => new SharpIdDbContext();
}
