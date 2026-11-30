using System.Net;
using System.Net.Sockets;

namespace Ofertio.Infrastructure.Services.Telegram;

/// <summary>
/// Conector TCP do WTelegram que tolera host sem IPv6 (containers Docker, VPS sem rota IPv6).
/// </summary>
/// <remarks>
/// O Telegram pode mandar <c>force_try_ipv6</c> na configuração, e o WTelegram passa a tentar o endereço IPv6
/// do datacenter. Sem IPv6, o .NET lança <see cref="NotSupportedException"/>
/// ("This protocol version is not supported"). O WTelegram só tenta outro endereço do mesmo datacenter
/// quando recebe <see cref="SocketException"/>, então convertemos o erro para que ele caia no IPv4.
/// </remarks>
public static class TelegramTcpHandler
{
    public static async Task<TcpClient> ConnectAsync(string host, int port)
    {
        var family = IPAddress.TryParse(host, out var address) ? address.AddressFamily : AddressFamily.InterNetwork;
        if (family == AddressFamily.InterNetworkV6 && !Socket.OSSupportsIPv6)
        {
            throw Unsupported();
        }

        var client = family == AddressFamily.InterNetworkV6 ? new TcpClient(AddressFamily.InterNetworkV6) : new TcpClient();
        try
        {
            await client.ConnectAsync(host, port);
            return client;
        }
        catch (NotSupportedException)
        {
            client.Dispose();
            throw Unsupported();
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static SocketException Unsupported() => new((int)SocketError.AddressFamilyNotSupported);
}
