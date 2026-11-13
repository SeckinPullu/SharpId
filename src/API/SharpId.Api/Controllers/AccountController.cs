using Microsoft.AspNetCore.Mvc;
using SharpId.Api.Authentication;
using SharpId.Api.Filters;
using SharpId.Api.Models;
using SharpId.Application.Users;
using SharpId.Application.Common;

namespace SharpId.Api.Controllers;

[Route("account")]
public sealed class AccountController(UserService users, TimeProvider timeProvider, ILogger<AccountController> logger) : Controller
{
    [HttpGet("login")]
    public IActionResult Login(string? returnUrl) =>
        View(new LoginViewModel { ReturnUrl = returnUrl, RegistrationEnabled = users.RegistrationEnabled });

    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginViewModel model, CancellationToken cancellationToken)
    {
        var result = await users.SignInAsync(new SignInRequest(model.Email, model.Password), cancellationToken);

        if (!result.IsSuccess)
        {
            AddErrors(result.Errors);
            model.RegistrationEnabled = users.RegistrationEnabled;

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
        var result = await users.RegisterAsync(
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
        var available = await users.IsEmailAvailableAsync(request ?? new EmailAvailabilityRequest(null), cancellationToken);

        return Ok(new EmailAvailabilityResponse(available));
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        var userId = SessionCookie.UserId(User);
        await SessionCookie.SignOutAsync(HttpContext);

        if (userId is not null)
        {
            logger.LogInformation("User {UserId} signed out", userId);
        }

        return RedirectToAction(nameof(Login));
    }

    private Task SignInAsync(UserDto user) => SessionCookie.SignInAsync(HttpContext, user.Id, timeProvider.GetUtcNow());

    private string SafeReturnUrl(string? returnUrl) => Url.IsLocalUrl(returnUrl) ? returnUrl : "/";

    private void AddErrors(IEnumerable<Error> errors)
    {
        foreach (var error in errors)
        {
            ModelState.AddModelError(error.Field ?? string.Empty, error.Message);
        }
    }
}
