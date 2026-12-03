using Microsoft.Extensions.Logging;
using Ofertio.Business.Dto;
using Ofertio.Business.Interfaces.Services;
using Ofertio.Database.Entity;
using Ofertio.Infrastructure.Services.LinkStrategies;

namespace Ofertio.Infrastructure.Services.Service.ExternalServices;

/// <summary>
/// Reserva oficial de nome/preço/imagem quando o scrape da página falha: <c>productOfferV2</c> da Affiliate Open API,
/// que vale para produto de qualquer loja (o antigo get_item_base_info da Partner API só via itens da própria loja).
/// Usa a credencial de afiliado do dono da loja e, sem ela, a global do cofre.
/// </summary>
public sealed class ShopeeService : IShopeeService
{
    private readonly IShopeeAffiliateOfferService _offerService;
    private readonly ILogger<ShopeeService> _logger;

    public ShopeeService(IShopeeAffiliateOfferService offerService, ILogger<ShopeeService> logger)
    {
        _offerService = offerService;
        _logger = logger;
    }

    public async Task<ProductMetadataDto?> TryGetAffiliateItemDetailsAsync(
        string productUrl,
        IntegracaoLoja store,
        CancellationToken cancellationToken = default)
    {
        if (!ProductMetadataService.TryParseShopeeItemIds(productUrl, out var shopId, out var itemId))
        {
            return null;
        }

        var offer = await _offerService.GetProductOfferAsync(store.UserId, shopId, itemId, cancellationToken);
        if (offer is null)
        {
            _logger.LogInformation("productOfferV2 sem dados para Shop={ShopId} Item={ItemId}.", shopId, itemId);
            return null;
        }

        var name = ProductMetadataService.NormalizePersistedProductName(offer.ProductName);
        if (name is null && offer.Price is not > 0 && string.IsNullOrWhiteSpace(offer.ImageUrl))
        {
            return null;
        }

        return new ProductMetadataDto
        {
            ProductName = name,
            ProductPrice = offer.Price is > 0 ? decimal.Round(offer.Price.Value, 2, MidpointRounding.AwayFromZero) : null,
            ProductImageUrl = offer.ImageUrl
        };
    }
}
