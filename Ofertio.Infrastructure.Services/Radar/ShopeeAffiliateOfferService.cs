using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ofertio.Business.Dto;
using Ofertio.Business.Integrations.Shopee;
using Ofertio.Business.Interfaces.Services;
using Ofertio.Business.Service.Radar;
using Ofertio.Core.Entities;
using Ofertio.Core.Enums;
using Ofertio.Database;

namespace Ofertio.Infrastructure.Services.Radar;

public sealed class ShopeeAffiliateOfferService : IShopeeAffiliateOfferService
{
    private readonly HttpClient _http;
    private readonly ShopeeIntegrationOptions _options;
    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ILogger<ShopeeAffiliateOfferService> _logger;

    public ShopeeAffiliateOfferService(
        HttpClient http,
        IOptions<ShopeeIntegrationOptions> options,
        IDbContextFactory<AppDbContext> dbContextFactory,
        ILogger<ShopeeAffiliateOfferService> logger)
    {
        _http = http;
        _options = options.Value;
        _dbContextFactory = dbContextFactory;
        _logger = logger;
    }

    public async Task<OfficialOfferSnapshotDto?> GetProductOfferAsync(
        int userId,
        string shopId,
        string itemId,
        CancellationToken cancellationToken = default)
    {
        if (!ShopeeAffiliateGraphQl.IsNumericId(shopId) || !ShopeeAffiliateGraphQl.IsNumericId(itemId))
        {
            return null;
        }

        var (appId, secret) = await ResolveCredentialsAsync(userId, cancellationToken);
        if (!OfficialCatalogSearchRules.HasRealAffiliateCredentials(appId, secret))
        {
            return null;
        }

        try
        {
            // IDs já validados como numéricos: seguros para o literal GraphQL (o schema usa Int64).
            var query =
                "{ productOfferV2(shopId: " + shopId.Trim() + ", itemId: " + itemId.Trim()
                + ") { nodes { productName priceMin commissionRate productStatus shopName imageUrl } } }";
            var jsonBody = ShopeeAffiliateGraphQl.BuildPayload(query);
            using var request = ShopeeAffiliateGraphQl.CreateRequest(appId!, secret!, jsonBody);
            using var response = await _http.SendAsync(request, cancellationToken);
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            var error = ShopeeAffiliateGraphQl.ReadError(json);
            if (!response.IsSuccessStatusCode || error is not null)
            {
                _logger.LogDebug("Shopee productOfferV2 falhou. Status={Status} Erro={Erro}", (int)response.StatusCode, error);
                return null;
            }

            return Parse(json);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Falha no productOfferV2. Shop={Shop} Item={Item}", shopId, itemId);
            return null;
        }
    }

    /// <summary>productOfferV2 por palavra-chave, com página e sortType (2 vendidos, 4 menor preço, 5 comissão).</summary>
    public static string BuildSearchQuery(string keyword, int limit, int page, int? sortType)
    {
        var escaped = OfficialCatalogSearchRules.EscapeGraphQl(keyword.Trim());
        var sort = sortType is >= 1 and <= 5 ? ", sortType: " + sortType.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
        return "{ productOfferV2(keyword: \"" + escaped + "\", page: " + Math.Max(1, page).ToString(System.Globalization.CultureInfo.InvariantCulture)
               + ", limit: " + limit.ToString(System.Globalization.CultureInfo.InvariantCulture) + sort
               + ") { nodes { itemId shopId productName priceMin productStatus imageUrl productLink shopName shopType commissionRate commission sales ratingStar priceDiscountRate } } }";
    }

    public async Task<OfficialCatalogChannelResult> SearchProductsAsync(
        int userId,
        string query,
        int limit = 20,
        int page = 1,
        int? sortType = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return OfficialCatalogChannelResult.Empty;
        }

        var (appId, secret) = await ResolveCredentialsAsync(userId, cancellationToken);
        if (!OfficialCatalogSearchRules.HasRealAffiliateCredentials(appId, secret))
        {
            return OfficialCatalogChannelResult.Unconfigured();
        }

