namespace SharpId.Application.Abstractions.Security;

/// <summary>Computes a keyed hash that allows exact-match lookup of encrypted values.</summary>
public interface IBlindIndexer
{
    /// <summary>The index under the current key, which every write stores.</summary>
    string Compute(string value, string context);

    /// <summary>One index per configured key, the current key's first, so lookups find records not yet re-encrypted.</summary>
    IReadOnlyList<string> ComputeAll(string value, string context);
}
