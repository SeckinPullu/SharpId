using System.Reflection;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Persistence.Context;
using SharpId.Persistence.Encryption;

namespace SharpId.Persistence.Repositories;

/// <summary>Rewrites encrypted values through their value converters, which always encrypt with the current key.</summary>
internal sealed class EncryptedDataRepository(SharpIdDbContext dbContext) : IEncryptedDataRepository
{
    private static readonly MethodInfo LoadBatchMethod =
        typeof(EncryptedDataRepository).GetMethod(nameof(LoadBatchAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static readonly MethodInfo LoadIdsMethod =
        typeof(EncryptedDataRepository).GetMethod(nameof(LoadIdsAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static readonly MethodInfo LoadOneMethod =
        typeof(EncryptedDataRepository).GetMethod(nameof(LoadOneAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;

    public IReadOnlyList<string> EntityTypes => [.. FieldEncryptionExtensions.EncryptedEntityTypes(dbContext.Model).Select(Name)];

    public async Task<EncryptedBatch> ReencryptBatchAsync(
        string entityType, Guid? afterId, int batchSize, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);

        var type = FieldEncryptionExtensions.EncryptedEntityTypes(dbContext.Model).SingleOrDefault(type => Name(type) == entityType)
            ?? throw new ArgumentException($"'{entityType}' holds no encrypted values.", nameof(entityType));
        var key = type.FindPrimaryKey()!.Properties[0].Name;
        IReadOnlyList<object> entities;

        try
        {
            entities = await InvokeAsync<IReadOnlyList<object>>(LoadBatchMethod, type, key, afterId, batchSize, cancellationToken);
        }
        catch (Exception exception) when (IsDecryptionFailure(exception))
        {
            var id = await FindUnreadableAsync(type, key, afterId, batchSize, cancellationToken);

            throw new UnreadableRecordException(entityType, id, afterId, exception);
        }

        var encrypted = type.GetProperties().Where(FieldEncryptionExtensions.IsEncryptedProperty).Select(property => property.Name).ToList();
        Guid? lastId = null;

        foreach (var entity in entities)
        {
            var entry = dbContext.Entry(entity);

            // A modified value goes through its converter again, and the blind index interceptor follows its source.
            foreach (var property in encrypted)
            {
                entry.Property(property).IsModified = true;
            }

            dbContext.ReencryptionMarks.Mark(entity);
            lastId = (Guid)entry.Property(key).CurrentValue!;
        }

        return new EncryptedBatch(entities.Count, lastId);
    }

    private static string Name(IEntityType type) => type.ClrType.Name;

    private static bool IsDecryptionFailure(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is CryptographicException)
            {
                return true;
            }
        }

        return false;
    }

    private Task<T> InvokeAsync<T>(MethodInfo method, IEntityType type, params object?[] arguments) =>
        (Task<T>)Invoke(method, type, arguments);

    private Task Invoke(MethodInfo method, IEntityType type, params object?[] arguments) =>
        (Task)method.MakeGenericMethod(type.ClrType).Invoke(this, arguments)!;

    // Reads keys only, which decrypts nothing, then each record alone to single out the one that fails.
    private async Task<Guid?> FindUnreadableAsync(IEntityType type, string key, Guid? afterId, int batchSize, CancellationToken cancellationToken)
    {
        var ids = await InvokeAsync<IReadOnlyList<Guid>>(LoadIdsMethod, type, key, afterId, batchSize, cancellationToken);

        foreach (var id in ids)
        {
            try
            {
                await Invoke(LoadOneMethod, type, key, id, cancellationToken);
            }
            catch (Exception exception) when (IsDecryptionFailure(exception))
            {
                return id;
            }
        }

        return null;
    }

    // Query filters are ignored: a filtered-out row left under an old key would become unreadable once that key is removed.
    private async Task<IReadOnlyList<object>> LoadBatchAsync<TEntity>(string key, Guid? afterId, int batchSize, CancellationToken cancellationToken)
        where TEntity : class =>
        await After<TEntity>(dbContext.Set<TEntity>().IgnoreAutoIncludes().IgnoreQueryFilters(), key, afterId)
            .OrderBy(entity => EF.Property<Guid>(entity, key))
            .Take(batchSize)
            .ToListAsync(cancellationToken);

    private async Task<IReadOnlyList<Guid>> LoadIdsAsync<TEntity>(string key, Guid? afterId, int batchSize, CancellationToken cancellationToken)
        where TEntity : class =>
        await After<TEntity>(dbContext.Set<TEntity>().AsNoTracking().IgnoreQueryFilters(), key, afterId)
            .OrderBy(entity => EF.Property<Guid>(entity, key))
            .Select(entity => EF.Property<Guid>(entity, key))
            .Take(batchSize)
            .ToListAsync(cancellationToken);

    private async Task LoadOneAsync<TEntity>(string key, Guid id, CancellationToken cancellationToken)
        where TEntity : class =>
        await dbContext.Set<TEntity>().AsNoTracking().IgnoreAutoIncludes().IgnoreQueryFilters()
            .Where(entity => EF.Property<Guid>(entity, key) == id)
            .ToListAsync(cancellationToken);

    // CompareTo becomes the database's own comparison, which matches its ordering of the key.
    private static IQueryable<TEntity> After<TEntity>(IQueryable<TEntity> query, string key, Guid? afterId)
        where TEntity : class
    {
        if (afterId is not { } after)
        {
            return query;
        }

        return query.Where(entity => EF.Property<Guid>(entity, key).CompareTo(after) > 0);
    }
}
