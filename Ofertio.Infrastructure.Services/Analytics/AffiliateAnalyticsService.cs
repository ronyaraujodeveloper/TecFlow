using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ofertio.Business.Dto;
using Ofertio.Business.Integrations.Auth;
using Ofertio.Business.Integrations.Common;
using Ofertio.Business.Integrations.Shopee;
using Ofertio.Business.Integrations.TikTokShop;
using Ofertio.Business.Interfaces.Services;
using Ofertio.Business.Interfaces.Telemetry;
using Ofertio.Core.Entities;
using Ofertio.Core.Enums;
using Ofertio.Database;
using Ofertio.Database.Entity;

namespace Ofertio.Infrastructure.Services.Analytics;

public class AffiliateAnalyticsService : IAffiliateAnalyticsService
{
    private const decimal DivergenceTolerance = 0.05m;

    private readonly AppDbContext _db;
    private readonly IMarketplaceAuthService _authService;
    private readonly IMarketplaceSignatureService _signatureService;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ShopeeIntegrationOptions _shopeeOptions;
    private readonly TikTokShopIntegrationOptions _tikTokOptions;
    private readonly IOfertioBusinessMetrics _metrics;
    private readonly ITelemetryRecentErrorRecorder _errorRecorder;
    private readonly ILogger<AffiliateAnalyticsService> _logger;

    public AffiliateAnalyticsService(
        AppDbContext db,
        IMarketplaceAuthService authService,
        IMarketplaceSignatureService signatureService,
        IHttpClientFactory httpClientFactory,
        IOptions<ShopeeIntegrationOptions> shopeeOptions,
        IOptions<TikTokShopIntegrationOptions> tikTokOptions,
        IOfertioBusinessMetrics metrics,
        ITelemetryRecentErrorRecorder errorRecorder,
        ILogger<AffiliateAnalyticsService> logger)
    {
        _db = db;
        _authService = authService;
        _signatureService = signatureService;
        _httpClientFactory = httpClientFactory;
        _shopeeOptions = shopeeOptions.Value;
        _tikTokOptions = tikTokOptions.Value;
        _metrics = metrics;
        _errorRecorder = errorRecorder;
        _logger = logger;
    }

    public async Task<IReadOnlyList<MarketplaceCommissionLineDto>> FetchMarketplaceCommissionsAsync(
        int ownerId,
        string affiliateId,
        DateTime startDateUtc,
        DateTime endDateUtc,
        int? lojaId = null,
        CancellationToken cancellationToken = default)
    {
        var affiliate = await ResolveAffiliateAsync(ownerId, affiliateId, cancellationToken);
        var scopedLoja = await ResolveLojaScopeAsync(ownerId, lojaId, cancellationToken);

        var shopIds = scopedLoja is not null
            ? new List<string> { scopedLoja.ShopId ?? string.Empty }
            : await _db.Products
                .Where(p => p.OwnerId == ownerId && p.MarketplaceShopId != null)
                .Select(p => p.MarketplaceShopId!)
                .Distinct()
                .ToListAsync(cancellationToken);

        var tokensQuery = _db.MarketplaceTokens.AsQueryable();
        if (scopedLoja is not null)
        {
            tokensQuery = tokensQuery.Where(t =>
                t.ShopId == scopedLoja.ShopId && t.MarketplaceType == scopedLoja.PlatformType);
        }
        else if (shopIds.Count > 0)
        {
            tokensQuery = tokensQuery.Where(t => shopIds.Contains(t.ShopId));
        }

        var tokens = await tokensQuery.ToListAsync(cancellationToken);

        var lines = new List<MarketplaceCommissionLineDto>();

        foreach (var token in tokens)
        {
            var imported = await TryFetchFromMarketplaceApiAsync(
                token,
                startDateUtc,
                endDateUtc,
                cancellationToken);

            if (imported.Count > 0)
            {
                lines.AddRange(imported);
            }
        }

        lines.AddRange(await FetchShopeeAffiliateReportsAsync(
            ownerId,
            scopedLoja,
            startDateUtc,
            endDateUtc,
            cancellationToken));

        if (lines.Count == 0)
        {
            lines.AddRange(await BuildLinesFromLocalOrdersAsync(
                ownerId,
                startDateUtc,
                endDateUtc,
                scopedLoja?.ShopId,
                cancellationToken));
        }

        if (affiliate is not null)
        {
            foreach (var line in lines)
            {
                line.TrackingCode = string.IsNullOrWhiteSpace(line.TrackingCode)
                    ? affiliate.AffiliateCode
                    : line.TrackingCode;
            }
        }

        return lines;
    }

