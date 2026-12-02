using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Ofertio.Business.Integrations.Shopee;
using Ofertio.Business.Interfaces.Services;
using Ofertio.Core.Enums;
using Ofertio.Database;
using Ofertio.Database.Entity;

namespace Ofertio.Infrastructure.Services.LinkStrategies;

/// <summary>
/// <c>generateShortLink</c> da Shopee Affiliate Open API (GraphQL), assinado com o AppId/Secret gravados
/// (criptografados) na <c>MarketplaceAccount</c> Shopee do cliente dono da loja.
/// </summary>
public sealed class ShopeeAffiliateLinkClient : IShopeeAffiliateLinkClient
{
    public const string GenerateShortLinkMutation =
        "mutation($originUrl: String!, $subIds: [String]) { generateShortLink(input: { originUrl: $originUrl, subIds: $subIds }) { shortLink } }";

    private readonly HttpClient _httpClient;
    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ILogger<ShopeeAffiliateLinkClient> _logger;

    public ShopeeAffiliateLinkClient(
        HttpClient httpClient,
        IDbContextFactory<AppDbContext> dbContextFactory,
        ILogger<ShopeeAffiliateLinkClient> logger)
    {
        _httpClient = httpClient;
        _dbContextFactory = dbContextFactory;
        _logger = logger;
    }

    public async Task<ShopeeShortLinkResult> GenerateShortLinkAsync(
        IntegracaoLoja store,
        string originUrl,
        IEnumerable<string?> subIds,
        CancellationToken cancellationToken = default)
    {
        var credentials = await LoadCredentialsAsync(store, cancellationToken);
        if (credentials is null)
        {
            return ShopeeShortLinkResult.NoCredentials();
        }

        var payload = ShopeeAffiliateGraphQl.BuildPayload(
            GenerateShortLinkMutation,
            new { originUrl, subIds = ShopeeAffiliateGraphQl.SanitizeSubIds(subIds) });

        try
        {
            using var request = ShopeeAffiliateGraphQl.CreateRequest(credentials.Value.AppId, credentials.Value.Secret, payload);
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            var error = ShopeeAffiliateGraphQl.ReadError(body);
            if (!response.IsSuccessStatusCode || error is not null)
            {
                _logger.LogWarning(
                    "Shopee generateShortLink recusado. Status={Status} StoreId={StoreId} Erro={Erro}",
                    (int)response.StatusCode,
                    store.Id,
                    error ?? response.ReasonPhrase);
                return ShopeeShortLinkResult.Fail(error ?? $"HTTP {(int)response.StatusCode}");
            }

            var shortLink = ParseShortLink(body);
            return string.IsNullOrWhiteSpace(shortLink)
                ? ShopeeShortLinkResult.Fail("Shopee não devolveu shortLink.")
                : ShopeeShortLinkResult.Ok(shortLink);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _logger.LogWarning(ex, "Falha ao chamar generateShortLink da Shopee. StoreId={StoreId}", store.Id);
            return ShopeeShortLinkResult.Fail("API de afiliados da Shopee indisponível.");
        }
    }

    public static string? ParseShortLink(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("data", out var data)
               && data.ValueKind == JsonValueKind.Object
               && data.TryGetProperty("generateShortLink", out var result)
               && result.ValueKind == JsonValueKind.Object
               && result.TryGetProperty("shortLink", out var link)
               && link.ValueKind == JsonValueKind.String
            ? link.GetString()
            : null;
    }

    /// <summary>Só a conta do mesmo usuário e da mesma loja: usar outra conta desviaria a comissão.</summary>
    private async Task<(string AppId, string Secret)?> LoadCredentialsAsync(
        IntegracaoLoja store,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(store.ShopId) || store.UserId <= 0)
        {
            return null;
        }

        var userKey = store.UserId.ToString(CultureInfo.InvariantCulture);
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var account = await dbContext.MarketplaceAccounts.AsNoTracking()
            .Where(item => item.MarketplaceType == MarketplaceType.Shopee
                           && item.IsActive
                           && item.UserId == userKey
                           && item.ShopId == store.ShopId)
            .Select(item => new { item.AppKey, item.AppSecret })
            .FirstOrDefaultAsync(cancellationToken);

        return account is null
               || string.IsNullOrWhiteSpace(account.AppKey)
               || string.IsNullOrWhiteSpace(account.AppSecret)
            ? null
            : (account.AppKey.Trim(), account.AppSecret.Trim());
    }
}
