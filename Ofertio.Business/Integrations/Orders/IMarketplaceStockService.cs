using Ofertio.Core.Enums;

namespace Ofertio.Business.Integrations.Orders;

public interface IMarketplaceStockService
{
    Task<bool> UpdatePlatformStockAsync(
        string shopId,
        string externalSkuId,
        int newQuantity,
        MarketplaceType type,
        CancellationToken cancellationToken = default);

    Task<int?> DeductLocalStockAsync(
        string shopId,
        string externalSkuId,
        int quantity,
        MarketplaceType type,
        CancellationToken cancellationToken = default);

    /// <summary>Devolve ao estoque local (pedido cancelado depois da baixa). Nulo quando o produto não está vinculado.</summary>
    Task<int?> RestoreLocalStockAsync(
        string shopId,
        string externalSkuId,
        int quantity,
        MarketplaceType type,
        CancellationToken cancellationToken = default);
}
