using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Ofertio.Business.Dto;
using Ofertio.Business.Integrations.Auth;
using Ofertio.Core.Enums;
using Ofertio.Core.Security;
using Ofertio.SharedUi.Services.Integrations;

namespace Ofertio.WebUi.Extensions;

public static class IntegracoesEndpointExtensions
{
    public static IEndpointRouteBuilder MapIntegracoesEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/integracoes");

        group.MapGet("/oauth/start", StartMarketplaceOAuthAsync);
        group.MapGet("/oauth/callback", FinishMarketplaceOAuthAsync).AllowAnonymous();
        endpoints.MapGet(OAuthRedirectUriNormalizer.TikTokShopCallbackPath, FinishMarketplaceOAuthAsync).AllowAnonymous();

        return endpoints;
    }

    private static async Task<IResult> StartMarketplaceOAuthAsync(
        HttpContext httpContext,
        MarketplaceType platform,
        string friendlyName,
        IIntegracaoLojaPendingLinkStore pendingLinkStore,
        IHttpClientFactory httpClientFactory,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("Ofertio.WebUi.Integracoes");

        if (httpContext.User.Identity?.IsAuthenticated != true)
        {
            return Results.Redirect("/?login=required");
        }

        if (string.IsNullOrWhiteSpace(friendlyName))
        {
            return Results.Redirect("/minhas-lojas?link=failed&message=" + Uri.EscapeDataString("Informe um apelido para a loja."));
        }

        var redirectUri = OAuthRedirectUriNormalizer.Normalize(
            $"{httpContext.Request.Scheme}://{httpContext.Request.Host}{OAuthRedirectUriNormalizer.CallbackPath}");
        var ticket = pendingLinkStore.Create(
            platform,
            friendlyName,
            redirectUri,
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier));

        try
        {
            var client = httpClientFactory.CreateClient("Orquestrador");
            var url =
                $"api/marketplace-auth/authorize-url?type={(int)platform}&redirectUri={Uri.EscapeDataString(redirectUri)}&state={Uri.EscapeDataString(ticket)}"
                + $"&friendlyName={Uri.EscapeDataString(friendlyName.Trim())}";

            using var authorizeRequest = new HttpRequestMessage(HttpMethod.Get, url);
            var startJwt = httpContext.User.FindFirstValue(OfertioClaimTypes.AccessToken);
            if (!string.IsNullOrWhiteSpace(startJwt))
            {
                authorizeRequest.Headers.Authorization =
                    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", startJwt);
            }

            using var response = await client.SendAsync(authorizeRequest, httpContext.RequestAborted);
            var content = await response.Content.ReadAsStringAsync(httpContext.RequestAborted);

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Falha ao gerar URL OAuth. Status={StatusCode}", (int)response.StatusCode);
                return Results.Redirect("/minhas-lojas?link=failed&message=" + Uri.EscapeDataString("Não foi possível iniciar OAuth."));
            }

            var payload = JsonSerializer.Deserialize<AuthorizationUrlResponse>(
                content,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (string.IsNullOrWhiteSpace(payload?.AuthorizationUrl))
            {
                return Results.Redirect("/minhas-lojas?link=failed&message=" + Uri.EscapeDataString("URL OAuth inválida."));
            }

            return Results.Redirect(payload.AuthorizationUrl);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Erro ao iniciar OAuth de marketplace.");
            return Results.Redirect("/minhas-lojas?link=failed&message=" + Uri.EscapeDataString("Erro inesperado ao iniciar OAuth."));
        }
    }

    private static async Task<IResult> FinishMarketplaceOAuthAsync(
        HttpContext httpContext,
        IIntegracaoLojaPendingLinkStore pendingLinkStore,
        IHttpClientFactory httpClientFactory,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("Ofertio.WebUi.Integracoes");

        var query = httpContext.Request.Query;
        var state = query["state"].ToString();
        var code = query["code"].ToString();
        var shopId = query["shop_id"].ToString();

        if (string.IsNullOrWhiteSpace(shopId))
        {
            shopId = query["shopId"].ToString();
        }

        if (MarketplaceOAuthStateRules.IsProtected(state))
        {
            return await CompleteSealedCallbackAsync(httpContext, httpClientFactory, logger, code, state);
        }

        if (httpContext.User.Identity?.IsAuthenticated != true)
        {
            var bounce = ResolveOriginBounce(httpContext, pendingLinkStore.Peek(state));
            return bounce is null ? Results.Redirect("/?login=required") : Results.Redirect(bounce);
        }

        var pending = pendingLinkStore.Consume(state);
        if (pending is null)
        {
            return Results.Redirect("/minhas-lojas?link=failed&message=" + Uri.EscapeDataString("Sessão OAuth expirada. Tente novamente."));
        }

        // O ticket vale só para quem iniciou: impede vincular a loja de outra pessoa via link de retorno repassado.
        if (!string.IsNullOrWhiteSpace(pending.OwnerUserId)
            && !string.Equals(pending.OwnerUserId, httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier), StringComparison.Ordinal))
        {
            logger.LogWarning("Callback OAuth com ticket de outro usuário recusado. Plataforma={Platform}", pending.PlatformType);
            return Results.Redirect("/minhas-lojas?link=failed&message=" + Uri.EscapeDataString("Esta autorização foi iniciada por outra conta. Clique em Conectar novamente."));
        }

        if (!string.IsNullOrWhiteSpace(query["error"].ToString()))
        {
            var reason = FirstNonEmpty(query["error_description"].ToString(), query["error"].ToString());
            return Results.Redirect("/minhas-lojas?link=failed&message=" + Uri.EscapeDataString($"Autorização recusada: {reason}"));
        }

        var requiresShopId = pending.PlatformType != MarketplaceType.MercadoLivre;
        if (string.IsNullOrWhiteSpace(code) || (requiresShopId && string.IsNullOrWhiteSpace(shopId)))
        {
            return Results.Redirect("/minhas-lojas?link=failed&message=" + Uri.EscapeDataString(
                requiresShopId ? "Callback OAuth incompleto (code/shopId)." : "Callback OAuth incompleto (code)."));
        }

        var jwt = httpContext.User.FindFirstValue(OfertioClaimTypes.AccessToken);
        if (string.IsNullOrWhiteSpace(jwt))
        {
            return Results.Redirect("/minhas-lojas?link=failed&message=" + Uri.EscapeDataString("Sessão inválida. Faça login novamente."));
        }

        try
        {
            var client = httpClientFactory.CreateClient("Orquestrador");
            using var request = new HttpRequestMessage(HttpMethod.Post, "api/integracoes/vincular");
            request.Headers.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", jwt);
            request.Content = JsonContent.Create(new IntegracaoLojaDto
            {
                PlatformType = pending.PlatformType,
                AuthorizationCode = code,
                ShopId = shopId,
                FriendlyName = pending.FriendlyName,
                RedirectUri = pending.CallbackUri
            });

            using var response = await client.SendAsync(request, httpContext.RequestAborted);
            var content = await response.Content.ReadAsStringAsync(httpContext.RequestAborted);

            if (response.IsSuccessStatusCode)
            {
                return Results.Redirect("/minhas-lojas?link=success");
            }

            logger.LogWarning(
                "Falha ao vincular loja via OAuth. Status={StatusCode}. Body={Body}",
                (int)response.StatusCode,
                content);

            var apiMessage = TryReadDescricao(content);
            return Results.Redirect("/minhas-lojas?link=failed&message=" + Uri.EscapeDataString(
                string.IsNullOrWhiteSpace(apiMessage) ? "Não foi possível vincular a loja." : apiMessage));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Erro ao concluir vinculação OAuth de marketplace.");
            return Results.Redirect("/minhas-lojas?link=failed&message=" + Uri.EscapeDataString("Erro inesperado ao vincular loja."));
        }
    }

    /// <summary>
    /// State selado (Mercado Livre ou TikTok Shop): não exige cookie de sessão. A API abre o state, despacha pela
    /// plataforma, grava os tokens e devolve a origem onde o OAuth começou
    /// (ex.: https://localhost:7002/marketplace-accounts?status=success).
    /// </summary>
    private static async Task<IResult> CompleteSealedCallbackAsync(
        HttpContext httpContext,
        IHttpClientFactory httpClientFactory,
        ILogger logger,
        string code,
        string state)
    {
        var query = httpContext.Request.Query;
        var error = FirstNonEmpty(query["error_description"].ToString(), query["error"].ToString());
        try
        {
            var client = httpClientFactory.CreateClient("Orquestrador");
            using var response = await client.PostAsJsonAsync(
                "api/marketplace-auth/oauth/sealed-callback",
                new MarketplaceOAuthCallbackRequestDto
                {
                    Code = string.IsNullOrWhiteSpace(code) ? null : code,
                    State = state,
                    Error = string.IsNullOrWhiteSpace(error) ? null : error
                },
                httpContext.RequestAborted);
            var content = await response.Content.ReadAsStringAsync(httpContext.RequestAborted);
            var result = TryDeserialize<MarketplaceOAuthCallbackResultDto>(content);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Callback OAuth selado recusado pela API. Status={StatusCode} Message={Message}",
                    (int)response.StatusCode,
                    result?.Message);
            }

            return Results.Redirect(SafeReturnUrl(result?.ReturnUrl, response.IsSuccessStatusCode, result?.Message));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Erro ao concluir callback OAuth selado sem sessão.");
            return Results.Redirect(MarketplaceOAuthStateRules.BuildReturnUrl(null, success: false, "Erro inesperado ao vincular loja."));
        }
    }

    private static string SafeReturnUrl(string? returnUrl, bool success, string? message)
    {
        if (!string.IsNullOrWhiteSpace(returnUrl)
            && ((returnUrl.StartsWith('/') && !returnUrl.StartsWith("//", StringComparison.Ordinal)
                    && MarketplaceOAuthStateRules.IsAllowedReturnPath(returnUrl.Split('?', 2)[0]))
                || (Uri.TryCreate(returnUrl, UriKind.Absolute, out var absolute)
                    && (absolute.Scheme == Uri.UriSchemeHttps || absolute.Scheme == Uri.UriSchemeHttp)
                    && MarketplaceOAuthStateRules.IsAllowedReturnPath(absolute.AbsolutePath))))
        {
            return returnUrl;
        }

        return MarketplaceOAuthStateRules.BuildReturnUrl(null, success, message);
    }

    private static T? TryDeserialize<T>(string content)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(content, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// O callback pode chegar por outro host (ex.: túnel HTTPS cadastrado no Mercado Livre) sem o cookie
    /// de sessão; nesse caso reenvia code/state para o callback da origem onde o OAuth foi iniciado.
    /// </summary>
    private static string? ResolveOriginBounce(HttpContext httpContext, IntegracaoLojaPendingLink? pending)
    {
        if (pending is null
            || !Uri.TryCreate(pending.CallbackUri, UriKind.Absolute, out var origin)
            || string.Equals(origin.Authority, httpContext.Request.Host.Value, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return origin.GetLeftPart(UriPartial.Path) + httpContext.Request.QueryString.Value;
    }

    private static string? TryReadDescricao(string content)
    {
        try
        {
            using var document = JsonDocument.Parse(content);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("descricao", out var descricao)
                && descricao.ValueKind == JsonValueKind.String
                    ? descricao.GetString()
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;

    private sealed class AuthorizationUrlResponse
    {
        public string AuthorizationUrl { get; set; } = string.Empty;
    }
}
