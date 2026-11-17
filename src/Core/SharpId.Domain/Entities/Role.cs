namespace SharpId.Domain.Entities;

/// <summary>A named permission set that access tokens list under the role claim.</summary>
public sealed class Role : ITimestamped
{
    public const int NameMaxLength = 64;
    public const int DescriptionMaxLength = 1000;

    private Role()
    {
    }

    private Role(string name, string? description)
    {
        Id = Guid.CreateVersion7();
        Name = name;
        Description = description;
    }

    public Guid Id { get; private set; }

    /// <summary>Never changes, since resource servers match on it.</summary>
    public string Name { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Role Create(string name, string? description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return new Role(name, Text.OrNull(description));
    }

    public void ChangeDescription(string? description) => Description = Text.OrNull(description);
}
