using Ofertio.Business.Dto;
using Ofertio.Core.Entities;
using Ofertio.Core.Enums;
using Ofertio.Database.Filter;

namespace Ofertio.Business.Interfaces.Services;

public interface IMercadoLivreApiService
{
    Task<OfficialOfferSnapshotDto?> GetItemAsync(
        int userId,
        string itemId,
        CancellationToken cancellationToken = default);

    Task<OfficialCatalogChannelResult> SearchProductsAsync(
        int userId,
        string query,
        int limit = 20,
        string? trackingId = null,
        CancellationToken cancellationToken = default);

    Task<OfficialCatalogChannelResult> SearchCatalogAsync(
        int userId,
        MercadoLivreCatalogSearchRequest request,
        CancellationToken cancellationToken = default);
}

public interface IShopeeAffiliateOfferService
{
    Task<OfficialOfferSnapshotDto?> GetProductOfferAsync(
        int userId,
        string shopId,
        string itemId,
        CancellationToken cancellationToken = default);

    /// <param name="page">Página da Shopee (começa em 1).</param>
    /// <param name="sortType">sortType do productOfferV2 (2 vendidos, 4 menor preço, 5 comissão); nulo = relevância.</param>
    Task<OfficialCatalogChannelResult> SearchProductsAsync(
        int userId,
        string query,
        int limit = 20,
        int page = 1,
        int? sortType = null,
        CancellationToken cancellationToken = default);
}

public interface IAmazonPaApiService
{
    Task<OfficialOfferSnapshotDto?> GetItemAsync(
        int userId,
        string asin,
        CancellationToken cancellationToken = default);

    Task<OfficialCatalogChannelResult> SearchProductsAsync(
        int userId,
        string query,
        int limit = 20,
        CancellationToken cancellationToken = default);
}

public interface IOfficialCatalogSearchService
{
    Task<OfficialCatalogSearchResponseDto> SearchAsync(
        int userId,
        OfficialCatalogSearchFilter filter,
        CancellationToken cancellationToken = default);
}

public interface ILiveCheckSearchService
{
    Task<OfficialOfferSnapshotDto> CheckAndPersistAsync(
        GroupCapturedMessage entity,
        int userId,
        CancellationToken cancellationToken = default);

    Task<OfficialOfferSnapshotDto> CheckUrlAsync(
        int userId,
        string? url,
        MarketplaceType? platform,
        decimal? capturedPrice,
        CancellationToken cancellationToken = default);
}
