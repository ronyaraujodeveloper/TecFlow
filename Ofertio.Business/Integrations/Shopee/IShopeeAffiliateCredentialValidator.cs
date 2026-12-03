namespace Ofertio.Business.Integrations.Shopee;

/// <summary>Testa AppId/Secret da Affiliate Open API antes de gravar na conta do cliente.</summary>
public interface IShopeeAffiliateCredentialValidator
{
    Task<ShopeeCredentialCheck> CheckAsync(string appId, string secret, CancellationToken cancellationToken = default);
}

public enum ShopeeCredentialCheckStatus
{
    /// <summary>A Shopee aceitou a assinatura.</summary>
    Valid,

    /// <summary>A Shopee recusou: chave errada ou conta sem acesso à Open API. Não grava.</summary>
    Invalid,

    /// <summary>Não deu para confirmar (Shopee fora do ar, tempo esgotado). Grava com aviso.</summary>
    Unknown
}

public sealed record ShopeeCredentialCheck(ShopeeCredentialCheckStatus Status, string? Message = null)
{
    public static ShopeeCredentialCheck Valid() => new(ShopeeCredentialCheckStatus.Valid);
}
