using SharpId.Domain.Entities;

namespace SharpId.Application.UnitTests;

/// <summary>Builds users with profile data and roles, and a fixed update time that only the database would set.</summary>
internal static class TestUsers
{
    public static User With(
        string? firstName = null, string? lastName = null, string? phoneNumber = null, bool active = true, params string[] roles)
    {
        var user = User.Register("ada@example.com", "hash");
        user.UpdateProfile(firstName, lastName, phoneNumber);
        typeof(User).GetProperty(nameof(User.UpdatedAt))!.SetValue(user, new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero));

        foreach (var role in roles)
        {
            user.AssignRole(Role.Create(role, description: null));
        }

        if (!active)
        {
            user.Deactivate();
        }

        return user;
    }
}
