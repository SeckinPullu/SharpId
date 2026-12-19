namespace SharpId.Persistence.Context;

/// <summary>The entities one DbContext re-encrypts in its next save, which keep their timestamps since their data did not change.</summary>
internal sealed class ReencryptionMarks
{
    private readonly HashSet<object> _entities = new(ReferenceEqualityComparer.Instance);

    public void Mark(object entity) => _entities.Add(entity);

    public bool IsMarked(object entity) => _entities.Contains(entity);

    public void Clear() => _entities.Clear();
}
