using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Ofertio.Business.Integrations.Common;
using Ofertio.Business.Integrations.Shopee;
using Ofertio.Business.Integrations.TikTokShop;
using Ofertio.Business.Interfaces.Services;
using Ofertio.Infrastructure.Services.Integrations.Common;
using Ofertio.Infrastructure.Services.Service.ExternalServices;

namespace Ofertio.Infrastructure.Services.LinkStrategies;

public static class AffiliateLinkInfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddAffiliateLinkInfrastructureServices(this IServiceCollection services)
    {
        // Estes clientes abrem URLs informadas por usuários (inclusive na página pública anônima):
        // o handler só conecta em IPs da internet pública, nunca na rede interna (SSRF).
        // UrlExpansion não segue redirecionamentos: o UrlExpansionService decide salto a salto
        // (ex.: para na página de produto do Mercado Livre sem baixá-la).
        services.AddHttpClient(IntegrationHttpClientNames.UrlExpansion)
            .ConfigurePrimaryHttpMessageHandler(() => PublicNetworkHttpHandler.Create(allowAutoRedirect: false))
            .ConfigureHttpClient(ConfigureExpansionClient);

        services.AddHttpClient(IntegrationHttpClientNames.UrlExpansionFollow)
            .ConfigurePrimaryHttpMessageHandler(() => PublicNetworkHttpHandler.Create())
            .ConfigureHttpClient(ConfigureExpansionClient);

        services.AddHttpClient(IntegrationHttpClientNames.UrlResolver)
            .ConfigurePrimaryHttpMessageHandler(() => PublicNetworkHttpHandler.Create())
            .ConfigureHttpClient(ConfigureExpansionClient);

        services.AddHttpClient(IntegrationHttpClientNames.ProductMetadata)
            .ConfigurePrimaryHttpMessageHandler(ProductMetadataService.CreateShopeeCookieHandler)
            .ConfigureHttpClient(ConfigureAntiBotBrowserClient);

        services.AddScoped<IUrlExpansionService, UrlExpansionService>();
        services.AddScoped<IUrlResolverService, UrlResolverService>();
        services.AddScoped<IAffiliateLinkConverterService, AffiliateLinkConverterService>();
        services.AddScoped<IProductMetadataService, ProductMetadataService>();
        services.AddScoped<IShopeeService, ShopeeService>();
        services.AddScoped<IIntegracaoLojaScopeResolver, IntegracaoLojaScopeResolver>();
        services.AddScoped<IPublicConverterPageService, Ofertio.Infrastructure.Services.PublicPages.PublicConverterPageService>();
        services.AddScoped<IPublicPageProfileService, Ofertio.Infrastructure.Services.PublicPages.PublicPageProfileService>();
        services.AddScoped<IPublicPageEventService, Ofertio.Infrastructure.Services.PublicPages.PublicPageEventService>();
        services.AddScoped<Ofertio.Infrastructure.Services.PublicPages.JoinLinkHealthService>();
        services.AddScoped<Ofertio.Infrastructure.Services.PublicPages.IpRetentionService>();
        services.AddSingleton<IGeoLocationService, Ofertio.Infrastructure.Services.Geo.MaxMindGeoLocationService>();
        services.AddSingleton<ILocationCatalog, Ofertio.Infrastructure.Services.Geo.LocationCatalog>();

        services.AddHttpClient<IShopeeAffiliateLinkClient, ShopeeAffiliateLinkClient>((sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<ShopeeIntegrationOptions>>().Value;
            client.BaseAddress = new Uri(options.AffiliateApiBaseUrl.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        });

        services.AddHttpClient<ITikTokAffiliateLinkClient, TikTokAffiliateLinkClient>((sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<TikTokShopIntegrationOptions>>().Value;
            client.BaseAddress = new Uri(options.ApiBaseUrl.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        });

        return services;
    }

    private static void ConfigureExpansionClient(HttpClient client)
    {
        client.Timeout = TimeSpan.FromSeconds(15);
        ApplyAntiBotBrowserHeaders(client);
        client.DefaultRequestHeaders.TryAddWithoutValidation("Upgrade-Insecure-Requests", "1");
    }

    private static void ConfigureAntiBotBrowserClient(HttpClient client)
    {
        client.Timeout = TimeSpan.FromSeconds(10);
        ApplyAntiBotBrowserHeaders(client);
    }

    private static void ApplyAntiBotBrowserHeaders(HttpClient client)
    {
        client.DefaultRequestHeaders.UserAgent.Clear();
        client.DefaultRequestHeaders.TryAddWithoutValidation(
            "User-Agent",
            "Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1");
        client.DefaultRequestHeaders.TryAddWithoutValidation(
            "Accept",
            "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "pt-BR,pt;q=0.9,en-US;q=0.8");
    }
}
