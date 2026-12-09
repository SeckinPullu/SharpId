using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;
using SharpId.Api.Authentication;
using SharpId.Api.Filters;
using SharpId.Api.Hosting;
using SharpId.Api.Localization;
using SharpId.Api.Models;
using SharpId.Application.Authorization;
using SharpId.Application.Users;
using SharpId.Application.Common;

namespace SharpId.Api.Controllers;

[Route("account")]
public sealed class AccountController(
    UserService users,
    AccountEmailService emails,
    MfaService mfa,
    ConfirmationTickets tickets,
    MfaChallengeCookie challenges,
    TimeProvider timeProvider,
    IStringLocalizer<UiText> text,
    ILogger<AccountController> logger) : Controller
{
    [HttpGet("login")]
    public IActionResult Login(string? returnUrl, bool passwordReset = false, bool signInAgain = false) =>
        View(WithLinks(new LoginViewModel { ReturnUrl = returnUrl, PasswordReset = passwordReset, SignInAgain = signInAgain }));

    [HttpPost("login")]
    [EnableRateLimiting(RateLimiting.AccountPolicy)]
    public async Task<IActionResult> Login(LoginViewModel model, CancellationToken cancellationToken)
    {
        var result = await users.SignInAsync(new SignInRequest(model.Email, model.Password), cancellationToken);

        if (!result.IsSuccess)
        {
            AddErrors(result.Errors);

            return View(WithLinks(model));
        }

        if (result.Value.MustConfirmEmail)
        {
            return View("ConfirmEmailRequired", new ResendConfirmationViewModel { Ticket = tickets.Issue(result.Value.Id) });
        }

        if (result.Value.MustChallengeMfa)
        {
            challenges.Issue(HttpContext, result.Value.Id, result.Value.SecurityStamp, SafeReturnUrl(model.ReturnUrl));

            return RedirectToAction(nameof(LoginMfa));
        }

        await SignInAsync(result.Value);

        return LocalRedirect(SafeReturnUrl(model.ReturnUrl));
    }

    [HttpGet("login/mfa")]
    public IActionResult LoginMfa() =>
        challenges.Read(HttpContext) is not { } challenge ? SignInAgain(null) : View(new MfaChallengeViewModel { ReturnUrl = challenge.ReturnUrl });

    [HttpPost("login/mfa")]
    [EnableRateLimiting(RateLimiting.AccountPolicy)]
    public async Task<IActionResult> LoginMfa(MfaChallengeViewModel model, CancellationToken cancellationToken)
    {
        if (challenges.Read(HttpContext) is not { } challenge)
        {
            return SignInAgain(null);
        }

        var result = await mfa.VerifyChallengeAsync(challenge.UserId, challenge.SecurityStamp, model.Code, cancellationToken);

        if (result.IsSuccess)
        {
            challenges.Drop(HttpContext);
            await SessionCookie.SignInAsync(
                HttpContext, result.Value.UserId, result.Value.SecurityStamp, timeProvider.GetUtcNow(), result.Value.Methods);

            return LocalRedirect(SafeReturnUrl(challenge.ReturnUrl));
        }

        if (result.Errors.Contains(MfaErrors.SignInAgain))
        {
            return SignInAgain(challenge.ReturnUrl);
        }

        AddErrors(result.Errors);

        // A locked account ends the challenge, so trying again means signing in again once the lockout is over.
        if (result.Errors.Contains(MfaErrors.TooManyAttempts))
        {
            challenges.Drop(HttpContext);

            return View(new MfaChallengeViewModel { Locked = true, ReturnUrl = challenge.ReturnUrl });
        }

        return View(new MfaChallengeViewModel { ReturnUrl = challenge.ReturnUrl });
    }

    [HttpGet("register")]
    [RequireRegistration]
    public IActionResult Register(string? returnUrl) => View(new RegisterViewModel { ReturnUrl = returnUrl });

    [HttpPost("register")]
    [EnableRateLimiting(RateLimiting.AccountPolicy)]
    [RequireRegistration]
    public async Task<IActionResult> Register(RegisterViewModel model, CancellationToken cancellationToken)
    {
        var result = await users.RegisterAsync(
            new RegisterUserRequest(model.Email, model.Password, model.ConfirmPassword), cancellationToken);

        if (!result.IsSuccess)
        {
            AddErrors(result.Errors);

            return View(model);
        }

        if (result.Value.MustConfirmEmail)
        {
            return View("CheckEmail", new ResendConfirmationViewModel { Ticket = tickets.Issue(result.Value.Id) });
        }

        await SignInAsync(result.Value);

        return LocalRedirect(SafeReturnUrl(model.ReturnUrl));
    }

    [HttpPost("validate-email")]
    [EnableRateLimiting(RateLimiting.AccountPolicy)]
    [RequireRegistration]
    [Consumes("application/json")]
    public async Task<IActionResult> ValidateEmail([FromBody] EmailAvailabilityRequest? request, CancellationToken cancellationToken)
    {
        var available = await users.IsEmailAvailableAsync(request ?? new EmailAvailabilityRequest(null), cancellationToken);

        return Ok(new EmailAvailabilityResponse(available));
    }

    /// <summary>Sends the confirmation link again to the signed-in user, or to the one the ticket names; the page never says whether it did.</summary>
    [HttpPost("resend-confirmation")]
    [EnableRateLimiting(RateLimiting.AccountPolicy)]
    [RequireEmail]
    public async Task<IActionResult> ResendConfirmation(ResendConfirmationViewModel model, CancellationToken cancellationToken)
    {
        var userId = (await SessionCookie.ReadAsync(HttpContext))?.UserId ?? tickets.Read(model.Ticket);

        // An expired or altered ticket names nobody, and saying a link is on its way would be false.
        if (userId is not { } id)
        {
            return View("CheckEmail", new ResendConfirmationViewModel { TicketExpired = true });
        }

        await emails.ResendConfirmationAsync(id, cancellationToken);

        return View("CheckEmail", new ResendConfirmationViewModel { Ticket = model.Ticket, Resent = true });
    }

    // Shows a button only: link scanners follow GET links, and the token is used up by the POST alone.
    [HttpGet("confirm-email")]
    public IActionResult ConfirmEmail(string? token) => View(new ConfirmEmailViewModel { Token = token });

    [HttpPost("confirm-email")]
    [EnableRateLimiting(RateLimiting.AccountPolicy)]
    public async Task<IActionResult> ConfirmEmail(ConfirmEmailViewModel model, CancellationToken cancellationToken)
    {
        var result = await emails.ConfirmEmailAsync(model.Token, cancellationToken);

        if (!result.IsSuccess)
        {
            AddErrors(result.Errors);

            return View(model);
        }

        return View(new ConfirmEmailViewModel { Confirmed = true });
    }

    [HttpGet("forgot-password")]
    [RequireEmail]
    public IActionResult ForgotPassword() => View(new ForgotPasswordViewModel());

    [HttpPost("forgot-password")]
    [EnableRateLimiting(RateLimiting.AccountPolicy)]
    [RequireEmail]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model, CancellationToken cancellationToken)
    {
        var result = await emails.ForgotPasswordAsync(new ForgotPasswordRequest(model.Email), cancellationToken);

        if (!result.IsSuccess)
        {
            AddErrors(result.Errors);

            return View(model);
        }

        return View(new ForgotPasswordViewModel { Sent = true });
    }

    [HttpGet("reset-password")]
    [RequireEmail]
    public IActionResult ResetPassword(string? token) => View(new ResetPasswordViewModel { Token = token });

    [HttpPost("reset-password")]
    [EnableRateLimiting(RateLimiting.AccountPolicy)]
    [RequireEmail]
    public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model, CancellationToken cancellationToken)
    {
        var result = await emails.ResetPasswordAsync(
            new ResetPasswordRequest(model.Token, model.Password, model.ConfirmPassword), cancellationToken);

        if (!result.IsSuccess)
        {
            AddErrors(result.Errors);

            return View(new ResetPasswordViewModel { Token = model.Token });
        }

        // No session yet: the user signs in with the new password, which every other session now lacks.
        return RedirectToAction(nameof(Login), new { passwordReset = true });
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await SessionCookie.SignOutAsync(HttpContext, logger);

        return RedirectToAction(nameof(Login));
    }

    private LoginViewModel WithLinks(LoginViewModel model)
    {
        model.RegistrationEnabled = users.RegistrationEnabled;
        model.PasswordResetEnabled = emails.Enabled;

        return model;
    }

    private Task SignInAsync(AuthenticatedUser user) =>
        SessionCookie.SignInAsync(HttpContext, user.Id, user.SecurityStamp, timeProvider.GetUtcNow(), AuthenticationMethods.Password);

    // The challenge cookie knew where the user was going, and the login page checks that it is local again.
    private RedirectToActionResult SignInAgain(string? returnUrl)
    {
        challenges.Drop(HttpContext);

        return RedirectToAction(nameof(Login), new { signInAgain = true, returnUrl = returnUrl is "/" ? null : returnUrl });
    }

    private string SafeReturnUrl(string? returnUrl) => Url.IsLocalUrl(returnUrl) ? returnUrl : "/";

    private void AddErrors(IEnumerable<Error> errors)
    {
        foreach (var error in errors)
        {
            ModelState.AddModelError(error.Field ?? string.Empty, text.ForError(error));
        }
    }
}
