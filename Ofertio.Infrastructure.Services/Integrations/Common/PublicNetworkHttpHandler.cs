using System.Net;
using System.Net.Sockets;
using Ofertio.Business.Integrations.Common;

namespace Ofertio.Infrastructure.Services.Integrations.Common;

/// <summary>
/// Handler HTTP que só conecta em IPs da internet pública (proteção contra SSRF).
/// Para clientes que abrem URLs vindas de usuários: o DNS é resolvido aqui e a conexão vai para o IP
/// conferido, então nem um redirecionamento nem um DNS que mude de resposta alcançam a rede interna.
/// </summary>
public static class PublicNetworkHttpHandler
{
    /// <param name="allowAutoRedirect">false para quem decide cada salto pelo Location; a checagem de IP público continua valendo.</param>
    public static SocketsHttpHandler Create(bool useCookies = false, bool allowAutoRedirect = true)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = allowAutoRedirect,
            MaxAutomaticRedirections = 10,
            UseCookies = useCookies,
            ConnectCallback = ConnectToPublicAddressAsync
        };

        if (useCookies)
        {
            handler.CookieContainer = new CookieContainer();
            handler.AutomaticDecompression = DecompressionMethods.GZip
                | DecompressionMethods.Deflate
                | DecompressionMethods.Brotli;
        }

        return handler;
    }

    private static async ValueTask<Stream> ConnectToPublicAddressAsync(
        SocketsHttpConnectionContext context,
        CancellationToken cancellationToken)
    {
        var host = context.DnsEndPoint.Host;
        var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
        if (addresses.Length == 0 || !addresses.All(NetworkAddressRules.IsPublic))
        {
            throw new HttpRequestException($"Outbound request blocked: host {host} resolves to a non-public address.");
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
