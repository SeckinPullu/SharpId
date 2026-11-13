namespace SharpId.Domain.Entities;

/// <summary>An ASP.NET Core Data Protection key, shared by every replica through the database.</summary>
public sealed class DataProtectionKey
{
    public const int MaxFriendlyNameLength = 128;

    private DataProtectionKey()
    {
    }

    private DataProtectionKey(string friendlyName, string xml)
    {
        Id = Guid.CreateVersion7();
        FriendlyName = friendlyName;
        Xml = xml;
    }

    public Guid Id { get; private set; }

    public string FriendlyName { get; private set; } = string.Empty;

    /// <summary>The key element as Data Protection wrote it, including the secret.</summary>
    public string Xml { get; private set; } = string.Empty;

    public static DataProtectionKey Create(string friendlyName, string xml)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(friendlyName);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(friendlyName.Length, MaxFriendlyNameLength, nameof(friendlyName));
        ArgumentException.ThrowIfNullOrWhiteSpace(xml);

        return new DataProtectionKey(friendlyName, xml);
    }
}
