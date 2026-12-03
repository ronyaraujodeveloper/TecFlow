using Microsoft.Extensions.Logging;
using Ofertio.Business.Dto;
using Ofertio.Business.Integrations.MercadoLivre;
using Ofertio.Business.Interfaces.Services;
using Ofertio.Business.Service.LinkStrategies;

namespace Ofertio.Infrastructure.Services.LinkStrategies;

public sealed class UrlResolverService : IUrlResolverService
{
    private readonly IUrlExpansionService _expansion;
    private readonly ILogger<UrlResolverService> _logger;

    public UrlResolverService(IUrlExpansionService expansion, ILogger<UrlResolverService> logger)
    {
        _expansion = expansion;
        _logger = logger;
    }

    public async Task<UrlResolverResultDto> ResolveCanonicalAsync(
        string capturedUrl,
        CancellationToken cancellationToken = default)
    {
        var working = (capturedUrl ?? string.Empty).Trim();
        if (!Uri.TryCreate(working, UriKind.Absolute, out var start)
            || (start.Scheme != Uri.UriSchemeHttp && start.Scheme != Uri.UriSchemeHttps))
        {
            return new UrlResolverResultDto { CanonicalUrl = working };
        }

        working = start.ToString();
        try
        {
            // Uma única cadeia de redirecionamentos, seguida salto a salto pelo serviço de expansão.
            working = await _expansion.ExpandUrlAsync(working, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "URL expansion failed while resolving canonical URL. Url={Url}", capturedUrl);
        }

        if (MercadoLivreShowcaseRules.TryExtractFocusedProductUrl(working, out var focusedProductUrl))
        {
            _logger.LogInformation(
                "Vitrine Meli Social convertida no produto focado. Url={Url} Produto={ProductUrl}",
                capturedUrl,
                focusedProductUrl);
            working = focusedProductUrl;
        }

        if (UrlUnshortenerService.IsSupportedMarketplaceUrl(working))
        {
            working = UrlUnshortenerService.StripForeignTracking(working);
        }

        UrlUnshortenerService.TryDetectMarketplace(working, out var platform);
        return new UrlResolverResultDto
        {
            CanonicalUrl = working,
            Platform = UrlUnshortenerService.IsSupportedMarketplaceUrl(working) ? platform : null,
            IsMarketplace = UrlUnshortenerService.IsSupportedMarketplaceUrl(working)
        };
    }
}
