using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ofertio.Business.Integrations.Auth;
using Ofertio.Business.Integrations.Orders;
using Ofertio.Business.Integrations.Shopee;
using Ofertio.Business.Integrations.Shopee.Payloads;
using Ofertio.Business.Integrations.TikTokShop;
using Ofertio.Business.Integrations.TikTokShop.Payloads;
using Ofertio.Business.Interfaces.Repositories;
using Ofertio.Core.Enums;

namespace Ofertio.Infrastructure.Services.Integrations.Orders;

public class MarketplaceStockService : IMarketplaceStockService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IProductRepository _productRepository;
    private readonly IMarketplaceAuthService _authService;
    private readonly IMarketplaceSignatureService _signatureService;
    private readonly IShopeeIntegrationClient _shopeeClient;
    private readonly ITikTokShopIntegrationClient _tikTokClient;
    private readonly ShopeeIntegrationOptions _shopeeOptions;
    private readonly TikTokShopIntegrationOptions _tikTokOptions;
    private readonly StockConcurrencyGate _stockGate;
    private readonly ILogger<MarketplaceStockService> _logger;

    public MarketplaceStockService(
        IProductRepository productRepository,
        IMarketplaceAuthService authService,
        IMarketplaceSignatureService signatureService,
        IShopeeIntegrationClient shopeeClient,
        ITikTokShopIntegrationClient tikTokClient,
        IOptions<ShopeeIntegrationOptions> shopeeOptions,
        IOptions<TikTokShopIntegrationOptions> tikTokOptions,
        StockConcurrencyGate stockGate,
        ILogger<MarketplaceStockService> logger)
    {
        _productRepository = productRepository;
        _authService = authService;
        _signatureService = signatureService;
        _shopeeClient = shopeeClient;
        _tikTokClient = tikTokClient;
        _shopeeOptions = shopeeOptions.Value;
        _tikTokOptions = tikTokOptions.Value;
        _stockGate = stockGate;
        _logger = logger;
    }

    public Task<int?> DeductLocalStockAsync(
        string shopId,
        string externalSkuId,
        int quantity,
        MarketplaceType type,
        CancellationToken cancellationToken = default)
    {
        var key = $"{type}:{shopId}:{externalSkuId}";
        return _stockGate.RunAsync(key, async () =>
        {
            var product = await _productRepository.GetByMarketplaceSkuAsync(shopId, type, externalSkuId);
            if (product is null)
            {
                _logger.LogWarning(
                    "Produto não vinculado para baixa de estoque. Shop={ShopId}, SKU={Sku}, Marketplace={Marketplace}",
                    shopId, externalSkuId, type);
                return (int?)null;
            }

            var newStock = await _productRepository.AdjustStockAsync(product.Id, -quantity, cancellationToken);
            return newStock >= 0 ? newStock : null;
        });
    }

    public Task<int?> RestoreLocalStockAsync(
        string shopId,
        string externalSkuId,
        int quantity,
        MarketplaceType type,
        CancellationToken cancellationToken = default)
    {
        var key = $"{type}:{shopId}:{externalSkuId}";
        return _stockGate.RunAsync(key, async () =>
        {
            var product = await _productRepository.GetByMarketplaceSkuAsync(shopId, type, externalSkuId);
            if (product is null)
            {
                return (int?)null;
            }

            return await _productRepository.AdjustStockAsync(product.Id, quantity, cancellationToken);
        });
    }

    public Task<bool> UpdatePlatformStockAsync(
        string shopId,
        string externalSkuId,
        int newQuantity,
        MarketplaceType type,
        CancellationToken cancellationToken = default)
    {
        var key = $"{type}:{shopId}:{externalSkuId}:push";
        return _stockGate.RunAsync(key, () => type switch
        {
            MarketplaceType.Shopee => PushShopeeStockAsync(shopId, externalSkuId, newQuantity, cancellationToken),
            MarketplaceType.TikTokShop => PushTikTokStockAsync(shopId, externalSkuId, newQuantity, cancellationToken),
            _ => Task.FromResult(false)
        });
    }

    private async Task<bool> PushShopeeStockAsync(
        string shopId,
        string externalSkuId,
        int newQuantity,
        CancellationToken cancellationToken)
    {
        var product = await _productRepository.GetByMarketplaceSkuAsync(shopId, MarketplaceType.Shopee, externalSkuId);
        if (product is null || string.IsNullOrWhiteSpace(product.ExternalProductId))
        {
            return false;
        }

        if (!TryResolveShopeeItemAndModel(product.ExternalProductId, product.SkuCode, out var itemId, out var modelId))
        {
            _logger.LogWarning("Produto {ProductId} sem item_id Shopee válido; estoque não enviado.", product.Id);
            return false;
        }

        var accessToken = await _authService.GetValidTokenAsync(shopId, MarketplaceType.Shopee, cancellationToken);
        var body = new ShopeeUpdateStockRequestPayload
        {
            ItemId = itemId,
            StockList =
            [
                new ShopeeStockUpdateEntry
                {
                    ModelId = modelId,
                    SellerStock =
                    [
                        // location_id só para vendedor com vários armazéns; vazio a Shopee pode recusar.
                        new ShopeeSellerStockUpdate { LocationId = null, Stock = newQuantity }
                    ]
                }
            ]
        };

        var bodyJson = JsonSerializer.Serialize(body, JsonOptions);
        var url = BuildShopeeSignedUrl(_shopeeOptions.UpdateStockPath, shopId, accessToken);
        using var content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
        using var response = await _shopeeClient.PostAsync(url, content, cancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        var failure = ReadShopeeStockFailure(responseBody);
        if (!response.IsSuccessStatusCode || failure is not null)
        {
            _logger.LogWarning(
                "Shopee update_stock recusado. Shop={ShopId} Item={ItemId} Model={ModelId} Status={Status} Erro={Erro}",
                shopId, itemId, modelId, (int)response.StatusCode, failure);
            return false;
        }

        return true;
    }

    /// <summary>
    /// item_id e model_id para o update_stock. Formato novo: ExternalProductId "itemId-modelId" (variação).
    /// Produto antigo só com itemId: model_id vem do SKU apenas quando ele é o SKU gerado "itemId-modelId";
    /// SKU do vendedor (ex.: CAMISA-P, ABC-123) não carrega model_id e vira item sem variação (model_id 0).
    /// </summary>
    public static bool TryResolveShopeeItemAndModel(string? externalProductId, string? skuCode, out long itemId, out long modelId)
    {
        itemId = 0;
        modelId = 0;
        if (string.IsNullOrWhiteSpace(externalProductId))
        {
            return false;
        }

        var parts = externalProductId.Trim().Split('-', 2);
        if (!long.TryParse(parts[0], out itemId))
        {
            return false;
        }

        if (parts.Length == 2 && long.TryParse(parts[1], out var fromExternal))
        {
            modelId = fromExternal;
            return true;
        }

        var generatedPrefix = $"{itemId}-";
        if (skuCode?.StartsWith(generatedPrefix, StringComparison.Ordinal) == true
            && long.TryParse(skuCode[generatedPrefix.Length..], out var fromSku))
        {
            modelId = fromSku;
        }

        return true;
    }

    /// <summary>A Shopee responde HTTP 200 com <c>error</c> ou com itens em <c>failure_list</c>.</summary>
    public static string? ReadShopeeStockFailure(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(error.GetString()))
            {
                var message = root.TryGetProperty("message", out var msg) ? msg.GetString() : null;
                return $"{error.GetString()}: {message}";
            }

            if (root.TryGetProperty("response", out var response) && response.ValueKind == JsonValueKind.Object
                && response.TryGetProperty("failure_list", out var failures) && failures.ValueKind == JsonValueKind.Array
                && failures.GetArrayLength() > 0)
            {
                var first = failures[0];
                return first.TryGetProperty("failed_reason", out var reason) ? reason.GetString() : first.GetRawText();
            }

            return null;
        }
        catch (JsonException)
        {
            return "Resposta inválida da Shopee.";
        }
    }

    private async Task<bool> PushTikTokStockAsync(
        string shopId,
        string externalSkuId,
        int newQuantity,
        CancellationToken cancellationToken)
    {
        var accessToken = await _authService.GetValidTokenAsync(shopId, MarketplaceType.TikTokShop, cancellationToken);
        var relativePath = _tikTokOptions.UpdateStocksPath.TrimStart('/');
        var apiPath = relativePath.StartsWith("api/", StringComparison.OrdinalIgnoreCase)
            ? "/" + relativePath
            : "/" + relativePath;

        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var body = new TikTokShopUpdateStocksRequestPayload
        {
            Skus =
            [
                new TikTokShopStockUpdateSku
                {
                    SkuId = externalSkuId,
                    Inventory =
                    [
                        new TikTokShopSkuInventory { Quantity = newQuantity, AvailableStock = newQuantity }
                    ]
                }
            ]
        };

        var bodyJson = JsonSerializer.Serialize(body, JsonOptions);
        var sign = _signatureService.GenerateTikTokShopSign(
            _tikTokOptions.AppKey,
            _tikTokOptions.AppSecret,
            apiPath,
            timestamp,
            bodyJson,
            new Dictionary<string, string?> { ["shop_id"] = shopId });

        var url = AppendQuery(relativePath, new Dictionary<string, string?>
        {
            ["app_key"] = _tikTokOptions.AppKey,
            ["timestamp"] = timestamp.ToString(),
            ["sign"] = sign,
            ["access_token"] = accessToken,
            ["shop_id"] = shopId
        });

        using var content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
        using var response = await _tikTokClient.PostAsync(url, content, cancellationToken);
        return response.IsSuccessStatusCode;
    }

    private string BuildShopeeSignedUrl(string relativePath, string shopId, string accessToken)
    {
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var apiPath = NormalizeShopeePath(relativePath);
        var sign = _signatureService.GenerateShopeeSign(
            _shopeeOptions.PartnerId,
            _shopeeOptions.PartnerKey,
            apiPath,
            timestamp,
            accessToken,
            shopId);

        return AppendQuery(relativePath.TrimStart('/'), new Dictionary<string, string?>
        {
            ["partner_id"] = _shopeeOptions.PartnerId,
            ["timestamp"] = timestamp.ToString(),
            ["sign"] = sign,
            ["access_token"] = accessToken,
            ["shop_id"] = shopId
        });
    }

    private static string NormalizeShopeePath(string relativePath)
    {
        var path = relativePath.Trim();
        return path.StartsWith("api/v2/", StringComparison.OrdinalIgnoreCase)
            ? "/" + path
            : "/api/v2/" + path.TrimStart('/');
    }

    private static string AppendQuery(string basePath, Dictionary<string, string?> query)
    {
        var separator = basePath.Contains('?') ? '&' : '?';
        var pairs = query
            .Where(kv => !string.IsNullOrWhiteSpace(kv.Value))
            .Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value!)}");

        return $"{basePath}{separator}{string.Join('&', pairs)}";
    }
}
