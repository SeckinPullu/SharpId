namespace SharpId.Domain;

/// <summary>How optional text is stored: trimmed, and null when blank.</summary>
public static class Text
{
    public static string? OrNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
