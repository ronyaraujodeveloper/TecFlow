using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Ofertio.Database;
using Ofertio.Infrastructure.Security.KeyRotation;

namespace Ofertio.API.Extensions;

/// <summary>
/// Comando de linha: <c>dotnet Ofertio.API.dll --rotate-encryption-key [--dry-run]</c>.
/// As chaves vêm de ROTATE_OLD_KEY e ROTATE_NEW_KEY (nunca por argumento, para não ficarem no histórico do shell).
/// Passo a passo: docs/auditoria/ROTEIRO_BACKUP_E_SEGREDOS.md, item C5.
/// </summary>
public static class EncryptionKeyRotationCommand
{
    public const string Name = "--rotate-encryption-key";
    public const string OldKeyVariable = "ROTATE_OLD_KEY";
    public const string NewKeyVariable = "ROTATE_NEW_KEY";

    public static bool IsRequested(string[] args) =>
        args.Length >= 1 && string.Equals(args[0], Name, StringComparison.OrdinalIgnoreCase);

    /// <returns>Código de saída: 0 sucesso, 1 falha (nada gravado).</returns>
    public static async Task<int> RunEncryptionKeyRotationAsync(this WebApplication app, string[] args)
    {
        var dryRun = args.Any(arg => string.Equals(arg, "--dry-run", StringComparison.OrdinalIgnoreCase));

        EncryptionKeyRotator rotator;
        try
        {
            rotator = new EncryptionKeyRotator(
                Environment.GetEnvironmentVariable(OldKeyVariable) ?? string.Empty,
                Environment.GetEnvironmentVariable(NewKeyVariable) ?? string.Empty);
        }
        catch (InvalidOperationException ex)
        {
            Console.WriteLine($"ERRO: {ex.Message} Use as variáveis {OldKeyVariable} e {NewKeyVariable}.");
            return 1;
        }

        using var scope = app.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!dbContext.Database.IsSqlServer())
        {
            Console.WriteLine("ERRO: a troca de chave só é suportada no SQL Server.");
            return 1;
        }

        Console.WriteLine(dryRun
            ? "Simulação (--dry-run): nada será gravado."
            : "Troca da chave de criptografia: tudo numa única transação.");

        EncryptionKeyRotationReport report;
        try
        {
            var store = new SqlServerEncryptedColumnStore(dbContext.Database.GetDbConnection());
            report = await EncryptionKeyRotationRunner.RunAsync(store, rotator, dryRun);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"ERRO: {ex.GetType().Name}: {ex.Message}");
            Console.WriteLine("Nenhuma alteração foi gravada (transação desfeita).");
            return 1;
        }

        PrintReport(report);
        return report.IsSafe ? 0 : 1;
    }

    private static void PrintReport(EncryptionKeyRotationReport report)
    {
        Console.WriteLine();
        Console.WriteLine($"{"Coluna",-60} {"Recifrar",8} {"Já nova",8} {"Falha",6} {"Embutido",8}");
        foreach (var column in report.Columns)
        {
            Console.WriteLine(
                $"{column.Column,-60} {column.Rotated,8} {column.AlreadyNewKey,8} {column.Failed,6} {column.Embedded,8}");
        }

        Console.WriteLine();
        Console.WriteLine(
            $"Total: {report.Rotated} a recifrar, {report.AlreadyNewKey} já com a chave nova, " +
            $"{report.Failed} que não abrem, {report.Embedded} embutidos em texto.");

        if (report.Failed > 0)
        {
            Console.WriteLine("FALHA: há valores que não abrem com a chave antiga nem com a nova. Nada foi gravado.");
        }
        else if (report.Embedded > 0)
        {
            Console.WriteLine("FALHA: há \"ENC1:\" no meio de textos, que esta ferramenta não sabe recifrar. Nada foi gravado.");
        }
        else if (report.DryRun)
        {
            Console.WriteLine("OK: todos os valores abrem com a chave antiga. Pode rodar sem --dry-run.");
        }
        else if (report.Applied)
        {
            Console.WriteLine("OK: valores recifrados e gravados. Agora troque ENCRYPTION_KEY no .env e suba a API.");
        }
        else
        {
            Console.WriteLine("OK: nada a recifrar (todos já estão com a chave nova).");
        }
    }
}

