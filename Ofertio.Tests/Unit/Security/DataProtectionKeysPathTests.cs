using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Ofertio.Infrastructure.Security;

namespace Ofertio.Tests.Unit.Security;

public class DataProtectionKeysPathTests
{
    private static IConfiguration Build(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    // Caminhos montados com Path.Combine sobre a pasta temporária: o teste vale em Windows e em Linux (CI e produção).
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ofertio-dp-tests");

    [Fact]
    public void ResolveKeysPath_ShouldCombineRelativePathWithContentRoot()
    {
        var contentRoot = Path.Combine(Root, "api");
        var configuration = Build(
            (DataProtectionRegistrationExtensions.KeysPathSetting, "App_Data/OfertioDataProtectionKeys"),
            (HostDefaults.ContentRootKey, contentRoot));

        var path = DataProtectionRegistrationExtensions.ResolveKeysPath(configuration);

        Assert.Equal(Path.GetFullPath(Path.Combine(contentRoot, "App_Data", "OfertioDataProtectionKeys")), Path.GetFullPath(path));
    }

    [Fact]
    public void ResolveKeysPath_ShouldKeepAbsolutePath()
    {
        var absoluteKeys = Path.Combine(Root, "api", "App_Data", "OfertioDataProtectionKeys");
        var configuration = Build(
            (DataProtectionRegistrationExtensions.KeysPathSetting, absoluteKeys),
            (HostDefaults.ContentRootKey, Path.Combine(Root, "outro-content-root")));

        var path = DataProtectionRegistrationExtensions.ResolveKeysPath(configuration);

        Assert.Equal(absoluteKeys, path);
    }

    [Fact]
    public void ResolveKeysPath_ShouldFallBackToProgramDataOfertio()
    {
        var path = DataProtectionRegistrationExtensions.ResolveKeysPath(Build());

        Assert.EndsWith(Path.Combine("Ofertio", "DataProtectionKeys"), path);
    }

    [Fact]
    public void ApplicationName_ShouldStayLegacyToKeepProtectedTokensReadable()
    {
        Assert.Equal("TecFlow", DataProtectionRegistrationExtensions.ApplicationName);
        Assert.Equal("TecFlow.MarketplaceTokens.v1", SecurityEncryptionService.Purpose);
    }
}
