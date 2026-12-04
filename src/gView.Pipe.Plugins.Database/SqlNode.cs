using gView.Pipe.Abstraction;
using gView.Pipe.Abstraction.Data;
using gView.Pipe.Abstraction.Nodes;
using gView.Pipe.Abstraction.Serialization;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Npgsql;
using System.ComponentModel.DataAnnotations;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace gView.Pipe.Plugins.Database;

public enum SqlProvider
{
    [PipeEnumValue("The database named in the credential (sqlserver, postgres or sqlite)", Label = "From the credential")]
    FromCredential,

    [PipeEnumValue("Microsoft SQL Server or Azure SQL", Label = "SQL Server")]
    SqlServer,

    [PipeEnumValue("PostgreSQL", Label = "PostgreSQL")]
    PostgreSql,

    [PipeEnumValue("A SQLite file", Label = "SQLite")]
    Sqlite
}

public enum SqlOperation
{
    [PipeEnumValue("SELECT: every result row becomes an item")]
    Query,

    [PipeEnumValue("INSERT, UPDATE, DELETE, …: one item with the number of affected rows")]
    Execute
}

public enum SqlOutput
{
    [PipeEnumValue("Every row becomes an item, e.g. for a few hundred rows")]
    Items,

    [PipeEnumValue("All rows go into one record set, read now: millions of rows pass Filter, If, Set, … with little memory", Label = "Record set (read now)")]
    RecordSet,

    [PipeEnumValue("One record set per input item that reads the rows only when a node takes it, and again for every node that takes it; for statements without side effects", Label = "Record set (read on demand)")]
    RecordSetOnDemand
}

public sealed class SqlNodeParameters
{
    /// <summary>Id of the built-in Connection String credential type.</summary>
    public const string ConnectionStringCredential = "d4e5f6a7-b8c9-4d0e-9f1a-2b3c4d5e6f14";

    [Required, PipeCredential(ConnectionStringCredential)]
    [PipeParameter(Label = "Connection", Order = 1, Expressions = false, Description = "Connection String credential: which database (sqlserver, postgres or sqlite) and how to reach it")]
    public string? CredentialId { get; set; }

    [PipeParameter(Label = "Database", Order = 2, Expressions = false, Advanced = true,
        Description = "Kind of database; usually it comes from the credential")]
    public SqlProvider Provider { get; set; } = SqlProvider.FromCredential;

    [PipeParameter(Label = "Operation", Order = 3, Expressions = false, Description = "Read rows, or change data")]
    public SqlOperation Operation { get; set; } = SqlOperation.Query;

    [Required, PipeParameter(Label = "SQL", Order = 4, Code = true, CodeLanguage = "sql",
        Description = "The statement; use @name for values, e.g. WHERE id = @id. They are passed as parameters, never inserted into the SQL text")]
    public string Sql { get; set; } = "";

    [PipeParameter(Label = "Parameters", Order = 5, Description = "@name → value, e.g. id → {{ $json.id }}; evaluated per item")]
    public Dictionary<string, JsonNode?> Parameters { get; set; } = new();

    [PipeParameter(Label = "Timeout (seconds)", Order = 6, Expressions = false, Advanced = true, Description = "Longest wait for a statement; 0 waits without limit")]
    [Range(0, 3600)]
    public int CommandTimeout { get; set; } = 30;

    [PipeParameter(Label = "Output", Order = 7, Expressions = false, ShowWhen = nameof(Operation), ShowWhenValues = ["query"],
        Description = "Rows as items, or as a record set for many rows (see Record sets in the docs)")]
    public SqlOutput Output { get; set; } = SqlOutput.Items;
}

/// <summary>Fields of the Connection String credential the node reads.</summary>
internal sealed class ConnectionStringData
{
    public string? Provider { get; set; }
    public string ConnectionString { get; set; } = "";
}

[PipeNode("98f2efaf-ce68-4446-9997-46bbca748494", "SQL",
    Category = "Database",
    Description = "Runs SQL against SQL Server, PostgreSQL or SQLite, once per input item. "
                  + "Query returns the rows as items or as a record set, Execute the number of affected rows.")]
[PipeNodeExamples]
public sealed class SqlNode : IPipeNode<SqlNodeParameters>
{
    /// <summary>The provider of the record sets the node reads on demand (ADR 0049).</summary>
    public const string RecordSetProvider = "sql";

