namespace SharpId.Domain.Entities;

/// <summary>An entity whose creation and last change times persistence records on save.</summary>
public interface ITimestamped
{
    DateTimeOffset CreatedAt { get; }

    DateTimeOffset UpdatedAt { get; }
}
