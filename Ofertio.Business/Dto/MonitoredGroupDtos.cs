using Ofertio.Core.Enums;

namespace Ofertio.Business.Dto;

public class MonitoredGroupDto
{
    public string GroupKey { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Channel { get; set; } = string.Empty;
}

public class ProductTagDto
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Slug { get; set; } = string.Empty;
}

public class GroupCapturedOfferDto
{
    public int Id { get; set; }

    public string Channel { get; set; } = string.Empty;

    public string GroupKey { get; set; } = string.Empty;

    public string GroupName { get; set; } = string.Empty;

    public string? ProductName { get; set; }

    public string? Title
    {
        get => ProductName;
        set => ProductName = value;
    }

    public string? CouponCode { get; set; }

    public decimal? ExtractedPrice { get; set; }

    public decimal? Price
    {
        get => ExtractedPrice;
        set => ExtractedPrice = value;
    }

    public decimal? ValidatedPrice { get; set; }

    public string? ProductImageUrl { get; set; }

    public string? ImageUrl
    {
        get => ProductImageUrl;
        set => ProductImageUrl = value;
    }

    public string OriginalUrl { get; set; } = string.Empty;

    public string? PrimaryProductUrl { get; set; }

    public string? AffiliateUrl { get; set; }

    public MarketplaceType? PlatformType { get; set; }

    public string? PlatformName { get; set; }

    public string OfferStatus { get; set; } = string.Empty;

    public string OfferStatusLabel { get; set; } = string.Empty;

    public DateTime ReceivedAt { get; set; }

    public bool HasDirectProductUrl { get; set; }

    public bool IsIgnored { get; set; }

    public bool IsAvailable { get; set; } = true;

    public bool IsMediaPending { get; set; }

    public string? ExternalMessageId { get; set; }

    public bool IsLowestPrice30Days { get; set; }

    public decimal? MinPrice30Days { get; set; }

    public decimal? AveragePrice30Days { get; set; }

    public decimal? SavingsVersusAverage { get; set; }

    public OfferType Type { get; set; } = OfferType.Product;

    public string? CouponDiscount { get; set; }

    public string? CouponValidity { get; set; }

    public List<string> CouponRules { get; set; } = [];
}

public class CloneMonitoredOfferResultDto
{
    public bool Status { get; set; }

    public string Descricao { get; set; } = string.Empty;

    public string? AffiliateUrl { get; set; }

    public string? ImageUrl { get; set; }

    public string? Title { get; set; }

    public string? Message { get; set; }

    public string? OfferStatus { get; set; }

    public string? RedirectUrl { get; set; }
}

public class PlatformFilterOptionDto
{
    /// <summary>Nome de <c>MarketplaceType</c> enviado no parâmetro <c>platform</c>.</summary>
    public string Value { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;
}

public class MonitoredGroupsResponseDto
{
    public bool Status { get; set; } = true;

    public string Descricao { get; set; } = string.Empty;

    public List<MonitoredGroupDto> Groups { get; set; } = [];

    public List<GroupCapturedOfferDto> Offers { get; set; } = [];

    /// <summary>Características ativas (<c>ProductTags</c>) para o combo de filtro do feed.</summary>
    public List<ProductTagDto> Tags { get; set; } = [];

    /// <summary>Plataformas conectadas/detectadas para o combo "Todas as Plataformas" do feed.</summary>
    public List<PlatformFilterOptionDto> Platforms { get; set; } = [];

    public int TotalOffers { get; set; }

    public int Skip { get; set; }

    public int Take { get; set; }

    public CloneMonitoredOfferResultDto? Clone { get; set; }

    public bool Ignored { get; set; }

    /// <summary>Oferta revalidada pelo botão Verificar, já com o status persistido.</summary>
    public GroupCapturedOfferDto? ValidatedOffer { get; set; }

    /// <summary>True quando a revalidação tirou a oferta do feed (esgotada, pausada ou vitrine genérica).</summary>
    public bool OfferRemoved { get; set; }

    /// <summary>True quando o Verificar trocou o preço exibido pelo preço à vista da página (Descricao traz o novo valor).</summary>
    public bool PriceUpdated { get; set; }

    /// <summary>
    /// Canal ("Telegram"/"WhatsApp") que precisa ser conectado antes de sincronizar. Quando preenchido,
    /// a sincronização não foi iniciada e a UI deve levar o usuário para Gerenciamento de conexões.
    /// </summary>
    public string? RequiresConnectionChannel { get; set; }
}

public class PrioritizeMonitoredMediaRequest
{
    public List<int> OfferIds { get; set; } = [];
}
