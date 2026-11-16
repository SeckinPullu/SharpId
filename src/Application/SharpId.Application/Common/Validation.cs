using FluentValidation.Results;

namespace SharpId.Application.Common;

internal static class Validation
{
    public static IReadOnlyList<Error> ToErrors(ValidationResult validation) =>
        [.. validation.Errors.Select(failure => new Error(failure.ErrorCode, failure.ErrorMessage, failure.PropertyName))];
}
