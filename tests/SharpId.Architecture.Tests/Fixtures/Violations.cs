using Microsoft.AspNetCore.Mvc;

namespace SharpId.Architecture.Tests.Fixtures.Forbidden
{
    internal sealed class ForbiddenRepository
    {
        public int Count() => 0;
    }
}

namespace SharpId.Architecture.Tests.Fixtures.Controllers
{
    internal sealed class ControllerUsingForbiddenRepository : ControllerBase
    {
        public int Get() => new Forbidden.ForbiddenRepository().Count();
    }
}

namespace SharpId.Architecture.Tests.Fixtures.Clean
{
    internal sealed class CleanService
    {
        public int Get() => 1;
    }
}
