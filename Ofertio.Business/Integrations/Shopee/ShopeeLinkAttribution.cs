namespace Ofertio.Business.Integrations.Shopee;

/// <summary>
/// Atribuição de venda a link do Ofertio: o grupo do link vai num subId (<c>g</c> + Guid sem hífens) do
/// generateShortLink, e volta no <c>utmContent</c> do conversionReport (subIds unidos por <c>-</c>).
/// </summary>
public static class ShopeeLinkAttribution
{
    public const string SourceSubId = "ofertio";
    private const char GroupPrefix = 'g';

    public static string? BuildGroupSubId(Guid linkGroupId) =>
        linkGroupId == Guid.Empty ? null : GroupPrefix + linkGroupId.ToString("N");

    public static bool TryParseLinkGroupId(string? utmContent, out Guid linkGroupId)
    {
        linkGroupId = Guid.Empty;
        if (string.IsNullOrWhiteSpace(utmContent))
        {
            return false;
        }

        foreach (var part in utmContent.Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.Length == 33
                && (part[0] == GroupPrefix || part[0] == char.ToUpperInvariant(GroupPrefix))
                && Guid.TryParseExact(part[1..], "N", out var parsed)
                && parsed != Guid.Empty)
            {
                linkGroupId = parsed;
                return true;
            }
        }

        return false;
    }
}
