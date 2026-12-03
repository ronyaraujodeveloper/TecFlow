using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using Microsoft.Extensions.Options;
using Ofertio.Business.Integrations.Auth;
using Ofertio.Business.Integrations.MercadoLivre;
using Ofertio.Business.Integrations.Shopee;
using Ofertio.Business.Integrations.TikTokShop;
using Ofertio.Business.Interfaces.Repositories;
using Ofertio.Business.Interfaces.Services;
using Ofertio.Core.Entities;
using Ofertio.Core.Enums;
using Ofertio.Database;
using Ofertio.Database.MultiTenancy;

namespace Ofertio.Infrastructure.Services.Integrations.Auth;

public class MarketplaceAuthService : IMarketplaceAuthService
{
    private static readonly TimeSpan ExpirySkew = TimeSpan.FromMinutes(5);

    /// <summary>Validade do refresh_token da Shopee (a API não informa; documentação oficial: 30 dias).</summary>
    public const int ShopeeRefreshTokenLifetimeSeconds = 30 * 24 * 3600;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> RefreshLocks = new();

    private readonly IMarketplaceTokenRepository _tokenRepository;
    private readonly IMarketplaceAccountRepository _accountRepository;
    private readonly AppDbContext _context;
    private readonly ICurrentTenantService _currentTenant;
    private readonly IMarketplaceSignatureService _signatureService;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly TikTokShopIntegrationOptions _tikTokOptions;
    private readonly ShopeeIntegrationOptions _shopeeOptions;
    private readonly MercadoLivreIntegrationOptions _mercadoLivreOptions;
    private readonly ILogger<MarketplaceAuthService> _logger;
    private readonly IHostEnvironment _hostEnvironment;
    private readonly ITenantProvisioningService _tenantProvisioning;
    private readonly IOAuthStateProtector? _stateProtector;
    private readonly IOptionsMonitor<TikTokShopIntegrationOptions>? _tikTokMonitor;

    /// <summary>Valor atual (cofre Master recarregável) quando o monitor está disponível.</summary>
    private TikTokShopIntegrationOptions TikTok => _tikTokMonitor?.CurrentValue ?? _tikTokOptions;

    public MarketplaceAuthService(
        IMarketplaceTokenRepository tokenRepository,
        IMarketplaceAccountRepository accountRepository,
        AppDbContext context,
        ICurrentTenantService currentTenant,
        IMarketplaceSignatureService signatureService,
        IHttpClientFactory httpClientFactory,
        IOptions<TikTokShopIntegrationOptions> tikTokOptions,
        IOptions<ShopeeIntegrationOptions> shopeeOptions,
        ILogger<MarketplaceAuthService> logger,
        IHostEnvironment hostEnvironment,
        ITenantProvisioningService tenantProvisioning,
        IOptions<MercadoLivreIntegrationOptions>? mercadoLivreOptions = null,
        IOAuthStateProtector? stateProtector = null,
        IOptionsMonitor<TikTokShopIntegrationOptions>? tikTokMonitor = null)
    {
        _mercadoLivreOptions = mercadoLivreOptions?.Value ?? new MercadoLivreIntegrationOptions();
        _stateProtector = stateProtector;
        _tikTokMonitor = tikTokMonitor;
        _tokenRepository = tokenRepository;
        _accountRepository = accountRepository;
        _context = context;
        _currentTenant = currentTenant;
        _signatureService = signatureService;
        _httpClientFactory = httpClientFactory;
        _tikTokOptions = tikTokOptions.Value;
        _shopeeOptions = shopeeOptions.Value;
        _logger = logger;
        _hostEnvironment = hostEnvironment;
        _tenantProvisioning = tenantProvisioning;
    }

    public string GenerateAuthorizationUrl(MarketplaceType type, string redirectUri, string? state = null)
    {
        if (string.IsNullOrWhiteSpace(redirectUri))
        {
            throw new ArgumentException("redirectUri é obrigatório.", nameof(redirectUri));
        }

        var stateValue = string.IsNullOrWhiteSpace(state)
            ? Guid.NewGuid().ToString("N")
            : state;

        return type switch
        {
            MarketplaceType.TikTokShop => BuildTikTokAuthorizationUrl(redirectUri, stateValue),
            MarketplaceType.Shopee => BuildShopeeAuthorizationUrl(redirectUri, stateValue),
            MarketplaceType.MercadoLivre => BuildMercadoLivreAuthorizationUrl(redirectUri, stateValue),
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Marketplace não suportado.")
        };
    }

    public async Task<MarketplaceOAuthExchangeResult> ExchangeMercadoLivreCodeAsync(
        string code,
        string? redirectUri,
        string? codeVerifier = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return MarketplaceOAuthExchangeResult.Fail("Código de autorização do Mercado Livre ausente.");
        }

        if (HomologMarketplaceAuth.IsStubAuthorizationCode(code))
        {
            return new MarketplaceOAuthExchangeResult
            {
                Success = true,
                AccessToken = HomologMarketplaceAuth.StubAccessToken,
                RefreshToken = HomologMarketplaceAuth.StubRefreshToken,
                ExpiresAt = DateTime.UtcNow.AddSeconds(HomologMarketplaceAuth.StubAccessTokenLifetimeSeconds)
            };
        }

