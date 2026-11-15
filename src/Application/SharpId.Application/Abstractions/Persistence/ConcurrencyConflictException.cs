namespace SharpId.Application.Abstractions.Persistence;

/// <summary>Thrown by <see cref="IUnitOfWork"/> when a saved entity was changed or deleted by someone else since it was read.</summary>
public sealed class ConcurrencyConflictException : Exception
{
    public ConcurrencyConflictException()
    {
    }

    public ConcurrencyConflictException(string message)
        : base(message)
    {
    }

    public ConcurrencyConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
