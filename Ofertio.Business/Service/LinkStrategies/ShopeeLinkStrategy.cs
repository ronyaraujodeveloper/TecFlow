using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ofertio.Business.Integrations.Auth;
using Ofertio.Business.Integrations.Shopee;
using Ofertio.Business.Interfaces.Services;
using Ofertio.Core.Enums;
using Ofertio.Database.Entity;

namespace Ofertio.Business.Service.LinkStrategies;

/// <summary>Estratégia Shopee com unshorten, extração ShopId/ItemId e URL de comissão rastreada.</summary>
public sealed class ShopeeLinkStrategy : IPlatformLinkStrategy
{
    private readonly IUrlExpansionService _urlExpansionService;
    private readonly IIntegracaoLojaScopeResolver _storeResolver;
    private readonly IAffiliateLinkGenerationContext _generationContext;
    private readonly IShopeeAffiliateLinkClient _affiliateLinkClient;
    private readonly ShopeeIntegrationOptions _options;
    private readonly IHostEnvironment _hostEnvironment;
    private readonly ILogger<ShopeeLinkStrategy> _logger;

    public const string MissingCredentialsWarning =
        "Link gerado sem a API oficial da Shopee: cadastre o AppId e o Secret da sua Open API de afiliados na conta Shopee para garantir a comissão.";

    public const string ApiFailureWarning =
        "A API oficial da Shopee não gerou o link curto agora; foi usado um link direto, sem garantia de comissão.";

    public ShopeeLinkStrategy(
        IUrlExpansionService urlExpansionService,
        IIntegracaoLojaScopeResolver storeResolver,
        IAffiliateLinkGenerationContext generationContext,
        IShopeeAffiliateLinkClient affiliateLinkClient,
        IOptions<ShopeeIntegrationOptions> options,
        IHostEnvironment hostEnvironment,
        ILogger<ShopeeLinkStrategy> logger)
    {
        _urlExpansionService = urlExpansionService;
        _storeResolver = storeResolver;
        _generationContext = generationContext;
        _affiliateLinkClient = affiliateLinkClient;
        _options = options.Value;
        _hostEnvironment = hostEnvironment;
        _logger = logger;
    }

    private static readonly Regex DesktopItemRegex = new(
        @"i\.(?<shopId>\d+)\.(?<itemId>\d+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public MarketplaceType PlatformType => MarketplaceType.Shopee;

    public string PlatformName => "Shopee";

    public bool CanProcess(string url) => ShopeeLinkHostMatcher.IsShopeeUrl(url);

    public async Task<string> GenerateDeepLinkAsync(
        string originalUrl,
        Guid storeId,
        string affiliateId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(affiliateId))
        {
            throw new AffiliateLinkGenerationException("Código de afiliado não informado.");
        }

        var store = await _storeResolver.ResolveAsync(
            storeId,
            _generationContext.UserId,
            MarketplaceType.Shopee,
            cancellationToken);

        if (TryExtractDesktopProductIds(originalUrl, out var desktopIds))
        {
            _logger.LogInformation(
                "Shopee desktop i.shop.item extraído. ShopId={ShopId} ItemId={ItemId}",
                desktopIds.ShopId,
                desktopIds.ItemId);

            return await ConvertCleanProductUrlAsync(
                store,
                desktopIds,
                originalUrl.Trim(),
                usedHomologIds: false,
                cancellationToken);
        }

        var workingUrl = ShopeeProductUrlParser.Sanitize(originalUrl);
        if (string.IsNullOrWhiteSpace(workingUrl))
        {
            workingUrl = originalUrl.Trim();
        }

        if (ShopeeLinkHostMatcher.IsShortenerUrl(workingUrl)
            || !ShopeeProductUrlParser.TryParse(workingUrl, out _))
        {
            _logger.LogInformation("Expandindo URL encurtada Shopee antes da geração do link de afiliado.");
            workingUrl = ShopeeProductUrlParser.Sanitize(
                await _urlExpansionService.ExpandUrlAsync(workingUrl, cancellationToken));
        }

        var allowHomologFallback = HomologMarketplaceAuth.ShouldSkipRemoteOAuth(
            _hostEnvironment.EnvironmentName,
            authorizationCode: null)
            || _options.IsSandboxMode;

        if (!CanProcess(workingUrl) && !allowHomologFallback)
        {
            throw new AffiliateLinkGenerationException(ShopeeProductUrlParser.UnrecognizedLinkMessage);
        }

        ShopeeProductUrlIds productIds;
        try
        {
            productIds = ShopeeProductUrlParser.ParseOrThrow(
                workingUrl,
                originalUrl.Trim(),
                allowHomologFallback);
        }
        catch (AffiliateLinkGenerationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Falha ao analisar URL Shopee: {Url}", originalUrl);
            throw new AffiliateLinkGenerationException(
                ShopeeProductUrlParser.UnrecognizedLinkMessage,
                ex);
        }

        var usedHomologIds = productIds.ShopId == ShopeeProductUrlParser.HomologShopId
            && productIds.ItemId == ShopeeProductUrlParser.HomologItemId
            && !ShopeeProductUrlParser.TryParse(workingUrl, out _);

        if (usedHomologIds)
        {
            workingUrl = ShopeeCommissionUrlBuilder.ToUniversalWebUrl(productIds);
            _logger.LogInformation(
                "Shopee homologação: IDs simulados a partir do hash {ShortHash}. ShopId={ShopId} ItemId={ItemId}",
                ShopeeProductUrlParser.TryExtractShortHash(originalUrl),
                productIds.ShopId,
                productIds.ItemId);
        }
        else
        {
            workingUrl = ShopeeProductUrlParser.Sanitize(workingUrl);
            if (string.IsNullOrWhiteSpace(workingUrl) || !ShopeeProductUrlParser.TryParse(workingUrl, out _))
            {
                workingUrl = ShopeeCommissionUrlBuilder.ToUniversalWebUrl(productIds);
            }

            _logger.LogInformation(
                "Shopee URL expandida extraída. ShopId={ShopId} ItemId={ItemId} CleanUrl={CleanUrl}",
                productIds.ShopId,
                productIds.ItemId,
                workingUrl);
        }

        return await ConvertCleanProductUrlAsync(
            store,
            productIds,
            originalUrl.Trim(),
            usedHomologIds,
            cancellationToken);
    }

