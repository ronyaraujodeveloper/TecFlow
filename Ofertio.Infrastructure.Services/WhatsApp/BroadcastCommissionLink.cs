using Microsoft.EntityFrameworkCore;
using Ofertio.Business.Service.WhatsApp;
using Ofertio.Database;

namespace Ofertio.Infrastructure.Services.WhatsApp;

/// <summary>Link da tag de comissão dos disparos (WhatsApp e Telegram): o link curto mais recente e ativo do dono.</summary>
public static class BroadcastCommissionLink
{
    public static async Task<string> LoadAsync(
        AppDbContext context,
        int userId,
        string? shortLinkBaseUrl,
        CancellationToken cancellationToken)
    {
        var latest = await context.ShortAffiliateLinks
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(link => link.UserId == userId && link.IsActive)
            .OrderByDescending(link => link.CreatedAt)
            .Select(link => new { link.ShortCode, link.AffiliateUrl, link.MarketplaceAccountId })
            .FirstOrDefaultAsync(cancellationToken);
        if (latest is null)
        {
            return string.Empty;
        }

        string? storeFriendlyName = null;
        if (latest.MarketplaceAccountId is int accountId)
        {
            storeFriendlyName = await context.MarketplaceAccounts
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(account => account.Id == accountId)
                .Select(account => account.FriendlyName)
                .FirstOrDefaultAsync(cancellationToken);
        }

        return WhatsAppBroadcastRules.ResolveCommissionLink(
            shortLinkBaseUrl,
            storeFriendlyName,
            latest.ShortCode,
            latest.AffiliateUrl);
    }
}
