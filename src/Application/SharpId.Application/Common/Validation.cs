using FluentValidation.Results;

namespace SharpId.Application.Common;

internal static class Validation
{
    public static IReadOnlyList<Error> ToErrors(ValidationResult validation) =>
        [.. validation.Errors.Select(failure => ToError(failure, failure.ErrorCode))];

    /// <summary>The failures under one code, for validators whose rules are shared with forms that need no codes.</summary>
    public static IReadOnlyList<Error> ToErrors(ValidationResult validation, string code) =>
        [.. validation.Errors.Select(failure => ToError(failure, code))];

    private static Error ToError(ValidationFailure failure, string code)
    {
        var error = new Error(code, failure.ErrorMessage, failure.PropertyName);

        return failure.CustomState is ErrorText text ? text.ApplyTo(error) : error;
    }
}