/// <summary>Varre as colunas de texto pelo INFORMATION_SCHEMA. SQL só com nomes vindos do próprio catálogo, sempre entre colchetes.</summary>
internal sealed class SqlServerEncryptedColumnStore : IEncryptedColumnStore
{
    // "ENC1:" + Base64 de 32 bytes (IV + 1 bloco) = 49 caracteres no mínimo.
    private const int MinimumCipherLength = 49;
    private const int CommandTimeoutSeconds = 600;

    private readonly DbConnection _connection;

    public SqlServerEncryptedColumnStore(DbConnection connection)
    {
        _connection = connection;
    }

    public async Task<IReadOnlyList<EncryptedColumn>> ListTextColumnsAsync(CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT c.TABLE_SCHEMA, c.TABLE_NAME, c.COLUMN_NAME
            FROM INFORMATION_SCHEMA.COLUMNS c
            JOIN INFORMATION_SCHEMA.TABLES t
              ON t.TABLE_SCHEMA = c.TABLE_SCHEMA AND t.TABLE_NAME = c.TABLE_NAME AND t.TABLE_TYPE = 'BASE TABLE'
            WHERE c.DATA_TYPE IN ('nvarchar', 'varchar')
              AND (c.CHARACTER_MAXIMUM_LENGTH = -1 OR c.CHARACTER_MAXIMUM_LENGTH >= @minLength)
              AND c.TABLE_NAME <> '__EFMigrationsHistory'
              AND COLUMNPROPERTY(OBJECT_ID(QUOTENAME(c.TABLE_SCHEMA) + '.' + QUOTENAME(c.TABLE_NAME)), c.COLUMN_NAME, 'IsComputed') = 0
            ORDER BY c.TABLE_SCHEMA, c.TABLE_NAME, c.COLUMN_NAME
            """;

        await EnsureOpenAsync(cancellationToken);
        await using var command = CreateCommand(sql);
        AddParameter(command, "@minLength", MinimumCipherLength, DbType.Int32);

        var columns = new List<EncryptedColumn>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            columns.Add(new EncryptedColumn(reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        }

        return columns;
    }

    public async Task<IReadOnlyList<string>> ReadEncryptedValuesAsync(EncryptedColumn column, CancellationToken cancellationToken)
    {
        var name = QuoteColumn(column);
        await EnsureOpenAsync(cancellationToken);
        await using var command = CreateCommand(
            $"SELECT {name} FROM {QuoteTable(column)} WHERE {name} LIKE N'ENC1:%'");

        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    public async Task<int> CountEmbeddedAsync(EncryptedColumn column, CancellationToken cancellationToken)
    {
        var name = QuoteColumn(column);
        await EnsureOpenAsync(cancellationToken);
        await using var command = CreateCommand(
            $"SELECT COUNT(*) FROM {QuoteTable(column)} WHERE {name} LIKE N'%ENC1:%' AND {name} NOT LIKE N'ENC1:%'");
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
    }

    public async Task ApplyAsync(IReadOnlyList<ValueReplacement> replacements, CancellationToken cancellationToken)
    {
        await EnsureOpenAsync(cancellationToken);
        await using var transaction = await _connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            foreach (var replacement in replacements)
            {
                var name = QuoteColumn(replacement.Column);
                await using var command = CreateCommand(
                    $"UPDATE {QuoteTable(replacement.Column)} SET {name} = @new WHERE {name} = @old");
                command.Transaction = transaction;
                AddParameter(command, "@new", replacement.NewValue, DbType.String);
                AddParameter(command, "@old", replacement.OldValue, DbType.String);

                if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
                {
                    throw new InvalidOperationException(
                        $"Um valor de {replacement.Column} mudou durante a troca (a API está parada?).");
                }
            }

            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task EnsureOpenAsync(CancellationToken cancellationToken)
    {
        if (_connection.State != ConnectionState.Open)
        {
            await _connection.OpenAsync(cancellationToken);
        }
    }

    private DbCommand CreateCommand(string sql)
    {
        var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = CommandTimeoutSeconds;
        return command;
    }

    private static void AddParameter(DbCommand command, string name, object value, DbType type)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        parameter.DbType = type;
        if (type == DbType.String)
        {
            parameter.Size = -1;
        }

        command.Parameters.Add(parameter);
    }

    private static string QuoteTable(EncryptedColumn column) => $"{Quote(column.Schema)}.{Quote(column.Table)}";

    private static string QuoteColumn(EncryptedColumn column) => Quote(column.Column);

    private static string Quote(string identifier) => "[" + identifier.Replace("]", "]]") + "]";
}
