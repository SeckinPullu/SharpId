using Microsoft.AspNetCore.Mvc;
using SharpId.Application.Common;
using SharpId.Application.Scopes;

namespace SharpId.Api.Controllers.Admin;

/// <summary>Defines the scopes clients can request and the resources, or audiences, they grant access to.</summary>
[Route("scopes")]
public sealed class ScopesController(ScopeService scopes) : AdminControllerBase
{
    /// <summary>Lists the built-in scopes first, then the others.</summary>
    [HttpGet]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<Page<ScopeDto>>> List(
        int offset = 0, int limit = PageRequest.DefaultLimit, CancellationToken cancellationToken = default) =>
        Respond(await scopes.ListAsync(new PageRequest(offset, limit), cancellationToken));

    [HttpGet("{id}")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ScopeDto>> Get(string id, CancellationToken cancellationToken) =>
        Respond(await scopes.GetAsync(id, cancellationToken));

    [HttpPost]
    [ProducesResponseType<ScopeDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ScopeDto>> Create(ScopeRequest request, CancellationToken cancellationToken)
    {
        var result = await scopes.CreateAsync(request, cancellationToken);

        return result.IsSuccess ? CreatedAtAction(nameof(Get), new { id = result.Value.Name }, result.Value) : Failure(result);
    }

    /// <summary>Replaces the scope's settings; new resources reach the tokens issued from now on.</summary>
    [HttpPut("{id}")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ScopeDto>> Update(string id, ScopeRequest request, CancellationToken cancellationToken) =>
        Respond(await scopes.UpdateAsync(id, request, cancellationToken));

    /// <summary>Deletes a scope that no client uses.</summary>
    [HttpDelete("{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(string id, CancellationToken cancellationToken)
    {
        var result = await scopes.DeleteAsync(id, cancellationToken);

        return result.IsSuccess ? NoContent() : Failure(result);
    }
}
