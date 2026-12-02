using Ofertio.Infrastructure.Services.Integrations.Shopee;

namespace Ofertio.API.Workers;

/// <summary>
/// Lojas Shopee (Open Platform): a cada 15 min renova os tokens perto de vencer e busca os pedidos
/// das últimas 24 h que o push não entregou. Sem PartnerId/PartnerKey reais, não faz nada.
/// </summary>
public sealed class ShopeeShopMaintenanceWorker : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ShopeeShopMaintenanceWorker> _logger;

    public ShopeeShopMaintenanceWorker(IServiceScopeFactory scopeFactory, ILogger<ShopeeShopMaintenanceWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Um escopo por etapa: o refresh grava tokens que o polling lê em seguida.
                await using (var scope = _scopeFactory.CreateAsyncScope())
                {
                    var refreshed = await scope.ServiceProvider.GetRequiredService<ShopeeShopMaintenanceService>()
                        .RefreshExpiringTokensAsync(stoppingToken);
                    if (refreshed > 0)
                    {
                        _logger.LogInformation("Shopee: {Count} token(s) de loja renovado(s).", refreshed);
                    }
                }

                await using (var scope = _scopeFactory.CreateAsyncScope())
                {
                    var processed = await scope.ServiceProvider.GetRequiredService<ShopeeShopMaintenanceService>()
                        .PollOrdersAsync(stoppingToken);
                    if (processed > 0)
                    {
                        _logger.LogInformation("Shopee: polling processou {Count} pedido(s).", processed);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Falha na rotina das lojas Shopee.");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
