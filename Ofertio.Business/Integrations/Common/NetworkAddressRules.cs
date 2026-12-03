using System.Net;
using System.Net.Sockets;

namespace Ofertio.Business.Integrations.Common;

/// <summary>
/// Classifica endereços IP: privados, de loopback, link-local e reservados não são da internet pública.
/// Usado para barrar acesso do servidor à rede interna (SSRF) e para ignorar IPs internos na geolocalização.
/// </summary>
public static class NetworkAddressRules
{
    public static bool IsPublic(IPAddress address) => !IsPrivateOrReserved(address);

    public static bool IsPrivateOrReserved(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return address.Equals(IPAddress.IPv6Any)
                || address.IsIPv6LinkLocal
                || address.IsIPv6SiteLocal
                || address.IsIPv6UniqueLocal
                || address.IsIPv6Multicast;
        }

        var b = address.GetAddressBytes();
        return b[0] == 0                                   // 0.0.0.0/8
            || b[0] == 10                                  // 10.0.0.0/8
            || (b[0] == 100 && b[1] is >= 64 and <= 127)   // 100.64.0.0/10 (CGNAT)
            || (b[0] == 169 && b[1] == 254)                // 169.254.0.0/16 (link-local, metadados de nuvem)
            || (b[0] == 172 && b[1] is >= 16 and <= 31)    // 172.16.0.0/12 (inclui redes do Docker)
            || (b[0] == 192 && b[1] == 168)                // 192.168.0.0/16
            || (b[0] == 198 && b[1] is 18 or 19)           // 198.18.0.0/15 (testes de rede)
            || b[0] >= 224;                                // multicast e reservados
    }
}
