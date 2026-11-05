using System.Data;
using NpgsqlTypes;
using Serilog;
using Serilog.Sinks.MSSqlServer;
using Serilog.Sinks.PostgreSQL.ColumnWriters;
using SharpId.Application.Options;

namespace SharpId.Infrastructure.Logging;

/// <summary>Writes log events to the migrated Logs table of the selected database.</summary>
internal static class DatabaseLogSink
{
    private const string TableName = "Logs";

    public static void AddTo(LoggerConfiguration logger, DatabaseOptions options)
    {
        switch (options.Provider)
        {
            case DatabaseProvider.PostgreSql:
                logger.WriteTo.PostgreSQL(options.ConnectionString!, TableName, PostgreSqlColumns(), needAutoCreateTable: false);
                break;
            case DatabaseProvider.SqlServer:
                logger.WriteTo.MSSqlServer(
                    options.ConnectionString,
                    new MSSqlServerSinkOptions { TableName = TableName, AutoCreateSqlTable = false },
                    columnOptions: SqlServerColumns());
                break;
            default:
                throw new InvalidOperationException($"Unsupported database provider '{options.Provider}'.");
        }
    }

    private static Dictionary<string, ColumnWriterBase> PostgreSqlColumns() => new()
    {
        ["Timestamp"] = new TimestampColumnWriter(NpgsqlDbType.TimestampTz),
        ["Level"] = new LevelColumnWriter(true, NpgsqlDbType.Varchar),
        ["Message"] = new RenderedMessageColumnWriter(NpgsqlDbType.Text),
        ["MessageTemplate"] = new MessageTemplateColumnWriter(NpgsqlDbType.Text),
        ["Exception"] = new ExceptionColumnWriter(NpgsqlDbType.Text),
        ["Properties"] = new LogEventSerializedColumnWriter(NpgsqlDbType.Text),
    };

    private static ColumnOptions SqlServerColumns()
    {
        var columns = new ColumnOptions();

        columns.Store.Remove(StandardColumn.Properties);
        columns.Store.Add(StandardColumn.LogEvent);
        columns.Id.DataType = SqlDbType.BigInt;
        columns.TimeStamp.ColumnName = "Timestamp";
        columns.TimeStamp.DataType = SqlDbType.DateTimeOffset;
        columns.LogEvent.ColumnName = "Properties";

        return columns;
    }
}
