using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Ofertio.Business.Integrations.Shopee;
using Ofertio.Core.Entities;
using Ofertio.Core.Enums;
using Ofertio.Database;
using Ofertio.Database.MultiTenancy;
using Ofertio.Infrastructure.Services.Integrations.Shopee;
using Ofertio.Util.Security;

namespace Ofertio.Tests.Unit.Integrations;

public class ShopeeConversionAttributionTests
{
    private static readonly Guid Group = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

    [Fact]
    public void GroupSubId_ShouldRoundTripThroughUtmContent()
    {
        var subId = ShopeeLinkAttribution.BuildGroupSubId(Group)!;

        Assert.Equal(33, subId.Length);
        Assert.All(subId, ch => Assert.True(char.IsAsciiLetterOrDigit(ch)));
        // A Shopee devolve os subIds unidos por "-" no utmContent.
        Assert.True(ShopeeLinkAttribution.TryParseLinkGroupId($"ofertio-{subId}-MinhaLoja", out var parsed));
        Assert.Equal(Group, parsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ofertio-MinhaLoja")]
    [InlineData("gNAOEGUID")]
    public void TryParseLinkGroupId_ShouldIgnoreUtmWithoutGroup(string? utm) =>
        Assert.False(ShopeeLinkAttribution.TryParseLinkGroupId(utm, out _));

    [Fact]
    public void BuildGroupSubId_ShouldSkipEmptyGroup() =>
        Assert.Null(ShopeeLinkAttribution.BuildGroupSubId(Guid.Empty));

    [Fact]
    public async Task Upsert_ShouldLinkSaleToShortLinkOfSameAccountAndUpdateStatus()
    {
        await using var db = CreateDb();
        var ownLink = Guid.NewGuid();
        db.ShortAffiliateLinks.AddRange(
            new ShortAffiliateLink { LinkGroupId = Group, AffiliateLinkId = Guid.NewGuid(), UserId = 10, PlatformType = MarketplaceType.Shopee, MarketplaceAccountId = 99, ShortCode = "a" },
            new ShortAffiliateLink { LinkGroupId = Group, AffiliateLinkId = ownLink, UserId = 10, PlatformType = MarketplaceType.Shopee, MarketplaceAccountId = 7, ShortCode = "b" });
        await db.SaveChangesAsync();
        var sut = new ShopeeConversionSyncService(db, Moq.Mock.Of<IHttpClientFactory>(), Options.Create(new ShopeeIntegrationOptions()), NullLogger<ShopeeConversionSyncService>.Instance);
        var utm = $"ofertio-{ShopeeLinkAttribution.BuildGroupSubId(Group)}";
        var when = new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);

        var first = await sut.UpsertAsync(7, Guid.Empty, 10,
            [new ShopeeConversionRecord("c1", "o1", "PENDING", 100m, 8m, utm, when, "555")], CancellationToken.None);
        var unchanged = await sut.UpsertAsync(7, Guid.Empty, 10,
            [new ShopeeConversionRecord("c1", "o1", "PENDING", 100m, 8m, utm, when, "555")], CancellationToken.None);
        var completed = await sut.UpsertAsync(7, Guid.Empty, 10,
            [new ShopeeConversionRecord("c1", "o1", "COMPLETED", 100m, 8m, utm, when, "555")], CancellationToken.None);

        Assert.Equal(1, first);
        Assert.Equal(0, unchanged);
        Assert.Equal(1, completed);
        var sale = Assert.Single(db.AffiliateConversions);
        Assert.Equal(Group, sale.LinkGroupId);
        Assert.Equal(ownLink, sale.AffiliateLinkId);
        Assert.Equal("COMPLETED", sale.OrderStatus);
        Assert.Equal(8m, sale.Commission);
    }

    [Fact]
    public async Task Upsert_ShouldKeepSaleWithoutOfertioGroup()
    {
        await using var db = CreateDb();
        var sut = new ShopeeConversionSyncService(db, Moq.Mock.Of<IHttpClientFactory>(), Options.Create(new ShopeeIntegrationOptions()), NullLogger<ShopeeConversionSyncService>.Instance);

        await sut.UpsertAsync(7, Guid.Empty, 10,
            [new ShopeeConversionRecord("c2", "o2", "COMPLETED", 50m, 2m, "link-do-painel", DateTime.UtcNow, null)], CancellationToken.None);

        var sale = Assert.Single(db.AffiliateConversions);
        Assert.Null(sale.LinkGroupId);
        Assert.Null(sale.AffiliateLinkId);
    }

    [Fact]
    public void ReaderParse_ShouldReturnOneRecordPerOrderWithStatus()
    {
        const string json = """
            {"data":{"conversionReport":{"nodes":[{"conversionId":123,"purchaseTime":1700000000,"utmContent":"ofertio",
              "orders":[{"orderId":"A","orderStatus":"CANCELLED","items":[]},{"orderId":"B","orderStatus":"COMPLETED","items":[{"itemId":9,"actualAmount":"10.00","itemTotalCommission":"1.00"}]}]}],
              "pageInfo":{"scrollId":"s"}}}}
            """;

        var (records, next) = ShopeeConversionReportReader.Parse(json);

        Assert.Equal(2, records.Count);
        Assert.True(records[0].IsCancelled);
        Assert.True(records[1].IsCompleted);
        Assert.Equal("123", records[1].ConversionId);
        Assert.Equal("9", records[1].SingleItemId);
        Assert.Null(next);
    }

    private static AppDbContext CreateDb()
    {
        var encryption = new Mock<IEncryptionService>();
        encryption.Setup(e => e.Encrypt(It.IsAny<string>())).Returns<string>(s => s);
        encryption.Setup(e => e.Decrypt(It.IsAny<string>())).Returns<string>(s => s);
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        return new AppDbContext(options, encryption.Object, new NullCurrentTenantService());
    }
}
