namespace SharpId.Persistence.Context;

internal sealed class FixtureUnitOfWork
{
    public object Create() => new SharpIdDbContext();
}