        try
        {
            var gql = BuildSearchQuery(query, OfficialCatalogSearchRules.ClampLimit(limit), page, sortType);
            var jsonBody = ShopeeAffiliateGraphQl.BuildPayload(gql);
            using var request = ShopeeAffiliateGraphQl.CreateRequest(appId!, secret!, jsonBody);
            using var response = await _http.SendAsync(request, cancellationToken);
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            var error = ShopeeAffiliateGraphQl.ReadError(json);
            if (!response.IsSuccessStatusCode || error is not null)
            {
                _logger.LogDebug("Shopee productOfferV2 keyword falhou. Status={Status} Erro={Erro}", (int)response.StatusCode, error);
                return OfficialCatalogChannelResult.Empty;
            }

            return OfficialCatalogChannelResult.From(ParseSearch(json));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Falha na busca Shopee. Query={Query}", query);
            return OfficialCatalogChannelResult.Empty;
        }
    }

    public static OfficialOfferSnapshotDto? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("data", out var data)
            || !data.TryGetProperty("productOfferV2", out var offer)
            || !offer.TryGetProperty("nodes", out var nodes)
            || nodes.ValueKind != JsonValueKind.Array
            || nodes.GetArrayLength() == 0)
        {
            return null;
        }

        var node = nodes[0];
        var status = node.TryGetProperty("productStatus", out var st) ? st.GetString() : "active";
        var available = !string.Equals(status, "INACTIVE", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(status, "DELETED", StringComparison.OrdinalIgnoreCase);
        decimal? price = null;
        if (node.TryGetProperty("priceMin", out var priceEl))
        {
            if (priceEl.ValueKind == JsonValueKind.Number && priceEl.TryGetDecimal(out var numeric))
            {
                price = numeric;
            }
            else if (priceEl.ValueKind == JsonValueKind.String
                && decimal.TryParse(priceEl.GetString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
            {
                price = parsed;
            }
        }

        return new OfficialOfferSnapshotDto
        {
            IsAvailable = available,
            Status = LiveSearchRules.MapListingStatus(status, available),
            Price = price,
            ProductName = node.TryGetProperty("productName", out var name) ? name.GetString() : null,
            ImageUrl = node.TryGetProperty("imageUrl", out var image) && image.ValueKind == JsonValueKind.String ? image.GetString() : null,
            CouponCode = node.TryGetProperty("commissionRate", out _) ? null : null,
            Source = "Api",
            Platform = MarketplaceType.Shopee
        };
    }

    public static IReadOnlyList<OfficialCatalogProductDto> ParseSearch(string json)
    {
        var list = new List<OfficialCatalogProductDto>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("data", out var data)
            || !data.TryGetProperty("productOfferV2", out var offer)
            || !offer.TryGetProperty("nodes", out var nodes)
            || nodes.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (var node in nodes.EnumerateArray())
        {
            var shopId = ReadId(node, "shopId");
            var itemId = ReadId(node, "itemId");
            var link = node.TryGetProperty("productLink", out var linkEl) ? linkEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(link) && !string.IsNullOrWhiteSpace(shopId) && !string.IsNullOrWhiteSpace(itemId))
            {
                link = $"https://shopee.com.br/product/{shopId}/{itemId}";
            }

            if (string.IsNullOrWhiteSpace(link))
            {
                continue;
            }

            decimal? price = null;
            if (node.TryGetProperty("priceMin", out var priceEl))
            {
                if (priceEl.ValueKind == JsonValueKind.Number && priceEl.TryGetDecimal(out var numeric))
                {
                    price = numeric;
                }
                else if (priceEl.ValueKind == JsonValueKind.String
                    && decimal.TryParse(priceEl.GetString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                {
                    price = parsed;
                }
            }

            var commissionRate = ReadFlexibleDecimal(node, "commissionRate");
            var discountRate = ReadFlexibleDecimal(node, "priceDiscountRate");
            var shopTypes = ReadShopTypes(node);
            var sales = ReadFlexibleDecimal(node, "sales");
            var rating = ReadFlexibleDecimal(node, "ratingStar");
            list.Add(new OfficialCatalogProductDto
            {
                Platform = nameof(MarketplaceType.Shopee),
                PlatformType = MarketplaceType.Shopee,
                ProductId = string.IsNullOrWhiteSpace(shopId) ? itemId : $"{shopId}:{itemId}",
                ProductName = node.TryGetProperty("productName", out var name) ? name.GetString() : null,
                Price = price,
                OriginalPrice = price is > 0 && discountRate is > 0 and < 100
                    ? decimal.Round(price.Value / (1m - (discountRate.Value / 100m)), 2)
                    : null,
                ImageUrl = node.TryGetProperty("imageUrl", out var img) ? img.GetString() : null,
                SourceUrl = link,
                Source = "Api",
                CommissionPercent = commissionRate is > 0
                    ? decimal.Round(commissionRate.Value <= 1m ? commissionRate.Value * 100m : commissionRate.Value, 2)
                    : null,
                EstimatedCommission = ReadFlexibleDecimal(node, "commission") is decimal commission and > 0 ? decimal.Round(commission, 2) : null,
                CommissionSource = commissionRate is > 0 ? AffiliateCommissionRules.SourceShopeeApi : null,
                SoldQuantity = sales is > 0 ? (int)Math.Min(int.MaxValue, sales.Value) : null,
                RatingAverage = rating is > 0 ? decimal.Round(rating.Value, 1) : null,
                SellerName = node.TryGetProperty("shopName", out var shopName) && shopName.ValueKind == JsonValueKind.String
                    ? shopName.GetString()
                    : null,
                IsOfficialStore = shopTypes.Contains(1),
                SellerPowerStatus = shopTypes.Contains(2) || shopTypes.Contains(4) ? "preferred" : null
            });
        }

        return list;
    }

    private static decimal? ReadFlexibleDecimal(JsonElement node, string name)
    {
        if (!node.TryGetProperty(name, out var el))
        {
            return null;
        }

        if (el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out var numeric))
        {
            return numeric;
        }

        return el.ValueKind == JsonValueKind.String
            && decimal.TryParse(el.GetString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : null;
    }

    /// <summary>Shopee <c>shopType</c>: 1 = Shopee Mall (loja oficial), 2 = Indicado, 4 = Indicado+.</summary>
    private static IReadOnlyList<int> ReadShopTypes(JsonElement node)
    {
        if (!node.TryGetProperty("shopType", out var el))
        {
            return [];
        }

        List<JsonElement> source = el.ValueKind == JsonValueKind.Array ? el.EnumerateArray().ToList() : [el];
        return source
            .Where(value => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _))
            .Select(value => value.GetInt32())
            .ToList();
    }

    private async Task<MarketplaceAccount?> LoadShopeeAccountAsync(int userId, CancellationToken cancellationToken)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await dbContext.MarketplaceAccounts.AsNoTracking()
            .Where(item => item.IsActive && item.MarketplaceType == MarketplaceType.Shopee
                && item.UserId == userId.ToString() && item.AppKey != null && item.AppSecret != null)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static string? ReadId(JsonElement node, string name)
    {
        if (!node.TryGetProperty(name, out var el))
        {
            return null;
        }

        return el.ValueKind == JsonValueKind.Number ? el.GetRawText() : el.GetString();
    }

    /// <summary>Credencial do próprio usuário (conta Shopee conectada) primeiro; senão a global do cofre Master.</summary>
    private async Task<(string? AppId, string? Secret)> ResolveCredentialsAsync(int userId, CancellationToken cancellationToken)
    {
        var account = await LoadShopeeAccountAsync(userId, cancellationToken);
        if (OfficialCatalogSearchRules.HasRealAffiliateCredentials(account?.AppKey, account?.AppSecret))
        {
            return (account!.AppKey!.Trim(), account.AppSecret!.Trim());
        }

        return (_options.ResolveAffiliateAppId(), _options.ResolveAffiliateSecret());
    }
}
