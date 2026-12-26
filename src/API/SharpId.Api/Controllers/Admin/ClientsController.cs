using Microsoft.AspNetCore.Mvc;
using SharpId.Application.Clients;
using SharpId.Application.Common;

namespace SharpId.Api.Controllers.Admin;

/// <summary>Registers the clients that sign users in or call APIs for themselves.</summary>
[Route("clients")]
public sealed class ClientsController(ClientService clients) : AdminControllerBase
{
    [HttpGet]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<Page<ClientDto>>> List(
        int offset = 0, int limit = PageRequest.DefaultLimit, CancellationToken cancellationToken = default) =>
        Respond(await clients.ListAsync(new PageRequest(offset, limit), cancellationToken));

    [HttpGet("{id}")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClientDto>> Get(string id, CancellationToken cancellationToken) =>
        Respond(await clients.GetAsync(ClientIdRoute.Decode(HttpContext, id), cancellationToken));

    /// <summary>Creates a client; a confidential one gets a secret that this response shows once.</summary>
    [HttpPost]
    [ProducesResponseType<ClientCreatedDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ClientCreatedDto>> Create(ClientRequest request, CancellationToken cancellationToken)
    {
        var result = await clients.CreateAsync(request, cancellationToken);

        return result.IsSuccess
            ? CreatedAtAction(nameof(Get), new { id = result.Value.Client.ClientId }, result.Value)
            : Failure(result);
    }

    /// <summary>Replaces the client's settings; its ID, type and secret stay.</summary>
    [HttpPut("{id}")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ClientDto>> Update(string id, ClientRequest request, CancellationToken cancellationToken) =>
        Respond(await clients.UpdateAsync(ClientIdRoute.Decode(HttpContext, id), request, cancellationToken));

    /// <summary>Replaces a confidential client's secret; the old one stops working at once.</summary>
    [HttpPost("{id}/secret")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ClientSecretDto>> RotateSecret(string id, CancellationToken cancellationToken) =>
        Respond(await clients.RotateSecretAsync(ClientIdRoute.Decode(HttpContext, id), cancellationToken));

    /// <summary>Deletes the client with its consents and tokens.</summary>
    [HttpDelete("{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(string id, CancellationToken cancellationToken)
    {
        return NoContentOrFailure(await clients.DeleteAsync(ClientIdRoute.Decode(HttpContext, id), cancellationToken));
    }
}
