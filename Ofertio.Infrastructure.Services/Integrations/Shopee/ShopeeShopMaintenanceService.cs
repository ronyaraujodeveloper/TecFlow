using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ofertio.Business.Integrations.Auth;
using Ofertio.Business.Integrations.Orders;
using Ofertio.Business.Integrations.Shopee;
using Ofertio.Core.Enums;
using Ofertio.Database;

namespace Ofertio.Infrastructure.Services.Integrations.Shopee;

/// <summary>
/// Rotinas das lojas Shopee conectadas pela Open Platform (rodadas pelos workers da API):
/// renova o access_token antes de vencer (4 h) e busca pedidos que o push não entregou.
/// </summary>
public sealed class ShopeeShopMaintenanceService
{
    /// <summary>Renova quando faltar menos que isso: cada renovação também gera novo refresh_token de 30 dias.</summary>
    public static readonly TimeSpan RefreshAhead = TimeSpan.FromMinutes(75);

    /// <summary>Alerta quando o refresh_token estiver perto de vencer (renovações falhando há dias).</summary>
    public static readonly TimeSpan RefreshTokenWarning = TimeSpan.FromDays(5);

    public const int PollingHoursBack = 24;

    private readonly AppDbContext _db;
    private readonly IMarketplaceAuthService _authService;
    private readonly IMarketplaceOrderService _orderService;
    private readonly IOptions<ShopeeIntegrationOptions> _options;
    private readonly ILogger<ShopeeShopMaintenanceService> _logger;

    public ShopeeShopMaintenanceService(
        AppDbContext db,
        IMarketplaceAuthService authService,
        IMarketplaceOrderService orderService,
        IOptions<ShopeeIntegrationOptions> options,
        ILogger<ShopeeShopMaintenanceService> logger)
    {
        _db = db;
        _authService = authService;
        _orderService = orderService;
        _options = options;
        _logger = logger;
    }

    /// <returns>Quantas lojas tiveram o token renovado.</returns>
    public async Task<int> RefreshExpiringTokensAsync(CancellationToken cancellationToken)
    {
        if (_options.Value.IsSandboxMode)
        {
            return 0;
        }

        var now = DateTime.UtcNow;
        var tokens = (await LoadLiveShopeeTokensAsync(cancellationToken))
            .Where(t => t.ExpiresAt < now.Add(RefreshAhead))
            .ToList();

        var refreshed = 0;
        foreach (var token in tokens)
        {
            if (token.RefreshExpiresAt is { } refreshExpires && refreshExpires < now.Add(RefreshTokenWarning))
            {
                _logger.LogWarning(
                    "Refresh token da loja Shopee {ShopId} vence em {Data:u}; se não renovar, o vendedor terá de autorizar de novo.",
                    token.ShopId,
                    refreshExpires);
            }

            try
            {
                await _authService.RefreshTokenAsync(token.ShopId, MarketplaceType.Shopee, cancellationToken);
                refreshed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Não foi possível renovar o token da loja Shopee {ShopId}.", token.ShopId);
            }
        }

        return refreshed;
    }

    /// <returns>Quantos pedidos novos ou com baixa de estoque o polling processou.</returns>
    public async Task<int> PollOrdersAsync(CancellationToken cancellationToken)
    {
        if (_options.Value.IsSandboxMode)
        {
            return 0;
        }

        var shopIds = (await LoadLiveShopeeTokensAsync(cancellationToken))
            .Select(t => t.ShopId)
            .Distinct()
            .ToList();

        var processed = 0;
        foreach (var shopId in shopIds)
        {
            try
            {
                var result = await _orderService.SyncMissingOrdersPollingAsync(
                    shopId,
                    MarketplaceType.Shopee,
                    PollingHoursBack,
                    cancellationToken);
                if (result.Status)
                {
                    processed += result.LinesProcessed;
                }
                else
                {
                    _logger.LogWarning("Polling Shopee da loja {ShopId} falhou: {Motivo}", shopId, result.Descricao);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Polling Shopee da loja {ShopId} falhou.", shopId);
            }
        }

        return processed;
    }

    /// <summary>Lojas Shopee com OAuth real: tem refresh_token e não é o token fictício de homologação.</summary>
    /// <remarks>O access_token é criptografado no banco: o filtro do token fictício roda em memória.</remarks>
    private async Task<List<Ofertio.Core.Entities.MarketplaceToken>> LoadLiveShopeeTokensAsync(CancellationToken cancellationToken)
    {
        var tokens = await _db.MarketplaceTokens
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.MarketplaceType == MarketplaceType.Shopee && t.RefreshToken != null)
            .ToListAsync(cancellationToken);

        return tokens.Where(t => !HomologMarketplaceAuth.IsStubToken(t.AccessToken)).ToList();
    }
}
