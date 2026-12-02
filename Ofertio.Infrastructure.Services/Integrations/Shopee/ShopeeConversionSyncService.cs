using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ofertio.Business.Integrations.Shopee;
using Ofertio.Core.Entities;
using Ofertio.Core.Enums;
using Ofertio.Database;

namespace Ofertio.Infrastructure.Services.Integrations.Shopee;

/// <summary>
/// Importa as vendas das contas Shopee com AppId/Secret (conversionReport) e liga cada pedido ao link do Ofertio
/// pelo subId do grupo (<see cref="ShopeeLinkAttribution"/>). Reimportar atualiza status, valor e comissão.
/// </summary>
public sealed class ShopeeConversionSyncService
{
    /// <summary>Janela de compra relida a cada ciclo: o status de pedido antigo ainda muda (PENDING → COMPLETED).</summary>
    public const int LookbackDays = 30;

    private readonly AppDbContext _db;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptions<ShopeeIntegrationOptions> _options;
    private readonly ILogger<ShopeeConversionSyncService> _logger;

    public ShopeeConversionSyncService(
        AppDbContext db,
        IHttpClientFactory httpClientFactory,
        IOptions<ShopeeIntegrationOptions> options,
        ILogger<ShopeeConversionSyncService> logger)
    {
        _db = db;
        _httpClientFactory = httpClientFactory;
        _options = options;
        _logger = logger;
    }

    /// <returns>Quantos pedidos foram gravados ou atualizados.</returns>
    public async Task<int> SyncAsync(CancellationToken cancellationToken)
    {
        var accounts = await _db.MarketplaceAccounts
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.MarketplaceType == MarketplaceType.Shopee && a.IsActive
                        && a.AppKey != null && a.AppSecret != null)
            .Select(a => new { a.Id, a.TenantId, a.UserId, a.AppKey, a.AppSecret })
            .ToListAsync(cancellationToken);

        var url = $"{_options.Value.AffiliateApiBaseUrl.TrimEnd('/')}/{ShopeeAffiliateGraphQl.RelativePath}";
        var client = _httpClientFactory.CreateClient();
        var end = DateTime.UtcNow;
        var start = end.AddDays(-LookbackDays);
        var saved = 0;

        foreach (var account in accounts)
        {
            if (string.IsNullOrWhiteSpace(account.AppKey) || string.IsNullOrWhiteSpace(account.AppSecret)
                || !int.TryParse(account.UserId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var userId))
            {
                continue;
            }

            try
            {
                var records = await ShopeeConversionReportReader.FetchAsync(
                    client, url, account.AppKey.Trim(), account.AppSecret.Trim(), start, end, cancellationToken);
                saved += await UpsertAsync(account.Id, account.TenantId, userId, records, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(ex, "Vendas Shopee não importadas para a conta {AccountId}.", account.Id);
            }
        }

        return saved;
    }

    public async Task<int> UpsertAsync(
        int accountId,
        Guid tenantId,
        int userId,
        IReadOnlyList<ShopeeConversionRecord> records,
        CancellationToken cancellationToken)
    {
        if (records.Count == 0)
        {
            return 0;
        }

        var since = records.Min(r => r.PurchaseTimeUtc).AddDays(-1);
        var existing = await _db.AffiliateConversions
            .IgnoreQueryFilters()
            .Where(c => c.MarketplaceType == MarketplaceType.Shopee && c.MarketplaceAccountId == accountId
                        && c.PurchaseTimeUtc >= since)
            .ToListAsync(cancellationToken);
        var byKey = existing.ToDictionary(c => (c.ConversionId, c.OrderId));

        var groupIds = records
            .Select(r => ShopeeLinkAttribution.TryParseLinkGroupId(r.UtmContent, out var g) ? g : Guid.Empty)
            .Where(g => g != Guid.Empty)
            .Distinct()
            .ToList();
        var links = groupIds.Count == 0
            ? []
            : await _db.ShortAffiliateLinks
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(l => groupIds.Contains(l.LinkGroupId) && l.UserId == userId && l.PlatformType == MarketplaceType.Shopee)
                .Select(l => new { l.LinkGroupId, l.AffiliateLinkId, l.MarketplaceAccountId })
                .ToListAsync(cancellationToken);

        var changed = 0;
        foreach (var record in records.DistinctBy(r => (r.ConversionId, r.OrderId)))
        {
            Guid? groupId = ShopeeLinkAttribution.TryParseLinkGroupId(record.UtmContent, out var parsed) ? parsed : null;
            // Mesmo grupo existe por loja: prefere o link da conta que gerou a venda.
            var link = groupId is null
                ? null
                : links.FirstOrDefault(l => l.LinkGroupId == groupId && l.MarketplaceAccountId == accountId)
                  ?? links.FirstOrDefault(l => l.LinkGroupId == groupId);

            if (!byKey.TryGetValue((record.ConversionId, record.OrderId), out var entity))
            {
                entity = new AffiliateConversion
                {
                    TenantId = tenantId,
                    UserId = userId,
                    MarketplaceType = MarketplaceType.Shopee,
                    MarketplaceAccountId = accountId,
                    ConversionId = Truncate(record.ConversionId, 64),
                    OrderId = Truncate(record.OrderId, 64),
                    CreatedAt = DateTime.UtcNow
                };
                _db.AffiliateConversions.Add(entity);
                byKey[(record.ConversionId, record.OrderId)] = entity;
            }
            else if (entity.OrderStatus == record.OrderStatus && entity.Commission == record.Commission
                     && entity.OrderAmount == record.OrderAmount && entity.AffiliateLinkId == link?.AffiliateLinkId)
            {
                continue;
            }

            entity.LinkGroupId = groupId;
            entity.AffiliateLinkId = link?.AffiliateLinkId;
            entity.OrderStatus = Truncate(record.OrderStatus, 32);
            entity.OrderAmount = record.OrderAmount;
            entity.Commission = record.Commission;
            entity.UtmContent = record.UtmContent is null ? null : Truncate(record.UtmContent, 256);
            entity.PurchaseTimeUtc = record.PurchaseTimeUtc;
            entity.Touch();
            changed++;
        }

        await _db.SaveChangesAsync(cancellationToken);
        return changed;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
