using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SharpId.Application.Abstractions.Security;

namespace SharpId.Persistence.Encryption;

public static class FieldEncryptionExtensions
{
    private const string ContextAnnotation = "SharpId:EncryptionContext";

    /// <summary>Marks a string property as personal data; its context is part of every ciphertext and must never change.</summary>
    public static PropertyBuilder<TProperty> IsEncrypted<TProperty>(this PropertyBuilder<TProperty> property, string context)
    {
        ArgumentException.ThrowIfNullOrEmpty(context);

        return property.HasAnnotation(ContextAnnotation, context);
    }

    /// <summary>Attaches encrypting converters to every property marked with <see cref="IsEncrypted{TProperty}"/>.</summary>
    public static ModelBuilder ApplyFieldEncryption(this ModelBuilder modelBuilder, IFieldEncryptor encryptor)
    {
        var marked = modelBuilder.Model.GetEntityTypes()
            .SelectMany(entity => entity.GetDeclaredProperties())
            .Select(property => (Property: property, Context: property.FindAnnotation(ContextAnnotation)?.Value as string))
            .Where(marked => marked.Context is not null);

        foreach (var (property, context) in marked)
        {
            if (property.ClrType != typeof(string))
            {
                throw new InvalidOperationException(
                    $"Only string properties can be encrypted, but '{property.DeclaringType.ClrType.Name}.{property.Name}' is {property.ClrType.Name}.");
            }

            property.SetValueConverter(new EncryptedStringConverter(encryptor, context!));
        }

        return modelBuilder;
    }

    /// <summary>Caches the model per encryptor and rejects queries that would run on ciphertext.</summary>
    public static DbContextOptionsBuilder UseFieldEncryption(this DbContextOptionsBuilder builder) =>
        builder
            .ReplaceService<IModelCacheKeyFactory, FieldEncryptionModelCacheKeyFactory>()
            .AddInterceptors(EncryptedPropertyQueryGuard.Instance);

    /// <summary>The entity types with encrypted properties, ordered by CLR type name.</summary>
    /// <exception cref="InvalidOperationException">One of them lacks the single Guid key that secret rotation walks in order.</exception>
    public static IReadOnlyList<IEntityType> EncryptedEntityTypes(IModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var types = model.GetEntityTypes()
            .Where(entity => entity.GetProperties().Any(IsEncryptedProperty))
            .OrderBy(entity => entity.ClrType.Name, StringComparer.Ordinal)
            .ToList();

        foreach (var entity in types)
        {
            if (entity.FindPrimaryKey()?.Properties is not [{ ClrType: var keyType }] || keyType != typeof(Guid))
            {
                throw new InvalidOperationException(
                    $"'{entity.ClrType.Name}' has encrypted properties, so it needs a single Guid primary key for secret rotation to walk it in key order.");
            }
        }

        return types;
    }

    internal static bool IsEncryptedProperty(IReadOnlyProperty property) => property.FindAnnotation(ContextAnnotation) is not null;
}
