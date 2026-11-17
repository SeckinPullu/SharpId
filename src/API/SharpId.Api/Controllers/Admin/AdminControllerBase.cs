using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SharpId.Api.Authentication;
using SharpId.Api.Hosting;
using SharpId.Application.Common;

namespace SharpId.Api.Controllers.Admin;

/// <summary>The base of every Admin API controller, which brings the bearer policy, the /api/v1 prefix and JSON failures.</summary>
[ApiController]
[Authorize(Policy = AdminPolicy.Name)]
[IgnoreAntiforgeryToken]
[TypeFilter<AdminWriteLog>]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public abstract class AdminControllerBase : ControllerBase
{
    private protected ActionResult<T> Respond<T>(Result<T> result) =>
        result.IsSuccess ? Ok(result.Value) : Failure(result);

    private protected ActionResult Failure(Result result) => ApiProblems.From(HttpContext, result.Errors);

    /// <summary>204 for a write that returns nothing, or its failure.</summary>
    private protected IActionResult NoContentOrFailure(Result result) => result.IsSuccess ? NoContent() : Failure(result);
}
