namespace SharpId.Persistence.Encryption;

/// <summary>How a value is canonicalized before hashing; changing a property's choice breaks its lookups.</summary>
public enum BlindIndexNormalization
{
    Exact,
    Email,
}
