using Microsoft.Extensions.Localization;
using SharpId.Application.Common;

namespace SharpId.Api.Localization;

internal static class UiTextExtensions
{
    /// <summary>The error's text in the current UI culture, or its English message when the UI has none.</summary>
    public static string ForError(this IStringLocalizer<UiText> text, Error error)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(error);

        var localized = text["Error." + (error.Key ?? error.Code), [.. error.Arguments.Select(argument => (object)argument!)]];

        return localized.ResourceNotFound ? error.Message : localized.Value;
    }
}
