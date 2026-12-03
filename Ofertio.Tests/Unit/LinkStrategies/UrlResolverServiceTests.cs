using Microsoft.Extensions.Logging.Abstractions;
using Ofertio.Business.Interfaces.Services;
using Ofertio.Core.Enums;
using Ofertio.Infrastructure.Services.LinkStrategies;

namespace Ofertio.Tests.Unit.LinkStrategies;

public class UrlResolverServiceTests
{
    [Fact]
    public async Task ResolveCanonicalAsync_ShouldExpandOnceAndDetectMarketplace()
    {
        var expansion = new StaticExpansion("https://shopee.com.br/product-i.111.222");
        var service = new UrlResolverService(expansion, NullLogger<UrlResolverService>.Instance);

        var result = await service.ResolveCanonicalAsync("https://pelando.com.br/d/abc");

        Assert.Equal(["https://pelando.com.br/d/abc"], expansion.Calls);
        Assert.True(result.IsMarketplace);
        Assert.Equal(MarketplaceType.Shopee, result.Platform);
        Assert.Contains("shopee.com.br", result.CanonicalUrl, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ResolveCanonicalAsync_ShouldConvertMeliSocialRedirectIntoFocusedProduct()
    {
        var service = new UrlResolverService(
            new StaticExpansion(
                "https://www.mercadolivre.com.br/social/mastertechjr?matt_tool=88888888&matt_d2id=x#item_id=MLB4012345678"),
            NullLogger<UrlResolverService>.Instance);

        var result = await service.ResolveCanonicalAsync("https://meli.la/1aBcDeF");

        Assert.Equal("https://produto.mercadolivre.com.br/MLB-4012345678", result.CanonicalUrl);
    }

    [Fact]
    public async Task ResolveCanonicalAsync_ShouldKeepCapturedUrl_WhenExpansionFails()
    {
        var service = new UrlResolverService(
            new StaticExpansion(error: new HttpRequestException("falha")),
            NullLogger<UrlResolverService>.Instance);

        var result = await service.ResolveCanonicalAsync("https://pelando.com.br/d/abc");

        Assert.Equal("https://pelando.com.br/d/abc", result.CanonicalUrl);
        Assert.False(result.IsMarketplace);
        Assert.Null(result.Platform);
    }

    [Fact]
    public async Task ResolveCanonicalAsync_ShouldNotExpand_WhenUrlIsNotHttp()
    {
        var expansion = new StaticExpansion("https://shopee.com.br/product-i.111.222");
        var service = new UrlResolverService(expansion, NullLogger<UrlResolverService>.Instance);

        var result = await service.ResolveCanonicalAsync(" ftp://exemplo.com/a ");

        Assert.Empty(expansion.Calls);
        Assert.Equal("ftp://exemplo.com/a", result.CanonicalUrl);
    }

    private sealed class StaticExpansion : IUrlExpansionService
    {
        private readonly string? _url;
        private readonly Exception? _error;

        public StaticExpansion(string? url = null, Exception? error = null)
        {
            _url = url;
            _error = error;
        }

        public List<string> Calls { get; } = [];

        public Task<string> ExpandUrlAsync(string shortenedUrl, CancellationToken cancellationToken = default)
        {
            Calls.Add(shortenedUrl);
            return _error is null ? Task.FromResult(_url!) : Task.FromException<string>(_error);
        }
    }
}
