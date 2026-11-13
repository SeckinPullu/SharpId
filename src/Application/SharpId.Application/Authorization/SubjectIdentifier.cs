using System.Globalization;

namespace SharpId.Application.Authorization;

/// <summary>Converts between user IDs and the <c>sub</c> values SharpId issues.</summary>
public static class SubjectIdentifier
{
    public static string For(Guid userId) => userId.ToString("D", CultureInfo.InvariantCulture);

    public static Guid? Parse(string? subject) => Guid.TryParse(subject, out var userId) ? userId : null;
}
