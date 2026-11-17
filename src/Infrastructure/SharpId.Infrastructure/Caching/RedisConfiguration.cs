using StackExchange.Redis;

namespace SharpId.Infrastructure.Caching;

/// <summary>Builds Redis settings that keep the server running, without delays, while Redis is down.</summary>
internal static class RedisConfiguration
{
    // Values in the operator's connection string come later and win.
    private const string Defaults = "abortConnect=false,asyncTimeout=500,";

    /// <summary>Throws <see cref="ArgumentException"/> for a malformed connection string.</summary>
    public static ConfigurationOptions Parse(string connectionString)
    {
        var options = ConfigurationOptions.Parse(Defaults + connectionString);

        if (options.EndPoints.Count == 0)
        {
            throw new ArgumentException("The connection string names no endpoint.", nameof(connectionString));
        }

        // Commands fail at once while disconnected instead of waiting in a queue for the timeout.
        options.BacklogPolicy = BacklogPolicy.FailFast;

        return options;
    }
}
