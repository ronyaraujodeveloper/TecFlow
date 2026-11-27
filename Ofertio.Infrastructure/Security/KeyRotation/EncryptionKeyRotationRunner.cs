namespace Ofertio.Infrastructure.Security.KeyRotation;

public sealed record EncryptedColumn(string Schema, string Table, string Column)
{
    public override string ToString() => $"{Schema}.{Table}.{Column}";
}

public sealed record ValueReplacement(EncryptedColumn Column, string OldValue, string NewValue);

/// <summary>Acesso ao banco usado pela troca de chave. A implementação de produção é SQL Server.</summary>
public interface IEncryptedColumnStore
{
    /// <summary>Colunas de texto que podem guardar um valor "ENC1:".</summary>
    Task<IReadOnlyList<EncryptedColumn>> ListTextColumnsAsync(CancellationToken cancellationToken);

    /// <summary>Valores da coluna que começam com "ENC1:".</summary>
    Task<IReadOnlyList<string>> ReadEncryptedValuesAsync(EncryptedColumn column, CancellationToken cancellationToken);

    /// <summary>Quantas linhas têm "ENC1:" no meio do texto (ex.: dentro de um JSON), que a troca não sabe tratar.</summary>
    Task<int> CountEmbeddedAsync(EncryptedColumn column, CancellationToken cancellationToken);

    /// <summary>Grava tudo numa única transação; qualquer falha desfaz tudo.</summary>
    Task ApplyAsync(IReadOnlyList<ValueReplacement> replacements, CancellationToken cancellationToken);
}

public sealed record ColumnRotationReport(EncryptedColumn Column, int Rotated, int AlreadyNewKey, int Failed, int Embedded);

public sealed record EncryptionKeyRotationReport(IReadOnlyList<ColumnRotationReport> Columns, bool DryRun, bool Applied)
{
    public int Rotated => Columns.Sum(column => column.Rotated);

    public int AlreadyNewKey => Columns.Sum(column => column.AlreadyNewKey);

    public int Failed => Columns.Sum(column => column.Failed);

    public int Embedded => Columns.Sum(column => column.Embedded);

    /// <summary>Todos os valores abrem e nenhum está embutido em texto.</summary>
    public bool IsSafe => Failed == 0 && Embedded == 0;
}

/// <summary>
/// Planeja a troca inteira em memória antes de gravar: se um único valor não abrir com a chave antiga
/// (nem com a nova), nada é gravado. Sem <c>dryRun</c>, grava tudo numa transação.
/// </summary>
public static class EncryptionKeyRotationRunner
{
    public static async Task<EncryptionKeyRotationReport> RunAsync(
        IEncryptedColumnStore store,
        EncryptionKeyRotator rotator,
        bool dryRun,
        CancellationToken cancellationToken = default)
    {
        var columnReports = new List<ColumnRotationReport>();
        var replacements = new List<ValueReplacement>();

        foreach (var column in await store.ListTextColumnsAsync(cancellationToken))
        {
            var embedded = await store.CountEmbeddedAsync(column, cancellationToken);
            var values = (await store.ReadEncryptedValuesAsync(column, cancellationToken))
                .Where(EncryptionKeyRotator.IsEncrypted)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (values.Count == 0 && embedded == 0)
            {
                continue;
            }

            int rotated = 0, alreadyNew = 0, failed = 0;
            foreach (var value in values)
            {
                var result = rotator.Rotate(value);
                switch (result.Outcome)
                {
                    case RotationOutcome.Rotated:
                        rotated++;
                        replacements.Add(new ValueReplacement(column, value, result.NewStoredValue!));
                        break;
                    case RotationOutcome.AlreadyNewKey:
                        alreadyNew++;
                        break;
                    default:
                        failed++;
                        break;
                }
            }

            columnReports.Add(new ColumnRotationReport(column, rotated, alreadyNew, failed, embedded));
        }

        var report = new EncryptionKeyRotationReport(columnReports, dryRun, Applied: false);
        if (dryRun || !report.IsSafe || replacements.Count == 0)
        {
            return report;
        }

        await store.ApplyAsync(replacements, cancellationToken);
        return report with { Applied = true };
    }
}
