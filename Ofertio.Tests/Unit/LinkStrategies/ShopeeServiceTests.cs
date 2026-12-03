using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Ofertio.Business.Dto;
using Ofertio.Business.Interfaces.Services;
using Ofertio.Core.Enums;
using Ofertio.Database.Entity;
using Ofertio.Infrastructure.Services.Service.ExternalServices;

namespace Ofertio.Tests.Unit.LinkStrategies;

public class ShopeeServiceTests
{
    private static readonly IntegracaoLoja Store = new() { Id = 9, UserId = 10, ShopId = "ul-10-loja", PlatformType = MarketplaceType.Shopee };

    [Fact]
    public async Task TryGetAffiliateItemDetailsAsync_ShouldUseProductOfferV2WithStoreOwner()
    {
        var offers = new Mock<IShopeeAffiliateOfferService>();
        offers.Setup(o => o.GetProductOfferAsync(10, "1890496775", "23499652945", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OfficialOfferSnapshotDto
            {
                ProductName = "Fone Bluetooth",
                Price = 79.905m,
                ImageUrl = "https://cf.shopee.com.br/file/abc"
            });

        var result = await new ShopeeService(offers.Object, NullLogger<ShopeeService>.Instance)
            .TryGetAffiliateItemDetailsAsync("https://shopee.com.br/product/1890496775/23499652945", Store);

        Assert.NotNull(result);
        Assert.Equal("Fone Bluetooth", result!.ProductName);
        Assert.Equal(79.91m, result.ProductPrice);
        Assert.Equal("https://cf.shopee.com.br/file/abc", result.ProductImageUrl);
    }

    [Fact]
    public async Task TryGetAffiliateItemDetailsAsync_ShouldReturnNull_WhenApiHasNoData()
    {
        var offers = new Mock<IShopeeAffiliateOfferService>();
        offers.Setup(o => o.GetProductOfferAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((OfficialOfferSnapshotDto?)null);

        var result = await new ShopeeService(offers.Object, NullLogger<ShopeeService>.Instance)
            .TryGetAffiliateItemDetailsAsync("https://shopee.com.br/product/1890496775/23499652945", Store);

        Assert.Null(result);
    }

    [Fact]
    public async Task TryGetAffiliateItemDetailsAsync_ShouldSkipApi_WhenUrlHasNoIds()
    {
        var offers = new Mock<IShopeeAffiliateOfferService>(MockBehavior.Strict);

        var result = await new ShopeeService(offers.Object, NullLogger<ShopeeService>.Instance)
            .TryGetAffiliateItemDetailsAsync("https://shopee.com.br/", Store);

        Assert.Null(result);
    }
}
