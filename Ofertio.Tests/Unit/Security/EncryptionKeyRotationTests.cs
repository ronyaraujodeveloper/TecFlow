using System.Security.Cryptography;
using Ofertio.Infrastructure.Security;
using Ofertio.Infrastructure.Security.KeyRotation;

namespace Ofertio.Tests.Unit.Security;

/// <summary>Auditoria A3 / roteiro C5: troca da Encryption:Key sem perder os dados cifrados.</summary>
public class EncryptionKeyRotationTests
{
    private static readonly string OldKey = NewKey();
    private static readonly string NewKeyValue = NewKey();
    private static readonly string OtherKey = NewKey();

    private static readonly EncryptedColumn PasswordColumn = new("dbo", "Usuarios", "PasswordHash");
    private static readonly EncryptedColumn VaultColumn = new("dbo", "SystemSettings", "Value");

    [Theory]
    [InlineData("$2a$11$hash.bcrypt.de.exemplo")]
    [InlineData("token-com-acentuação-e-emoji-🚀")]
    [InlineData("x")]
    public void Rotate_ValorDaChaveAntiga_AbreComAChaveNova(string plainText)
    {
        var stored = new DataEncryptionService(OldKey).Encrypt(plainText);

        var result = new EncryptionKeyRotator(OldKey, NewKeyValue).Rotate(stored);

        Assert.Equal(RotationOutcome.Rotated, result.Outcome);
        Assert.StartsWith("ENC1:", result.NewStoredValue);
        Assert.Equal(plainText, new DataEncryptionService(NewKeyValue).Decrypt(result.NewStoredValue!));
    }

    [Fact]
    public void Rotate_ValorJaComAChaveNova_NaoRecifra()
    {
        var stored = new DataEncryptionService(NewKeyValue).Encrypt("segredo");

        var result = new EncryptionKeyRotator(OldKey, NewKeyValue).Rotate(stored);

        Assert.Equal(RotationOutcome.AlreadyNewKey, result.Outcome);
        Assert.Null(result.NewStoredValue);
    }

    [Fact]
    public void Rotate_ValorDeOutraChave_Falha()
    {
        var stored = new DataEncryptionService(OtherKey).Encrypt("segredo com tamanho de alguns blocos AES");

        var result = new EncryptionKeyRotator(OldKey, NewKeyValue).Rotate(stored);

        Assert.Equal(RotationOutcome.Failed, result.Outcome);
    }

    [Theory]
    [InlineData("ENC1:não-é-base64")]
    [InlineData("ENC1:AAAA")]
    public void Rotate_ValorCorrompido_Falha(string stored)
    {
        Assert.Equal(RotationOutcome.Failed, new EncryptionKeyRotator(OldKey, NewKeyValue).Rotate(stored).Outcome);
    }

    [Fact]
    public void Construtor_ChavesIguais_Recusa()
    {
        Assert.Throws<InvalidOperationException>(() => new EncryptionKeyRotator(OldKey, OldKey));
    }

    [Theory]
    [InlineData("")]
    [InlineData("não-é-base64")]
    [InlineData("AAAA")]
    public void Construtor_ChaveNovaInvalida_Recusa(string newKey)
    {
        Assert.Throws<InvalidOperationException>(() => new EncryptionKeyRotator(OldKey, newKey));
    }

    [Fact]
    public async Task Run_DryRun_ContaMasNaoGrava()
    {
        var store = StoreWith(OldKey, "a", "b");
        var before = store.Snapshot();

        var report = await EncryptionKeyRotationRunner.RunAsync(store, Rotator(), dryRun: true);

        Assert.True(report.IsSafe);
        Assert.False(report.Applied);
        Assert.Equal(2, report.Rotated);
        Assert.Equal(before, store.Snapshot());
    }

    [Fact]
    public async Task Run_SemDryRun_RecifraTodasAsColunas()
    {
        var store = StoreWith(OldKey, "senha-1", "senha-2");
        store.Add(VaultColumn, new DataEncryptionService(OldKey).Encrypt("smtp-password"));
        store.Add(VaultColumn, "valor em texto puro");

        var report = await EncryptionKeyRotationRunner.RunAsync(store, Rotator(), dryRun: false);

        Assert.True(report.Applied);
        Assert.Equal(3, report.Rotated);
        var newService = new DataEncryptionService(NewKeyValue);
        Assert.Equal(
            ["senha-1", "senha-2"],
            store.Values(PasswordColumn).Select(newService.Decrypt).Order().ToArray());
        Assert.Contains("smtp-password", store.Values(VaultColumn).Select(newService.Decrypt));
        Assert.Contains("valor em texto puro", store.Values(VaultColumn));
    }

