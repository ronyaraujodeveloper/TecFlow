using Ofertio.Core.Abstractions;
using Ofertio.Core.Enums;

namespace Ofertio.Core.Entities;

/// <summary>
/// Venda atribuída a um link do Ofertio, importada do relatório oficial do marketplace (Shopee: conversionReport).
/// Uma linha por pedido de cada conversão; o <see cref="LinkGroupId"/> vem dos subIds gravados no link.
/// </summary>
public class AffiliateConversion : BaseEntity, ITenantScopedEntity
{
    public Guid TenantId { get; set; }

    public int UserId { get; set; }

    public MarketplaceType MarketplaceType { get; set; }

    /// <summary>Conta de afiliado (MarketplaceAccount) dona do AppId que gerou a venda.</summary>
    public int MarketplaceAccountId { get; set; }

    /// <summary>Grupo do link do Ofertio (subId <c>g{LinkGroupId}</c>); nulo para venda de link criado fora do Ofertio.</summary>
    public Guid? LinkGroupId { get; set; }

    /// <summary>Link curto exato (loja + grupo) quando encontrado.</summary>
    public Guid? AffiliateLinkId { get; set; }

    public string ConversionId { get; set; } = string.Empty;

    public string OrderId { get; set; } = string.Empty;

    /// <summary>UNPAID, PENDING, COMPLETED ou CANCELLED.</summary>
    public string OrderStatus { get; set; } = string.Empty;

    public decimal OrderAmount { get; set; }

    public decimal Commission { get; set; }

    public string? UtmContent { get; set; }

    public DateTime PurchaseTimeUtc { get; set; }
}
