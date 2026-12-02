namespace Ofertio.Business.Integrations.Shopee;

/// <summary>Códigos do Push Mechanism da Shopee Open Platform v2 tratados pelo Ofertio.</summary>
public static class ShopeePushCodes
{
    /// <summary>Loja autorizou o app (shop_authorization_push).</summary>
    public const int ShopAuthorized = 1;

    /// <summary>Vendedor cancelou a autorização (shop_authorization_canceled_push).</summary>
    public const int ShopAuthorizationCanceled = 2;

    /// <summary>Mudança de status de pedido (order_status_push).</summary>
    public const int OrderStatus = 3;

    /// <summary>Número de rastreio do pedido (order_trackingno_push).</summary>
    public const int OrderTrackingNumber = 4;

    /// <summary>Autorização da Open API da loja expirou (open_api_authorization_expiry).</summary>
    public const int OpenApiAuthorizationExpiry = 12;
}
