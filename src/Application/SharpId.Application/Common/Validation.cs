using FluentValidation.Results;

namespace SharpId.Application.Common;

internal static class Validation
{
    public static IReadOnlyList<Error> ToErrors(ValidationResult validation) =>
        [.. validation.Errors.Select(failure => new Error(failure.ErrorCode, failure.ErrorMessage, failure.PropertyName))];

    /// <summary>The failures under one code, for validators whose rules are shared with forms that need no codes.</summary>
    public static IReadOnlyList<Error> ToErrors(ValidationResult validation, string code) =>
        [.. validation.Errors.Select(failure => new Error(code, failure.ErrorMessage, failure.PropertyName))];
}
