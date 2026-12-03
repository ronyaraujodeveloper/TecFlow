using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Ofertio.Business.Dto;
using Ofertio.Business.Integrations.Shopee;
using Ofertio.Core.Entities;
using Ofertio.Core.Enums;
using Ofertio.Database;
using Ofertio.Database.Entity;
using Ofertio.Infrastructure.Services.Analytics;
using Ofertio.Infrastructure.Services.Integrations;
using Ofertio.Infrastructure.Services.LinkStrategies;
using Ofertio.Tests.Helpers;

namespace Ofertio.Tests.Unit.Integrations;

public class ShopeeAffiliateOpenApiTests
{
    private const string AppId = "18300000001";
    private const string Secret = "segredo-de-teste";

    [Fact]
    public void BuildAuthorization_ShouldUsePlainSha256OfAppIdTimestampPayloadSecret()
    {
        const string payload = """{"query":"{ brandOffer { nodes { offerName } } }"}""";
        const long timestamp = 1577836800;

        var header = ShopeeAffiliateGraphQl.BuildAuthorization(AppId, Secret, timestamp, payload);

        var expected = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes($"{AppId}{timestamp}{payload}{Secret}")))
            .ToLowerInvariant();
        Assert.Equal($"SHA256 Credential={AppId}, Timestamp={timestamp}, Signature={expected}", header);
    }

    [Fact]
    public void CreateRequest_ShouldSignExactlyTheBodySent()
    {
        var payload = ShopeeAffiliateGraphQl.BuildPayload("query { x }", new { a = 1 });
        using var request = ShopeeAffiliateGraphQl.CreateRequest(AppId, Secret, payload, timestamp: 42);

        var body = request.Content!.ReadAsStringAsync().Result;
        Assert.Equal(payload, body);
        Assert.Equal(
            ShopeeAffiliateGraphQl.BuildAuthorization(AppId, Secret, 42, payload),
            request.Headers.GetValues("Authorization").Single());
        Assert.False(request.Headers.Contains("timestamp"));
    }

    [Fact]
    public void SanitizeSubIds_ShouldKeepAlphanumericUniqueAndAtMostFive()
    {
        var result = ShopeeAffiliateGraphQl.SanitizeSubIds(
            ["ofertio", "Loja Principal SP!", null, "  ", "ofertio", "a_b-c", "x1", "x2", "x3"]);

        Assert.Equal(["ofertio", "LojaPrincipalSP", "abc", "x1", "x2"], result);
    }

    [Fact]
    public void ReadError_ShouldReturnCodeAndMessage_WhenShopeeAnswers200WithErrors()
    {
        const string json = """{"errors":[{"message":"Invalid Signature","extensions":{"code":10020}}]}""";

        Assert.Equal("10020: Invalid Signature", ShopeeAffiliateGraphQl.ReadError(json));
        Assert.Null(ShopeeAffiliateGraphQl.ReadError("""{"data":{}}"""));
    }

    [Fact]
    public async Task GenerateShortLink_WithClientCredentials_ShouldCallGraphQlAndReturnShortLink()
    {
        HttpRequestMessage? sent = null;
        string? sentBody = null;
        var handler = new StubHttpMessageHandler(request =>
        {
            sent = request;
            sentBody = request.Content!.ReadAsStringAsync().Result;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"data":{"generateShortLink":{"shortLink":"https://s.shopee.com.br/7AbCdE"}}}""")
            };
        });
        var (client, store) = await CreateClientAsync(handler, withCredentials: true);

        var result = await client.GenerateShortLinkAsync(store, "https://shopee.com.br/product/1/2", ["ofertio", "Minha Loja"]);

        Assert.True(result.Success);
        Assert.Equal("https://s.shopee.com.br/7AbCdE", result.ShortLink);
        Assert.Equal("https://open-api.affiliate.shopee.com.br/graphql", sent!.RequestUri!.AbsoluteUri);
        Assert.StartsWith($"SHA256 Credential={AppId}, Timestamp=", sent.Headers.GetValues("Authorization").Single());
        Assert.Contains("generateShortLink", sentBody);
        Assert.Contains("\"originUrl\":\"https://shopee.com.br/product/1/2\"", sentBody);
        Assert.Contains("\"MinhaLoja\"", sentBody);
    }

    [Fact]
    public async Task GenerateShortLink_WithoutClientCredentials_ShouldNotCallHttp()
    {
        var handler = new StubHttpMessageHandler(_ => throw new InvalidOperationException("Não deveria chamar a Shopee."));
        var (client, store) = await CreateClientAsync(handler, withCredentials: false);

        var result = await client.GenerateShortLinkAsync(store, "https://shopee.com.br/product/1/2", ["ofertio"]);

        Assert.False(result.Success);
        Assert.True(result.CredentialsMissing);
    }

    [Fact]
    public async Task GenerateShortLink_WhenShopeeReturnsGraphQlError_ShouldFailWithReason()
    {
        var handler = StubHttpMessageHandler.WithJsonResponse(
            """{"errors":[{"message":"Invalid Signature","extensions":{"code":10020}}]}""");
        var (client, store) = await CreateClientAsync(handler, withCredentials: true);

        var result = await client.GenerateShortLinkAsync(store, "https://shopee.com.br/product/1/2", ["ofertio"]);

        Assert.False(result.Success);
        Assert.False(result.CredentialsMissing);
        Assert.Equal("10020: Invalid Signature", result.FailureReason);
    }

    [Fact]
    public async Task GenerateShortLink_ShouldIgnoreCredentialsOfAnotherUser()
    {
        var handler = new StubHttpMessageHandler(_ => throw new InvalidOperationException("Não deveria chamar a Shopee."));
        var (client, store) = await CreateClientAsync(handler, withCredentials: true, accountUserId: "99");

        var result = await client.GenerateShortLinkAsync(store, "https://shopee.com.br/product/1/2", ["ofertio"]);

        Assert.True(result.CredentialsMissing);
    }

    [Fact]
    public void ParseShopeeConversionReport_ShouldMapOrdersAndPaging()
    {
        const string json = """
            {"data":{"conversionReport":{
              "nodes":[{"purchaseTime":1700000000,"conversionId":"c1","totalCommission":"3.50","utmContent":"ofertio-MinhaLoja",
                "orders":[{"orderId":"240101ABC","orderStatus":"COMPLETED","items":[
                  {"itemId":"555","itemPrice":"20.00","qty":2,"itemTotalCommission":"3.50"}]}]}],
              "pageInfo":{"hasNextPage":true,"scrollId":"next-page"}}}}
            """;

        var (lines, hasNext, scrollId) = AffiliateAnalyticsService.ParseShopeeConversionReport(json, "ul-10-loja");

        var line = Assert.Single(lines);
        Assert.Equal("240101ABC", line.ExternalOrderId);
        Assert.Equal(3.50m, line.PaidCommission);
        Assert.Equal(40m, line.OrderAmount);
        Assert.Equal("ofertio-MinhaLoja", line.TrackingCode);
        Assert.Equal("555", line.ProductSku);
        Assert.Equal(MarketplaceType.Shopee, line.Marketplace);
        Assert.False(line.IsRetained);
        // Página com menos de 500 conversões é a última, mesmo vindo scrollId.
        Assert.False(hasNext);
        Assert.Null(scrollId);
    }

    [Fact]
    public void ParseShopeeConversionReport_ShouldSkipCancelledAndRetainPending()
    {
        const string json = """
            {"data":{"conversionReport":{"nodes":[{"purchaseTime":1700000000,"utmContent":"ofertio",
              "orders":[
                {"orderId":"A","orderStatus":"CANCELLED","items":[{"itemId":"1","itemPrice":"10","qty":1,"itemTotalCommission":"1.00"}]},
                {"orderId":"B","orderStatus":"PENDING","items":[{"itemId":"2","itemPrice":"10","actualAmount":"9.50","qty":1,"itemTotalCommission":"0.95"}]}]}],
              "pageInfo":{"scrollId":"x"}}}}
            """;

        var (lines, _, _) = AffiliateAnalyticsService.ParseShopeeConversionReport(json, "loja");

        var line = Assert.Single(lines);
        Assert.Equal("B", line.ExternalOrderId);
        Assert.True(line.IsRetained);
        Assert.Equal(9.50m, line.OrderAmount);
    }

    [Fact]
    public void ParseShopeeConversionReport_ShouldAskNextPage_WhenPageIsFull()
    {
        var nodes = string.Join(",", Enumerable.Range(0, AffiliateAnalyticsService.ShopeeReportPageSize)
            .Select(i => "{\"conversionId\":" + i + ",\"orders\":[]}"));
        var json = "{\"data\":{\"conversionReport\":{\"nodes\":[" + nodes + "],\"pageInfo\":{\"scrollId\":\"next\"}}}}";

        var (_, hasNext, scrollId) = AffiliateAnalyticsService.ParseShopeeConversionReport(json, "loja");

        Assert.True(hasNext);
        Assert.Equal("next", scrollId);
    }

    [Fact]
    public void ConversionReportQuery_ShouldUseIntForPurchaseTime()
    {
        Assert.Contains("$start: Int,", AffiliateAnalyticsService.ShopeeConversionReportQuery);
        Assert.DoesNotContain("Int64", AffiliateAnalyticsService.ShopeeConversionReportQuery);
    }

    [Theory]
    [InlineData("183001", "s3cr3t", null, "183001", "s3cr3t")]
    [InlineData("", "", null, "100", "old")]
    [InlineData("", "novo", null, "100", "novo")]
    [InlineData("abc", "x", "só números", "100", "old")]
    public void ApplyShopeeAffiliateCredentials_ShouldValidateAndKeepExistingSecret(
        string appId,
        string secret,
        string? expectedErrorFragment,
        string expectedAppKey,
        string expectedSecret)
    {
        var account = new MarketplaceAccount { MarketplaceType = MarketplaceType.Shopee, AppKey = "100", AppSecret = "old" };
        var dto = new IntegracaoLojaDto { PlatformType = MarketplaceType.Shopee, AffiliateAppId = appId, AffiliateSecret = secret };

        var error = IntegracaoLojaService.ApplyShopeeAffiliateCredentials(dto, account);

        if (expectedErrorFragment is null)
        {
            Assert.Null(error);
        }
        else
        {
            Assert.Contains(expectedErrorFragment, error);
        }

        Assert.Equal(expectedAppKey, account.AppKey);
        Assert.Equal(expectedSecret, account.AppSecret);
    }

    [Fact]
    public void ApplyShopeeAffiliateCredentials_ShouldRequireBothOnFirstRegistration()
    {
        var account = new MarketplaceAccount { MarketplaceType = MarketplaceType.Shopee };
        var dto = new IntegracaoLojaDto { PlatformType = MarketplaceType.Shopee, AffiliateAppId = "183001" };

        var error = IntegracaoLojaService.ApplyShopeeAffiliateCredentials(dto, account);

        Assert.NotNull(error);
        Assert.Null(account.AppKey);
    }

    private static async Task<(ShopeeAffiliateLinkClient Client, IntegracaoLoja Store)> CreateClientAsync(
        HttpMessageHandler handler,
        bool withCredentials,
        string accountUserId = "10")
    {
        var dbName = Guid.NewGuid().ToString();
        await using (var seed = CreateDbContext(dbName))
        {
            seed.MarketplaceAccounts.Add(new MarketplaceAccount
            {
                UserId = accountUserId,
                MarketplaceType = MarketplaceType.Shopee,
                ShopId = "ul-10-loja",
                IsActive = true,
                AppKey = withCredentials ? AppId : null,
                AppSecret = withCredentials ? Secret : null
            });
            await seed.SaveChangesAsync();
        }

        var factory = new Mock<IDbContextFactory<AppDbContext>>();
        factory.Setup(x => x.CreateDbContextAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => CreateDbContext(dbName));

        var http = new HttpClient(handler, disposeHandler: false)
        {
            BaseAddress = new Uri("https://open-api.affiliate.shopee.com.br/")
        };
        var store = new IntegracaoLoja
        {
            Id = 1,
            UserId = 10,
            ShopId = "ul-10-loja",
            FriendlyName = "Minha Loja",
            PlatformType = MarketplaceType.Shopee
        };

        return (new ShopeeAffiliateLinkClient(http, factory.Object, NullLogger<ShopeeAffiliateLinkClient>.Instance), store);
    }

    private static AppDbContext CreateDbContext(string name)
    {
        var encryption = new Mock<Ofertio.Util.Security.IEncryptionService>();
        encryption.Setup(e => e.Encrypt(It.IsAny<string>())).Returns<string>(s => s);
        encryption.Setup(e => e.Decrypt(It.IsAny<string>())).Returns<string>(s => s);

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(name)
            .Options;

        return new AppDbContext(options, encryption.Object, new Ofertio.Database.MultiTenancy.NullCurrentTenantService());
    }
}
