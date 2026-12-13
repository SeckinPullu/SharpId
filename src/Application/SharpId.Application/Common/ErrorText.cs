using FluentValidation;

namespace SharpId.Application.Common;

/// <summary>The UI text key and arguments a validation failure carries into its <see cref="Error"/>.</summary>
internal sealed record ErrorText(string Key, IReadOnlyList<object?> Arguments)
{
    public Error ApplyTo(Error error) => error with { Key = Key, Arguments = Arguments };
}

internal static class ErrorTextExtensions
{
    public static IRuleBuilderOptions<T, TProperty> WithKey<T, TProperty>(
        this IRuleBuilderOptions<T, TProperty> rule, string key, params object?[] arguments) =>
        rule.WithState(_ => new ErrorText(key, arguments));
}
