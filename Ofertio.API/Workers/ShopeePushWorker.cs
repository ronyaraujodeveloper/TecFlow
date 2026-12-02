using Ofertio.Business.Integrations.Orders;
using Ofertio.Core.Enums;
using Ofertio.Infrastructure.Services.Integrations.Orders;

namespace Ofertio.API.Workers;

/// <summary>
/// Processa os pushes da Shopee enfileirados pelo webhook (pedido, desautorização de loja).
/// Desligado, o webhook processa na própria requisição.
/// </summary>
public sealed class ShopeePushWorker : BackgroundService
{
    private readonly ShopeePushQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ShopeePushWorker> _logger;

    public ShopeePushWorker(ShopeePushQueue queue, IServiceScopeFactory scopeFactory, ILogger<ShopeePushWorker> logger)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _queue.MarkConsumerStarted();
        try
        {
            await foreach (var rawBody in _queue.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var orders = scope.ServiceProvider.GetRequiredService<IMarketplaceOrderService>();
                    var result = await orders.ProcessWebhookOrderAsync(rawBody, MarketplaceType.Shopee, stoppingToken);
                    if (!result.Status)
                    {
                        _logger.LogWarning("Push Shopee não processado: {Motivo}. O polling de pedidos recupera.", result.Descricao);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Falha ao processar push Shopee da fila.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            _queue.MarkConsumerStopped();
        }
    }
}
