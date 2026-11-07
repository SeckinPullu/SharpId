using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SharpId.Application.Abstractions.Security;

namespace SharpId.Persistence.Encryption;

public static class FieldEncryptionExtensions
{
    private const string ContextAnnotation = "SharpId:EncryptionContext";

    /// <summary>Marks a string property as personal data, encrypted with the given context.</summary>
    /// <remarks>The context is part of every ciphertext, so it must never change once data exists.</remarks>
    public static PropertyBuilder<TProperty> IsEncrypted<TProperty>(this PropertyBuilder<TProperty> property, string context)
    {
        ArgumentException.ThrowIfNullOrEmpty(context);

        return property.HasAnnotation(ContextAnnotation, context);
    }

    /// <summary>Attaches encrypting converters to every property marked with <see cref="IsEncrypted{TProperty}"/>.</summary>
    public static ModelBuilder ApplyFieldEncryption(this ModelBuilder modelBuilder, IFieldEncryptor encryptor)
    {
        var properties = modelBuilder.Model.GetEntityTypes()
            .SelectMany(entity => entity.GetDeclaredProperties())
            .Where(property => property.FindAnnotation(ContextAnnotation) is not null);

        foreach (var property in properties)
        {
            if (property.ClrType != typeof(string))
            {
                throw new InvalidOperationException($"Only string properties can be encrypted, but '{property.Name}' is {property.ClrType.Name}.");
            }

            var context = (string)property.FindAnnotation(ContextAnnotation)!.Value!;
            property.SetValueConverter(new EncryptedStringConverter(encryptor, context));
        }

        return modelBuilder;
    }

    /// <summary>Caches the EF model per encryptor, because the converters capture it.</summary>
    public static DbContextOptionsBuilder UseFieldEncryption(this DbContextOptionsBuilder builder) =>
        builder.ReplaceService<IModelCacheKeyFactory, FieldEncryptionModelCacheKeyFactory>();

    public static DbContextOptionsBuilder<TContext> UseFieldEncryption<TContext>(this DbContextOptionsBuilder<TContext> builder)
        where TContext : DbContext
    {
        ((DbContextOptionsBuilder)builder).UseFieldEncryption();

        return builder;
    }
}