    public static bool TryExtractDesktopProductIds(string? url, out ShopeeProductUrlIds ids)
    {
        ids = default;
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        var match = DesktopItemRegex.Match(url);
        if (!match.Success)
        {
            return false;
        }

        ids = new ShopeeProductUrlIds(match.Groups["shopId"].Value, match.Groups["itemId"].Value);
        return !string.IsNullOrWhiteSpace(ids.ShopId) && !string.IsNullOrWhiteSpace(ids.ItemId);
    }

    private async Task<string> ConvertCleanProductUrlAsync(
        IntegracaoLoja store,
        ShopeeProductUrlIds productIds,
        string originalUrl,
        bool usedHomologIds,
        CancellationToken cancellationToken)
    {
        if (usedHomologIds)
        {
            var homologUrl = ShopeeCommissionUrlBuilder.BuildHomologConvertedLink(
                ShopeeProductUrlParser.TryExtractShortHash(originalUrl));
            AssignOfficialShortUrl(homologUrl, originalUrl);
            return homologUrl;
        }

        var official = await _affiliateLinkClient.GenerateShortLinkAsync(
            store,
            ShopeeCommissionUrlBuilder.ToUniversalWebUrl(productIds),
            [
                ShopeeLinkAttribution.SourceSubId,
                ShopeeLinkAttribution.BuildGroupSubId(_generationContext.LinkGroupId),
                store.FriendlyName,
                _generationContext.CustomNickname
            ],
            cancellationToken);

        if (official.Success)
        {
            _logger.LogInformation(
                "Shopee link curto oficial gerado. ShopId={ShopId} ItemId={ItemId} StoreId={StoreId}",
                productIds.ShopId,
                productIds.ItemId,
                store.Id);
            _generationContext.OfficialShortenedShopeeUrl = official.ShortLink!.Trim();
            return official.ShortLink.Trim();
        }

        var subId = ShopeeCommissionUrlBuilder.ResolveUniversalSubId(store);
        var affiliateUrl = ShopeeCommissionUrlBuilder.BuildUniversalDeeplink(productIds, subId);
        _generationContext.GenerationWarning = official.CredentialsMissing ? MissingCredentialsWarning : ApiFailureWarning;
        _logger.LogWarning(
            "Shopee sem link curto oficial ({Motivo}); usando Universal Link sem garantia de comissão. ShopId={ShopId} ItemId={ItemId} StoreId={StoreId}",
            official.FailureReason,
            productIds.ShopId,
            productIds.ItemId,
            store.Id);

        AssignOfficialShortUrl(affiliateUrl, originalUrl);
        return affiliateUrl;
    }

    private void AssignOfficialShortUrl(string affiliateUrl, string originalUrl)
    {
        if (ShopeeOfficialShortUrl.IsOfficialShortener(_generationContext.OfficialShortenedShopeeUrl))
        {
            _generationContext.OfficialShortenedShopeeUrl =
                ShopeeOfficialShortUrl.Sanitize(_generationContext.OfficialShortenedShopeeUrl!);
            return;
        }

        if (ShopeeOfficialShortUrl.IsOfficialShortener(originalUrl))
        {
            _generationContext.OfficialShortenedShopeeUrl = ShopeeOfficialShortUrl.Sanitize(originalUrl);
            return;
        }

        _generationContext.OfficialShortenedShopeeUrl = affiliateUrl;
    }
}
