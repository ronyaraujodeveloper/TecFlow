using Microsoft.EntityFrameworkCore;
using Moq;
using Ofertio.Business.Service.Attribution;
using Ofertio.Business.Service.WhatsApp;
using Ofertio.Core.Entities;
using Ofertio.Core.Enums;
using Ofertio.Database;
using Ofertio.Database.MultiTenancy;
using Ofertio.Infrastructure.Services.WhatsApp;
using Ofertio.Util.Security;
using Xunit;

namespace Ofertio.Tests.Unit.WhatsApp;

/// <summary>A tag [LINK_COMISSAO] dos disparos usa o link curto rastreado; a URL direta fica só como reserva.</summary>
public sealed class BroadcastCommissionLinkTests
{
    private const string BaseUrl = "https://ofertio.link";
    private const string AffiliateUrl = "https://s.shopee.com.br/afiliado";

    [Fact]
    public void ResolveCommissionLink_ShouldPreferShortLink()
    {
        var link = WhatsAppBroadcastRules.ResolveCommissionLink(BaseUrl, "Minha Loja", "abc1234", AffiliateUrl);

        Assert.Equal("https://ofertio.link/MinhaLoja/abc1234", link);
    }

    [Theory]
    [InlineData(null, "abc1234")]
    [InlineData(BaseUrl, null)]
    [InlineData(" ", " ")]
    public void ResolveCommissionLink_ShouldFallBackToAffiliateUrl(string? baseUrl, string? shortCode)
    {
        Assert.Equal(AffiliateUrl, WhatsAppBroadcastRules.ResolveCommissionLink(baseUrl, "Loja", shortCode, AffiliateUrl));
    }

    [Fact]
    public void ResolveCommissionLink_WithoutAnything_ShouldBeEmpty()
    {
        Assert.Equal(string.Empty, WhatsAppBroadcastRules.ResolveCommissionLink(null, null, null, null));
    }

    [Theory]
    [InlineData('w')]
    [InlineData('t')]
    public void CommissionTag_ShouldBecomeTrackedChannelLink(char channel)
    {
        var commission = WhatsAppBroadcastRules.ResolveCommissionLink(BaseUrl, "Loja", "abc1234", AffiliateUrl);
        var text = WhatsAppBroadcastRules.ApplyCommissionTag("Oferta [LINK_COMISSAO]", commission);
        var key = GroupKeyRules.Compute("segredo-de-teste", 5, channel == 'w' ? "WhatsApp" : "Telegram", "grupo-1");

        var stamped = LinkChannelUrl.ApplyToMessage(text, BaseUrl, channel, key);

        Assert.Equal($"Oferta https://ofertio.link/{channel}/Loja/abc1234?g={key}", stamped);
    }

    [Fact]
    public async Task LoadAsync_ShouldUseLatestActiveShortLinkOfOwnerWithStoreName()
    {
        await using var context = CreateContext();
        var account = new MarketplaceAccount { FriendlyName = "Loja Top", MarketplaceType = MarketplaceType.Shopee };
        context.MarketplaceAccounts.Add(account);
        await context.SaveChangesAsync();
        context.ShortAffiliateLinks.AddRange(
            Link(5, "old0001", DateTime.UtcNow.AddDays(-1)),
            Link(5, "new0001", DateTime.UtcNow, account.Id),
            Link(5, "off0001", DateTime.UtcNow.AddMinutes(1), isActive: false),
            Link(9, "oth0001", DateTime.UtcNow.AddMinutes(2)));
        await context.SaveChangesAsync();

        var link = await BroadcastCommissionLink.LoadAsync(context, 5, BaseUrl, CancellationToken.None);

        Assert.Equal("https://ofertio.link/LojaTop/new0001", link);
    }

    [Fact]
    public async Task LoadAsync_WithoutShortLinkBase_ShouldFallBackToAffiliateUrl()
    {
        await using var context = CreateContext();
        context.ShortAffiliateLinks.Add(Link(5, "abc1234", DateTime.UtcNow));
        await context.SaveChangesAsync();

        Assert.Equal(AffiliateUrl, await BroadcastCommissionLink.LoadAsync(context, 5, null, CancellationToken.None));
        Assert.Equal(string.Empty, await BroadcastCommissionLink.LoadAsync(context, 7, BaseUrl, CancellationToken.None));
    }

    private static ShortAffiliateLink Link(int userId, string code, DateTime createdAt, int? accountId = null, bool isActive = true) => new()
    {
        ShortCode = code,
        DestinationUrl = AffiliateUrl,
        OriginalUrl = "https://shopee.com.br/produto",
        AffiliateUrl = AffiliateUrl,
        PlatformType = MarketplaceType.Shopee,
        UserId = userId,
        MarketplaceAccountId = accountId,
        TenantId = Guid.NewGuid(),
        IsActive = isActive,
        CreatedAt = createdAt
    };

    private static AppDbContext CreateContext()
    {
        var encryption = new Mock<IEncryptionService>();
        encryption.Setup(service => service.Encrypt(It.IsAny<string>())).Returns<string>(value => value ?? string.Empty);
        encryption.Setup(service => service.Decrypt(It.IsAny<string>())).Returns<string>(value => value ?? string.Empty);
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        return new AppDbContext(options, encryption.Object, new NullCurrentTenantService());
    }
}
