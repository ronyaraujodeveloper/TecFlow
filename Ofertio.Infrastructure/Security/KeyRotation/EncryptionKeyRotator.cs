using System.Security.Cryptography;
using System.Text;
using Ofertio.Util.Security;

namespace Ofertio.Infrastructure.Security.KeyRotation;

public enum RotationOutcome
{
    /// <summary>Abriu com a chave antiga e foi cifrado de novo com a nova.</summary>
    Rotated,

    /// <summary>Já está com a chave nova (ex.: rodada repetida); nada a gravar.</summary>
    AlreadyNewKey,

    /// <summary>Não abre com nenhuma das duas chaves: a troca não pode seguir.</summary>
    Failed,
}

public readonly record struct RotatedValue(RotationOutcome Outcome, string? NewStoredValue);

/// <summary>
/// Troca a chave AES-256 dos valores "ENC1:" (mesmo formato de <see cref="DataEncryptionService"/>).
/// O AES-CBC não tem MAC: com a chave errada, o padding às vezes "passa" e devolve lixo.
/// Por isso o texto aberto também precisa ser UTF-8 válido, o que torna o falso positivo desprezível.
/// </summary>
public sealed class EncryptionKeyRotator
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly byte[] _oldKey;
    private readonly byte[] _newKey;

    public EncryptionKeyRotator(string oldBase64Key, string newBase64Key)
    {
        _oldKey = ParseKey(oldBase64Key, "antiga");
        _newKey = ParseKey(newBase64Key, "nova");

        if (CryptographicOperations.FixedTimeEquals(_oldKey, _newKey))
        {
            throw new InvalidOperationException("A chave nova é igual à antiga.");
        }
    }

    public static bool IsEncrypted(string? storedValue) =>
        storedValue is not null && storedValue.StartsWith(AesEncryptionService.CipherPrefix, StringComparison.Ordinal);

    public RotatedValue Rotate(string storedValue)
    {
        if (TryDecrypt(storedValue, _oldKey, out var plainText))
        {
            return new RotatedValue(RotationOutcome.Rotated, Encrypt(plainText, _newKey));
        }

        return TryDecrypt(storedValue, _newKey, out _)
            ? new RotatedValue(RotationOutcome.AlreadyNewKey, null)
            : new RotatedValue(RotationOutcome.Failed, null);
    }

    private static byte[] ParseKey(string base64Key, string label)
    {
        if (string.IsNullOrWhiteSpace(base64Key))
        {
            throw new InvalidOperationException($"Chave {label} não informada.");
        }

        byte[] key;
        try
        {
            key = Convert.FromBase64String(base64Key.Trim());
        }
        catch (FormatException)
        {
            throw new InvalidOperationException($"Chave {label} não está em Base64.");
        }

        if (key.Length != 32)
        {
            throw new InvalidOperationException($"Chave {label} deve decodificar para exatamente 32 bytes (AES-256).");
        }

        return key;
    }

    private static bool TryDecrypt(string storedValue, byte[] key, out string plainText)
    {
        plainText = string.Empty;
        if (!IsEncrypted(storedValue))
        {
            return false;
        }

        try
        {
            var payload = Convert.FromBase64String(storedValue[AesEncryptionService.CipherPrefix.Length..]);
            if (payload.Length < 32 || payload.Length % 16 != 0)
            {
                return false;
            }

            using var aes = Aes.Create();
            aes.Key = key;
            aes.IV = payload.AsSpan(0, 16).ToArray();
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            using var decryptor = aes.CreateDecryptor();
            var plainBytes = decryptor.TransformFinalBlock(payload, 16, payload.Length - 16);
            plainText = StrictUtf8.GetString(plainBytes);
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            return false;
        }
    }

    private static string Encrypt(string plainText, byte[] key)
    {
        var plainBytes = Encoding.UTF8.GetBytes(plainText);
        var iv = RandomNumberGenerator.GetBytes(16);
        using var aes = Aes.Create();
        aes.Key = key;
        aes.IV = iv;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        using var encryptor = aes.CreateEncryptor();
        var encrypted = encryptor.TransformFinalBlock(plainBytes, 0, plainBytes.Length);
        var payload = new byte[iv.Length + encrypted.Length];
        Buffer.BlockCopy(iv, 0, payload, 0, iv.Length);
        Buffer.BlockCopy(encrypted, 0, payload, iv.Length, encrypted.Length);
        return AesEncryptionService.CipherPrefix + Convert.ToBase64String(payload);
    }
}