    public async Task<(AffiliatePerformanceDto Performance, IReadOnlyList<CommissionDiscrepancyReportDto> Discrepancies)>
        ReconcileCommissionsAsync(
            int ownerId,
            string affiliateId,
            DateTime startDateUtc,
            DateTime endDateUtc,
            int? lojaId = null,
            CancellationToken cancellationToken = default)
    {
        var affiliate = await ResolveAffiliateAsync(ownerId, affiliateId, cancellationToken)
            ?? throw new InvalidOperationException($"Afiliado '{affiliateId}' não encontrado para o utilizador {ownerId}.");

        await ResolveLojaScopeAsync(ownerId, lojaId, cancellationToken);

        var marketplaceLines = await FetchMarketplaceCommissionsAsync(
            ownerId,
            affiliateId,
            startDateUtc,
            endDateUtc,
            lojaId,
            cancellationToken);

        var conversions = await _db.Conversions
            .Where(c => c.OwnerId == ownerId && c.AffiliateId == affiliate.Id)
            .Where(c => c.CreatedAt >= startDateUtc && c.CreatedAt <= endDateUtc)
            .ToListAsync(cancellationToken);

        var metricsQuery = _db.Metrics
            .Where(m => m.OwnerId == ownerId && m.CreatedAt >= startDateUtc && m.CreatedAt <= endDateUtc);

        if (lojaId.HasValue)
        {
            metricsQuery = metricsQuery.Where(m => m.LojaId == lojaId.Value);
        }

        var metrics = await metricsQuery.ToListAsync(cancellationToken);

        var products = await _db.Products
            .Where(p => p.OwnerId == ownerId)
            .ToListAsync(cancellationToken);

        var discrepancies = new List<CommissionDiscrepancyReportDto>();
        var lineId = 1;
        var commissionRate = NormalizeCommissionRate(affiliate.Commission);

        foreach (var mpLine in marketplaceLines)
        {
            var localConversion = conversions.FirstOrDefault(c =>
                mpLine.ExternalOrderId.Contains(c.Id.ToString(), StringComparison.OrdinalIgnoreCase) ||
                mpLine.TrackingCode.Equals(affiliate.AffiliateCode, StringComparison.OrdinalIgnoreCase));

            var orderAmount = mpLine.OrderAmount > 0
                ? mpLine.OrderAmount
                : localConversion?.SaleAmount ?? 0m;

            var expected = Math.Round(orderAmount * commissionRate, 2, MidpointRounding.AwayFromZero);
            var paid = mpLine.PaidCommission;
            var difference = paid - expected;

            var status = ClassifyCommission(mpLine, expected, paid, difference);
            var isDivergent = status is CommissionStatus.Retido
                or CommissionStatus.Cancelado
                || (expected > 0 && paid < expected * (1m - DivergenceTolerance));

            if (isDivergent)
            {
                discrepancies.Add(new CommissionDiscrepancyReportDto
                {
                    LineId = lineId++,
                    ExternalOrderId = mpLine.ExternalOrderId,
                    TrackingCode = mpLine.TrackingCode,
                    Marketplace = mpLine.Marketplace,
                    ExpectedCommission = expected,
                    PaidCommission = paid,
                    Difference = difference,
                    Status = status,
                    IsDivergent = true,
                    Reason = BuildDiscrepancyReason(status, expected, paid, mpLine.IsRetained),
                    ProductSku = mpLine.ProductSku,
                    OccurredAtUtc = mpLine.ReportedAtUtc
                });
            }
        }

        var totalClicks = metrics.Sum(m => (long)m.Clicks) + marketplaceLines.Sum(l => l.Clicks);
        var totalConversions = conversions.Sum(c => c.Sales) + marketplaceLines.Sum(l => l.Conversions);
        if (totalConversions == 0)
        {
            totalConversions = marketplaceLines.Count;
        }

        var estimated = marketplaceLines.Sum(l =>
            Math.Round(l.OrderAmount * commissionRate, 2, MidpointRounding.AwayFromZero));
        if (estimated == 0)
        {
            estimated = conversions.Sum(c => Math.Round(c.SaleAmount * commissionRate, 2, MidpointRounding.AwayFromZero));
        }

        var paidTotal = marketplaceLines.Sum(l => l.PaidCommission);
        var retained = marketplaceLines.Where(l => l.IsRetained || l.PaidCommission == 0).Sum(l =>
            Math.Round(l.OrderAmount * commissionRate, 2, MidpointRounding.AwayFromZero));

        var performance = new AffiliatePerformanceDto
        {
            AffiliateId = affiliate.AffiliateCode,
            OwnerId = ownerId,
            TotalClicks = totalClicks,
            TotalConversions = totalConversions,
            ConversionRate = totalClicks == 0
                ? 0
                : Math.Round((decimal)totalConversions / totalClicks * 100m, 2, MidpointRounding.AwayFromZero),
            EstimatedCommission = estimated,
            PaidCommission = paidTotal,
            RetainedAmount = retained,
            DiscrepancyCount = discrepancies.Count,
            PeriodStartUtc = startDateUtc,
            PeriodEndUtc = endDateUtc,
            PrimaryMarketplace = marketplaceLines.FirstOrDefault()?.Marketplace
        };

        return (performance, discrepancies);
    }

