namespace SharpId.Application.Abstractions.Security;

/// <summary>Computes a keyed hash that allows exact-match lookup of encrypted values.</summary>
public interface IBlindIndexer
{
    string Compute(string value, string context);
}
