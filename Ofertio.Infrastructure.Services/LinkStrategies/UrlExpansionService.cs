using Microsoft.Extensions.Logging;
using Ofertio.Business.Integrations;
using Ofertio.Business.Integrations.MercadoLivre;
using Ofertio.Business.Interfaces.Services;
using Ofertio.Business.Service.LinkStrategies;

namespace Ofertio.Infrastructure.Services.LinkStrategies;

/// <summary>Expansão cíclica de URLs encurtadas via cabeçalho Location (301/302).</summary>
public sealed class UrlExpansionService : IUrlExpansionService
{
    private static readonly int[] RedirectStatusCodes = [301, 302, 303, 307, 308];

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<UrlExpansionService> _logger;

    public UrlExpansionService(IHttpClientFactory httpClientFactory, ILogger<UrlExpansionService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<string> ExpandUrlAsync(string shortenedUrl, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(shortenedUrl))
        {
            throw new AffiliateLinkGenerationException("URL encurtada não informada.");
        }

        if (!Uri.TryCreate(shortenedUrl.Trim(), UriKind.Absolute, out var currentUri))
        {
            throw new AffiliateLinkGenerationException("URL informada é inválida.");
        }

        var originalUrl = currentUri.ToString();
        var currentUrl = originalUrl;
        var maxHops = UniversalLinkResolverEngine.MaxHops;

        if (ShouldPreferAutoRedirect(currentUrl))
        {
            currentUrl = SanitizeExpandedUrl(
                await FollowWithAutoRedirectAsync(currentUrl, cancellationToken),
                originalUrl);
            if (!AffiliateTrackingIdValidator.IsShortenerUrl(currentUrl)
                && !string.Equals(currentUrl, originalUrl, StringComparison.OrdinalIgnoreCase))
            {
                return AffiliateTrackingIdValidator.UnwrapTikTokLoginRedirect(currentUrl);
            }
        }

        var client = _httpClientFactory.CreateClient(Ofertio.Business.Integrations.Common.IntegrationHttpClientNames.UrlExpansion);

        for (var hop = 0; hop < maxHops; hop++)
        {
            if (IsMercadoLivreProductUrl(currentUrl))
            {
                break;
            }

            using var response = await SendWithoutAutoRedirectAsync(client, currentUrl, cancellationToken);
            var requestUri = SanitizeExpandedUrl(response.RequestMessage?.RequestUri?.ToString(), currentUrl);
            if (!string.Equals(requestUri, currentUrl, StringComparison.OrdinalIgnoreCase))
            {
                currentUrl = requestUri;
            }

            string? nextUrl = null;
            if (IsRedirect(response))
            {
                nextUrl = SanitizeExpandedUrl(ResolveRedirectLocation(currentUrl, response), currentUrl);
            }
            else if (!MercadoLivreAvailabilityRules.IsMercadoLivreUrl(currentUrl))
            {
                var html = await TryReadHtmlAsync(response, cancellationToken);
                nextUrl = UrlUnshortenerService.TryExtractRedirectFromHtml(html, currentUrl);
                if (!string.IsNullOrWhiteSpace(nextUrl))
                {
                    nextUrl = SanitizeExpandedUrl(nextUrl, currentUrl);
                }
            }

            if (string.IsNullOrWhiteSpace(nextUrl)
                || string.Equals(nextUrl, currentUrl, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            _logger.LogDebug("ExpandUrl hop {Hop}: {From} -> {To}", hop + 1, currentUrl, nextUrl);
            currentUrl = nextUrl;
        }

        if (AffiliateTrackingIdValidator.IsShortenerUrl(currentUrl))
        {
            currentUrl = SanitizeExpandedUrl(
                await FollowWithAutoRedirectAsync(currentUrl, cancellationToken),
                currentUrl);
        }

        return FinalizeExpandedUrl(currentUrl, originalUrl);
    }

    /// <summary>Página de produto do Mercado Livre já identificada pelo MLB: o HTML público nunca é baixado.</summary>
    private static bool IsMercadoLivreProductUrl(string url) =>
        MercadoLivreAvailabilityRules.IsMercadoLivreUrl(url)
        && !MercadoLivreProductUrlParser.IsSecShortUrl(url)
        && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && !uri.Host.StartsWith("click", StringComparison.OrdinalIgnoreCase)
        && MercadoLivreProductUrlParser.TryParse(uri.GetLeftPart(UriPartial.Path), out _);

    private static string FinalizeExpandedUrl(string currentUrl, string originalUrl)
    {
        var sanitized = AffiliateTrackingIdValidator.UnwrapTikTokLoginRedirect(
            SanitizeExpandedUrl(currentUrl, originalUrl));
        return UrlUnshortenerService.IsSupportedMarketplaceUrl(sanitized)
            ? UrlUnshortenerService.StripForeignTracking(sanitized)
            : sanitized;
    }

    private static async Task<string?> TryReadHtmlAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Content is null)
        {
            return null;
        }

        try
        {
            var html = await response.Content.ReadAsStringAsync(cancellationToken);
            return html.Length <= 131_072 ? html : html[..131_072];
        }
        catch
        {
            return null;
        }
    }

