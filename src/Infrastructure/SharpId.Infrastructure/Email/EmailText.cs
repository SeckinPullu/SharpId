using System.Globalization;
using System.Resources;

namespace SharpId.Infrastructure.Email;

/// <summary>The texts of the account emails, read for the culture each email was asked in.</summary>
internal static class EmailText
{
    public static ResourceManager ResourceManager { get; } = new(typeof(EmailText).FullName!, typeof(EmailText).Assembly);

    // The culture is passed explicitly, since emails are written on a background thread whose culture is not the request's.
    public static string Format(CultureInfo culture, string key, params object?[] arguments) =>
        string.Format(culture, ResourceManager.GetString(key, culture) ?? throw new InvalidOperationException($"The email text {key} is missing."), arguments);
}