    private readonly IPipeRecordSets _recordSets;

    public SqlNode(IPipeRecordSets recordSets)
    {
        _recordSets = recordSets;
    }

    public async Task<PipeNodeResult> ExecuteAsync(IPipeNodeContext context, CancellationToken cancellationToken)
    {
        var items = context.GetInput();
        // the SQL text is never evaluated: values only travel as parameters
        var sql = context.RawParameters["sql"]?.GetValue<string>() ?? "";
        if (string.IsNullOrWhiteSpace(sql))
        {
            throw new PipeException("The SQL statement is empty");
        }

        var first = context.GetParameters<SqlNodeParameters>(items.Count > 0 ? items[0] : null);
        if (string.IsNullOrEmpty(first.CredentialId))
        {
            throw new PipeException("Select a connection");
        }
        var output = first.Operation == SqlOperation.Query ? first.Output : SqlOutput.Items;

        if (output == SqlOutput.RecordSetOnDemand)
        {
            // nothing is read now: every node that takes a set runs the statement with these values
            var sets = new List<PipeItem>();
            for (var i = 0; i < Math.Max(items.Count, 1); i++)
            {
                var parameters = i == 0 ? first : context.GetParameters<SqlNodeParameters>(items[i], i);
                sets.Add(_recordSets.CreateQuerySet(RecordSetProvider, new JsonObject
                {
                    ["credentialId"] = first.CredentialId,
                    ["provider"] = JsonSerializer.SerializeToNode(first.Provider, PipeJson.Options),
                    ["sql"] = sql,
                    ["parameters"] = JsonSerializer.SerializeToNode(parameters.Parameters, PipeJson.Options),
                    ["commandTimeout"] = parameters.CommandTimeout
                }));
            }
            return PipeNodeResult.FromMain(sets);
        }

        await using var connection = await OpenAsync(context, first.CredentialId, first.Provider, cancellationToken);
        await using var writer = output == SqlOutput.RecordSet ? await _recordSets.CreateAsync(context, cancellationToken: cancellationToken) : null;

        var results = new List<PipeItem>();
        for (var i = 0; i < items.Count; i++)
        {
            var parameters = i == 0 ? first : context.GetParameters<SqlNodeParameters>(items[i], i);
            await using var command = CreateCommand(connection, sql, parameters.Parameters, parameters.CommandTimeout);

            if (parameters.Operation == SqlOperation.Execute)
            {
                var affected = await command.ExecuteNonQueryAsync(cancellationToken);
                context.Logger.LogInformation("{Rows} row(s) affected", affected);
                results.Add(new PipeItem(new JsonObject { ["affectedRows"] = affected }));
                continue;
            }

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var rows = 0L;
            if (writer is not null)
            {
                writer.Fields ??= Fields(reader);
            }
            while (await reader.ReadAsync(cancellationToken))
            {
                if (writer is null)
                {
                    results.Add(new PipeItem(ToJson(reader)));
                }
                else
                {
                    writer.Add(new PipeRecord(ToJson(reader)));
                    if ((writer.Count & 1023) == 0)
                    {
                        context.ReportProgress(new PipeNodeProgress(writer.Count, Text: "rows read"));
                    }
                }
                rows++;
            }
            context.Logger.LogInformation("{Rows:N0} row(s) read", rows);
        }

        return writer is null
            ? PipeNodeResult.FromMain(results)
            : PipeNodeResult.FromMain([await writer.CompleteAsync(cancellationToken)]);
    }

