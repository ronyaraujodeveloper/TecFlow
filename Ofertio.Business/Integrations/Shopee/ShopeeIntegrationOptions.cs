namespace Ofertio.Business.Integrations.Shopee;

/// <summary>Credenciais e endpoints da Shopee Open Platform (produção).</summary>
public class ShopeeIntegrationOptions
{
    public const string SectionName = "Integrations:Shopee";

    public string PartnerId { get; set; } = string.Empty;
    public string PartnerKey { get; set; } = string.Empty;
    public string AppSecret { get; set; } = string.Empty;
    public string AppKey { get; set; } = string.Empty;
    public string AppSignature { get; set; } = string.Empty;
    public string ApiBaseUrl { get; set; } = "https://partner.shopeemobile.com/api/v2/";
    public string AuthPartnerPath { get; set; } = "shop/auth_partner";
    public string TokenPath { get; set; } = "auth/token/get";
    public string RefreshTokenPath { get; set; } = "auth/access_token/get";
    public string GetItemListPath { get; set; } = "product/get_item_list";
    public string GetItemBaseInfoPath { get; set; } = "product/get_item_base_info";
    public string GetModelListPath { get; set; } = "product/get_model_list";
    public string GetOrderListPath { get; set; } = "order/get_order_list";
    public string GetOrderDetailPath { get; set; } = "order/get_order_detail";
    public string UpdateStockPath { get; set; } = "product/update_stock";
    /// <summary>Shopee Affiliate Open API (GraphQL). Credenciais globais servem só para busca/radar; o link curto usa o AppId do cliente.</summary>
    public string AffiliateApiBaseUrl { get; set; } = ShopeeAffiliateGraphQl.DefaultBaseUrl;
    public string? AffiliateAppId { get; set; }
    public string? AffiliateSecret { get; set; }
    public string SandboxTrackingCode { get; set; } = ShopeeSandboxLinkBuilder.DefaultTrackingCode;
    public string WebhookCallbackUrl { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 100;
    public bool EnableRequestLogging { get; set; } = true;

    /// <summary>
    /// AppId global da Affiliate Open API (cofre Master: "Afiliados — AppKey"). Nunca cai para PartnerId:
    /// Open Platform e Afiliados são programas com chaves diferentes.
    /// </summary>
    public string? ResolveAffiliateAppId() => FirstNonEmpty(AffiliateAppId, AppKey);

    public string? ResolveAffiliateSecret() => FirstNonEmpty(AffiliateSecret, AppSecret);

    public bool HasAffiliateCredentials =>
        !string.IsNullOrWhiteSpace(ResolveAffiliateAppId())
        && !string.IsNullOrWhiteSpace(ResolveAffiliateSecret());

    /// <summary>PartnerId fictício usado nos appsettings de exemplo.</summary>
    public const long SandboxPartnerId = 100000;

    /// <summary>Credenciais reais da Open Platform v2 (Partner API: OAuth da loja, catálogo, pedidos).</summary>
    public bool HasPartnerCredentials =>
        long.TryParse(PartnerId, out var id) && id > 0 && id != SandboxPartnerId
        && !string.IsNullOrWhiteSpace(PartnerKey);

    /// <summary>Sem credenciais reais de partner, a Open Platform roda em modo sandbox (homologação).</summary>
    public bool IsSandboxMode => !HasPartnerCredentials;

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }
}
