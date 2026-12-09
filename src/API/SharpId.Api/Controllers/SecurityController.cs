using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;
using SharpId.Api.Authentication;
using SharpId.Api.Hosting;
using SharpId.Api.Localization;
using SharpId.Api.Models;
using SharpId.Application.Authorization;
using SharpId.Application.Common;
using SharpId.Application.Users;

namespace SharpId.Api.Controllers;

/// <summary>Where a signed-in user turns MFA on and off and manages recovery codes.</summary>
[Authorize]
[Route("account/security")]
public sealed class SecurityController(
    MfaService mfa,
    MfaEnrollmentTickets tickets,
    IStringLocalizer<UiText> text,
    ILogger<SecurityController> logger) : Controller
{
    private const string NoStore = "no-store";

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        if (await SessionCookie.ReadAsync(HttpContext) is not { } session)
        {
            return await SessionEndedAsync();
        }

        return await IndexAsync(session, notice: null, cancellationToken);
    }

    [HttpGet("enable")]
    public async Task<IActionResult> Enable(CancellationToken cancellationToken)
    {
        if (await SessionCookie.ReadAsync(HttpContext) is not { } session)
        {
            return await SessionEndedAsync();
        }

        return await EnrollmentAsync(session, secret: null, ticket: null, cancellationToken);
    }

    [HttpPost("enable")]
    [EnableRateLimiting(RateLimiting.AccountPolicy)]
    public async Task<IActionResult> Enable(EnableMfaViewModel model, CancellationToken cancellationToken)
    {
        if (await SessionCookie.ReadAsync(HttpContext) is not { } session)
        {
            return await SessionEndedAsync();
        }

        // The page was open too long to trust its secret, so the user starts again with a new one.
        if (tickets.Read(model.Ticket, session.UserId) is not { } secret)
        {
            ModelState.AddModelError(string.Empty, text["Security.SetupExpired"]);

            return await EnrollmentAsync(session, secret: null, ticket: null, cancellationToken);
        }

        var result = await mfa.EnableAsync(session, secret, model.Code, cancellationToken);

        if (!result.IsSuccess)
        {
            if (result.Errors.Contains(MfaErrors.SignInAgain) || result.Errors.Contains(MfaErrors.AlreadyEnabled))
            {
                return await FailedAsync(session, result.Errors, cancellationToken);
            }

            AddErrors(result.Errors);

            return await EnrollmentAsync(session, secret, model.Ticket, cancellationToken);
        }

        await ResignAsync(session, result.Value.SecurityStamp);
        NoStoreResponse();

        return View("RecoveryCodes", new RecoveryCodesViewModel { Heading = text["Security.On"], Codes = result.Value.RecoveryCodes });
    }

    [HttpPost("disable")]
    [EnableRateLimiting(RateLimiting.AccountPolicy)]
    public async Task<IActionResult> Disable(SecurityViewModel model, CancellationToken cancellationToken)
    {
        if (await SessionCookie.ReadAsync(HttpContext) is not { } session)
        {
            return await SessionEndedAsync();
        }

        var result = await mfa.DisableAsync(session, model.Password, model.Code, cancellationToken);

        if (!result.IsSuccess)
        {
            return await FailedAsync(session, result.Errors, cancellationToken);
        }

        await ResignAsync(session, result.Value.SecurityStamp);

        return await IndexAsync(session with { SecurityStamp = result.Value.SecurityStamp }, text["Security.TurnedOff"], cancellationToken);
    }

    [HttpPost("recovery-codes")]
    [EnableRateLimiting(RateLimiting.AccountPolicy)]
    public async Task<IActionResult> RecoveryCodes(SecurityViewModel model, CancellationToken cancellationToken)
    {
        if (await SessionCookie.ReadAsync(HttpContext) is not { } session)
        {
            return await SessionEndedAsync();
        }

        var result = await mfa.RegenerateRecoveryCodesAsync(session, model.Password, model.Code, cancellationToken);

        if (!result.IsSuccess)
        {
            return await FailedAsync(session, result.Errors, cancellationToken);
        }

        NoStoreResponse();

        return View("RecoveryCodes", new RecoveryCodesViewModel { Heading = text["Security.NewCodes"], Codes = result.Value.Codes });
    }

    private async Task<IActionResult> IndexAsync(UserSession session, string? notice, CancellationToken cancellationToken)
    {
        var status = await mfa.GetStatusAsync(session, cancellationToken);

        return status.IsSuccess ? View("Index", SecurityViewModel.From(status.Value, notice)) : await SessionEndedAsync();
    }

    private async Task<IActionResult> EnrollmentAsync(UserSession session, string? secret, string? ticket, CancellationToken cancellationToken)
    {
        var enrollment = await mfa.BeginEnrollmentAsync(session, secret, cancellationToken);

        if (!enrollment.IsSuccess)
        {
            return await FailedAsync(session, enrollment.Errors, cancellationToken);
        }

        // The page shows a secret and its QR code.
        NoStoreResponse();

        // The posted value would win over the model in the hidden field, so a new ticket must replace it there too.
        ModelState.Remove(nameof(EnableMfaViewModel.Ticket));
        ModelState.Remove(nameof(EnableMfaViewModel.Code));

        return View("Enable", new EnableMfaViewModel
        {
            Ticket = ticket ?? tickets.Issue(session.UserId, enrollment.Value.Secret),
            DisplaySecret = enrollment.Value.DisplaySecret,
            QrSvg = enrollment.Value.QrSvg,
        });
    }

    /// <summary>Answers a failed change: a session that no longer holds ends, anything else shows on the security page.</summary>
    private async Task<IActionResult> FailedAsync(UserSession session, IEnumerable<Error> errors, CancellationToken cancellationToken)
    {
        var failures = errors.ToList();

        if (failures.Contains(MfaErrors.SignInAgain))
        {
            return await SessionEndedAsync();
        }

        AddErrors(failures);

        return await IndexAsync(session, notice: null, cancellationToken);
    }

    private async Task<IActionResult> SessionEndedAsync()
    {
        await SessionCookie.SignOutAsync(HttpContext, logger);

        return RedirectToAction(nameof(AccountController.Login), "Account", new { signInAgain = true, returnUrl = "/account/security" });
    }

    // The new stamp ends every other session, and this one carries on with it and with how it was signed in.
    private Task ResignAsync(UserSession session, string securityStamp) =>
        SessionCookie.SignInAsync(HttpContext, session.UserId, securityStamp, session.AuthenticatedAt, session.Amr);

    private void NoStoreResponse() => Response.Headers.CacheControl = NoStore;

    private void AddErrors(IEnumerable<Error> errors)
    {
        foreach (var error in errors)
        {
            ModelState.AddModelError(string.Empty, text.ForError(error));
        }
    }
}
