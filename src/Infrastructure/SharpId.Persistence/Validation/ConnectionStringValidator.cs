using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Npgsql;
using SharpId.Application.Options;

namespace SharpId.Persistence.Validation;

/// <summary>Rejects malformed connection strings without echoing their contents.</summary>
internal sealed class ConnectionStringValidator : IValidateOptions<DatabaseOptions>
{
    public ValidateOptionsResult Validate(string? name, DatabaseOptions options)
    {
        if (options.Provider is null || string.IsNullOrEmpty(options.ConnectionString))
        {
            return ValidateOptionsResult.Skip;
        }

        try
        {
            Parse(options.Provider.Value, options.ConnectionString);

            return ValidateOptionsResult.Success;
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or OverflowException)
        {
            return ValidateOptionsResult.Fail($"ConnectionString is not a valid {options.Provider} connection string.");
        }
    }

    private static void Parse(DatabaseProvider provider, string connectionString)
    {
        switch (provider)
        {
            case DatabaseProvider.PostgreSql:
                _ = new NpgsqlConnectionStringBuilder(connectionString);
                break;
            case DatabaseProvider.SqlServer:
                _ = new SqlConnectionStringBuilder(connectionString);
                break;
        }
    }
}
