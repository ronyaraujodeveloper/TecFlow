using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace Ofertio.Infrastructure.Services.Integrations.Common;

/// <summary>
/// Registra método, URL, status e duração das chamadas HTTP externas (sem corpo/senhas).
/// Parâmetros sensíveis da query (access_token, sign, app_secret...) saem mascarados.
/// </summary>
public sealed partial class ExternalApiLoggingHandler : DelegatingHandler
{
    private readonly ILogger<ExternalApiLoggingHandler> _logger;
    private readonly string _platformName;

    public ExternalApiLoggingHandler(ILogger<ExternalApiLoggingHandler> logger, string platformName)
    {
        _logger = logger;
        _platformName = platformName;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var started = DateTime.UtcNow;
        var url = MaskUrl(request.RequestUri);

        _logger.LogInformation(
            "[{Platform}] HTTP {Method} {Url}",
            _platformName,
            request.Method,
            url);

        var response = await base.SendAsync(request, cancellationToken);

        var elapsedMs = (DateTime.UtcNow - started).TotalMilliseconds;

        if (response.IsSuccessStatusCode)
        {
            _logger.LogInformation(
                "[{Platform}] HTTP {StatusCode} em {ElapsedMs:F0}ms — {Method} {Url}",
                _platformName,
                (int)response.StatusCode,
                elapsedMs,
                request.Method,
                url);
        }
        else
        {
            _logger.LogWarning(
                "[{Platform}] HTTP {StatusCode} em {ElapsedMs:F0}ms — {Method} {Url}",
                _platformName,
                (int)response.StatusCode,
                elapsedMs,
                request.Method,
                url);
        }

        return response;
    }

    /// <summary>Troca o valor dos parâmetros sensíveis por <c>***</c>, mantendo o resto da URL legível.</summary>
    public static string MaskUrl(Uri? uri)
    {
        if (uri is null)
        {
            return string.Empty;
        }

        var text = uri.IsAbsoluteUri ? uri.AbsoluteUri : uri.OriginalString;
        return SensitiveQueryParameter().Replace(text, match => $"{match.Groups["key"].Value}=***");
    }

    [GeneratedRegex(
        @"(?<=[?&])(?<key>access_token|refresh_token|sign|app_secret|client_secret|code|auth_code|partner_key)=[^&#]*",
        RegexOptions.IgnoreCase)]
    private static partial Regex SensitiveQueryParameter();
}
