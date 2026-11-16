using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using SharpId.Application.Authorization;
using SharpId.Application.Common;

namespace SharpId.Api.Hosting;

/// <summary>Turns expected failures into RFC 9457 problem details whose errors extension lists code, message and field.</summary>
internal static class ApiProblems
{
    public const string ErrorsExtension = "errors";
    public const string InvalidRequestCode = "request.invalid";
    public const string ConflictCode = "request.conflict";

    public static ObjectResult From(HttpContext context, IReadOnlyList<Error> errors)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(errors);

        var status = StatusOf(errors);
        var detail = errors.Count == 1 ? errors[0].Message : $"The request has {errors.Count} errors.";
        var problem = context.RequestServices.GetRequiredService<ProblemDetailsFactory>()
            .CreateProblemDetails(context, status, detail: detail);
        problem.Extensions[ErrorsExtension] = errors.Select(error => new ApiError(error.Code, error.Message, FieldName(error.Field))).ToList();

        return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }

    /// <summary>Model binding failures, such as malformed JSON or an unknown enum value, in the same shape.</summary>
    public static IActionResult FromModelState(ActionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var errors = context.ModelState
            .Where(entry => entry.Value is { ValidationState: ModelValidationState.Invalid })
            .SelectMany(entry => entry.Value!.Errors.Select(error => new Error(
                InvalidRequestCode,
                string.IsNullOrEmpty(error.ErrorMessage) ? "The value is not valid." : error.ErrorMessage,
                entry.Key.TrimStart('$', '.'))))
            .ToList();

        return From(context.HttpContext, errors.Count > 0 ? errors : [new Error(InvalidRequestCode, "The request is not valid.")]);
    }

    /// <summary>Gives the problem details the framework writes, such as 401 or 500, an errors entry like every other failure.</summary>
    public static void AddDefaultErrors(ProblemDetailsContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!context.HttpContext.Request.Path.StartsWithSegments(AdminApiGate.ApiPath)
            || context.ProblemDetails.Extensions.ContainsKey(ErrorsExtension))
        {
            return;
        }

        var (code, message) = context.ProblemDetails.Status switch
        {
            StatusCodes.Status401Unauthorized => ("request.unauthenticated", "Send an access token issued for the Admin API."),
            StatusCodes.Status403Forbidden => ("request.forbidden", $"The access token lacks the {AdminApi.Scope} scope."),
            StatusCodes.Status404NotFound => ("request.not_found", "Nothing answers at this address."),
            StatusCodes.Status409Conflict => (ConflictCode, "Another change was saved at the same time; read the resource again and retry."),
            >= StatusCodes.Status500InternalServerError => ("server.error", "The server failed to handle the request."),
            _ => (InvalidRequestCode, context.ProblemDetails.Title ?? "The request failed."),
        };
        context.ProblemDetails.Detail ??= message;
        context.ProblemDetails.Extensions[ErrorsExtension] = new List<ApiError> { new(code, message, null) };
    }

    private static int StatusOf(IReadOnlyList<Error> errors) =>
        errors.Any(error => error.Kind == ErrorKind.NotFound) ? StatusCodes.Status404NotFound
        : errors.Any(error => error.Kind == ErrorKind.Conflict) ? StatusCodes.Status409Conflict
        : StatusCodes.Status400BadRequest;

    // Fields are reported as the JSON names: RedirectUris[0] becomes redirectUris[0].
    private static string? FieldName(string? field) =>
        string.IsNullOrEmpty(field)
            ? null
            : string.Join('.', field.Split('.').Select(segment => JsonNamingPolicy.CamelCase.ConvertName(segment)));

    private sealed record ApiError(string Code, string Message, string? Field);
}
