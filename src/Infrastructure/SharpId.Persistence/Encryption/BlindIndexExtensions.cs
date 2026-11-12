using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SharpId.Application.Abstractions.Security;
using SharpId.Domain;

namespace SharpId.Persistence.Encryption;

public static class BlindIndexExtensions
{
    // Base64 of an HMAC-SHA256.
    public const int IndexLength = 44;

    private const string ContextAnnotation = "SharpId:BlindIndexContext";
    private const string NormalizationAnnotation = "SharpId:BlindIndexNormalization";
    private const string IndexSuffix = "Index";

    /// <summary>Adds a shadow column holding the blind index of a string property, kept current on every save.</summary>
    public static IndexBuilder<TEntity> HasBlindIndex<TEntity>(
        this EntityTypeBuilder<TEntity> entity,
        Expression<Func<TEntity, string?>> source,
        string context,
        BlindIndexNormalization normalization)
        where TEntity : class
    {
        ArgumentException.ThrowIfNullOrEmpty(context);

        var sourceProperty = entity.Property(source)
            .HasAnnotation(ContextAnnotation, context)
            .HasAnnotation(NormalizationAnnotation, normalization.ToString());
        var indexName = sourceProperty.Metadata.Name + IndexSuffix;

        entity.Property<string>(indexName)
            .HasMaxLength(IndexLength)
            .IsRequired(!sourceProperty.Metadata.IsNullable);

        return entity.HasIndex(indexName);
    }

    /// <summary>A filter matching the entity whose blind indexed property equals the value.</summary>
    internal static Expression<Func<TEntity, bool>> BlindIndexEquals<TEntity>(
        IModel model, IBlindIndexer indexer, string sourceProperty, string value)
        where TEntity : class
    {
        var source = model.FindEntityType(typeof(TEntity))!.FindProperty(sourceProperty)!;
        var indexName = IndexPropertyName(source);
        var index = Compute(indexer, source, value);

        return entity => EF.Property<string>(entity, indexName) == index;
    }

    internal static bool HasBlindIndex(IReadOnlyProperty property) => property.FindAnnotation(ContextAnnotation) is not null;

    internal static string IndexPropertyName(IReadOnlyProperty source) => source.Name + IndexSuffix;

    internal static string Compute(IBlindIndexer indexer, IReadOnlyProperty source, string value)
    {
        var context = (string)source.FindAnnotation(ContextAnnotation)!.Value!;
        var normalization = Enum.Parse<BlindIndexNormalization>((string)source.FindAnnotation(NormalizationAnnotation)!.Value!);

        return indexer.Compute(Normalize(value, normalization), context);
    }

    private static string Normalize(string value, BlindIndexNormalization normalization) => normalization switch
    {
        BlindIndexNormalization.Email => EmailAddress.Normalize(value),
        _ => throw new InvalidOperationException($"Unknown blind index normalization '{normalization}'."),
    };
}
