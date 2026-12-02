using Ofertio.Core.Entities;
using Ofertio.Core.Enums;

namespace Ofertio.Business.Interfaces.Repositories;

public interface IMarketplaceOrderRepository
{
    Task<bool> ExistsAsync(string externalOrderId, string shopId, MarketplaceType marketplaceType);

    Task<MarketplaceOrder?> GetByExternalIdAsync(
        string externalOrderId,
        string shopId,
        MarketplaceType marketplaceType);

    Task<MarketplaceOrder> CreateAsync(MarketplaceOrder order);

    /// <summary>Grava mudança de status / baixa de estoque de um pedido já existente.</summary>
    Task UpdateAsync(MarketplaceOrder order);

    Task<IReadOnlyList<MarketplaceOrder>> ListConsolidatedForCurrentTenantAsync();

    Task<IReadOnlyList<MarketplaceOrder>> ListForShopAsync(string shopId);
}
