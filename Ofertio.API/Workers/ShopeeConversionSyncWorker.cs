using Ofertio.Infrastructure.Services.Integrations.Shopee;

namespace Ofertio.API.Workers;

/// <summary>
/// A cada hora importa as vendas das contas Shopee com AppId/Secret da Open API (conversionReport dos últimos
/// 30 dias) e liga cada pedido ao link do Ofertio que o gerou.
/// </summary>
public sealed class ShopeeConversionSyncWorker : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ShopeeConversionSyncWorker> _logger;

    public ShopeeConversionSyncWorker(IServiceScopeFactory scopeFactory, ILogger<ShopeeConversionSyncWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var saved = await scope.ServiceProvider.GetRequiredService<ShopeeConversionSyncService>()
                    .SyncAsync(stoppingToken);
                if (saved > 0)
                {
                    _logger.LogInformation("Shopee: {Count} venda(s) importada(s) ou atualizada(s).", saved);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Falha ao importar as vendas da Shopee.");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
