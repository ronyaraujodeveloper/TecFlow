using Ofertio.Core.Enums;
using System.Text.Json.Serialization;

namespace Ofertio.Business.Dto;

public class IntegracaoLojaDto
{
    [JsonPropertyName("platformType")]
    [JsonConverter(typeof(MarketplaceTypeJsonConverter))]
    public MarketplaceType PlatformType { get; set; } = MarketplaceType.Shopee;

    /// <summary>Authorization code retornado pelo callback OAuth do marketplace.</summary>
    [JsonPropertyName("authorizationCode")]
    [JsonConverter(typeof(FlexibleJsonStringConverter))]
    public string AuthorizationCode { get; set; } = string.Empty;

    /// <summary>Identificador da loja na plataforma (aceita string ou número JSON).</summary>
    [JsonPropertyName("shopId")]
    [JsonConverter(typeof(FlexibleJsonStringConverter))]
    public string ShopId { get; set; } = string.Empty;

    /// <summary>Apelido amigável definido pelo usuário no painel.</summary>
    [JsonPropertyName("friendlyName")]
    [JsonConverter(typeof(FlexibleJsonStringConverter))]
    public string FriendlyName { get; set; } = string.Empty;

    /// <summary>ID de afiliado / Tracking ID da Shopee (opcional; usado em sub_id do Universal Link).</summary>
    [JsonPropertyName("trackingId")]
    [JsonConverter(typeof(FlexibleJsonStringConverter))]
    public string? TrackingId { get; set; }

    /// <summary>Shopee: AppId da Open API de afiliados do próprio cliente (painel affiliate.shopee.com.br → Open API).</summary>
    [JsonPropertyName("affiliateAppId")]
    [JsonConverter(typeof(FlexibleJsonStringConverter))]
    public string? AffiliateAppId { get; set; }

    /// <summary>Shopee: Secret da Open API de afiliados. Só entrada; gravado criptografado e nunca devolvido.</summary>
    [JsonPropertyName("affiliateSecret")]
    public string? AffiliateSecret { get; set; }

    /// <summary>Redirect URI usada na autorização OAuth (obrigatória na troca do code do Mercado Livre).</summary>
    [JsonPropertyName("redirectUri")]
    public string? RedirectUri { get; set; }

    /// <summary>PKCE do Mercado Livre: vem só do state selado no callback, nunca do corpo da requisição.</summary>
    [JsonIgnore]
    public string? CodeVerifier { get; set; }
}
