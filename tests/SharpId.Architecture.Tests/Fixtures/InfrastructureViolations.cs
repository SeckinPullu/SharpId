using Microsoft.EntityFrameworkCore;
using OpenIddict.EntityFrameworkCore;

namespace SharpId.Infrastructure.Jobs;

internal sealed class EfConsumer
{
    public object Create() => new DbContext();
}

internal sealed class OpenIddictStoreConsumer
{
    public object Create() => new FixtureStore();
}
