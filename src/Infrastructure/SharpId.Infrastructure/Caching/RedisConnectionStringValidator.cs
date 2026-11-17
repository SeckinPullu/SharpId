using Microsoft.Extensions.Options;
using SharpId.Application.Options;

namespace SharpId.Infrastructure.Caching;

/// <summary>Rejects malformed Redis connection strings without echoing their contents.</summary>
internal sealed class RedisConnectionStringValidator : IValidateOptions<CacheOptions>
{
    public ValidateOptionsResult Validate(string? name, CacheOptions options)
    {
        if (options.Provider != CacheProvider.Redis || string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            return ValidateOptionsResult.Skip;
        }

        try
        {
            RedisConfiguration.Parse(options.ConnectionString);

            return ValidateOptionsResult.Success;
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or OverflowException)
        {
            return ValidateOptionsResult.Fail("ConnectionString is not a valid Redis connection string.");
        }
    }
}
