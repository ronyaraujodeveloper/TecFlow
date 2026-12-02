using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Ofertio.Business.Integrations.Shopee;

/// <summary>
/// Requisições assinadas para a Shopee Affiliate Open API (endpoint único GraphQL).
/// Especificação oficial: header <c>Authorization: SHA256 Credential={AppId}, Timestamp={ts}, Signature={sig}</c>,
/// com <c>sig = sha256_hex(AppId + Timestamp + Payload + Secret)</c> (SHA256 simples, não HMAC).
/// </summary>
public static class ShopeeAffiliateGraphQl
{
    public const string RelativePath = "graphql";
    public const string DefaultBaseUrl = "https://open-api.affiliate.shopee.com.br";

    /// <summary>Limite oficial de subIds por link curto.</summary>
    public const int MaxSubIds = 5;

    public static string BuildAuthorization(string appId, string secret, long timestamp, string payload)
    {
        var ts = timestamp.ToString(CultureInfo.InvariantCulture);
        var raw = appId + ts + payload + secret;
        var signature = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
        return $"SHA256 Credential={appId}, Timestamp={ts}, Signature={signature}";
    }

    /// <summary>Serializa query + variables uma única vez: o mesmo texto vai no corpo e na assinatura.</summary>
    public static string BuildPayload(string query, object? variables = null) =>
        variables is null
            ? JsonSerializer.Serialize(new { query })
            : JsonSerializer.Serialize(new { query, variables });

    public static HttpRequestMessage CreateRequest(
        string appId,
        string secret,
        string payload,
        long? timestamp = null,
        string? absoluteUrl = null)
    {
        var ts = timestamp ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var request = new HttpRequestMessage(HttpMethod.Post, absoluteUrl ?? RelativePath)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        request.Headers.TryAddWithoutValidation("Authorization", BuildAuthorization(appId, secret, ts, payload));
        return request;
    }

    /// <summary>Primeira mensagem de <c>errors[]</c> (a Shopee responde HTTP 200 com erro no corpo).</summary>
    public static string? ReadError(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("errors", out var errors)
                || errors.ValueKind != JsonValueKind.Array
                || errors.GetArrayLength() == 0)
            {
                return null;
            }

            var first = errors[0];
            var message = first.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String
                ? msg.GetString()
                : first.GetRawText();
            if (first.TryGetProperty("extensions", out var ext)
                && ext.ValueKind == JsonValueKind.Object
                && ext.TryGetProperty("code", out var code))
            {
                message = $"{code.GetRawText()}: {message}";
            }

            return message;
        }
        catch (JsonException)
        {
            return "Resposta inválida da Shopee.";
        }
    }

    /// <summary>
    /// SubIds aceitos pela Shopee: só letras e números. Remove o resto, descarta vazios e duplicados,
    /// corta em 50 caracteres e limita a <see cref="MaxSubIds"/>.
    /// </summary>
    public static IReadOnlyList<string> SanitizeSubIds(IEnumerable<string?> values)
    {
        var result = new List<string>();
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            var clean = new string(value.Where(char.IsAsciiLetterOrDigit).ToArray());
            if (clean.Length > 50)
            {
                clean = clean[..50];
            }

            if (clean.Length == 0 || result.Contains(clean, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            result.Add(clean);
            if (result.Count == MaxSubIds)
            {
                break;
            }
        }

        return result;
    }

    public static bool IsNumericId(string? value) =>
        !string.IsNullOrWhiteSpace(value) && long.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out _);
}
