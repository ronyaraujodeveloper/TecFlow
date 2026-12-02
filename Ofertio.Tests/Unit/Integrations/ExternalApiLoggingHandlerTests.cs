using Ofertio.Infrastructure.Services.Integrations.Common;

namespace Ofertio.Tests.Unit.Integrations;

public class ExternalApiLoggingHandlerTests
{
    [Fact]
    public void MaskUrl_ShouldHideTokensAndSignatureButKeepTheRest()
    {
        var uri = new Uri(
            "https://partner.shopeemobile.com/api/v2/order/get_order_list?partner_id=100001&timestamp=1&sign=abc123&access_token=secret-token&shop_id=10&page_size=50");

        var masked = ExternalApiLoggingHandler.MaskUrl(uri);

        Assert.DoesNotContain("abc123", masked);
        Assert.DoesNotContain("secret-token", masked);
        Assert.Contains("sign=***", masked);
        Assert.Contains("access_token=***", masked);
        Assert.Contains("partner_id=100001", masked);
        Assert.Contains("shop_id=10", masked);
        Assert.Contains("page_size=50", masked);
    }

    [Fact]
    public void MaskUrl_ShouldNotTouchParametersThatOnlyContainSensitiveNames()
    {
        var masked = ExternalApiLoggingHandler.MaskUrl(new Uri("https://api.test/x?postcode=123&design=a"));

        Assert.Equal("https://api.test/x?postcode=123&design=a", masked);
    }
}
