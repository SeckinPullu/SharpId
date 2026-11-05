using SharpId.Api.Controllers;
using SharpId.Persistence.Context;

namespace SharpId.Persistence.Helpers;

internal sealed class DbContextConsumer
{
    public object Create() => new SharpIdDbContext();
}

internal sealed class ApiConsumer
{
    public object Create() => new CleanController();
}
