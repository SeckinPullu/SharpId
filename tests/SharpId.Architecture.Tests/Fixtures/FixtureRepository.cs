using SharpId.Persistence.Context;

namespace SharpId.Persistence.Repositories;

internal sealed class FixtureRepository
{
    public object Create() => new SharpIdDbContext();
}