    static internal async Task<DbConnection> OpenAsync(IPipeNodeContext context, string credentialId, SqlProvider provider, CancellationToken cancellationToken)
    {
        var credential = await context.GetCredentialAsync<ConnectionStringData>(credentialId, cancellationToken);
        var connection = Factory(provider, credential).CreateConnection()!;
        connection.ConnectionString = credential.ConnectionString;
        try
        {
            await connection.OpenAsync(cancellationToken);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
        return connection;
    }

    static internal DbCommand CreateCommand(DbConnection connection, string sql, IReadOnlyDictionary<string, JsonNode?> values, int timeout)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = timeout;
        foreach (var (name, value) in values.Where(p => p.Key.Trim().Length > 0))
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name.Trim().TrimStart('@', ':', '$');
            parameter.Value = ToDbValue(value);
            command.Parameters.Add(parameter);
        }
        return command;
    }

    /// <summary>The schema of a result, in the types of record sets.</summary>
    static internal List<PipeRecordField> Fields(DbDataReader reader)
        => Enumerable.Range(0, reader.FieldCount)
            .Select(i => new PipeRecordField(ColumnName(reader, i), Type.GetTypeCode(reader.GetFieldType(i)) switch
            {
                TypeCode.Boolean => "boolean",
                TypeCode.Byte or TypeCode.SByte or TypeCode.Int16 or TypeCode.UInt16 or TypeCode.Int32 or TypeCode.UInt32 or TypeCode.Int64 or TypeCode.UInt64 => "integer",
                TypeCode.Decimal or TypeCode.Single or TypeCode.Double => "number",
                TypeCode.DateTime => "dateTime",
                _ when reader.GetFieldType(i) == typeof(DateTimeOffset) => "dateTime",
                _ when reader.GetFieldType(i) == typeof(DateOnly) => "date",
                _ => "string"
            }))
            .ToList();

    static private string ColumnName(DbDataReader reader, int i)
    {
        var name = reader.GetName(i);
        return string.IsNullOrEmpty(name) ? $"column{i + 1}" : name;
    }

    static private DbProviderFactory Factory(SqlProvider provider, ConnectionStringData credential)
    {
        if (provider == SqlProvider.FromCredential)
        {
            provider = credential.Provider?.Trim().ToLowerInvariant() switch
            {
                "sqlserver" or "mssql" or "sql server" => SqlProvider.SqlServer,
                "postgres" or "postgresql" or "npgsql" or "pg" => SqlProvider.PostgreSql,
                "sqlite" => SqlProvider.Sqlite,
                var other => throw new PipeException(string.IsNullOrEmpty(other)
                    ? "The connection has no provider; set it in the credential (sqlserver, postgres, sqlite) or choose the database here"
                    : $"Unknown provider '{credential.Provider}'; use sqlserver, postgres or sqlite")
            };
        }

        return provider switch
        {
            SqlProvider.SqlServer => SqlClientFactory.Instance,
            SqlProvider.PostgreSql => NpgsqlFactory.Instance,
            _ => SqliteFactory.Instance
        };
    }

    /// <summary>JSON values to parameter values; objects and arrays are passed as JSON text.</summary>
    static private object ToDbValue(JsonNode? value) => value switch
    {
        null => DBNull.Value,
        JsonValue v => v.GetValueKind() switch
        {
            JsonValueKind.String => v.GetValue<string>(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => DBNull.Value,
            JsonValueKind.Number when v.TryGetValue<long>(out var integer) => integer,
            JsonValueKind.Number when v.TryGetValue<decimal>(out var number) => number,
            JsonValueKind.Number => double.Parse(v.ToJsonString(), CultureInfo.InvariantCulture),
            _ => v.ToJsonString()
        },
        _ => value.ToJsonString()
    };

    /// <summary>A result row as JSON: dates as ISO text, binary data as base64, unknown types as text.</summary>
    static internal JsonObject ToJson(DbDataReader reader)
    {
        var json = new JsonObject();
        for (var i = 0; i < reader.FieldCount; i++)
        {
            var name = reader.GetName(i);
            if (string.IsNullOrEmpty(name))
            {
                name = $"column{i + 1}";
            }

            json[name] = reader.IsDBNull(i) ? null : reader.GetValue(i) switch
            {
                string s => s,
                bool b => b,
                byte or short or int or long => JsonValue.Create(Convert.ToInt64(reader.GetValue(i))),
                decimal d => d,
                float or double => JsonValue.Create(Convert.ToDouble(reader.GetValue(i))),
                DateTime dt => dt.ToString("O"),
                DateTimeOffset dto => dto.ToString("O"),
                DateOnly date => date.ToString("O"),
                TimeOnly time => time.ToString("O"),
                TimeSpan span => span.ToString("c"),
                Guid guid => guid.ToString(),
                byte[] bytes => Convert.ToBase64String(bytes),
                var other => Convert.ToString(other, CultureInfo.InvariantCulture)
            };
        }
        return json;
    }
}
