using Microsoft.AspNetCore.Mvc;
using SharpId.Application.Common;
using SharpId.Application.Roles;
using SharpId.Application.Users;

namespace SharpId.Api.Controllers.Admin;

/// <summary>Manages the users of the deployment and the roles they hold.</summary>
[Route("users")]
public sealed class UsersController(UserManagementService users, AccountEmailService emails) : AdminControllerBase
{
    /// <summary>Lists users in ID order, optionally only the one with an exact email or the holders of a role.</summary>
    [HttpGet]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<Page<UserDto>>> List(
        string? email = null,
        string? role = null,
        int offset = 0,
        int limit = PageRequest.DefaultLimit,
        CancellationToken cancellationToken = default) =>
        Respond(await users.ListAsync(new UserFilter(email, role), new PageRequest(offset, limit), cancellationToken));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserDto>> Get(Guid id, CancellationToken cancellationToken) =>
        Respond(await users.GetAsync(id, cancellationToken));

    /// <summary>Creates an active user; without a password the user cannot sign in until one is set.</summary>
    [HttpPost]
    [ProducesResponseType<UserDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<UserDto>> Create(CreateUserRequest request, CancellationToken cancellationToken)
    {
        var result = await users.CreateAsync(request, cancellationToken);

        return result.IsSuccess ? CreatedAtAction(nameof(Get), new { id = result.Value.Id }, result.Value) : Failure(result);
    }

    /// <summary>Replaces the email and profile; a left-out value clears it, and a changed email must be confirmed again.</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<UserDto>> Update(Guid id, UpdateUserRequest request, CancellationToken cancellationToken) =>
        Respond(await users.UpdateAsync(id, request, cancellationToken));

    /// <summary>Sets a new password, which ends the user's sessions and revokes their tokens; consents stay.</summary>
    [HttpPost("{id:guid}/password")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetPassword(Guid id, SetPasswordRequest request, CancellationToken cancellationToken) =>
        NoContentOrFailure(await users.SetPasswordAsync(id, request, cancellationToken));

    /// <summary>Sends a new confirmation link at once, replacing the previous one.</summary>
    [HttpPost("{id:guid}/send-confirmation")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SendConfirmation(Guid id, CancellationToken cancellationToken) =>
        NoContentOrFailure(await emails.SendConfirmationAsync(id, cancellationToken));

    /// <summary>Sends a new password reset link at once; for a user without a password it works as an invitation.</summary>
    [HttpPost("{id:guid}/send-password-reset")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SendPasswordReset(Guid id, CancellationToken cancellationToken) =>
        NoContentOrFailure(await emails.SendPasswordResetAsync(id, cancellationToken));

    /// <summary>Lifts a lockout, so the user has every sign-in attempt again.</summary>
    [HttpPost("{id:guid}/unlock")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Unlock(Guid id, CancellationToken cancellationToken) =>
        NoContentOrFailure(await users.UnlockAsync(id, cancellationToken));

    /// <summary>Removes the user's authenticator and recovery codes, which ends their other sessions when MFA was on; it answers 204 either way.</summary>
    [HttpDelete("{id:guid}/mfa")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ResetMfa(Guid id, CancellationToken cancellationToken) =>
        NoContentOrFailure(await users.ResetMfaAsync(id, cancellationToken));

    [HttpPost("{id:guid}/activate")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Activate(Guid id, CancellationToken cancellationToken) =>
        NoContentOrFailure(await users.ActivateAsync(id, cancellationToken));

    [HttpPost("{id:guid}/deactivate")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Deactivate(Guid id, CancellationToken cancellationToken) =>
        NoContentOrFailure(await users.DeactivateAsync(id, cancellationToken));

    /// <summary>Deletes the user with their consents and tokens.</summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        NoContentOrFailure(await users.DeleteAsync(id, cancellationToken));

    [HttpGet("{id:guid}/roles")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<RoleDto>>> ListRoles(Guid id, CancellationToken cancellationToken) =>
        Respond(await users.ListRolesAsync(id, cancellationToken));

    /// <summary>Gives the user the role; it answers 204 whether or not the user already had it.</summary>
    [HttpPut("{id:guid}/roles/{roleName}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AssignRole(Guid id, string roleName, CancellationToken cancellationToken) =>
        NoContentOrFailure(await users.AssignRoleAsync(id, roleName, cancellationToken));

    /// <summary>Takes the role away; it answers 204 whether or not the user had it.</summary>
    [HttpDelete("{id:guid}/roles/{roleName}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemoveRole(Guid id, string roleName, CancellationToken cancellationToken) =>
        NoContentOrFailure(await users.RemoveRoleAsync(id, roleName, cancellationToken));
}
