using System.Text.Json;
using Microsoft.Extensions.Logging;
using Ofertio.Business.Integrations.Shopee;

namespace Ofertio.Infrastructure.Services.Integrations.Shopee;

/// <summary>
/// Consulta mínima (<c>productOfferV2</c>, 1 item) assinada com o AppId/Secret informado. Erro 10020 (assinatura,
/// credencial, timestamp) ou de permissão = credencial inválida; falha de rede ou 5xx = não confirmado.
/// </summary>
public sealed class ShopeeAffiliateCredentialValidator : IShopeeAffiliateCredentialValidator
{
    public const string ProbeQuery = "{ productOfferV2(keyword: \"celular\", page: 1, limit: 1) { nodes { itemId } } }";

    public const string InvalidMessage =
        "A Shopee recusou o AppId/Secret. Confira as duas chaves em affiliate.shopee.com.br → Open API (o Secret é sensível a maiúsculas).";

    public const string UnknownMessage =
        "Não foi possível confirmar o AppId/Secret com a Shopee agora; as chaves foram salvas e serão usadas no próximo link.";

    private readonly HttpClient _http;
    private readonly ILogger<ShopeeAffiliateCredentialValidator> _logger;

    public ShopeeAffiliateCredentialValidator(HttpClient http, ILogger<ShopeeAffiliateCredentialValidator> logger)
    {
        _http = http;
        _logger = logger;
    }

    public async Task<ShopeeCredentialCheck> CheckAsync(string appId, string secret, CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = ShopeeAffiliateGraphQl.CreateRequest(appId, secret, ShopeeAffiliateGraphQl.BuildPayload(ProbeQuery));
            using var response = await _http.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if ((int)response.StatusCode >= 500)
            {
                return new ShopeeCredentialCheck(ShopeeCredentialCheckStatus.Unknown, UnknownMessage);
            }

            var error = ShopeeAffiliateGraphQl.ReadError(body);
            if (error is null && response.IsSuccessStatusCode)
            {
                return ShopeeCredentialCheck.Valid();
            }

            _logger.LogInformation("Shopee recusou credencial de afiliado no teste. Status={Status} Erro={Erro}", (int)response.StatusCode, error);
            return new ShopeeCredentialCheck(
                ShopeeCredentialCheckStatus.Invalid,
                string.IsNullOrWhiteSpace(error) ? InvalidMessage : $"{InvalidMessage} Retorno da Shopee: {error}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _logger.LogWarning(ex, "Teste da credencial Shopee sem resposta.");
            return new ShopeeCredentialCheck(ShopeeCredentialCheckStatus.Unknown, UnknownMessage);
        }
    }
}
