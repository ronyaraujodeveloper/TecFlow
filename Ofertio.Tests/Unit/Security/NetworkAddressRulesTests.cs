using System.Net;
using Ofertio.Business.Integrations.Common;
using Ofertio.Infrastructure.Services.Integrations.Common;

namespace Ofertio.Tests.Unit.Security;

public class NetworkAddressRulesTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("127.10.0.5")]
    [InlineData("0.0.0.0")]
    [InlineData("10.1.2.3")]
    [InlineData("100.64.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("172.17.0.2")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.0.10")]
    [InlineData("198.18.0.1")]
    [InlineData("224.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("::1")]
    [InlineData("::")]
    [InlineData("fe80::1")]
    [InlineData("fd00::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("::ffff:10.0.0.1")]
    public void IsPublic_ShouldRejectInternalAndReservedAddresses(string ip)
    {
        Assert.False(NetworkAddressRules.IsPublic(IPAddress.Parse(ip)));
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("172.15.0.1")]
    [InlineData("172.32.0.1")]
    [InlineData("100.128.0.1")]
    [InlineData("200.147.3.157")]
    [InlineData("2606:4700:4700::1111")]
    [InlineData("::ffff:8.8.8.8")]
    public void IsPublic_ShouldAcceptInternetAddresses(string ip)
    {
        Assert.True(NetworkAddressRules.IsPublic(IPAddress.Parse(ip)));
    }

    [Theory]
    [InlineData("http://127.0.0.1:9/")]
    [InlineData("http://localhost:9/")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    public async Task PublicNetworkHttpHandler_ShouldRefuseToConnectToInternalHosts(string url)
    {
        using var client = new HttpClient(PublicNetworkHttpHandler.Create());

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(url));

        Assert.Contains("non-public address", ex.ToString(), StringComparison.Ordinal);
    }
}
