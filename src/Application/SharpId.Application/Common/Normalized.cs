namespace SharpId.Application.Common;

/// <summary>How request values are tidied before they are stored, so every read returns them in the same shape.</summary>
internal static class Normalized
{
    public static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static List<string> Names(IEnumerable<string>? values) =>
        [.. (values ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
}
