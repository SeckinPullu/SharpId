using SharpId.Domain.Entities;

namespace SharpId.Application.UnitTests;

/// <summary>Builds users with profile data, which no Domain method writes yet.</summary>
internal static class TestUsers
{
    public static User With(string? firstName = null, string? lastName = null, string? phoneNumber = null, bool active = true)
    {
        var user = User.Register("ada@example.com", "hash");
        Set(user, nameof(User.FirstName), firstName);
        Set(user, nameof(User.LastName), lastName);
        Set(user, nameof(User.PhoneNumber), phoneNumber);
        Set(user, nameof(User.UpdatedAt), new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero));

        if (!active)
        {
            user.Deactivate();
        }

        return user;
    }

    private static void Set(User user, string property, object? value) => typeof(User).GetProperty(property)!.SetValue(user, value);
}