    private async Task<IntegracaoLoja?> ResolveLojaScopeAsync(
        int ownerId,
        int? lojaId,
        CancellationToken cancellationToken)
    {
        if (!lojaId.HasValue)
        {
            return null;
        }

        var loja = await _db.IntegracaoLojas
            .FirstOrDefaultAsync(l => l.Id == lojaId.Value && l.UserId == ownerId, cancellationToken);

        if (loja is null)
        {
            throw new InvalidOperationException("Loja informada não pertence ao usuário autenticado.");
        }

        return loja;
    }

    private async Task<Affiliate?> ResolveAffiliateAsync(
        int ownerId,
        string affiliateId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(affiliateId))
        {
            return await _db.Affiliates
                .Where(a => a.OwnerId == ownerId)
                .OrderBy(a => a.Id)
                .FirstOrDefaultAsync(cancellationToken);
        }

        return await _db.Affiliates
            .FirstOrDefaultAsync(
                a => a.OwnerId == ownerId &&
                     (a.AffiliateCode == affiliateId || a.Id.ToString() == affiliateId),
                cancellationToken);
    }

    private async Task<List<MarketplaceCommissionLineDto>> TryFetchFromMarketplaceApiAsync(
        MarketplaceToken token,
        DateTime startUtc,
        DateTime endUtc,
        CancellationToken cancellationToken)
    {
        try
        {
            var accessToken = await _authService.GetValidTokenAsync(
                token.ShopId,
                token.MarketplaceType,
                cancellationToken);

            return token.MarketplaceType switch
            {
                // Shopee: comissão de afiliado vem do conversionReport (Affiliate Open API), não da Partner API.
                MarketplaceType.TikTokShop => await FetchTikTokReportAsync(token.ShopId, accessToken, startUtc, endUtc, cancellationToken),
                _ => []
            };
        }
        catch (Exception ex)
        {
            _metrics.RecordConciliationError();
            _errorRecorder.Record("MarketplaceReport", ex.Message, token.ShopId);
            _logger.LogWarning(
                ex,
                "Relatório de afiliado indisponível para {Marketplace} shop {ShopId}; fallback local será usado.",
                token.MarketplaceType,
                token.ShopId);
            return [];
        }
    }

    /// <remarks>
    /// purchaseTimeStart/End são <c>Int</c> (segundos Unix) no schema; limit máximo 500. O <c>scrollId</c> vale 30 s e é de
    /// uso único: a próxima página é pedida na sequência. <c>hasNextPage</c> não é documentado, então a página seguinte
    /// é pedida enquanto vier scrollId e a página vier cheia.
    /// </remarks>
    public const string ShopeeConversionReportQuery =
        "query($start: Int, $end: Int, $scrollId: String) { conversionReport(purchaseTimeStart: $start, purchaseTimeEnd: $end, limit: 500, scrollId: $scrollId) "
        + "{ nodes { purchaseTime clickTime conversionId totalCommission utmContent orders { orderId orderStatus items { itemId itemPrice actualAmount qty itemTotalCommission } } } "
        + "pageInfo { scrollId } } }";

    public const int ShopeeReportPageSize = 500;

    private const int ShopeeReportMaxPages = 20;

    /// <summary>
    /// <c>conversionReport</c> de cada conta Shopee do usuário que tem AppId/Secret da Open API de afiliados.
    /// Cada conta só enxerga as próprias conversões, então a chamada é feita conta a conta.
    /// </summary>
    private async Task<List<MarketplaceCommissionLineDto>> FetchShopeeAffiliateReportsAsync(
        int ownerId,
        IntegracaoLoja? scopedLoja,
        DateTime startUtc,
        DateTime endUtc,
        CancellationToken cancellationToken)
    {
        if (scopedLoja is not null && scopedLoja.PlatformType != MarketplaceType.Shopee)
        {
            return [];
        }

        var userKey = ownerId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var accountsQuery = _db.MarketplaceAccounts.AsNoTracking()
            .Where(a => a.MarketplaceType == MarketplaceType.Shopee && a.IsActive && a.UserId == userKey
                        && a.AppKey != null && a.AppSecret != null);
        if (scopedLoja is not null)
        {
            accountsQuery = accountsQuery.Where(a => a.ShopId == scopedLoja.ShopId);
        }

        var accounts = await accountsQuery
            .Select(a => new { a.ShopId, a.AppKey, a.AppSecret })
            .ToListAsync(cancellationToken);

        var lines = new List<MarketplaceCommissionLineDto>();
        foreach (var account in accounts)
        {
            try
            {
                lines.AddRange(await FetchShopeeConversionReportAsync(
                    account.AppKey!.Trim(),
                    account.AppSecret!.Trim(),
                    account.ShopId ?? string.Empty,
                    startUtc,
                    endUtc,
                    cancellationToken));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
            {
                _metrics.RecordConciliationError();
                _errorRecorder.Record("ShopeeConversionReport", ex.Message, account.ShopId);
                _logger.LogWarning(ex, "conversionReport da Shopee indisponível para a conta {ShopId}.", account.ShopId);
            }
        }

        return lines;
    }

    private async Task<List<MarketplaceCommissionLineDto>> FetchShopeeConversionReportAsync(
        string appId,
        string secret,
        string shopKey,
        DateTime startUtc,
        DateTime endUtc,
        CancellationToken cancellationToken)
    {
        var url = $"{_shopeeOptions.AffiliateApiBaseUrl.TrimEnd('/')}/{ShopeeAffiliateGraphQl.RelativePath}";
        var client = _httpClientFactory.CreateClient();
        var lines = new List<MarketplaceCommissionLineDto>();
        string? scrollId = null;

        for (var page = 0; page < ShopeeReportMaxPages; page++)
        {
            var payload = ShopeeAffiliateGraphQl.BuildPayload(ShopeeConversionReportQuery, new
            {
                start = new DateTimeOffset(DateTime.SpecifyKind(startUtc, DateTimeKind.Utc)).ToUnixTimeSeconds(),
                end = new DateTimeOffset(DateTime.SpecifyKind(endUtc, DateTimeKind.Utc)).ToUnixTimeSeconds(),
                scrollId
            });

            using var request = ShopeeAffiliateGraphQl.CreateRequest(appId, secret, payload, absoluteUrl: url);
            using var response = await client.SendAsync(request, cancellationToken);
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            var error = ShopeeAffiliateGraphQl.ReadError(json);
            if (!response.IsSuccessStatusCode || error is not null)
            {
                throw new InvalidOperationException($"Shopee recusou o conversionReport: {error ?? $"HTTP {(int)response.StatusCode}"}");
            }

            var (pageLines, hasNext, nextScroll) = ParseShopeeConversionReport(json, shopKey);
            lines.AddRange(pageLines);
            if (!hasNext || string.IsNullOrWhiteSpace(nextScroll))
            {
                break;
            }

            scrollId = nextScroll;
        }

        return lines;
    }

    /// <summary>Uma linha por pedido da conversão; <c>utmContent</c> carrega os subIds usados no link.</summary>
    public static (List<MarketplaceCommissionLineDto> Lines, bool HasNextPage, string? ScrollId) ParseShopeeConversionReport(
        string json,
        string shopKey)
    {
        var lines = new List<MarketplaceCommissionLineDto>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("data", out var data)
            || data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("conversionReport", out var report)
            || report.ValueKind != JsonValueKind.Object)
        {
            return (lines, false, null);
        }

        if (report.TryGetProperty("nodes", out var nodes) && nodes.ValueKind == JsonValueKind.Array)
        {
            foreach (var node in nodes.EnumerateArray())
            {
                var utm = ReadText(node, "utmContent") ?? string.Empty;
                var reportedAt = ReadDecimal(node, "purchaseTime") is decimal seconds and > 0
                    ? DateTimeOffset.FromUnixTimeSeconds((long)seconds).UtcDateTime
                    : DateTime.UtcNow;
                var orders = node.TryGetProperty("orders", out var ordersEl) && ordersEl.ValueKind == JsonValueKind.Array
                    ? ordersEl.EnumerateArray().ToList()
                    : [];

                if (orders.Count == 0)
                {
                    lines.Add(new MarketplaceCommissionLineDto
                    {
                        ExternalOrderId = ReadText(node, "conversionId") ?? string.Empty,
                        ShopId = shopKey,
                        Marketplace = MarketplaceType.Shopee,
                        TrackingCode = utm,
                        PaidCommission = ReadDecimal(node, "totalCommission") ?? 0m,
                        Conversions = 1,
                        ReportedAtUtc = reportedAt
                    });
                    continue;
                }

                foreach (var order in orders)
                {
                    var status = ReadText(order, "orderStatus");
                    // CANCELLED não gera comissão; UNPAID e PENDING ainda podem ser cancelados (retidos).
                    if (string.Equals(status, "CANCELLED", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var items = order.TryGetProperty("items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array
                        ? itemsEl.EnumerateArray().ToList()
                        : [];
                    lines.Add(new MarketplaceCommissionLineDto
                    {
                        ExternalOrderId = ReadText(order, "orderId") ?? string.Empty,
                        ShopId = shopKey,
                        Marketplace = MarketplaceType.Shopee,
                        TrackingCode = utm,
                        PaidCommission = items.Sum(item => ReadDecimal(item, "itemTotalCommission") ?? 0m),
                        OrderAmount = items.Sum(item => ReadDecimal(item, "actualAmount")
                                                        ?? (ReadDecimal(item, "itemPrice") ?? 0m) * (ReadDecimal(item, "qty") ?? 1m)),
                        Conversions = 1,
                        ProductSku = items.Count == 1 ? ReadText(items[0], "itemId") : null,
                        ReportedAtUtc = reportedAt,
                        IsRetained = !string.Equals(status, "COMPLETED", StringComparison.OrdinalIgnoreCase)
                    });
                }
            }
        }

        var nodeCount = report.TryGetProperty("nodes", out var nodesForCount) && nodesForCount.ValueKind == JsonValueKind.Array
            ? nodesForCount.GetArrayLength()
            : 0;
        var scroll = report.TryGetProperty("pageInfo", out var pageInfo) && pageInfo.ValueKind == JsonValueKind.Object
            ? ReadText(pageInfo, "scrollId")
            : null;
        var hasNext = !string.IsNullOrWhiteSpace(scroll) && nodeCount >= ShopeeReportPageSize;
        return (lines, hasNext, hasNext ? scroll : null);
    }

    private static string? ReadText(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value)
            ? value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Number => value.GetRawText(),
                _ => null
            }
            : null;

    private static decimal? ReadDecimal(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number))
        {
            return number;
        }

        return value.ValueKind == JsonValueKind.String
               && decimal.TryParse(value.GetString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    private async Task<List<MarketplaceCommissionLineDto>> FetchTikTokReportAsync(
        string shopId,
        string accessToken,
        DateTime startUtc,
        DateTime endUtc,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_tikTokOptions.AppKey))
        {
            return [];
        }

        var path = _tikTokOptions.AffiliatePerformanceReportPath;
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var body = JsonSerializer.Serialize(new
        {
            shop_id = shopId,
            start_time = startUtc.ToString("o"),
            end_time = endUtc.ToString("o")
        });

        var sign = _signatureService.GenerateTikTokShopSign(
            _tikTokOptions.AppKey,
            _tikTokOptions.AppSecret,
            path,
            timestamp,
            body);

        var client = _httpClientFactory.CreateClient(IntegrationHttpClientNames.TikTokShop);
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add("x-tts-access-token", accessToken);
        request.Headers.Add("app_key", _tikTokOptions.AppKey);
        request.Headers.Add("timestamp", timestamp.ToString());
        request.Headers.Add("sign", sign);
        request.Content = JsonContent.Create(new { shop_id = shopId, start_time = startUtc, end_time = endUtc });

        var response = await client.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return [];
        }

        return await ParseGenericCommissionPayloadAsync(
            await response.Content.ReadAsStringAsync(cancellationToken),
            MarketplaceType.TikTokShop,
            shopId);
    }

    private static Task<List<MarketplaceCommissionLineDto>> ParseGenericCommissionPayloadAsync(
        string json,
        MarketplaceType marketplace,
        string shopId)
    {
        var lines = new List<MarketplaceCommissionLineDto>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return Task.FromResult(lines);
        }

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("data", out var data) &&
            data.TryGetProperty("list", out var list) &&
            list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                lines.Add(new MarketplaceCommissionLineDto
                {
                    ExternalOrderId = item.TryGetProperty("order_id", out var oid) ? oid.GetString() ?? "" : "",
                    ShopId = shopId,
                    Marketplace = marketplace,
                    TrackingCode = item.TryGetProperty("tracking_code", out var tc) ? tc.GetString() ?? "" : "",
                    PaidCommission = item.TryGetProperty("commission", out var c) ? c.GetDecimal() : 0m,
                    OrderAmount = item.TryGetProperty("order_amount", out var oa) ? oa.GetDecimal() : 0m,
                    Clicks = item.TryGetProperty("clicks", out var cl) ? cl.GetInt32() : 0,
                    Conversions = item.TryGetProperty("conversions", out var cv) ? cv.GetInt32() : 1,
                    ProductSku = item.TryGetProperty("sku", out var sku) ? sku.GetString() : null,
                    ReportedAtUtc = DateTime.UtcNow,
                    IsRetained = item.TryGetProperty("status", out var st) &&
                                 st.GetString()?.Contains("retain", StringComparison.OrdinalIgnoreCase) == true
                });
            }
        }

        return Task.FromResult(lines);
    }

    private async Task<List<MarketplaceCommissionLineDto>> BuildLinesFromLocalOrdersAsync(
        int ownerId,
        DateTime startUtc,
        DateTime endUtc,
        string? shopId,
        CancellationToken cancellationToken)
    {
        var ordersQuery = _db.MarketplaceOrders
            .Include(o => o.Lines)
            .Where(o => o.ProcessedAt >= startUtc && o.ProcessedAt <= endUtc);

        if (!string.IsNullOrWhiteSpace(shopId))
        {
            ordersQuery = ordersQuery.Where(o => o.ShopId == shopId);
        }

        var orders = await ordersQuery.ToListAsync(cancellationToken);

        var lines = new List<MarketplaceCommissionLineDto>();
        foreach (var order in orders)
        {
            var sku = order.Lines.FirstOrDefault()?.SkuCode;
            lines.Add(new MarketplaceCommissionLineDto
            {
                ExternalOrderId = order.ExternalOrderId,
                ShopId = order.ShopId,
                Marketplace = order.MarketplaceType,
                TrackingCode = order.ExternalOrderId,
                PaidCommission = 0,
                OrderAmount = order.Lines.Sum(l => l.Quantity) * 10m,
                Conversions = 1,
                ProductSku = sku,
                ReportedAtUtc = order.ProcessedAt,
                IsRetained = string.Equals(order.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase)
            });
        }

        return lines;
    }

    private static decimal NormalizeCommissionRate(decimal commission) =>
        commission > 1m ? commission / 100m : commission;

    private static CommissionStatus ClassifyCommission(
        MarketplaceCommissionLineDto line,
        decimal expected,
        decimal paid,
        decimal difference)
    {
        if (line.IsRetained || (expected > 0 && paid == 0))
        {
            return CommissionStatus.Retido;
        }

        if (string.Equals(line.ExternalOrderId, "cancelled", StringComparison.OrdinalIgnoreCase))
        {
            return CommissionStatus.Cancelado;
        }

        if (expected > 0 && paid < expected * (1m - DivergenceTolerance))
        {
            return CommissionStatus.Retido;
        }

        if (paid >= expected * (1m - DivergenceTolerance))
        {
            return CommissionStatus.Pago;
        }

        return CommissionStatus.Rastreado;
    }

    private static string BuildDiscrepancyReason(
        CommissionStatus status,
        decimal expected,
        decimal paid,
        bool retained) =>
        retained
            ? "Comissão retida pelo marketplace sem repasse no período."
            : status == CommissionStatus.Cancelado
                ? "Pedido cancelado após rastreio de conversão."
                : $"Repasse ({paid:C}) inferior ao esperado ({expected:C}) para a taxa acordada.";
}
