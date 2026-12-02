using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Ofertio.Business.Dto;
using Ofertio.Business.Integrations.Auth;
using Ofertio.Business.Integrations.Orders;
using Ofertio.Business.Integrations.Shopee;
using Ofertio.Core.Entities;
using Ofertio.Core.Enums;
using Ofertio.Database;
using Ofertio.Database.MultiTenancy;
using Ofertio.Infrastructure.Services.Integrations.Shopee;
using Ofertio.Tests.Helpers;
using Ofertio.Util.Security;

namespace Ofertio.Tests.Unit.Integrations;

public class ShopeeShopMaintenanceServiceTests
{
    private readonly Mock<IMarketplaceAuthService> _auth = new();
    private readonly Mock<IMarketplaceOrderService> _orders = new();

    [Fact]
    public async Task RefreshExpiringTokens_ShouldRenewOnlyRealTokensCloseToExpiry()
    {
        await using var db = CreateDb();
        db.MarketplaceTokens.AddRange(
            Token("expiring", DateTime.UtcNow.AddMinutes(30)),
            Token("fresh", DateTime.UtcNow.AddHours(3)),
            Token("stub", DateTime.UtcNow.AddMinutes(10), HomologMarketplaceAuth.StubAccessToken),
            Token("no-refresh", DateTime.UtcNow.AddMinutes(10), refreshToken: null),
            Token("tiktok", DateTime.UtcNow.AddMinutes(10), type: MarketplaceType.TikTokShop));
        await db.SaveChangesAsync();

        var refreshed = await CreateSut(db, MarketplaceTestOptionsFactory.ShopeeOptions()).RefreshExpiringTokensAsync(CancellationToken.None);

        Assert.Equal(1, refreshed);
        _auth.Verify(a => a.RefreshTokenAsync("expiring", MarketplaceType.Shopee, It.IsAny<CancellationToken>()), Times.Once);
        _auth.Verify(a => a.RefreshTokenAsync(It.IsNotIn("expiring"), It.IsAny<MarketplaceType>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RefreshExpiringTokens_ShouldKeepGoing_WhenOneShopFails()
    {
        await using var db = CreateDb();
        db.MarketplaceTokens.AddRange(Token("a", DateTime.UtcNow), Token("b", DateTime.UtcNow));
        await db.SaveChangesAsync();
        _auth.Setup(a => a.RefreshTokenAsync("a", MarketplaceType.Shopee, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("error_auth"));

        var refreshed = await CreateSut(db, MarketplaceTestOptionsFactory.ShopeeOptions()).RefreshExpiringTokensAsync(CancellationToken.None);

        Assert.Equal(1, refreshed);
        _auth.Verify(a => a.RefreshTokenAsync("b", MarketplaceType.Shopee, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Routines_ShouldDoNothing_WithoutPartnerCredentials()
    {
        await using var db = CreateDb();
        db.MarketplaceTokens.Add(Token("expiring", DateTime.UtcNow));
        await db.SaveChangesAsync();
        var sut = CreateSut(db, Options.Create(new ShopeeIntegrationOptions { PartnerId = "100000", PartnerKey = "" }));

        Assert.Equal(0, await sut.RefreshExpiringTokensAsync(CancellationToken.None));
        Assert.Equal(0, await sut.PollOrdersAsync(CancellationToken.None));
        _auth.VerifyNoOtherCalls();
        _orders.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task PollOrders_ShouldSyncEachRealShopOverLast24Hours()
    {
        await using var db = CreateDb();
        db.MarketplaceTokens.AddRange(
            Token("shop-1", DateTime.UtcNow.AddHours(3)),
            Token("stub", DateTime.UtcNow.AddHours(3), HomologMarketplaceAuth.StubAccessToken));
        await db.SaveChangesAsync();
        _orders.Setup(o => o.SyncMissingOrdersPollingAsync("shop-1", MarketplaceType.Shopee, 24, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MarketplaceOrderResult { Status = true, LinesProcessed = 2 });

        var processed = await CreateSut(db, MarketplaceTestOptionsFactory.ShopeeOptions()).PollOrdersAsync(CancellationToken.None);

        Assert.Equal(2, processed);
        _orders.Verify(o => o.SyncMissingOrdersPollingAsync("stub", It.IsAny<MarketplaceType>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private ShopeeShopMaintenanceService CreateSut(AppDbContext db, IOptions<ShopeeIntegrationOptions> options) =>
        new(db, _auth.Object, _orders.Object, options, NullLogger<ShopeeShopMaintenanceService>.Instance);

    private static MarketplaceToken Token(
        string shopId,
        DateTime expiresAt,
        string accessToken = "real-token",
        string? refreshToken = "refresh",
        MarketplaceType type = MarketplaceType.Shopee) =>
        new()
        {
            ShopId = shopId,
            MarketplaceType = type,
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            ExpiresAt = expiresAt
        };

    private static AppDbContext CreateDb()
    {
        var encryption = new Mock<IEncryptionService>();
        encryption.Setup(e => e.Encrypt(It.IsAny<string>())).Returns<string>(s => s);
        encryption.Setup(e => e.Decrypt(It.IsAny<string>())).Returns<string>(s => s);
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        return new AppDbContext(options, encryption.Object, new NullCurrentTenantService());
    }
}
