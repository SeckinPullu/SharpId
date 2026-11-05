using Microsoft.AspNetCore.Mvc;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Domain;

namespace SharpId.Api.Controllers;

internal sealed class CleanController : ControllerBase
{
    public int Get() => 1;
}

internal sealed class ControllerUsingRepositoryContract(IFixtureRepository repository) : ControllerBase
{
    public int Get() => repository.Count();
}

internal sealed class ControllerUsingEntity : ControllerBase
{
    public object Get() => new FixtureEntity();
}
