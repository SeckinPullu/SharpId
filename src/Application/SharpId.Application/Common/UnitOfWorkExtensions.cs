using SharpId.Application.Abstractions.Persistence;

namespace SharpId.Application.Common;

internal static class UnitOfWorkExtensions
{
    /// <summary>False when the save would duplicate a unique value, such as one taken by a concurrent request.</summary>
    public static async Task<bool> TrySaveUniqueAsync(this IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);

            return true;
        }
        catch (UniqueConstraintViolationException)
        {
            return false;
        }
    }
}