    [Fact]
    public async Task Run_UmValorQueNaoAbre_NaoGravaNada()
    {
        var store = StoreWith(OldKey, "a", "b");
        store.Add(VaultColumn, new DataEncryptionService(OtherKey).Encrypt("de outra chave"));
        var before = store.Snapshot();

        var report = await EncryptionKeyRotationRunner.RunAsync(store, Rotator(), dryRun: false);

        Assert.False(report.IsSafe);
        Assert.False(report.Applied);
        Assert.Equal(1, report.Failed);
        Assert.Equal(before, store.Snapshot());
    }

    [Fact]
    public async Task Run_ValorEmbutidoEmTexto_NaoGravaNada()
    {
        var store = StoreWith(OldKey, "a");
        var cipher = new DataEncryptionService(OldKey).Encrypt("token");
        store.Add(VaultColumn, $"{{\"token\":\"{cipher}\"}}");
        var before = store.Snapshot();

        var report = await EncryptionKeyRotationRunner.RunAsync(store, Rotator(), dryRun: false);

        Assert.Equal(1, report.Embedded);
        Assert.False(report.Applied);
        Assert.Equal(before, store.Snapshot());
    }

    [Fact]
    public async Task Run_RodadaRepetida_NaoMexeEmNada()
    {
        var store = StoreWith(OldKey, "a", "b");
        await EncryptionKeyRotationRunner.RunAsync(store, Rotator(), dryRun: false);
        var afterFirst = store.Snapshot();

        var second = await EncryptionKeyRotationRunner.RunAsync(store, Rotator(), dryRun: false);

        Assert.True(second.IsSafe);
        Assert.False(second.Applied);
        Assert.Equal(2, second.AlreadyNewKey);
        Assert.Equal(afterFirst, store.Snapshot());
    }

    [Fact]
    public async Task Run_FalhaNaGravacao_PropagaEMantemOsValores()
    {
        var store = StoreWith(OldKey, "a", "b");
        store.FailOnApply = true;
        var before = store.Snapshot();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => EncryptionKeyRotationRunner.RunAsync(store, Rotator(), dryRun: false));

        Assert.Equal(before, store.Snapshot());
    }

    private static EncryptionKeyRotator Rotator() => new(OldKey, NewKeyValue);

    private static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private static FakeEncryptedColumnStore StoreWith(string key, params string[] plainTexts)
    {
        var store = new FakeEncryptedColumnStore();
        var service = new DataEncryptionService(key);
        foreach (var plainText in plainTexts)
        {
            store.Add(PasswordColumn, service.Encrypt(plainText));
        }

        return store;
    }

    /// <summary>Banco em memória: o ApplyAsync só troca os valores se todas as linhas existirem (como a transação real).</summary>
    private sealed class FakeEncryptedColumnStore : IEncryptedColumnStore
    {
        private readonly Dictionary<EncryptedColumn, List<string>> _rows = new();

        public bool FailOnApply { get; set; }

        public void Add(EncryptedColumn column, string value)
        {
            if (!_rows.TryGetValue(column, out var values))
            {
                _rows[column] = values = [];
            }

            values.Add(value);
        }

        public IReadOnlyList<string> Values(EncryptedColumn column) => _rows[column];

        public string Snapshot() => string.Join("|", _rows.SelectMany(pair => pair.Value.Select(value => $"{pair.Key}={value}")));

        public Task<IReadOnlyList<EncryptedColumn>> ListTextColumnsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<EncryptedColumn>>(_rows.Keys.ToList());

        public Task<IReadOnlyList<string>> ReadEncryptedValuesAsync(EncryptedColumn column, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>(_rows[column].Where(value => value.StartsWith("ENC1:", StringComparison.Ordinal)).ToList());

        public Task<int> CountEmbeddedAsync(EncryptedColumn column, CancellationToken cancellationToken) =>
            Task.FromResult(_rows[column].Count(value => value.Contains("ENC1:") && !value.StartsWith("ENC1:", StringComparison.Ordinal)));

        public Task ApplyAsync(IReadOnlyList<ValueReplacement> replacements, CancellationToken cancellationToken)
        {
            var copy = _rows.ToDictionary(pair => pair.Key, pair => pair.Value.ToList());
            foreach (var replacement in replacements)
            {
                if (FailOnApply)
                {
                    throw new InvalidOperationException("falha simulada no meio da transação");
                }

                var values = copy[replacement.Column];
                var index = values.IndexOf(replacement.OldValue);
                if (index < 0)
                {
                    throw new InvalidOperationException("valor mudou");
                }

                values[index] = replacement.NewValue;
            }

            foreach (var pair in copy)
            {
                _rows[pair.Key] = pair.Value;
            }

            return Task.CompletedTask;
        }
    }
}
