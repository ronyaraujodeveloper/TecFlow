using System.Globalization;
using System.Text.Json;
using Ofertio.Business.Integrations.Shopee;

namespace Ofertio.Infrastructure.Services.Integrations.Shopee;

/// <summary>Um pedido de uma conversão do conversionReport da Shopee.</summary>
public sealed record ShopeeConversionRecord(
    string ConversionId,
    string OrderId,
    string OrderStatus,
    decimal OrderAmount,
    decimal Commission,
    string? UtmContent,
    DateTime PurchaseTimeUtc,
    string? SingleItemId)
{
    public bool IsCancelled => string.Equals(OrderStatus, "CANCELLED", StringComparison.OrdinalIgnoreCase);

    public bool IsCompleted => string.Equals(OrderStatus, "COMPLETED", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Chamada e leitura do <c>conversionReport</c> (Affiliate Open API). purchaseTimeStart/End são <c>Int</c> (segundos);
/// limit máximo 500; o scrollId vale 30 s e é de uso único, então a página seguinte é pedida na sequência.
/// <c>hasNextPage</c> não é documentado: segue enquanto vier scrollId e a página vier cheia.
/// </summary>
public static class ShopeeConversionReportReader
{
    public const int PageSize = 500;
    public const int MaxPages = 20;

    public const string Query =
        "query($start: Int, $end: Int, $scrollId: String) { conversionReport(purchaseTimeStart: $start, purchaseTimeEnd: $end, limit: 500, scrollId: $scrollId) "
        + "{ nodes { purchaseTime clickTime conversionId totalCommission utmContent orders { orderId orderStatus items { itemId itemPrice actualAmount qty itemTotalCommission } } } "
        + "pageInfo { scrollId } } }";

    public static async Task<List<ShopeeConversionRecord>> FetchAsync(
        HttpClient client,
        string graphQlUrl,
        string appId,
        string secret,
        DateTime startUtc,
        DateTime endUtc,
        CancellationToken cancellationToken)
    {
        var records = new List<ShopeeConversionRecord>();
        string? scrollId = null;
        for (var page = 0; page < MaxPages; page++)
        {
            var payload = ShopeeAffiliateGraphQl.BuildPayload(Query, new
            {
                start = new DateTimeOffset(DateTime.SpecifyKind(startUtc, DateTimeKind.Utc)).ToUnixTimeSeconds(),
                end = new DateTimeOffset(DateTime.SpecifyKind(endUtc, DateTimeKind.Utc)).ToUnixTimeSeconds(),
                scrollId
            });

            using var request = ShopeeAffiliateGraphQl.CreateRequest(appId, secret, payload, absoluteUrl: graphQlUrl);
            using var response = await client.SendAsync(request, cancellationToken);
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            var error = ShopeeAffiliateGraphQl.ReadError(json);
            if (!response.IsSuccessStatusCode || error is not null)
            {
                throw new InvalidOperationException($"Shopee recusou o conversionReport: {error ?? $"HTTP {(int)response.StatusCode}"}");
            }

            var (pageRecords, nextScroll) = Parse(json);
            records.AddRange(pageRecords);
            if (nextScroll is null)
            {
                break;
            }

            scrollId = nextScroll;
        }

        return records;
    }

    /// <returns>Os pedidos da página e o scrollId da próxima (nulo quando é a última).</returns>
    public static (List<ShopeeConversionRecord> Records, string? NextScrollId) Parse(string json)
    {
        var records = new List<ShopeeConversionRecord>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("data", out var data)
            || data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("conversionReport", out var report)
            || report.ValueKind != JsonValueKind.Object)
        {
            return (records, null);
        }

        var nodeCount = 0;
        if (report.TryGetProperty("nodes", out var nodes) && nodes.ValueKind == JsonValueKind.Array)
        {
            foreach (var node in nodes.EnumerateArray())
            {
                nodeCount++;
                var conversionId = ReadText(node, "conversionId") ?? string.Empty;
                var utm = ReadText(node, "utmContent");
                var purchase = ReadDecimal(node, "purchaseTime") is decimal seconds and > 0
                    ? DateTimeOffset.FromUnixTimeSeconds((long)seconds).UtcDateTime
                    : DateTime.UtcNow;
                var orders = node.TryGetProperty("orders", out var ordersEl) && ordersEl.ValueKind == JsonValueKind.Array
                    ? ordersEl.EnumerateArray().ToList()
                    : [];

                if (orders.Count == 0)
                {
                    records.Add(new ShopeeConversionRecord(
                        conversionId, conversionId, string.Empty, 0m, ReadDecimal(node, "totalCommission") ?? 0m, utm, purchase, null));
                    continue;
                }

                foreach (var order in orders)
                {
                    var items = order.TryGetProperty("items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array
                        ? itemsEl.EnumerateArray().ToList()
                        : [];
                    records.Add(new ShopeeConversionRecord(
                        conversionId,
                        ReadText(order, "orderId") ?? string.Empty,
                        ReadText(order, "orderStatus") ?? string.Empty,
                        items.Sum(item => ReadDecimal(item, "actualAmount")
                                          ?? (ReadDecimal(item, "itemPrice") ?? 0m) * (ReadDecimal(item, "qty") ?? 1m)),
                        items.Sum(item => ReadDecimal(item, "itemTotalCommission") ?? 0m),
                        utm,
                        purchase,
                        items.Count == 1 ? ReadText(items[0], "itemId") : null));
                }
            }
        }

        var scroll = report.TryGetProperty("pageInfo", out var pageInfo) && pageInfo.ValueKind == JsonValueKind.Object
            ? ReadText(pageInfo, "scrollId")
            : null;
        var hasNext = !string.IsNullOrWhiteSpace(scroll) && nodeCount >= PageSize;
        return (records, hasNext ? scroll : null);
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
               && decimal.TryParse(value.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }
}
