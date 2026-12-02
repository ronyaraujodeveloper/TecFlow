using System.Net;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ofertio.Business.Integrations.Shopee;

namespace Ofertio.Infrastructure.Services.Integrations.Shopee;

public class ShopeeIntegrationClient : IShopeeIntegrationClient
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<ShopeeIntegrationClient> _logger;
    private readonly bool _isProduction;

    public ShopeeIntegrationClient(
        HttpClient httpClient,
        IOptions<ShopeeIntegrationOptions> options,
        ILogger<ShopeeIntegrationClient> logger,
        IHostEnvironment? hostEnvironment = null)
    {
        _httpClient = httpClient;
        Options = options.Value;
        _logger = logger;
        _isProduction = hostEnvironment?.IsProduction() == true;
    }

    public string PlatformName => "Shopee";

    public ShopeeIntegrationOptions Options { get; }

    public bool IsSandboxMode => Options.IsSandboxMode;

    public Task<HttpResponseMessage> GetAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        if (TryCreateSandboxResponse(HttpMethod.Get, relativePath, out var sandbox))
        {
            return Task.FromResult(sandbox);
        }

        return _httpClient.GetAsync(NormalizePath(relativePath), cancellationToken);
    }

    public Task<HttpResponseMessage> PostAsync(
        string relativePath,
        HttpContent content,
        CancellationToken cancellationToken = default)
    {
        if (TryCreateSandboxResponse(HttpMethod.Post, relativePath, out var sandbox))
        {
            return Task.FromResult(sandbox);
        }

        return _httpClient.PostAsync(NormalizePath(relativePath), content, cancellationToken);
    }

    public string BuildSandboxTrackedUrl(
        string productUrl,
        string? subId = null,
        string? universalLink = null,
        string? deepLink = null) =>
        ShopeeCommissionUrlBuilder.Merge(
            productUrl,
            Options.SandboxTrackingCode,
            subId,
            universalLink,
            deepLink);

    private bool TryCreateSandboxResponse(HttpMethod method, string relativePath, out HttpResponseMessage response)
    {
        if (!IsSandboxMode)
        {
            response = null!;
            return false;
        }

        if (_isProduction)
        {
            // Em produção, sem PartnerId/PartnerKey reais, falha visível em vez de sucesso simulado.
            _logger.LogError(
                "Shopee Open Platform sem credenciais de partner em produção ({Section}). {Method} {Path} recusado.",
                ShopeeIntegrationOptions.SectionName,
                method,
                relativePath);
            response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            {
                Content = new StringContent(
                    "{\"error\":\"partner_not_configured\",\"message\":\"Shopee Open Platform sem PartnerId/PartnerKey.\"}",
                    Encoding.UTF8,
                    "application/json")
            };
            return true;
        }

        _logger.LogInformation(
            "Shopee sandbox: credenciais vazias em {Section}. Ignorando {Method} {Path} e usando tracking {TrackingCode}.",
            ShopeeIntegrationOptions.SectionName,
            method,
            relativePath,
            Options.SandboxTrackingCode);

        response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                $"{{\"sandbox\":true,\"tracking_code\":\"{Options.SandboxTrackingCode}\"}}",
                Encoding.UTF8,
                "application/json")
        };
        return true;
    }

    private static string NormalizePath(string relativePath) =>
        relativePath.TrimStart('/');
}
