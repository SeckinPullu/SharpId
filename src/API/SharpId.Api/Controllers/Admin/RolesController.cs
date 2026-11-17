using Microsoft.AspNetCore.Mvc;
using SharpId.Application.Common;
using SharpId.Application.Roles;

namespace SharpId.Api.Controllers.Admin;

/// <summary>Defines the roles users hold, which access tokens list under the role claim.</summary>
[Route("roles")]
public sealed class RolesController(RoleService roles) : AdminControllerBase
{
    /// <summary>Lists roles in name order.</summary>
    [HttpGet]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<Page<RoleDto>>> List(
        int offset = 0, int limit = PageRequest.DefaultLimit, CancellationToken cancellationToken = default) =>
        Respond(await roles.ListAsync(new PageRequest(offset, limit), cancellationToken));

    [HttpGet("{id}")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RoleDto>> Get(string id, CancellationToken cancellationToken) =>
        Respond(await roles.GetAsync(id, cancellationToken));

    [HttpPost]
    [ProducesResponseType<RoleDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RoleDto>> Create(RoleRequest request, CancellationToken cancellationToken)
    {
        var result = await roles.CreateAsync(request, cancellationToken);

        return result.IsSuccess ? CreatedAtAction(nameof(Get), new { id = result.Value.Name }, result.Value) : Failure(result);
    }

    /// <summary>Changes the description; the name never changes.</summary>
    [HttpPut("{id}")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RoleDto>> Update(string id, RoleRequest request, CancellationToken cancellationToken) =>
        Respond(await roles.UpdateAsync(id, request, cancellationToken));

    /// <summary>Deletes the role, which removes it from every user; tokens already issued keep it until they expire.</summary>
    [HttpDelete("{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(string id, CancellationToken cancellationToken) =>
        NoContentOrFailure(await roles.DeleteAsync(id, cancellationToken));
}
