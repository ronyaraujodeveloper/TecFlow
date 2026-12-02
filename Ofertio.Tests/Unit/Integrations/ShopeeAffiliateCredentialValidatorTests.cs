using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Ofertio.Business.Integrations.Shopee;
using Ofertio.Infrastructure.Services.Integrations.Shopee;
using Ofertio.Tests.Helpers;

namespace Ofertio.Tests.Unit.Integrations;

public class ShopeeAffiliateCredentialValidatorTests
{
    [Fact]
    public async Task CheckAsync_ShouldBeValid_WhenShopeeAnswersData()
    {
        string? auth = null;
        var sut = Create(new StubHttpMessageHandler(request =>
        {
            auth = request.Headers.GetValues("Authorization").Single();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"data":{"productOfferV2":{"nodes":[]}}}""") };
        }));

        var result = await sut.CheckAsync("183001", "segredo");

        Assert.Equal(ShopeeCredentialCheckStatus.Valid, result.Status);
        Assert.StartsWith("SHA256 Credential=183001, Timestamp=", auth);
    }

    [Fact]
    public async Task CheckAsync_ShouldBeInvalid_WhenSignatureIsRefused()
    {
        var sut = Create(StubHttpMessageHandler.WithJsonResponse(
            """{"errors":[{"message":"Invalid Credential","extensions":{"code":10020}}]}"""));

        var result = await sut.CheckAsync("183001", "errado");

        Assert.Equal(ShopeeCredentialCheckStatus.Invalid, result.Status);
        Assert.Contains("10020: Invalid Credential", result.Message);
    }

    [Fact]
    public async Task CheckAsync_ShouldBeUnknown_WhenShopeeIsDown()
    {
        var down = Create(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway)));
        var timeout = Create(new StubHttpMessageHandler(_ => throw new TaskCanceledException()));

        Assert.Equal(ShopeeCredentialCheckStatus.Unknown, (await down.CheckAsync("1", "s")).Status);
        Assert.Equal(ShopeeCredentialCheckStatus.Unknown, (await timeout.CheckAsync("1", "s")).Status);
    }

    private static ShopeeAffiliateCredentialValidator Create(HttpMessageHandler handler) =>
        new(
            new HttpClient(handler) { BaseAddress = new Uri("https://open-api.affiliate.shopee.com.br/") },
            NullLogger<ShopeeAffiliateCredentialValidator>.Instance);
}
