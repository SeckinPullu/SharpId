namespace SharpId.Application.Abstractions.Security;

/// <summary>Hashes and verifies user passwords.</summary>
public interface IPasswordHasher
{
    string Hash(string password);

    PasswordVerification Verify(string hash, string password);

    /// <summary>Takes as long as a verification so unknown users cannot be told apart by timing.</summary>
    void SimulateVerification(string password);
}

public enum PasswordVerification
{
    Failed,
    Success,
    SuccessRehashNeeded,
}
