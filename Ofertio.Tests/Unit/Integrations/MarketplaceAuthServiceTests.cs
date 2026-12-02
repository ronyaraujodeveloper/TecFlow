using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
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
using Ofertio.Infrastructure.Services.Integrations.Auth;
using Ofertio.Tests.Helpers;
using Ofertio.Util.Security;

namespace Ofertio.Tests.Unit.Integrations;

public class MarketplaceAuthServiceTests
{
    private readonly Mock<IMarketplaceTokenRepository> _tokenRepository = new();
    private readonly Mock<IMarketplaceAccountRepository> _accountRepository = new();
    private readonly Mock<ICurrentTenantService> _currentTenant = new();
    private readonly Mock<IHttpClientFactory> _httpClientFactory = new();
    private readonly MarketplaceSignatureService _signatureService = new();

    private readonly Mock<IHostEnvironment> _hostEnvironment = new();
    private readonly Mock<ITenantProvisioningService> _tenants = new();

    private readonly AppDbContext _db = CreateDbContext();

    public MarketplaceAuthServiceTests()
    {
        var tenantId = Guid.NewGuid();
        _currentTenant.Setup(t => t.TenantId).Returns(tenantId);
        _hostEnvironment.SetupGet(environment => environment.EnvironmentName).Returns("Homologacao");
        _tenants.Setup(service => service.EnsurePersistedTenantAsync(It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Tenant { Id = tenantId, Name = "Tenant Principal", IsActive = true });
        _tenants.Setup(service => service.EnsureTenantForUserAsync(It.IsAny<UserAccount>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Tenant { Id = tenantId, Name = "Tenant Principal", IsActive = true });
    }

    private MarketplaceAuthService CreateService(
        IOptions<TikTokShopIntegrationOptions>? tikTokOptions = null,
        IOptions<ShopeeIntegrationOptions>? shopeeOptions = null) =>
        new(
            _tokenRepository.Object,
            _accountRepository.Object,
            _db,
            _currentTenant.Object,
            _signatureService,
            _httpClientFactory.Object,
            tikTokOptions ?? MarketplaceTestOptionsFactory.TikTokOptions(),
            shopeeOptions ?? MarketplaceTestOptionsFactory.ShopeeOptions(),
            NullLogger<MarketplaceAuthService>.Instance,
            _hostEnvironment.Object,
            _tenants.Object);

    private static AppDbContext CreateDbContext()
    {
        var encryption = new Mock<IEncryptionService>();
        encryption.Setup(item => item.Encrypt(It.IsAny<string>())).Returns<string>(value => value);
        encryption.Setup(item => item.Decrypt(It.IsAny<string>())).Returns<string>(value => value);

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new AppDbContext(options, encryption.Object, new NullCurrentTenantService());
    }

    [Fact]
    public void GenerateAuthorizationUrl_ShouldContainAppKey_WhenMarketplaceIsTikTokShop()
    {
        // Arrange
        var service = CreateService();

        // Act
        var url = service.GenerateAuthorizationUrl(
            MarketplaceType.TikTokShop,
            "https://app.ofertio.test/callback",
            "state-123");

        // Assert
        Assert.Contains(MarketplaceTestOptionsFactory.TikTokAppKey, url);
        Assert.Contains("shop.tiktok.com/alliance/creator/auth", url);
        Assert.Contains("state=state-123", url);
    }

    [Fact]
    public void GenerateAuthorizationUrl_ShouldContainPartnerId_WhenMarketplaceIsShopee()
    {
        // Arrange
        var service = CreateService();

        // Act
        var url = service.GenerateAuthorizationUrl(
            MarketplaceType.Shopee,
            "https://app.ofertio.test/callback",
            "state-shopee");

        // Assert
        Assert.Contains($"partner_id={MarketplaceTestOptionsFactory.ShopeePartnerId}", url);
        Assert.Contains("sign=", url);
        Assert.Contains("state-shopee", url);
    }

    [Fact]
    public void GenerateAuthorizationUrl_ShouldReturnSandboxShopeeUrl_WhenPartnerCredentialsAreEmpty()
    {
        var service = new MarketplaceAuthService(
            _tokenRepository.Object,
            _accountRepository.Object,
            CreateDbContext(),
            _currentTenant.Object,
            _signatureService,
            _httpClientFactory.Object,
            MarketplaceTestOptionsFactory.TikTokOptions(),
            Options.Create(new ShopeeIntegrationOptions
            {
                PartnerId = string.Empty,
                PartnerKey = string.Empty,
                ApiBaseUrl = string.Empty,
                AuthPartnerPath = string.Empty
            }),
            NullLogger<MarketplaceAuthService>.Instance,
            _hostEnvironment.Object,
            _tenants.Object);

        var url = service.GenerateAuthorizationUrl(
            MarketplaceType.Shopee,
            "https://localhost:7002/integracoes/oauth/callback",
            "ticket-homolog");

        Assert.Contains(
            ShopeeAuthorizationUrlFactory.AuthPartnerAbsoluteUrl,
            url,
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains($"partner_id={ShopeeAuthorizationUrlFactory.SandboxPartnerId}", url);
        Assert.Contains("sign=", url);
        Assert.Contains("shop/auth_partner", url, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ticket-homolog", url);
    }

    [Fact]
    public void GenerateAuthorizationUrl_ShouldThrow_WhenRedirectUriIsEmpty()
    {
        // Arrange
        var service = CreateService();

        // Act / Assert
        Assert.Throws<ArgumentException>(() =>
            service.GenerateAuthorizationUrl(MarketplaceType.Shopee, ""));
    }

    [Fact]
    public async Task CallbackAndGenerateTokensAsync_ShouldPersistTestTokens_WhenHomologCodeIsStub()
    {
        var service = CreateService();
        _tokenRepository
            .Setup(repository => repository.UpsertAsync(It.IsAny<MarketplaceToken>()))
            .Returns(Task.CompletedTask);

        var result = await service.CallbackAndGenerateTokensAsync(
            MarketplaceType.Shopee,
            HomologMarketplaceAuth.StubAuthorizationCode,
            "123456",
            userId: "7");

        Assert.True(result.Success);
        Assert.Equal("123456", result.ShopId);
        Assert.Equal(HomologMarketplaceAuth.ManualLinkSuccessMessage, result.Descricao);
        var savedAccount = Assert.Single(_db.MarketplaceAccounts);
        Assert.Equal("7", savedAccount.UserId);
        Assert.Equal(HomologMarketplaceAuth.StubAccessToken, savedAccount.AccessToken);
        _httpClientFactory.Verify(factory => factory.CreateClient(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task CallbackAndGenerateTokensAsync_ShouldNeverAcceptStubCode_InProduction()
    {
        _hostEnvironment.SetupGet(environment => environment.EnvironmentName).Returns("Production");
        var service = CreateService();
        _httpClientFactory
            .Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(new HttpClient(StubHttpMessageHandler.WithJsonResponse(
                """{"error":"error_auth","message":"Invalid code"}""")));

        var result = await service.CallbackAndGenerateTokensAsync(
            MarketplaceType.Shopee,
            "code_homolog_local",
            "123456",
            userId: "7");

        // Em produção o code_* vai para a Shopee de verdade, que recusa; nenhum token fictício é gravado.
        Assert.False(result.Success);
        Assert.Empty(_db.MarketplaceAccounts);
        _tokenRepository.Verify(r => r.UpsertAsync(It.IsAny<MarketplaceToken>()), Times.Never);
    }

    [Fact]
    public async Task CallbackAndGenerateTokensAsync_ShouldUseRealOAuth_InHomologacaoWithLiveCredentials()
    {
        var service = CreateService();
        _httpClientFactory
            .Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(new HttpClient(StubHttpMessageHandler.WithJsonResponse(
                """{"access_token":"real","refresh_token":"real-refresh","expire_in":14400,"error":""}""")));
        _accountRepository
            .Setup(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()))
            .Returns(Task.CompletedTask);
        _tokenRepository
            .Setup(repository => repository.UpsertAsync(It.IsAny<MarketplaceToken>()))
            .Returns(Task.CompletedTask);

        var result = await service.CallbackAndGenerateTokensAsync(
            MarketplaceType.Shopee,
            "oauth-real-code",
            "123456",
            userId: "7");

        Assert.True(result.Success);
        _httpClientFactory.Verify(factory => factory.CreateClient(It.IsAny<string>()), Times.Once);
    }

    [Theory]
    [InlineData("Production", "code_x", true, false)]
    [InlineData("Production", "real", false, false)]
    [InlineData("Staging", "code_x", false, false)]
    [InlineData("Development", "real", true, true)]
    [InlineData("Homologacao", "code_x", true, true)]
    [InlineData("Homologacao", "real", true, false)]
    [InlineData("Homologacao", "real", false, true)]
    public void ShouldSkipRemoteOAuth_Rules(string environment, string code, bool hasLiveCredentials, bool expected) =>
        Assert.Equal(expected, HomologMarketplaceAuth.ShouldSkipRemoteOAuth(environment, code, hasLiveCredentials));

    [Fact]
    public async Task CallbackAndGenerateTokensAsync_ShouldSkipRemoteOAuth_WhenEnvironmentIsHomologacao()
    {
        var service = CreateService(shopeeOptions: Options.Create(new ShopeeIntegrationOptions { PartnerId = "100000" }));
        _accountRepository
            .Setup(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()))
            .Returns(Task.CompletedTask);
        _tokenRepository
            .Setup(repository => repository.UpsertAsync(It.IsAny<MarketplaceToken>()))
            .Returns(Task.CompletedTask);

        var result = await service.CallbackAndGenerateTokensAsync(
            MarketplaceType.Shopee,
            "oauth-real-looking-code",
            "123456",
            userId: "7");

        Assert.True(result.Success);
        _httpClientFactory.Verify(factory => factory.CreateClient(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task GetValidTokenAsync_ShouldReturnExistingToken_WhenNotExpired()
    {
        // Arrange
        const string shopId = "shop-1";
        var service = CreateService();
        _tokenRepository
            .Setup(r => r.GetByShopAndMarketplaceAsync(shopId, MarketplaceType.Shopee))
            .ReturnsAsync(new MarketplaceToken
            {
                ShopId = shopId,
                MarketplaceType = MarketplaceType.Shopee,
                AccessToken = "valid-token",
                ExpiresAt = DateTime.UtcNow.AddHours(2)
            });

        // Act
        var token = await service.GetValidTokenAsync(shopId, MarketplaceType.Shopee);

        // Assert
        Assert.Equal("valid-token", token);
        _tokenRepository.Verify(r => r.UpsertAsync(It.IsAny<MarketplaceToken>()), Times.Never);
    }

    [Fact]
    public async Task GetValidTokenAsync_ShouldThrow_WhenTokenNotFound()
    {
        // Arrange
        var service = CreateService();
        _tokenRepository
            .Setup(r => r.GetByShopAndMarketplaceAsync("missing", MarketplaceType.TikTokShop))
            .ReturnsAsync((MarketplaceToken?)null);

        // Act / Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.GetValidTokenAsync("missing", MarketplaceType.TikTokShop));
    }

    [Fact]
    public async Task GetValidTokenAsync_ShouldRefreshAndUpsert_WhenTokenExpired()
    {
        // Arrange
        const string shopId = "shop-refresh";
        var service = CreateService();
        var stored = new MarketplaceToken
        {
            ShopId = shopId,
            MarketplaceType = MarketplaceType.TikTokShop,
            AccessToken = "old-token",
            RefreshToken = "refresh-token",
            ExpiresAt = DateTime.UtcNow.AddMinutes(-10)
        };

        _tokenRepository
            .Setup(r => r.GetByShopAndMarketplaceAsync(shopId, MarketplaceType.TikTokShop))
            .ReturnsAsync(stored);

        var oauthJson = """
            {
              "access_token": "new-token",
              "refresh_token": "new-refresh",
              "expire_in": 7200
            }
            """;

        var handler = StubHttpMessageHandler.WithJsonResponse(oauthJson);
        var client = new HttpClient(handler);
        _httpClientFactory
            .Setup(f => f.CreateClient(MarketplaceAuthService.TikTokShopOAuthClientName))
            .Returns(client);

        // Act
        var token = await service.GetValidTokenAsync(shopId, MarketplaceType.TikTokShop);

        // Assert
        Assert.Equal("new-token", token);
        _tokenRepository.Verify(r => r.UpsertAsync(It.Is<MarketplaceToken>(t => t.AccessToken == "new-token")), Times.Once);
    }

    [Fact]
    public async Task GetValidTokenAsync_Shopee_ShouldRefreshWithPublicSignatureAndBodyOnly()
    {
        const string shopId = "123456";
        var service = CreateService();
        _tokenRepository
            .Setup(r => r.GetByShopAndMarketplaceAsync(shopId, MarketplaceType.Shopee))
            .ReturnsAsync(new MarketplaceToken
            {
                ShopId = shopId,
                MarketplaceType = MarketplaceType.Shopee,
                AccessToken = "old-token",
                RefreshToken = "old-refresh",
                ExpiresAt = DateTime.UtcNow.AddMinutes(-1)
            });

        HttpRequestMessage? sent = null;
        string? body = null;
        var handler = new StubHttpMessageHandler(request =>
        {
            sent = request;
            body = request.Content!.ReadAsStringAsync().Result;
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""{"access_token":"new-token","refresh_token":"new-refresh","expire_in":14400,"error":"","message":""}""")
            };
        });
        _httpClientFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(new HttpClient(handler));

        var token = await service.GetValidTokenAsync(shopId, MarketplaceType.Shopee);

        Assert.Equal("new-token", token);
        var query = System.Web.HttpUtility.ParseQueryString(sent!.RequestUri!.Query);
        Assert.Null(query["access_token"]);
        Assert.Null(query["shop_id"]);
        var timestamp = long.Parse(query["timestamp"]!);
        var expectedSign = Ofertio.Business.Integrations.Common.MarketplaceSignatureHelper.GenerateShopeeSign(
            MarketplaceTestOptionsFactory.ShopeePartnerId,
            MarketplaceTestOptionsFactory.ShopeePartnerKey,
            "/api/v2/auth/access_token/get",
            timestamp);
        Assert.Equal(expectedSign, query["sign"]);
        Assert.Contains("\"refresh_token\":\"old-refresh\"", body);
        Assert.Contains("\"shop_id\":123456", body);
        _tokenRepository.Verify(r => r.UpsertAsync(It.Is<MarketplaceToken>(t =>
            t.AccessToken == "new-token"
            && t.RefreshToken == "new-refresh"
            && t.RefreshExpiresAt > DateTime.UtcNow.AddDays(29))), Times.Once);
    }

    [Fact]
    public async Task GetValidTokenAsync_Shopee_ShouldThrowAndKeepToken_WhenShopeeReturnsErrorWith200()
    {
        const string shopId = "123456";
        var service = CreateService();
        _tokenRepository
            .Setup(r => r.GetByShopAndMarketplaceAsync(shopId, MarketplaceType.Shopee))
            .ReturnsAsync(new MarketplaceToken
            {
                ShopId = shopId,
                MarketplaceType = MarketplaceType.Shopee,
                AccessToken = "old-token",
                RefreshToken = "old-refresh",
                ExpiresAt = DateTime.UtcNow.AddMinutes(-1)
            });
        var handler = StubHttpMessageHandler.WithJsonResponse(
            """{"error":"error_auth","message":"Invalid refresh_token","request_id":"abc"}""");
        _httpClientFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.GetValidTokenAsync(shopId, MarketplaceType.Shopee));

        Assert.Contains("error_auth", ex.Message);
        _tokenRepository.Verify(r => r.UpsertAsync(It.IsAny<MarketplaceToken>()), Times.Never);
    }

    [Fact]
    public void GenerateAuthorizationUrl_TikTokShop_ShouldUseCreatorLinkWithTrimmedServiceIdAndRedirect()
    {
        var options = MarketplaceTestOptionsFactory.TikTokOptions().Value;
        options.AppKey = " 6lpmld43qe6l4 ";
        options.ServiceId = " 7703455757279086357 ";
        options.RedirectUri = "https://dev.ofertio.com.br/integracoes/tiktok/callback";

        var url = CreateService(Options.Create(options)).GenerateAuthorizationUrl(
            MarketplaceType.TikTokShop,
            "https://dev.ofertio.com.br/integracoes/oauth/callback",
            "sealed-state");

        Assert.Equal(
            "https://shop.tiktok.com/alliance/creator/auth?app_key=6lpmld43qe6l4&service_id=7703455757279086357"
            + "&redirect_uri=" + Uri.EscapeDataString("https://dev.ofertio.com.br/integracoes/tiktok/callback")
            + "&state=sealed-state",
            url);
        Assert.DoesNotContain("services.tiktokshop.com", url);
        Assert.DoesNotContain("app_secret", url);
    }

    [Fact]
    public void GenerateAuthorizationUrl_TikTokShop_ShouldOmitServiceIdWhenNotConfigured()
    {
        var url = CreateService().GenerateAuthorizationUrl(
            MarketplaceType.TikTokShop,
            "https://dev.ofertio.com.br/integracoes/tiktok/callback",
            "sealed-state");

        Assert.StartsWith("https://shop.tiktok.com/alliance/creator/auth?app_key=", url);
        Assert.DoesNotContain("service_id", url);
        Assert.Contains("state=sealed-state", url);
    }

    [Fact]
    public async Task ExchangeTikTokShopCodeAsync_ShouldParseEnvelopeWithUnixExpiryAndCreatorType()
    {
        var now = DateTimeOffset.UtcNow;
        var accessExpire = now.AddDays(7).ToUnixTimeSeconds();
        var refreshExpire = now.AddDays(30).ToUnixTimeSeconds();
        var json = $$$"""
            {"code":0,"message":"success","data":{"access_token":"tts-access","access_token_expire_in":{{{accessExpire}}},
             "refresh_token":"tts-refresh","refresh_token_expire_in":{{{refreshExpire}}},"open_id":"open-1",
             "seller_name":"Criador X","user_type":1}}
            """;
        HttpRequestMessage? captured = null;
        var handler = new StubHttpMessageHandler(request =>
        {
            captured = request;
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(json) };
        });
        _httpClientFactory
            .Setup(f => f.CreateClient(MarketplaceAuthService.TikTokShopOAuthClientName))
            .Returns(new HttpClient(handler));

        var result = await CreateService().ExchangeTikTokShopCodeAsync("auth-code-real");

        Assert.True(result.Success);
        Assert.Equal("tts-access", result.AccessToken);
        Assert.Equal("tts-refresh", result.RefreshToken);
        Assert.Equal("open-1", result.OpenId);
        Assert.Equal("Criador X", result.AccountName);
        Assert.Equal(Ofertio.Business.Integrations.TikTokShop.TikTokShopUserTypes.Creator, result.UserType);
        Assert.InRange(result.ExpiresAt, now.AddDays(7).UtcDateTime.AddMinutes(-5), now.AddDays(7).UtcDateTime.AddMinutes(5));
        Assert.NotNull(result.RefreshExpiresAt);
        Assert.InRange(result.RefreshExpiresAt!.Value, now.AddDays(30).UtcDateTime.AddMinutes(-5), now.AddDays(30).UtcDateTime.AddMinutes(5));
        Assert.Equal(HttpMethod.Get, captured!.Method);
        Assert.Contains("grant_type=authorized_code", captured.RequestUri!.Query, StringComparison.Ordinal);
        Assert.Contains("auth_code=auth-code-real", captured.RequestUri.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExchangeTikTokShopCodeAsync_ShouldFailWhenEnvelopeHasErrorCode()
    {
        var handler = StubHttpMessageHandler.WithJsonResponse("""{"code":36004004,"message":"invalid auth_code","data":null}""");
        _httpClientFactory
            .Setup(f => f.CreateClient(MarketplaceAuthService.TikTokShopOAuthClientName))
            .Returns(new HttpClient(handler));

        var result = await CreateService().ExchangeTikTokShopCodeAsync("auth-code-real");

        Assert.False(result.Success);
        Assert.Contains("invalid auth_code", result.ErrorMessage, StringComparison.Ordinal);
    }

    private MarketplaceAuthService CreateMercadoLivreService(
        MercadoLivreIntegrationOptions options,
        Microsoft.Extensions.Logging.ILogger<MarketplaceAuthService>? logger = null,
        IOAuthStateProtector? stateProtector = null) =>
        new(
            _tokenRepository.Object,
            _accountRepository.Object,
            _db,
            _currentTenant.Object,
            _signatureService,
            _httpClientFactory.Object,
            MarketplaceTestOptionsFactory.TikTokOptions(),
            MarketplaceTestOptionsFactory.ShopeeOptions(),
            logger ?? NullLogger<MarketplaceAuthService>.Instance,
            _hostEnvironment.Object,
            _tenants.Object,
            Options.Create(options),
            stateProtector);

    [Fact]
    public void MercadoLivrePkce_ShouldMatchRfc7636S256Vector()
    {
        Assert.Equal(
            "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
            MercadoLivrePkce.ComputeCodeChallenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
        Assert.Matches("^[A-Za-z0-9_-]{64}$", MercadoLivrePkce.CreateCodeVerifier());
        Assert.NotEqual(MercadoLivrePkce.CreateCodeVerifier(), MercadoLivrePkce.CreateCodeVerifier());
    }

    [Fact]
    public async Task MercadoLivreOAuth_ShouldSendPkceChallengeInUrlAndVerifierInTokenExchange()
    {
        const string publicCallback = "https://dev.ofertio.com.br/api/mercadolivre/callback";
        string? body = null;
        var handler = new StubHttpMessageHandler(request =>
        {
            body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""{"access_token":"APP_USR-1","expires_in":21600,"refresh_token":"TG-r"}""")
            };
        });
        _httpClientFactory
            .Setup(f => f.CreateClient("Ofertio.MarketplaceOAuth"))
            .Returns(new HttpClient(handler));
        var protector = new OAuthStateProtector(Convert.ToBase64String(new byte[32]));
        var state = MarketplaceOAuthStateRules.Create(7, Guid.NewGuid(), MarketplaceType.MercadoLivre, "Loja ML", publicCallback);
        var service = CreateMercadoLivreService(
            new MercadoLivreIntegrationOptions { AppId = "123456", SecretKey = "secret", RedirectUri = publicCallback },
            stateProtector: protector);

        var url = service.GenerateAuthorizationUrl(MarketplaceType.MercadoLivre, publicCallback, protector.Protect(state));
        var result = await service.ExchangeMercadoLivreCodeAsync("TG-code", publicCallback, state.CodeVerifier);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Contains("code_challenge=" + Uri.EscapeDataString(MercadoLivrePkce.ComputeCodeChallenge(state.CodeVerifier!)), url);
        Assert.Contains("code_challenge_method=S256", url);
        Assert.DoesNotContain(state.CodeVerifier!, url, StringComparison.Ordinal);
        Assert.Contains("code_verifier=" + Uri.EscapeDataString(state.CodeVerifier!), body);
    }

    [Fact]
    public void GenerateAuthorizationUrl_ShouldOmitPkce_WhenStateIsNotSealed()
    {
        var service = CreateMercadoLivreService(
            new MercadoLivreIntegrationOptions { AppId = "123456", SecretKey = "secret" },
            stateProtector: new OAuthStateProtector(Convert.ToBase64String(new byte[32])));

        var url = service.GenerateAuthorizationUrl(MarketplaceType.MercadoLivre, "https://tunnel.test/cb", "ticket-ml");

        Assert.DoesNotContain("code_challenge", url, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExchangeMercadoLivreCodeAsync_ShouldPostExactFields_WithPublicCallback()
    {
        const string publicCallback = "https://dev.ofertio.com.br/api/mercadolivre/callback";
        string? body = null;
        HttpRequestMessage? captured = null;
        var handler = new StubHttpMessageHandler(request =>
        {
            captured = request;
            body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""{"access_token":"APP_USR-1","expires_in":21600,"refresh_token":"TG-r"}""")
            };
        });
        _httpClientFactory
            .Setup(f => f.CreateClient("Ofertio.MarketplaceOAuth"))
            .Returns(new HttpClient(handler));
        var service = CreateMercadoLivreService(new MercadoLivreIntegrationOptions
        {
            AppId = "123456",
            SecretKey = "secret",
            RedirectUri = publicCallback
        });

        var result = await service.ExchangeMercadoLivreCodeAsync("TG-code", "https://localhost:7002/integracoes/oauth/callback");

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(HttpMethod.Post, captured!.Method);
        Assert.Equal("https://api.mercadolibre.com/oauth/token", captured.RequestUri!.AbsoluteUri);
        var fields = body!.Split('&')
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(parts => parts[0], parts => Uri.UnescapeDataString(parts[1].Replace('+', ' ')));
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = "123456",
                ["client_secret"] = "secret",
                ["code"] = "TG-code",
                ["redirect_uri"] = publicCallback
            },
            fields);
    }

    [Fact]
    public async Task ExchangeMercadoLivreCodeAsync_OnBadRequest_ShouldLogMercadoLivreBodyAndExposeError()
    {
        const string mlBody =
            """{"message":"Error validating grant. Your authorization code or refresh token may be expired or it was already used","error":"invalid_grant","status":400,"cause":[]}""";
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.BadRequest)
        {
            Content = new StringContent(mlBody)
        });
        _httpClientFactory
            .Setup(f => f.CreateClient("Ofertio.MarketplaceOAuth"))
            .Returns(new HttpClient(handler));
        var logger = new Mock<Microsoft.Extensions.Logging.ILogger<MarketplaceAuthService>>();
        var service = CreateMercadoLivreService(
            new MercadoLivreIntegrationOptions
            {
                AppId = "123456",
                SecretKey = "super-secret",
                RedirectUri = "https://dev.ofertio.com.br/api/mercadolivre/callback"
            },
            logger.Object);

        var result = await service.ExchangeMercadoLivreCodeAsync("TG-used-code", null);

        Assert.False(result.Success);
        Assert.Contains("invalid_grant", result.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains("HTTP 400", result.ErrorMessage, StringComparison.Ordinal);
        logger.Verify(
            l => l.Log(
                Microsoft.Extensions.Logging.LogLevel.Error,
                It.IsAny<Microsoft.Extensions.Logging.EventId>(),
                It.Is<It.IsAnyType>((state, _) =>
                    state.ToString()!.Contains("invalid_grant", StringComparison.Ordinal)
                    && state.ToString()!.Contains("Error validating grant", StringComparison.Ordinal)
                    && state.ToString()!.Contains("https://dev.ofertio.com.br/api/mercadolivre/callback", StringComparison.Ordinal)
                    && !state.ToString()!.Contains("super-secret", StringComparison.Ordinal)
                    && !state.ToString()!.Contains("TG-used-code", StringComparison.Ordinal)),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public void GenerateAuthorizationUrl_ShouldUseConfiguredRedirect_WhenMarketplaceIsMercadoLivre()
    {
        var service = CreateMercadoLivreService(new MercadoLivreIntegrationOptions
        {
            AppId = "123456",
            SecretKey = "secret",
            RedirectUri = "https://tunnel.test/integracoes/oauth/callback"
        });

        var url = service.GenerateAuthorizationUrl(
            MarketplaceType.MercadoLivre,
            "http://localhost:5000/integracoes/oauth/callback",
            "ticket-ml");

        Assert.StartsWith("https://auth.mercadolivre.com.br/authorization?", url, StringComparison.Ordinal);
        Assert.Contains("response_type=code", url);
        Assert.Contains("client_id=123456", url);
        Assert.Contains("redirect_uri=https%3A%2F%2Ftunnel.test%2Fintegracoes%2Foauth%2Fcallback", url);
        Assert.Contains("state=ticket-ml", url);
    }

    [Fact]
    public async Task MercadoLivreOAuth_ShouldUsePublicApiCallback_InAuthorizeUrlAndTokenExchange()
    {
        const string publicCallback = "https://dev.ofertio.com.br/api/mercadolivre/callback";
        string? body = null;
        var handler = new StubHttpMessageHandler(request =>
        {
            body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""{"access_token":"APP_USR-1","expires_in":21600,"refresh_token":"TG-r"}""")
            };
        });
        _httpClientFactory
            .Setup(f => f.CreateClient("Ofertio.MarketplaceOAuth"))
            .Returns(new HttpClient(handler));
        var service = CreateMercadoLivreService(new MercadoLivreIntegrationOptions
        {
            AppId = "123456",
            SecretKey = "secret",
            RedirectUri = publicCallback
        });

        var url = service.GenerateAuthorizationUrl(
            MarketplaceType.MercadoLivre,
            "https://localhost:7002/integracoes/oauth/callback",
            "ticket-ml");
        await service.ExchangeMercadoLivreCodeAsync("TG-code", "https://localhost:7002/integracoes/oauth/callback");

        var expected = "redirect_uri=" + Uri.EscapeDataString(publicCallback);
        Assert.Contains(expected + "&", url);
        Assert.Contains(expected, body);
    }

    [Theory]
    [InlineData("https://camcorder-bonding-sloppily.ngrok-free.dev:7002/integracoes/oauth/callback")]
    [InlineData("http://camcorder-bonding-sloppily.ngrok-free.dev:5000/integracoes/oauth/callback")]
    [InlineData("https://camcorder-bonding-sloppily.ngrok-free.dev:7002")]
    public void GenerateAuthorizationUrl_ShouldStripLocalPort_WhenRedirectIsNgrok(string configured)
    {
        var service = CreateMercadoLivreService(new MercadoLivreIntegrationOptions
        {
            AppId = "123456",
            SecretKey = "secret",
            RedirectUri = configured
        });

        var url = service.GenerateAuthorizationUrl(MarketplaceType.MercadoLivre, "https://localhost:7002/integracoes/oauth/callback", "s");

        Assert.Contains(
            "redirect_uri=" + Uri.EscapeDataString("https://camcorder-bonding-sloppily.ngrok-free.dev/integracoes/oauth/callback") + "&",
            url);
    }

    [Fact]
    public async Task ExchangeMercadoLivreCodeAsync_ShouldSendSameCleanNgrokRedirect()
    {
        string? body = null;
        var handler = new StubHttpMessageHandler(request =>
        {
            body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""{"access_token":"APP_USR-1","expires_in":21600,"refresh_token":"TG-r"}""")
            };
        });
        _httpClientFactory
            .Setup(f => f.CreateClient("Ofertio.MarketplaceOAuth"))
            .Returns(new HttpClient(handler));
        var service = CreateMercadoLivreService(new MercadoLivreIntegrationOptions { AppId = "123456", SecretKey = "secret" });

        await service.ExchangeMercadoLivreCodeAsync("TG-code", "https://camcorder-bonding-sloppily.ngrok-free.dev:7002/integracoes/oauth/callback");

        Assert.Contains(
            "redirect_uri=https%3A%2F%2Fcamcorder-bonding-sloppily.ngrok-free.dev%2Fintegracoes%2Foauth%2Fcallback",
            body);
    }

    [Fact]
    public void GenerateAuthorizationUrl_ShouldExplainMissingAppId_WhenMercadoLivreIsNotConfigured()
    {
        var service = CreateMercadoLivreService(new MercadoLivreIntegrationOptions());

        var ex = Assert.Throws<InvalidOperationException>(() =>
            service.GenerateAuthorizationUrl(MarketplaceType.MercadoLivre, "https://tunnel.test/cb", "s"));

        Assert.Equal(MarketplaceAuthService.MercadoLivreMissingCredentialsMessage, ex.Message);
    }

    [Fact]
    public async Task ExchangeMercadoLivreCodeAsync_ShouldPostAuthorizationCodeGrant()
    {
        string? body = null;
        HttpRequestMessage? captured = null;
        var handler = new StubHttpMessageHandler(request =>
        {
            captured = request;
            body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"access_token":"APP_USR-1","token_type":"Bearer","expires_in":21600,"refresh_token":"TG-r","user_id":99}""")
            };
        });
        _httpClientFactory
            .Setup(f => f.CreateClient("Ofertio.MarketplaceOAuth"))
            .Returns(new HttpClient(handler));
        var service = CreateMercadoLivreService(new MercadoLivreIntegrationOptions
        {
            AppId = "123456",
            SecretKey = "secret"
        });

        var result = await service.ExchangeMercadoLivreCodeAsync(
            "TG-code",
            "https://tunnel.test/integracoes/oauth/callback");

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal("APP_USR-1", result.AccessToken);
        Assert.Equal("TG-r", result.RefreshToken);
        Assert.True(result.ExpiresAt > DateTime.UtcNow.AddHours(5));
        Assert.Equal("https://api.mercadolibre.com/oauth/token", captured!.RequestUri!.AbsoluteUri);
        Assert.Contains("grant_type=authorization_code", body);
        Assert.Contains("client_id=123456", body);
        Assert.Contains("client_secret=secret", body);
        Assert.Contains("code=TG-code", body);
        Assert.Contains("redirect_uri=https%3A%2F%2Ftunnel.test%2Fintegracoes%2Foauth%2Fcallback", body);
    }

    [Fact]
    public async Task ExchangeMercadoLivreCodeAsync_ShouldFailWithoutCallingApi_WhenCredentialsAreMissing()
    {
        var service = CreateMercadoLivreService(new MercadoLivreIntegrationOptions());

        var result = await service.ExchangeMercadoLivreCodeAsync("TG-code", "https://tunnel.test/cb");

        Assert.False(result.Success);
        Assert.Equal(MarketplaceAuthService.MercadoLivreMissingCredentialsMessage, result.ErrorMessage);
        _httpClientFactory.Verify(factory => factory.CreateClient(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task CallbackAndGenerateTokensAsync_ShouldReturnFailure_WhenCodeIsEmpty()
    {
        // Arrange
        var service = CreateService();

        // Act
        var result = await service.CallbackAndGenerateTokensAsync(
            MarketplaceType.Shopee,
            "",
            "shop-1");

        // Assert
        Assert.False(result.Success);
        Assert.Contains("inválido", result.Descricao, StringComparison.OrdinalIgnoreCase);
    }
}
