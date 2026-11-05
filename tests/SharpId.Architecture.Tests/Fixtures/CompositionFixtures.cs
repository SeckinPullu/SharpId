using SharpId.Persistence.Context;
using SharpId.Persistence.Repositories;

namespace SharpId.Api.Composition;

internal sealed class DbContextConsumer
{
    public object Create() => new SharpIdDbContext();
}

internal sealed class RepositoryConsumer
{
    public object Create() => new FixtureRepository();
}

internal sealed class RegistrationCaller
{
    public object Create() => new FixtureUnitOfWork();
}
