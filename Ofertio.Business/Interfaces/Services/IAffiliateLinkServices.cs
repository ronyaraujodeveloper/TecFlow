using Ofertio.Business.Dto;
using Ofertio.Core.Enums;
using Ofertio.Database.Entity;

namespace Ofertio.Business.Interfaces.Services;

/// <summary>Contexto da requisição de geração de link (usuário autenticado e apelido opcional).</summary>
public interface IAffiliateLinkGenerationContext
{
    int UserId { get; set; }

    string? CustomNickname { get; set; }

    string? ClientIpAddress { get; set; }

    string? UserAgent { get; set; }

    string? ReferrerUrl { get; set; }

    /// <summary>Encurtador oficial da Shopee (br.shp.ee) capturado na última conversão.</summary>
    string? OfficialShortenedShopeeUrl { get; set; }

    /// <summary>Grupo do link em geração: vai nos subIds da Shopee para atribuir a venda ao link do Ofertio.</summary>
    Guid LinkGroupId { get; set; }

    /// <summary>Aviso da última conversão exibido junto ao link (ex.: TikTok Shop sem conta de criador conectada).</summary>
    string? GenerationWarning { get; set; }
}

/// <summary>Expansão resiliente de URLs encurtadas (301/302) até a URL canônica.</summary>
public interface IUrlExpansionService
{
    Task<string> ExpandUrlAsync(string shortenedUrl, CancellationToken cancellationToken = default);
}

/// <summary>Extrai nome e preço do produto após expandir encurtadores (pipeline por plataforma).</summary>
public interface IProductMetadataService
{
    Task<ProductMetadataDto> ExtractAsync(string productUrl, CancellationToken cancellationToken = default);

    Task<ProductMetadataDto> ExtractMetadataAsync(string inputUrl, CancellationToken cancellationToken = default) =>
        ExtractAsync(inputUrl, cancellationToken);
}

/// <summary>Resolve IntegracaoLoja a partir do escopo global e do usuário autenticado.</summary>
public interface IIntegracaoLojaScopeResolver
{
    Task<IntegracaoLoja> ResolveAsync(
        Guid storeScopeId,
        int userId,
        MarketplaceType expectedPlatform,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Cliente da Shopee Affiliate Open API: link curto oficial (<c>generateShortLink</c>) assinado com o AppId/Secret
/// da conta de afiliado do próprio cliente, para que a comissão seja creditada a ele.
/// </summary>
public interface IShopeeAffiliateLinkClient
{
    Task<ShopeeShortLinkResult> GenerateShortLinkAsync(
        IntegracaoLoja store,
        string originUrl,
        IEnumerable<string?> subIds,
        CancellationToken cancellationToken = default);
}

/// <summary>Resultado do <c>generateShortLink</c>: link oficial ou o motivo de não ter sido gerado.</summary>
public sealed record ShopeeShortLinkResult(string? ShortLink, string? FailureReason, bool CredentialsMissing = false)
{
    public bool Success => !string.IsNullOrWhiteSpace(ShortLink);

    public static ShopeeShortLinkResult Ok(string shortLink) => new(shortLink, null);

    public static ShopeeShortLinkResult Fail(string reason) => new(null, reason);

    public static ShopeeShortLinkResult NoCredentials() =>
        new(null, "Conta Shopee sem AppId/Secret da Open API de afiliados.", CredentialsMissing: true);
}

/// <summary>Cliente do programa de afiliados TikTok Shop.</summary>
public interface ITikTokAffiliateLinkClient
{
    Task<string> GenerateAffiliateLinkAsync(
        IntegracaoLoja store,
        string expandedProductUrl,
        string affiliateId,
        string? customNickname,
        CancellationToken cancellationToken = default);
}

/// <summary>Orquestra a geração omnichannel de links de afiliado.</summary>
public interface IAffiliateLinkGenerationService
{
    Task<GerarLinkAfiliadoResponseDto> GenerateAsync(
        GerarLinkAfiliadoDto request,
        int userId,
        CancellationToken cancellationToken = default);
}
