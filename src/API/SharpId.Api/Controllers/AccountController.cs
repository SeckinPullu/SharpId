using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using SharpId.Api.Filters;
using SharpId.Api.Models;
using SharpId.Application.Accounts;
using SharpId.Application.Common;

namespace SharpId.Api.Controllers;

[Route("account")]
public sealed class AccountController(AccountService accounts, ILogger<AccountController> logger) : Controller
{
    private const string SubjectClaim = "sub";
    private const string RoleClaim = "role";

    [HttpGet("login")]
    public IActionResult Login(string? returnUrl) =>
        View(new LoginViewModel { ReturnUrl = returnUrl, RegistrationEnabled = accounts.RegistrationEnabled });

    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginViewModel model, CancellationToken cancellationToken)
    {
        var result = await accounts.SignInAsync(new SignInRequest(model.Email, model.Password), cancellationToken);

        if (!result.IsSuccess)
        {
            AddErrors(result.Errors);
            model.RegistrationEnabled = accounts.RegistrationEnabled;

            return View(model);
        }

        await SignInAsync(result.Value);

        return LocalRedirect(SafeReturnUrl(model.ReturnUrl));
    }

    [HttpGet("register")]
    [RequireRegistration]
    public IActionResult Register(string? returnUrl) => View(new RegisterViewModel { ReturnUrl = returnUrl });

    [HttpPost("register")]
    [RequireRegistration]
    public async Task<IActionResult> Register(RegisterViewModel model, CancellationToken cancellationToken)
    {
        var result = await accounts.RegisterAsync(
            new RegisterUserRequest(model.Email, model.Password, model.ConfirmPassword), cancellationToken);

        if (!result.IsSuccess)
        {
            AddErrors(result.Errors);

            return View(model);
        }

        await SignInAsync(result.Value);

        return LocalRedirect(SafeReturnUrl(model.ReturnUrl));
    }

    [HttpPost("validate-email")]
    [RequireRegistration]
    [Consumes("application/json")]
    public async Task<IActionResult> ValidateEmail([FromBody] EmailAvailabilityRequest? request, CancellationToken cancellationToken)
    {
        var available = await accounts.IsEmailAvailableAsync(request ?? new EmailAvailabilityRequest(null), cancellationToken);

        return Ok(new EmailAvailabilityResponse(available));
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        var userId = User.FindFirstValue(SubjectClaim);
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

        if (userId is not null)
        {
            logger.LogInformation("User {UserId} signed out", userId);
        }

        return RedirectToAction(nameof(Login));
    }

    private Task SignInAsync(UserDto user)
    {
        var identity = new ClaimsIdentity(
            [new Claim(SubjectClaim, user.Id.ToString())],
            CookieAuthenticationDefaults.AuthenticationScheme,
            SubjectClaim,
            RoleClaim);

        return HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = false });
    }

    private string SafeReturnUrl(string? returnUrl) => Url.IsLocalUrl(returnUrl) ? returnUrl : "/";

    private void AddErrors(IEnumerable<Error> errors)
    {
        foreach (var error in errors)
        {
            ModelState.AddModelError(error.Field ?? string.Empty, error.Message);
        }
    }
}
