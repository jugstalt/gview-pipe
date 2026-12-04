using gView.Pipe.Abstraction;
using gView.Pipe.Abstraction.Data;
using gView.Pipe.Abstraction.Nodes;
using gView.Pipe.Abstraction.Plugins;
using gView.Pipe.Abstraction.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace gView.Pipe.Plugins.Database;

/// <summary>
/// Reads the record sets of the SQL node with Output <i>Record set (read on demand)</i> (ADR 0049): the statement and the
/// values of its parameters lie in the set item; every node that takes the set runs the statement again.
/// </summary>
internal sealed class SqlRecordSource : IPipeRecordSource
{
    public string Provider => SqlNode.RecordSetProvider;

    public async IAsyncEnumerable<PipeRecord> ReadAsync(IPipeNodeContext context, PipeItem set, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var query = set.Json["query"] as JsonObject ?? throw new PipeException("The record set has no query");
        var credentialId = query["credentialId"]?.GetValue<string>() ?? throw new PipeException("The record set has no connection");
        var provider = query["provider"]?.Deserialize<SqlProvider>(PipeJson.Options) ?? SqlProvider.FromCredential;
        var sql = query["sql"]?.GetValue<string>() ?? "";
        var values = query["parameters"]?.Deserialize<Dictionary<string, JsonNode?>>(PipeJson.Options) ?? new();
        var timeout = query["commandTimeout"]?.GetValue<int>() ?? 30;

        await using var connection = await SqlNode.OpenAsync(context, credentialId, provider, cancellationToken);
        await using var command = SqlNode.CreateCommand(connection, sql, values, timeout);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = 0L;
        while (await reader.ReadAsync(cancellationToken))
        {
            rows++;
            yield return new PipeRecord(SqlNode.ToJson(reader));
        }
        context.Logger.LogInformation("{Rows:N0} row(s) read from the database", rows);
    }
}

/// <summary>Registers the services of the database plugin.</summary>
public sealed class DatabasePluginStartup : IPipePluginStartup
{
    public void ConfigureServices(IServiceCollection services)
        => services.AddSingleton<IPipeRecordSource, SqlRecordSource>();
}