    private async Task<string> FollowWithAutoRedirectAsync(string url, CancellationToken cancellationToken)
    {
        try
        {
            var followClient = _httpClientFactory.CreateClient(
                Ofertio.Business.Integrations.Common.IntegrationHttpClientNames.UrlExpansionFollow);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            AddRequestHeaders(request);
            using var response = await followClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            var finalUrl = SanitizeExpandedUrl(response.RequestMessage?.RequestUri?.ToString(), url);
            if (!string.Equals(finalUrl, url, StringComparison.OrdinalIgnoreCase)
                || Uri.TryCreate(finalUrl, UriKind.Absolute, out _))
            {
                _logger.LogDebug("ExpandUrl auto-redirect: {From} -> {To}", url, finalUrl);
                return AffiliateTrackingIdValidator.UnwrapTikTokLoginRedirect(finalUrl);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Falha ao seguir redirecionamento automático de {Url}.", url);
        }

        return url;
    }

    private static async Task<HttpResponseMessage> SendWithoutAutoRedirectAsync(
        HttpClient client,
        string url,
        CancellationToken cancellationToken)
    {
        using var getRequest = new HttpRequestMessage(HttpMethod.Get, url);
        AddRequestHeaders(getRequest);
        var getResponse = await client.SendAsync(
            getRequest,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        if (IsRedirect(getResponse)
            || (getResponse.StatusCode != System.Net.HttpStatusCode.MethodNotAllowed
                && getResponse.StatusCode != System.Net.HttpStatusCode.NotImplemented))
        {
            return getResponse;
        }

        getResponse.Dispose();
        using var headRequest = new HttpRequestMessage(HttpMethod.Head, url);
        AddRequestHeaders(headRequest);
        return await client.SendAsync(
            headRequest,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
    }

    // User-Agent, Accept, Accept-Language e Upgrade-Insecure-Requests vêm do cliente nomeado
    // (AffiliateLinkInfrastructureServiceCollectionExtensions); aqui só o que é por requisição.
    private static void AddRequestHeaders(HttpRequestMessage request) =>
        request.Headers.TryAddWithoutValidation("Referer", "https://www.tiktok.com/");

    private static bool ShouldPreferAutoRedirect(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var host = uri.Host.ToLowerInvariant();
        return host.Contains("onelink.me", StringComparison.Ordinal)
            || host.Contains("meli.la", StringComparison.Ordinal)
            || host.Contains("vt.tiktok.com", StringComparison.Ordinal)
            || host.Contains("vm.tiktok.com", StringComparison.Ordinal)
            || host.Contains("magalu.me", StringComparison.Ordinal)
            || host.Contains("bit.ly", StringComparison.Ordinal);
    }

    private static string SanitizeExpandedUrl(string? candidate, string fallback)
    {
        if (string.IsNullOrWhiteSpace(candidate)
            || AffiliateTrackingIdValidator.IsBooleanLiteral(candidate)
            || !Uri.TryCreate(candidate.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return fallback;
        }

        return uri.ToString();
    }

    private static bool IsRedirect(HttpResponseMessage response) =>
        RedirectStatusCodes.Contains((int)response.StatusCode);

    private static string? ResolveRedirectLocation(string currentUrl, HttpResponseMessage response)
    {
        var location = response.Headers.Location;
        if (location is null)
        {
            return null;
        }

        if (location.IsAbsoluteUri)
        {
            return location.ToString();
        }

        return Uri.TryCreate(new Uri(currentUrl), location, out var resolved)
            ? resolved.ToString()
            : null;
    }
}