        if (!_mercadoLivreOptions.HasAppCredentials)
        {
            return MarketplaceOAuthExchangeResult.Fail(MercadoLivreMissingCredentialsMessage);
        }

        var redirect = ResolveMercadoLivreRedirectUri(redirectUri);
        if (string.IsNullOrWhiteSpace(redirect))
        {
            return MarketplaceOAuthExchangeResult.Fail("Redirect URI do OAuth Mercado Livre não informada.");
        }

        var clientId = _mercadoLivreOptions.AppId.Trim();
        var fields = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = clientId,
            ["client_secret"] = _mercadoLivreOptions.SecretKey.Trim(),
            ["code"] = code.Trim(),
            ["redirect_uri"] = redirect
        };
        if (string.IsNullOrWhiteSpace(codeVerifier))
        {
            _logger.LogWarning(
                "[ML OAuth] Troca do code sem code_verifier (PKCE): o state não trouxe o verifier; apps com PKCE obrigatório recusam. Autorize novamente em Minhas Lojas.");
        }
        else
        {
            fields["code_verifier"] = codeVerifier.Trim();
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, _mercadoLivreOptions.TokenUrl)
            {
                Content = new FormUrlEncodedContent(fields)
            };
            request.Headers.Accept.ParseAdd("application/json");

            var client = _httpClientFactory.CreateClient("Ofertio.MarketplaceOAuth");
            using var response = await client.SendAsync(request, cancellationToken);
            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return FailMercadoLivreTokenExchange(response.StatusCode, content, clientId, redirect);
            }

            var payload = ParseTokenPayload(content);
            if (string.IsNullOrWhiteSpace(payload.AccessToken))
            {
                _logger.LogError(
                    "[ML OAuth] Resposta 200 sem access_token na troca do code. redirect_uri={RedirectUri} client_id={ClientId}",
                    redirect,
                    clientId);
                return MarketplaceOAuthExchangeResult.Fail("Mercado Livre não retornou access token.");
            }

            _logger.LogInformation(
                "[ML OAuth] Code trocado por access_token. redirect_uri={RedirectUri} client_id={ClientId}",
                redirect,
                clientId);
            return new MarketplaceOAuthExchangeResult
            {
                Success = true,
                AccessToken = payload.AccessToken,
                RefreshToken = payload.RefreshToken,
                ExpiresAt = DateTime.UtcNow.AddSeconds(payload.AccessTokenLifetimeSeconds),
                RefreshExpiresAt = DateTime.UtcNow.AddDays(MercadoLivreRefreshTokenLifetimeDays)
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Falha ao trocar code OAuth do Mercado Livre.");
            return MarketplaceOAuthExchangeResult.Fail(
                $"Mercado Livre recusou a autorização: {ex.Message}");
        }
    }

    /// <summary>
    /// Recusa do POST /oauth/token: o corpo do ML (sem dados da requisição, que contém client_secret e code) vai para o
    /// log e o código do erro (invalid_grant, invalid_client, redirect_uri_mismatch...) volta para a tela.
    /// </summary>
    private MarketplaceOAuthExchangeResult FailMercadoLivreTokenExchange(
        System.Net.HttpStatusCode statusCode,
        string body,
        string clientId,
        string redirectUri)
    {
        var (error, message) = ReadOAuthError(body);
        var loggedBody = body.Length > 2000 ? body[..2000] : body;
        if (statusCode == System.Net.HttpStatusCode.BadRequest)
        {
            _logger.LogError(
                "[ML OAuth] Mercado Livre recusou a troca do code (400) Error={Error} Message={Message} redirect_uri={RedirectUri} client_id={ClientId} Resposta={Body}",
                error ?? "-",
                message ?? "-",
                redirectUri,
                clientId,
                loggedBody);
        }
        else
        {
            _logger.LogError(
                "[ML OAuth] Falha na troca do code [{StatusCode}] redirect_uri={RedirectUri} client_id={ClientId} Resposta={Body}",
                (int)statusCode,
                redirectUri,
                clientId,
                loggedBody);
        }

        var detail = string.Join(" — ", new[] { error, message }.Where(part => !string.IsNullOrWhiteSpace(part)));
        return MarketplaceOAuthExchangeResult.Fail(
            string.IsNullOrWhiteSpace(detail)
                ? $"Mercado Livre recusou a autorização (HTTP {(int)statusCode})."
                : $"Mercado Livre recusou a autorização (HTTP {(int)statusCode}): {detail}");
    }

    private static (string? Error, string? Message) ReadOAuthError(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return (null, null);
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (null, null);
            }

            return (ReadString(root, "error"), ReadString(root, "message") ?? ReadString(root, "error_description"));
        }
        catch (JsonException)
        {
            return (null, null);
        }

        static string? ReadString(JsonElement root, string name) =>
            root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
    }

    public const string MercadoLivreMissingCredentialsMessage =
        "Configure Integrations:MercadoLivre:AppId e SecretKey (app do developers.mercadolivre.com.br).";

    private const int MercadoLivreRefreshTokenLifetimeDays = 180;

    private string BuildMercadoLivreAuthorizationUrl(string redirectUri, string state)
    {
        if (string.IsNullOrWhiteSpace(_mercadoLivreOptions.AppId))
        {
            throw new InvalidOperationException(MercadoLivreMissingCredentialsMessage);
        }

        var codeChallenge = ResolveMercadoLivreCodeChallenge(state);
        return AppendQuery(_mercadoLivreOptions.AuthorizeUrl, new Dictionary<string, string?>
        {
            ["response_type"] = "code",
            ["client_id"] = _mercadoLivreOptions.AppId.Trim(),
            ["redirect_uri"] = ResolveMercadoLivreRedirectUri(redirectUri),
            ["state"] = state,
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = codeChallenge is null ? null : MercadoLivrePkce.ChallengeMethod
        });
    }

    /// <summary>
    /// O verifier PKCE viaja dentro do state selado (AES-GCM); aqui só sai o challenge derivado dele.
    /// </summary>
    private string? ResolveMercadoLivreCodeChallenge(string state)
    {
        if (_stateProtector is null
            || !_stateProtector.TryUnprotect(state, out var sealedState)
            || string.IsNullOrWhiteSpace(sealedState?.CodeVerifier))
        {
            _logger.LogWarning("[ML OAuth] URL de autorização sem code_challenge (PKCE): state não selado ou sem verifier.");
            return null;
        }

        return MercadoLivrePkce.ComputeCodeChallenge(sealedState.CodeVerifier);
    }

    private string ResolveMercadoLivreRedirectUri(string? redirectUri) =>
        OAuthRedirectUriNormalizer.Normalize(
            string.IsNullOrWhiteSpace(_mercadoLivreOptions.RedirectUri)
                ? redirectUri
                : _mercadoLivreOptions.RedirectUri);

    public async Task<MarketplaceTokenResult> CallbackAndGenerateTokensAsync(
        MarketplaceType type,
        string code,
        string shopId,
        CancellationToken cancellationToken = default,
        string? userId = null)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Fail(type, shopId, "Código de autorização inválido.");
        }

        if (string.IsNullOrWhiteSpace(shopId))
        {
            return Fail(type, shopId, "ShopId é obrigatório.");
        }

        try
        {
            OAuthTokenPayload tokenPayload;
            if (ShouldSkipRemoteOAuth(type, code))
            {
                _logger.LogWarning(
                    "Pulando OAuth remoto da Shopee/TikTok para {Marketplace} shop {ShopId} (homologação/code_*).",
                    type,
                    shopId);
                tokenPayload = new OAuthTokenPayload
                {
                    AccessToken = HomologMarketplaceAuth.StubAccessToken,
                    RefreshToken = HomologMarketplaceAuth.StubRefreshToken,
                    AccessTokenLifetimeSeconds = HomologMarketplaceAuth.StubAccessTokenLifetimeSeconds,
                    RefreshTokenLifetimeSeconds = HomologMarketplaceAuth.StubAccessTokenLifetimeSeconds
                };
            }
            else
            {
                tokenPayload = type switch
                {
                    MarketplaceType.TikTokShop => await ExchangeTikTokCodeAsync(code, cancellationToken),
                    MarketplaceType.Shopee => await ExchangeShopeeCodeAsync(code, shopId, cancellationToken),
                    _ => throw new ArgumentOutOfRangeException(nameof(type), type, null)
                };
            }

            if (string.IsNullOrWhiteSpace(tokenPayload.AccessToken))
            {
                return Fail(type, shopId, "Access token não retornado pela plataforma.");
            }

            var tenant = await _tenantProvisioning.EnsurePersistedTenantAsync(
                _currentTenant.TenantId,
                cancellationToken);
            var tenantId = tenant.Id;

            var entity = new MarketplaceToken
            {
                TenantId = tenantId,
                ShopId = shopId,
                MarketplaceType = type,
                AccessToken = tokenPayload.AccessToken,
                RefreshToken = tokenPayload.RefreshToken,
                ExpiresAt = DateTime.UtcNow.AddSeconds(tokenPayload.AccessTokenLifetimeSeconds),
                RefreshExpiresAt = tokenPayload.RefreshTokenLifetimeSeconds > 0
                    ? DateTime.UtcNow.AddSeconds(tokenPayload.RefreshTokenLifetimeSeconds)
                    : null
            };

            entity.Touch();
            await _tokenRepository.UpsertAsync(entity);

            await PersistMarketplaceAccountAsync(new MarketplaceAccount
            {
                TenantId = tenantId,
                UserId = string.IsNullOrWhiteSpace(userId) ? string.Empty : userId.Trim(),
                ShopId = shopId.Trim(),
                ShopName = shopId.Trim(),
                FriendlyName = shopId.Trim(),
                MarketplaceType = type,
                AccessToken = entity.AccessToken,
                RefreshToken = entity.RefreshToken,
                IsActive = true,
                ExpiresAt = entity.ExpiresAt,
                RefreshExpiresAt = entity.RefreshExpiresAt,
                CreatedAt = DateTime.UtcNow
            }, cancellationToken);

            return new MarketplaceTokenResult
            {
                Success = true,
                Descricao = ShouldSkipRemoteOAuth(type, code)
                    ? HomologMarketplaceAuth.ManualLinkSuccessMessage
                    : "Tokens armazenados com sucesso.",
                ShopId = shopId,
                MarketplaceType = type,
                ExpiresAt = entity.ExpiresAt
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Falha no callback OAuth para {Marketplace} shop {ShopId}.", type, shopId);
            return Fail(type, shopId, FormatSqlError(ex));
        }
    }

    public async Task<string> GetValidTokenAsync(
        string shopId,
        MarketplaceType type,
        CancellationToken cancellationToken = default)
    {
        var stored = await _tokenRepository.GetByShopAndMarketplaceAsync(shopId, type)
            ?? throw new InvalidOperationException(
                $"Nenhum token encontrado para shop '{shopId}' e marketplace '{type}'.");

        if (stored.ExpiresAt > DateTime.UtcNow.Add(ExpirySkew))
        {
            return stored.AccessToken;
        }

        // O refresh_token da Shopee é de uso único: dois refresh simultâneos invalidam a loja.
        var gate = RefreshLocks.GetOrAdd($"{type}:{shopId}", _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            return await RefreshStoredTokenAsync(shopId, type, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task DeactivateShopAsync(
        string shopId,
        MarketplaceType type,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var stored = await _tokenRepository.GetByShopAndMarketplaceAsync(shopId, type);
        if (stored is not null)
        {
            stored.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
            stored.RefreshToken = null;
            stored.Touch();
            await _tokenRepository.UpsertAsync(stored);
        }

        var accounts = await _context.MarketplaceAccounts
            .IgnoreQueryFilters()
            .Where(item => item.ShopId == shopId && item.MarketplaceType == type)
            .ToListAsync(cancellationToken);
        foreach (var account in accounts)
        {
            account.IsActive = false;
            account.RefreshToken = null;
            account.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
            account.Touch();
        }

        var integrations = await _context.IntegracaoLojas
            .IgnoreQueryFilters()
            .Where(item => item.ShopId == shopId && item.PlatformType == type)
            .ToListAsync(cancellationToken);
        foreach (var integration in integrations)
        {
            integration.Status = MarketplaceIntegrationStatus.Inactive;
            integration.RefreshToken = null;
            integration.Touch();
        }

        await _context.SaveChangesAsync(cancellationToken);
        _logger.LogWarning("Loja {Marketplace} {ShopId} desativada: {Reason}", type, shopId, reason);
    }

    /// <summary>Força o refresh (worker proativo), respeitando a mesma trava por loja.</summary>
    public async Task RefreshTokenAsync(string shopId, MarketplaceType type, CancellationToken cancellationToken = default)
    {
        var gate = RefreshLocks.GetOrAdd($"{type}:{shopId}", _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            await RefreshStoredTokenAsync(shopId, type, cancellationToken, force: true);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<string> RefreshStoredTokenAsync(
        string shopId,
        MarketplaceType type,
        CancellationToken cancellationToken,
        bool force = false)
    {
        // Relê dentro da trava: outra requisição pode ter acabado de renovar.
        var stored = await _tokenRepository.GetByShopAndMarketplaceAsync(shopId, type)
            ?? throw new InvalidOperationException(
                $"Nenhum token encontrado para shop '{shopId}' e marketplace '{type}'.");

        if (!force && stored.ExpiresAt > DateTime.UtcNow.Add(ExpirySkew))
        {
            return stored.AccessToken;
        }

        if (string.IsNullOrWhiteSpace(stored.RefreshToken))
        {
            throw new InvalidOperationException(
                $"Token expirado e sem refresh token para shop '{shopId}' ({type}). Reautorize a loja.");
        }

        var refreshed = type switch
        {
            MarketplaceType.TikTokShop => await RefreshTikTokTokenAsync(stored.RefreshToken, cancellationToken),
            MarketplaceType.Shopee => await RefreshShopeeTokenAsync(stored, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, null)
        };

        stored.AccessToken = refreshed.AccessToken;
        stored.RefreshToken = refreshed.RefreshToken ?? stored.RefreshToken;
        stored.ExpiresAt = DateTime.UtcNow.AddSeconds(refreshed.AccessTokenLifetimeSeconds);
        if (refreshed.RefreshTokenLifetimeSeconds > 0)
        {
            stored.RefreshExpiresAt = DateTime.UtcNow.AddSeconds(refreshed.RefreshTokenLifetimeSeconds);
        }

        stored.Touch();
        await _tokenRepository.UpsertAsync(stored);

        var account = await _context.MarketplaceAccounts
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(
                item => item.ShopId == shopId && item.MarketplaceType == type,
                cancellationToken);
        if (account is not null)
        {
            account.AccessToken = stored.AccessToken;
            account.RefreshToken = stored.RefreshToken;
            account.ExpiresAt = stored.ExpiresAt;
            account.RefreshExpiresAt = stored.RefreshExpiresAt;
            account.IsActive = true;
            account.Touch();
            await _context.SaveChangesAsync(cancellationToken);
        }

        return stored.AccessToken;
    }

    private string BuildTikTokAuthorizationUrl(string redirectUri, string state)
    {
        EnsureTikTokCredentials();

        var options = TikTok;
        var appRedirectUri = string.IsNullOrWhiteSpace(options.RedirectUri)
            ? redirectUri.Trim()
            : options.RedirectUri.Trim();
        var query = new Dictionary<string, string?>
        {
            ["app_key"] = options.AppKey.Trim()
        };
        if (!string.IsNullOrWhiteSpace(options.ServiceId))
        {
            query["service_id"] = options.ServiceId.Trim();
        }

        query["redirect_uri"] = appRedirectUri;
        query["state"] = state.Trim();
        var url = AppendQuery(options.CreatorAuthorizeUrl, query);

        _logger.LogInformation("[TikTok OAuth] URL de autorização de criador gerada: {AuthorizationUrl}", url);
        return url;
    }

    public const string TikTokShopMissingCredentialsMessage =
        "Configure Integrations:TikTokShop:AppKey e AppSecret no Cofre de chaves (app do TikTok Shop Partner Center).";

    public async Task<MarketplaceOAuthExchangeResult> ExchangeTikTokShopCodeAsync(
        string code,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return MarketplaceOAuthExchangeResult.Fail("Código de autorização do TikTok Shop ausente.");
        }

        if (HomologMarketplaceAuth.IsStubAuthorizationCode(code))
        {
            return new MarketplaceOAuthExchangeResult
            {
                Success = true,
                AccessToken = HomologMarketplaceAuth.StubAccessToken,
                RefreshToken = HomologMarketplaceAuth.StubRefreshToken,
                ExpiresAt = DateTime.UtcNow.AddSeconds(HomologMarketplaceAuth.StubAccessTokenLifetimeSeconds),
                OpenId = "stub-open-id",
                AccountName = "Criador Homolog",
                UserType = TikTokShopUserTypes.Creator
            };
        }

        if (!TikTok.HasAppCredentials)
        {
            return MarketplaceOAuthExchangeResult.Fail(TikTokShopMissingCredentialsMessage);
        }

        try
        {
            return ToExchangeResult(await ExchangeTikTokCodeAsync(code.Trim(), cancellationToken));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[TikTok OAuth] Falha ao trocar o code por access_token.");
            return MarketplaceOAuthExchangeResult.Fail($"TikTok Shop recusou a autorização: {ex.Message}");
        }
    }

    public async Task<MarketplaceOAuthExchangeResult> RefreshTikTokShopTokenAsync(
        string refreshToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return MarketplaceOAuthExchangeResult.Fail("Refresh token do TikTok Shop ausente.");
        }

        if (!TikTok.HasAppCredentials)
        {
            return MarketplaceOAuthExchangeResult.Fail(TikTokShopMissingCredentialsMessage);
        }

        try
        {
            return ToExchangeResult(await RefreshTikTokTokenAsync(refreshToken.Trim(), cancellationToken));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[TikTok OAuth] Falha ao renovar o access_token.");
            return MarketplaceOAuthExchangeResult.Fail($"TikTok Shop recusou a renovação: {ex.Message}");
        }
    }

    private static MarketplaceOAuthExchangeResult ToExchangeResult(OAuthTokenPayload payload)
    {
        if (string.IsNullOrWhiteSpace(payload.AccessToken))
        {
            return MarketplaceOAuthExchangeResult.Fail("TikTok Shop não retornou access token.");
        }

        var now = DateTime.UtcNow;
        return new MarketplaceOAuthExchangeResult
        {
            Success = true,
            AccessToken = payload.AccessToken,
            RefreshToken = payload.RefreshToken,
            ExpiresAt = now.AddSeconds(payload.AccessTokenLifetimeSeconds),
            RefreshExpiresAt = payload.RefreshTokenLifetimeSeconds > 0 ? now.AddSeconds(payload.RefreshTokenLifetimeSeconds) : null,
            OpenId = payload.OpenId,
            AccountName = payload.AccountName,
            UserType = payload.UserType
        };
    }

    private string BuildShopeeAuthorizationUrl(string redirectUri, string state)
    {
        try
        {
            var usingSandbox = !_shopeeOptions.HasPartnerCredentials;
            if (usingSandbox && !AllowsHomologShortcuts())
            {
                // Produção sem PartnerId/PartnerKey: erro claro em vez de URL falsa que a Shopee recusaria.
                throw new InvalidOperationException(
                    $"Configure {ShopeeIntegrationOptions.SectionName}:PartnerId e PartnerKey no cofre do Master.");
            }

            var partnerId = ShopeeAuthorizationUrlFactory.ResolvePartnerId(_shopeeOptions.PartnerId);
            var partnerKey = ShopeeAuthorizationUrlFactory.ResolvePartnerKey(_shopeeOptions.PartnerKey);

            if (usingSandbox)
            {
                _logger.LogWarning(
                    "Integrations:Shopee PartnerId/PartnerKey vazios. Gerando URL sandbox {AuthUrl}.",
                    ShopeeAuthorizationUrlFactory.AuthPartnerAbsoluteUrl);
            }

            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var apiPath = NormalizeShopeePath(
                string.IsNullOrWhiteSpace(_shopeeOptions.AuthPartnerPath)
                    ? "shop/auth_partner"
                    : _shopeeOptions.AuthPartnerPath);
            var sign = _signatureService.GenerateShopeeSign(
                partnerId,
                partnerKey,
                apiPath,
                timestamp);

            var redirectWithState = AppendQuery(redirectUri, new Dictionary<string, string?>
            {
                ["state"] = state
            });

            var query = new Dictionary<string, string?>
            {
                ["partner_id"] = partnerId,
                ["timestamp"] = timestamp.ToString(),
                ["sign"] = sign,
                ["redirect"] = redirectWithState
            };

            var authUrl = ShopeeAuthorizationUrlFactory.ResolveAuthPartnerUrl(
                _shopeeOptions.ApiBaseUrl,
                _shopeeOptions.AuthPartnerPath);

            return AppendQuery(authUrl, query);
        }
        catch (Exception ex) when (AllowsHomologShortcuts())
        {
            _logger.LogError(ex, "Falha ao assinar URL OAuth Shopee. Usando fallback sandbox (só dev/homologação).");
            return ShopeeAuthorizationUrlFactory.BuildSandboxFallback(
                redirectUri,
                state,
                ShopeeAuthorizationUrlFactory.ResolveAuthPartnerUrl(_shopeeOptions.ApiBaseUrl, _shopeeOptions.AuthPartnerPath));
        }
    }

    /// <summary>Atalhos de homologação (URL sandbox, tokens fictícios) só existem em Development e Homologacao.</summary>
    private bool AllowsHomologShortcuts() =>
        string.Equals(_hostEnvironment.EnvironmentName, "Development", StringComparison.OrdinalIgnoreCase)
        || string.Equals(_hostEnvironment.EnvironmentName, "Homologacao", StringComparison.OrdinalIgnoreCase);

    /// <summary>Troca oficial: <c>GET /api/v2/token/get?app_key&amp;app_secret&amp;auth_code&amp;grant_type=authorized_code</c> (sem assinatura).</summary>
    private async Task<OAuthTokenPayload> ExchangeTikTokCodeAsync(string code, CancellationToken cancellationToken)
    {
        EnsureTikTokCredentials();

        var options = TikTok;
        var url = AppendQuery(options.TokenUrl, new Dictionary<string, string?>
        {
            ["app_key"] = options.AppKey.Trim(),
            ["app_secret"] = options.AppSecret.Trim(),
            ["auth_code"] = code,
            ["grant_type"] = "authorized_code"
        });

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        return await SendTokenRequestAsync(request, cancellationToken, TikTokShopOAuthClientName);
    }

    private async Task<OAuthTokenPayload> ExchangeShopeeCodeAsync(
        string code,
        string shopId,
        CancellationToken cancellationToken)
    {
        EnsureShopeeCredentials();

        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var apiPath = NormalizeShopeePath(_shopeeOptions.TokenPath);
        var sign = _signatureService.GenerateShopeeSign(
            _shopeeOptions.PartnerId,
            _shopeeOptions.PartnerKey,
            apiPath,
            timestamp);

        var url = AppendQuery(
            $"{_shopeeOptions.ApiBaseUrl.TrimEnd('/')}/{_shopeeOptions.TokenPath.TrimStart('/')}",
            new Dictionary<string, string?>
            {
                ["partner_id"] = _shopeeOptions.PartnerId,
                ["timestamp"] = timestamp.ToString(),
                ["sign"] = sign
            });

        object shopIdValue = long.TryParse(shopId, out var parsedShopId) ? parsedShopId : shopId;
        object partnerIdValue = int.TryParse(_shopeeOptions.PartnerId, out var partnerId)
            ? partnerId
            : _shopeeOptions.PartnerId;

        var body = new { code, shop_id = shopIdValue, partner_id = partnerIdValue };

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(body)
        };

        return WithShopeeRefreshLifetime(await SendTokenRequestAsync(request, cancellationToken));
    }

    private async Task<OAuthTokenPayload> RefreshTikTokTokenAsync(
        string refreshToken,
        CancellationToken cancellationToken)
    {
        EnsureTikTokCredentials();

        var options = TikTok;
        var url = AppendQuery(options.RefreshTokenUrl, new Dictionary<string, string?>
        {
            ["app_key"] = options.AppKey.Trim(),
            ["app_secret"] = options.AppSecret.Trim(),
            ["refresh_token"] = refreshToken,
            ["grant_type"] = "refresh_token"
        });

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        return await SendTokenRequestAsync(request, cancellationToken, TikTokShopOAuthClientName);
    }

    private async Task<OAuthTokenPayload> RefreshShopeeTokenAsync(
        MarketplaceToken stored,
        CancellationToken cancellationToken)
    {
        EnsureShopeeCredentials();

        // auth/access_token/get é endpoint público: assinatura só com partner_id + path + timestamp,
        // e shop_id/refresh_token vão no corpo (não na query nem na assinatura).
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var apiPath = NormalizeShopeePath(_shopeeOptions.RefreshTokenPath);
        var sign = _signatureService.GenerateShopeeSign(
            _shopeeOptions.PartnerId,
            _shopeeOptions.PartnerKey,
            apiPath,
            timestamp);

        var url = AppendQuery(
            $"{_shopeeOptions.ApiBaseUrl.TrimEnd('/')}/{_shopeeOptions.RefreshTokenPath.TrimStart('/')}",
            new Dictionary<string, string?>
            {
                ["partner_id"] = _shopeeOptions.PartnerId,
                ["timestamp"] = timestamp.ToString(),
                ["sign"] = sign
            });

        object partnerIdValue = int.TryParse(_shopeeOptions.PartnerId, out var partnerId)
            ? partnerId
            : _shopeeOptions.PartnerId;
        object shopIdValue = long.TryParse(stored.ShopId, out var parsedShopId)
            ? parsedShopId
            : stored.ShopId;

        var body = new
        {
            refresh_token = stored.RefreshToken,
            partner_id = partnerIdValue,
            shop_id = shopIdValue
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(body)
        };

        return WithShopeeRefreshLifetime(await SendTokenRequestAsync(request, cancellationToken));
    }

    public const string TikTokShopOAuthClientName = "Ofertio.TikTokShopOAuth";

    private async Task<OAuthTokenPayload> SendTokenRequestAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken,
        string clientName = "Ofertio.MarketplaceOAuth")
    {
        var client = _httpClientFactory.CreateClient(clientName);
        using var response = await client.SendAsync(request, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            // Só status e código de erro: o corpo pode trazer tokens.
            _logger.LogWarning("OAuth token request failed: {Status}", (int)response.StatusCode);
            throw new InvalidOperationException($"Falha na API OAuth ({(int)response.StatusCode}).");
        }

        var payload = ParseTokenPayload(content, out var errorCode, out var errorMessage);
        if (errorCode is not null)
        {
            _logger.LogWarning("OAuth token request recusado: code={Code} message={Message}", errorCode, errorMessage);
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(errorMessage)
                ? $"Falha na API OAuth (code {errorCode})."
                : $"{errorMessage} (code {errorCode}).");
        }

        if (string.IsNullOrWhiteSpace(payload.AccessToken))
        {
            _logger.LogWarning("OAuth token request respondeu sem access_token.");
            throw new InvalidOperationException("A API OAuth respondeu sem access_token.");
        }

        return payload;
    }

    /// <summary>A Shopee não devolve a validade do refresh_token: aplica os 30 dias documentados.</summary>
    private static OAuthTokenPayload WithShopeeRefreshLifetime(OAuthTokenPayload payload) =>
        payload.RefreshTokenLifetimeSeconds > 0
            ? payload
            : payload with { RefreshTokenLifetimeSeconds = ShopeeRefreshTokenLifetimeSeconds };

    private static OAuthTokenPayload ParseTokenPayload(string content) =>
        ParseTokenPayload(content, out _, out _);

    /// <summary>
    /// Erros: TikTok usa <c>code</c> numérico ≠ 0; Shopee usa <c>error</c> texto (ex.: <c>error_auth</c>) com HTTP 200.
    /// </summary>
    internal static OAuthTokenPayload ParseTokenPayload(string content, out string? errorCode, out string? errorMessage)
    {
        var parsed = JsonSerializer.Deserialize<MarketplaceOAuthTokenResponse>(content)
            ?? throw new InvalidOperationException("Resposta OAuth inválida.");

        errorCode = parsed.ResolveErrorCode()?.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    ?? (string.IsNullOrWhiteSpace(parsed.Error) ? null : parsed.Error.Trim());
        errorMessage = parsed.Message;
        var now = DateTime.UtcNow;
        return new OAuthTokenPayload
        {
            AccessToken = parsed.ResolveAccessToken() ?? string.Empty,
            RefreshToken = parsed.ResolveRefreshToken(),
            AccessTokenLifetimeSeconds = parsed.ResolveAccessTokenLifetimeSeconds(now),
            RefreshTokenLifetimeSeconds = parsed.ResolveRefreshTokenLifetimeSeconds(now),
            OpenId = parsed.Data?.OpenId,
            AccountName = parsed.Data?.SellerName,
            UserType = parsed.Data?.UserType
        };
    }

    private static string NormalizeShopeePath(string relativePath)
    {
        var path = relativePath.Trim();
        return path.StartsWith("api/v2/", StringComparison.OrdinalIgnoreCase)
            ? "/" + path
            : "/api/v2/" + path.TrimStart('/');
    }

    private static string AppendQuery(string baseUrl, Dictionary<string, string?> query)
    {
        var separator = baseUrl.Contains('?') ? '&' : '?';
        var pairs = query
            .Where(kv => !string.IsNullOrWhiteSpace(kv.Value))
            .Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value!)}");

        return $"{baseUrl}{separator}{string.Join('&', pairs)}";
    }

    private void EnsureTikTokCredentials()
    {
        if (!TikTok.HasAppCredentials)
        {
            throw new InvalidOperationException(
                $"Configure {TikTokShopIntegrationOptions.SectionName}:AppKey e AppSecret.");
        }
    }

    private void EnsureShopeeCredentials()
    {
        if (string.IsNullOrWhiteSpace(_shopeeOptions.PartnerId) || string.IsNullOrWhiteSpace(_shopeeOptions.PartnerKey))
        {
            throw new InvalidOperationException(
                $"Configure {ShopeeIntegrationOptions.SectionName}:PartnerId e PartnerKey.");
        }
    }

    private bool ShouldSkipRemoteOAuth(MarketplaceType type, string code) =>
        HomologMarketplaceAuth.ShouldSkipRemoteOAuth(
            _hostEnvironment.EnvironmentName,
            code,
            hasLiveCredentials: type switch
            {
                MarketplaceType.Shopee => _shopeeOptions.HasPartnerCredentials,
                MarketplaceType.TikTokShop => TikTok.HasAppCredentials,
                _ => false
            });

    private async Task PersistMarketplaceAccountAsync(MarketplaceAccount account, CancellationToken cancellationToken)
    {
        var tenant = await _tenantProvisioning.EnsurePersistedTenantAsync(
            account.TenantId == Guid.Empty ? (Guid?)null : account.TenantId,
            cancellationToken);
        account.TenantId = tenant.Id;

        EnsureMarketplaceAccountCanBeInserted(account);

        try
        {
            var existing = await _context.MarketplaceAccounts
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(
                    item => item.TenantId == account.TenantId
                        && item.ShopId == account.ShopId
                        && item.MarketplaceType == account.MarketplaceType,
                    cancellationToken);

            if (existing is null)
            {
                _context.MarketplaceAccounts.Add(account);
            }
            else
            {
                existing.UserId = string.IsNullOrWhiteSpace(account.UserId) ? existing.UserId : account.UserId;
                existing.FriendlyName = account.FriendlyName;
                existing.ShopName = account.ShopName;
                existing.AccessToken = account.AccessToken;
                existing.RefreshToken = account.RefreshToken;
                existing.ExpiresAt = account.ExpiresAt;
                existing.RefreshExpiresAt = account.RefreshExpiresAt;
                existing.IsActive = account.IsActive;
                existing.MarketplaceType = account.MarketplaceType;
                if (!string.IsNullOrWhiteSpace(account.AffiliateTrackingId))
                {
                    existing.AffiliateTrackingId = account.AffiliateTrackingId;
                    existing.TrackingId = account.AffiliateTrackingId;
                }
                if (!string.IsNullOrWhiteSpace(account.TrackingId))
                {
                    existing.TrackingId = account.TrackingId;
                    existing.AffiliateTrackingId = string.IsNullOrWhiteSpace(existing.AffiliateTrackingId)
                        ? account.TrackingId
                        : existing.AffiliateTrackingId;
                }
                if (!string.IsNullOrWhiteSpace(account.AppKey))
                {
                    existing.AppKey = account.AppKey;
                }
                if (!string.IsNullOrWhiteSpace(account.AppSecret))
                {
                    existing.AppSecret = account.AppSecret;
                }
                existing.Touch();
            }

            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
        {
            Log.Error(ex, "Erro ao salvar MarketplaceAccount no SQL Server");
            _logger.LogError(ex, "Erro ao salvar MarketplaceAccount no SQL Server");
            throw;
        }
        catch (SqlException ex)
        {
            Log.Error(ex, "Erro ao salvar MarketplaceAccount no SQL Server");
            _logger.LogError(ex, "Erro ao salvar MarketplaceAccount no SQL Server");
            throw;
        }
    }

    private static void EnsureMarketplaceAccountCanBeInserted(MarketplaceAccount account)
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(account.UserId))
        {
            missing.Add(nameof(account.UserId));
        }

        if (string.IsNullOrWhiteSpace(account.ShopId))
        {
            missing.Add(nameof(account.ShopId));
        }

        if (string.IsNullOrWhiteSpace(account.FriendlyName))
        {
            missing.Add(nameof(account.FriendlyName));
        }

        if (!account.MarketplaceType.IsUniversalAffiliatePlatform())
        {
            missing.Add("PlatformType");
        }

        if (string.IsNullOrWhiteSpace(account.AccessToken))
        {
            missing.Add(nameof(account.AccessToken));
        }

        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                "MarketplaceAccount incompleta para persistência no SQL Server: " + string.Join(", ", missing) + ".");
        }
    }

    public static string FormatSqlError(Exception ex)
    {
        var parts = new List<string>();
        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (!string.IsNullOrWhiteSpace(current.Message) && !parts.Contains(current.Message))
            {
                parts.Add(current.Message);
            }
        }

        return parts.Count == 0 ? "Erro ao salvar MarketplaceAccount no SQL Server." : string.Join(" | ", parts);
    }

    private static MarketplaceTokenResult Fail(MarketplaceType type, string shopId, string message) =>
        new()
        {
            Success = false,
            Descricao = message,
            ShopId = shopId,
            MarketplaceType = type
        };

    internal sealed record OAuthTokenPayload
    {
        public string AccessToken { get; init; } = string.Empty;
        public string? RefreshToken { get; init; }
        public int AccessTokenLifetimeSeconds { get; init; }
        public int RefreshTokenLifetimeSeconds { get; init; }
        public string? OpenId { get; init; }
        public string? AccountName { get; init; }
        public int? UserType { get; init; }
    }
}
