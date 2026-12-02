using System.Threading.Channels;

namespace Ofertio.Infrastructure.Services.Integrations.Orders;

/// <summary>
/// Fila em memória dos pushes da Shopee já validados: o webhook confirma na hora (a Shopee espera resposta rápida)
/// e o <c>ShopeePushWorker</c> processa em seguida. Um push perdido num reinício é recuperado pelo polling de pedidos.
/// </summary>
public sealed class ShopeePushQueue
{
    private readonly Channel<string> _channel = Channel.CreateBounded<string>(new BoundedChannelOptions(1000)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.Wait
    });

    private volatile bool _hasConsumer;

    /// <summary>Só enfileira com o worker rodando; sem ele o webhook processa na própria requisição.</summary>
    public bool HasConsumer => _hasConsumer;

    public void MarkConsumerStarted() => _hasConsumer = true;

    public void MarkConsumerStopped() => _hasConsumer = false;

    public bool TryEnqueue(string rawBody) => _hasConsumer && _channel.Writer.TryWrite(rawBody);

    public IAsyncEnumerable<string> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}
