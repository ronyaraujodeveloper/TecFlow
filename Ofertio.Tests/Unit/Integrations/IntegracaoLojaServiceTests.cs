using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Ofertio.Business.Dto;
using Ofertio.Business.Integrations;
using Ofertio.Business.Integrations.Auth;
using Ofertio.Business.Interfaces.Repositories;
using Ofertio.Business.Interfaces.Services;
using Ofertio.Core.Entities;
using Ofertio.Core.Enums;
using Ofertio.Database;
using Ofertio.Database.Entity;
using Ofertio.Database.Filter;
using Ofertio.Database.MultiTenancy;
using Ofertio.Infrastructure.Services.Integrations;
using Ofertio.Infrastructure.Services.Tenancy;
using Ofertio.Util.Security;

namespace Ofertio.Tests.Unit.Integrations;

public class IntegracaoLojaServiceTests
{
    [Fact]
    public async Task LinkAsync_ShouldPersistStore_WhenHomologStubCodeAndNumericShopId()
    {
        var user = new UserAccount
        {
            Id = 7,
            Name = "Demo",
            Email = "demo@tecso.local",
            PasswordHash = "hash",
            TenantId = Guid.NewGuid()
        };

        var users = new Mock<IUserAccountRepository>();
        users.Setup(repository => repository.GetByIdAsync(7)).ReturnsAsync(user);

        var auth = new Mock<IMarketplaceAuthService>();
        auth.Setup(service => service.CallbackAndGenerateTokensAsync(
                MarketplaceType.Shopee,
                HomologMarketplaceAuth.StubAuthorizationCode,
                "ul-7-loja-homolog",
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync(new MarketplaceTokenResult
            {
                Success = true,
                Descricao = "OK",
                ShopId = "ul-7-loja-homolog",
                MarketplaceType = MarketplaceType.Shopee,
                ExpiresAt = DateTime.UtcNow.AddDays(30)
            });

        var accounts = new Mock<IMarketplaceAccountRepository>();
        accounts.Setup(repository => repository.GetByShopAsync("ul-7-loja-homolog", MarketplaceType.Shopee))
            .ReturnsAsync((MarketplaceAccount?)null);
        MarketplaceAccount? savedAccount = null;
        accounts.Setup(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()))
            .Callback<MarketplaceAccount>(account => savedAccount = account)
            .Returns(Task.CompletedTask);

        IntegracaoLoja? saved = null;
        var stores = new Mock<IIntegracaoLojaRepository>();
        stores.Setup(repository => repository.GetByUserShopPlatformAsync(
                7, "ul-7-loja-homolog", MarketplaceType.Shopee, It.IsAny<CancellationToken>()))
            .ReturnsAsync((IntegracaoLoja?)null);
        stores.Setup(repository => repository.AddAsync(It.IsAny<IntegracaoLoja>(), It.IsAny<CancellationToken>()))
            .Callback<IntegracaoLoja, CancellationToken>((entity, _) => saved = entity)
            .Returns(Task.CompletedTask);

        var service = new IntegracaoLojaService(stores.Object, users.Object, accounts.Object, auth.Object, AccountPrep(users), Production());
        var result = await service.LinkAsync(7, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.Shopee,
            TrackingId = "6512300000",
            FriendlyName = "Loja Homolog"
        });

        Assert.True(result.Status);
        Assert.Contains("Universal Link", result.Descricao, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(saved);
        Assert.Equal("ul-7-loja-homolog", saved!.ShopId);
        Assert.Equal("6512300000", saved.AffiliateTrackingId);
        Assert.Equal("Loja Homolog", saved.FriendlyName);
        Assert.NotNull(savedAccount);
        Assert.Equal("ul-7-loja-homolog", savedAccount!.ShopId);
        Assert.Equal("6512300000", savedAccount.AffiliateTrackingId);
        auth.Verify(
            service => service.CallbackAndGenerateTokensAsync(
                It.IsAny<MarketplaceType>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()),
            Times.Never);
    }

    [Fact]
    public async Task LinkAsync_ShouldFail_WhenTrackingIdAlreadyActiveOnSamePlatform()
    {
        var (service, _, auth, accounts) = CreateShopeeLinkMocks(userId: 7, shopKey: "ul-7-loja-homolog");
        accounts.Setup(repository => repository.ExistsActiveTrackingIdAsync(
                MarketplaceType.Shopee,
                "6512300000",
                It.IsAny<int?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var result = await service.LinkAsync(7, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.Shopee,
            TrackingId = "6512300000",
            FriendlyName = "Loja Duplicada"
        });

        Assert.False(result.Status);
        Assert.Equal(
            AffiliateTrackingIdValidator.DuplicateTrackingIdMessage(MarketplaceType.Shopee),
            result.Descricao);
        accounts.Verify(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()), Times.Never);
        auth.Verify(
            service => service.CallbackAndGenerateTokensAsync(
                It.IsAny<MarketplaceType>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()),
            Times.Never);
    }

    [Fact]
    public async Task LinkAsync_ShouldPersistAlphanumericTrackingId_WhenShopeeUniversalLink()
    {
        var (service, stores, auth, accounts) = CreateShopeeLinkMocks(userId: 1, shopKey: "ul-1-loja-homolog");
        IntegracaoLoja? saved = null;
        MarketplaceAccount? savedAccount = null;
        stores.Setup(repository => repository.AddAsync(It.IsAny<IntegracaoLoja>(), It.IsAny<CancellationToken>()))
            .Callback<IntegracaoLoja, CancellationToken>((entity, _) => saved = entity)
            .Returns(Task.CompletedTask);
        accounts.Setup(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()))
            .Callback<MarketplaceAccount>(account => savedAccount = account)
            .Returns(Task.CompletedTask);

        var result = await service.LinkAsync(1, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.Shopee,
            TrackingId = "loja-abc",
            FriendlyName = "Loja Homolog"
        });

        Assert.True(result.Status);
        Assert.Equal("ul-1-loja-homolog", saved!.ShopId);
        Assert.Equal("loja-abc", saved.AffiliateTrackingId);
        Assert.Equal("loja-abc", savedAccount!.AffiliateTrackingId);
        auth.Verify(
            s => s.CallbackAndGenerateTokensAsync(
                It.IsAny<MarketplaceType>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()),
            Times.Never);
    }

    [Fact]
    public async Task LinkAsync_ShouldPersistTikTokShopAccount_WithFriendlyNameAndTrackingId()
    {
        var user = new UserAccount
        {
            Id = 1,
            Name = "Demo",
            Email = "demo@tecso.local",
            PasswordHash = "hash",
            TenantId = Guid.NewGuid()
        };
        var users = new Mock<IUserAccountRepository>();
        users.Setup(repository => repository.GetByIdAsync(1)).ReturnsAsync(user);

        var accounts = new Mock<IMarketplaceAccountRepository>();
        accounts.Setup(repository => repository.GetByShopAsync("ul-tt-1-loja-tiktok", MarketplaceType.TikTokShop))
            .ReturnsAsync((MarketplaceAccount?)null);
        MarketplaceAccount? savedAccount = null;
        accounts.Setup(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()))
            .Callback<MarketplaceAccount>(account => savedAccount = account)
            .Returns(Task.CompletedTask);

        IntegracaoLoja? saved = null;
        var stores = new Mock<IIntegracaoLojaRepository>();
        stores.Setup(repository => repository.GetByUserShopPlatformAsync(
                1, "ul-tt-1-loja-tiktok", MarketplaceType.TikTokShop, It.IsAny<CancellationToken>()))
            .ReturnsAsync((IntegracaoLoja?)null);
        stores.Setup(repository => repository.AddAsync(It.IsAny<IntegracaoLoja>(), It.IsAny<CancellationToken>()))
            .Callback<IntegracaoLoja, CancellationToken>((entity, _) => saved = entity)
            .Returns(Task.CompletedTask);

        var auth = new Mock<IMarketplaceAuthService>();
        var service = new IntegracaoLojaService(
            stores.Object,
            users.Object,
            accounts.Object,
            auth.Object,
            AccountPrep(users),
            Production());

        var result = await service.LinkAsync(1, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.TikTokShop,
            TrackingId = "6512300000",
            FriendlyName = "Loja TikTok"
        });

        Assert.True(result.Status);
        Assert.Contains("TikTok Shop", result.Descricao, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("ul-tt-1-loja-tiktok", saved!.ShopId);
        Assert.Equal(MarketplaceType.TikTokShop, saved.PlatformType);
        Assert.Equal("6512300000", saved.AffiliateTrackingId);
        Assert.Equal(MarketplaceType.TikTokShop, savedAccount!.MarketplaceType);
        auth.Verify(
            s => s.CallbackAndGenerateTokensAsync(
                It.IsAny<MarketplaceType>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()),
            Times.Never);
    }

    [Theory]
    [InlineData(Ofertio.Business.Integrations.Shopee.ShopeeCredentialCheckStatus.Invalid, false)]
    [InlineData(Ofertio.Business.Integrations.Shopee.ShopeeCredentialCheckStatus.Unknown, true)]
    [InlineData(Ofertio.Business.Integrations.Shopee.ShopeeCredentialCheckStatus.Valid, true)]
    public async Task LinkAsync_Shopee_ShouldTestAffiliateCredentialsBeforeSaving(
        Ofertio.Business.Integrations.Shopee.ShopeeCredentialCheckStatus status,
        bool expectSaved)
    {
        var user = new UserAccount { Id = 1, Name = "Demo", Email = "demo@tecso.local", PasswordHash = "hash", TenantId = Guid.NewGuid() };
        var users = new Mock<IUserAccountRepository>();
        users.Setup(repository => repository.GetByIdAsync(1)).ReturnsAsync(user);
        var accounts = new Mock<IMarketplaceAccountRepository>();
        accounts.Setup(repository => repository.GetByShopAsync(It.IsAny<string>(), MarketplaceType.Shopee))
            .ReturnsAsync((MarketplaceAccount?)null);
        MarketplaceAccount? savedAccount = null;
        accounts.Setup(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()))
            .Callback<MarketplaceAccount>(account => savedAccount = account)
            .Returns(Task.CompletedTask);
        var stores = new Mock<IIntegracaoLojaRepository>();
        stores.Setup(repository => repository.GetByUserShopPlatformAsync(
                1, It.IsAny<string>(), MarketplaceType.Shopee, It.IsAny<CancellationToken>()))
            .ReturnsAsync((IntegracaoLoja?)null);
        var validator = new Mock<Ofertio.Business.Integrations.Shopee.IShopeeAffiliateCredentialValidator>();
        validator.Setup(v => v.CheckAsync("183001", "segredo", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Ofertio.Business.Integrations.Shopee.ShopeeCredentialCheck(status, $"mensagem-{status}"));

        var service = new IntegracaoLojaService(
            stores.Object,
            users.Object,
            accounts.Object,
            new Mock<IMarketplaceAuthService>().Object,
            AccountPrep(users),
            Production(),
            shopeeCredentialValidator: validator.Object);

        var result = await service.LinkAsync(1, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.Shopee,
            FriendlyName = "Loja Shopee",
            AffiliateAppId = "183001",
            AffiliateSecret = "segredo"
        });

        Assert.Equal(expectSaved, result.Status);
        Assert.Equal(expectSaved, savedAccount is not null);
        if (status != Ofertio.Business.Integrations.Shopee.ShopeeCredentialCheckStatus.Valid)
        {
            Assert.Contains($"mensagem-{status}", result.Descricao);
        }
    }

    [Fact]
    public async Task LinkAsync_ShouldPersistMercadoLivreAccount_WithFriendlyNameAndMattToolId()
    {
        var user = new UserAccount
        {
            Id = 1,
            Name = "Demo",
            Email = "demo@tecso.local",
            PasswordHash = "hash",
            TenantId = Guid.NewGuid()
        };
        var users = new Mock<IUserAccountRepository>();
        users.Setup(repository => repository.GetByIdAsync(1)).ReturnsAsync(user);

        var accounts = new Mock<IMarketplaceAccountRepository>();
        accounts.Setup(repository => repository.GetByShopAsync("ul-ml-1-loja-ml", MarketplaceType.MercadoLivre))
            .ReturnsAsync((MarketplaceAccount?)null);
        MarketplaceAccount? savedAccount = null;
        accounts.Setup(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()))
            .Callback<MarketplaceAccount>(account => savedAccount = account)
            .Returns(Task.CompletedTask);

        IntegracaoLoja? saved = null;
        var stores = new Mock<IIntegracaoLojaRepository>();
        stores.Setup(repository => repository.GetByUserShopPlatformAsync(
                1, "ul-ml-1-loja-ml", MarketplaceType.MercadoLivre, It.IsAny<CancellationToken>()))
            .ReturnsAsync((IntegracaoLoja?)null);
        stores.Setup(repository => repository.AddAsync(It.IsAny<IntegracaoLoja>(), It.IsAny<CancellationToken>()))
            .Callback<IntegracaoLoja, CancellationToken>((entity, _) => saved = entity)
            .Returns(Task.CompletedTask);

        var auth = new Mock<IMarketplaceAuthService>();
        var service = new IntegracaoLojaService(
            stores.Object,
            users.Object,
            accounts.Object,
            auth.Object,
            AccountPrep(users),
            Production());

        var result = await service.LinkAsync(1, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.MercadoLivre,
            TrackingId = "987654321",
            FriendlyName = "Loja ML"
        });

        Assert.True(result.Status);
        Assert.Contains("Mercado Livre", result.Descricao, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("ul-ml-1-loja-ml", saved!.ShopId);
        Assert.Equal(MarketplaceType.MercadoLivre, saved.PlatformType);
        Assert.Equal("987654321", saved.AffiliateTrackingId);
        Assert.Equal(MarketplaceType.MercadoLivre, savedAccount!.MarketplaceType);
        auth.Verify(
            s => s.CallbackAndGenerateTokensAsync(
                It.IsAny<MarketplaceType>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()),
            Times.Never);
    }

    [Fact]
    public async Task LinkAsync_ShouldStoreMercadoLivreOAuthTokenOnExistingAccount_PreservingAffiliateId()
    {
        var user = new UserAccount
        {
            Id = 1,
            Name = "Demo",
            Email = "demo@tecso.local",
            PasswordHash = "hash",
            TenantId = Guid.NewGuid()
        };
        var users = new Mock<IUserAccountRepository>();
        users.Setup(repository => repository.GetByIdAsync(1)).ReturnsAsync(user);

        var existing = new MarketplaceAccount
        {
            Id = 5,
            TenantId = user.TenantId,
            UserId = "1",
            ShopId = "ul-ml-1-achadinhos-de-aaz",
            FriendlyName = "Achadinhos de Aaz",
            ShopName = "Achadinhos de Aaz",
            MarketplaceType = MarketplaceType.MercadoLivre,
            TrackingId = "14343296",
            AffiliateTrackingId = "14343296",
            AccessToken = HomologMarketplaceAuth.StubAccessToken,
            IsActive = true
        };
        var accounts = new Mock<IMarketplaceAccountRepository>();
        accounts.Setup(repository => repository.ListByUserIdAsync("1", It.IsAny<CancellationToken>()))
            .ReturnsAsync([existing]);
        MarketplaceAccount? savedAccount = null;
        accounts.Setup(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()))
            .Callback<MarketplaceAccount>(account => savedAccount = account)
            .Returns(Task.CompletedTask);

        IntegracaoLoja? saved = null;
        var stores = new Mock<IIntegracaoLojaRepository>();
        stores.Setup(repository => repository.AddAsync(It.IsAny<IntegracaoLoja>(), It.IsAny<CancellationToken>()))
            .Callback<IntegracaoLoja, CancellationToken>((entity, _) => saved = entity)
            .Returns(Task.CompletedTask);

        var expiresAt = DateTime.UtcNow.AddHours(6);
        var auth = new Mock<IMarketplaceAuthService>();
        auth.Setup(service => service.ExchangeMercadoLivreCodeAsync(
                "TG-real-code",
                "https://tunnel.test/integracoes/oauth/callback",
                "pkce-verifier-do-state",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MarketplaceOAuthExchangeResult
            {
                Success = true,
                AccessToken = "APP_USR-real",
                RefreshToken = "TG-refresh",
                ExpiresAt = expiresAt
            });

        var service = new IntegracaoLojaService(
            stores.Object,
            users.Object,
            accounts.Object,
            auth.Object,
            AccountPrep(users),
            Production());

        var result = await service.LinkAsync(1, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.MercadoLivre,
            FriendlyName = "Conta ML",
            AuthorizationCode = "TG-real-code",
            RedirectUri = "https://tunnel.test/integracoes/oauth/callback",
            CodeVerifier = "pkce-verifier-do-state"
        });

        Assert.True(result.Status, result.Descricao);
        Assert.Contains("OAuth", result.Descricao, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("ul-ml-1-achadinhos-de-aaz", savedAccount!.ShopId);
        Assert.Equal("Achadinhos de Aaz", savedAccount.FriendlyName);
        Assert.Equal("14343296", savedAccount.TrackingId);
        Assert.Equal("APP_USR-real", savedAccount.AccessToken);
        Assert.Equal("TG-refresh", savedAccount.RefreshToken);
        Assert.Equal(expiresAt, savedAccount.ExpiresAt);
        Assert.Equal("APP_USR-real", saved!.AccessToken);
        Assert.True(result.Data!.HasOAuthToken);
    }

    [Fact]
    public async Task LinkAsync_ShouldFail_WhenMercadoLivreCodeExchangeIsRejected()
    {
        var users = new Mock<IUserAccountRepository>();
        users.Setup(repository => repository.GetByIdAsync(1)).ReturnsAsync(new UserAccount
        {
            Id = 1,
            Name = "Demo",
            Email = "demo@tecso.local",
            PasswordHash = "hash",
            TenantId = Guid.NewGuid()
        });
        var accounts = new Mock<IMarketplaceAccountRepository>();
        var auth = new Mock<IMarketplaceAuthService>();
        auth.Setup(service => service.ExchangeMercadoLivreCodeAsync(
                It.IsAny<string>(),
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(MarketplaceOAuthExchangeResult.Fail("Configure Integrations:MercadoLivre:AppId e SecretKey."));

        var service = new IntegracaoLojaService(
            new Mock<IIntegracaoLojaRepository>().Object,
            users.Object,
            accounts.Object,
            auth.Object,
            AccountPrep(users),
            Production());

        var result = await service.LinkAsync(1, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.MercadoLivre,
            FriendlyName = "Conta ML",
            AuthorizationCode = "TG-real-code"
        });

        Assert.False(result.Status);
        Assert.Contains("AppId", result.Descricao, StringComparison.Ordinal);
        accounts.Verify(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()), Times.Never);
    }

    [Fact]
    public async Task LinkAsync_ShouldPersistAmazonAccount_WithFriendlyNameAndAssociateTag()
    {
        var user = new UserAccount
        {
            Id = 1,
            Name = "Demo",
            Email = "demo@tecso.local",
            PasswordHash = "hash",
            TenantId = Guid.NewGuid()
        };
        var users = new Mock<IUserAccountRepository>();
        users.Setup(repository => repository.GetByIdAsync(1)).ReturnsAsync(user);

        var accounts = new Mock<IMarketplaceAccountRepository>();
        accounts.Setup(repository => repository.GetByShopAsync("ul-am-1-loja-amazon", MarketplaceType.Amazon))
            .ReturnsAsync((MarketplaceAccount?)null);
        MarketplaceAccount? savedAccount = null;
        accounts.Setup(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()))
            .Callback<MarketplaceAccount>(account => savedAccount = account)
            .Returns(Task.CompletedTask);

        IntegracaoLoja? saved = null;
        var stores = new Mock<IIntegracaoLojaRepository>();
        stores.Setup(repository => repository.GetByUserShopPlatformAsync(
                1, "ul-am-1-loja-amazon", MarketplaceType.Amazon, It.IsAny<CancellationToken>()))
            .ReturnsAsync((IntegracaoLoja?)null);
        stores.Setup(repository => repository.AddAsync(It.IsAny<IntegracaoLoja>(), It.IsAny<CancellationToken>()))
            .Callback<IntegracaoLoja, CancellationToken>((entity, _) => saved = entity)
            .Returns(Task.CompletedTask);

        var auth = new Mock<IMarketplaceAuthService>();
        var service = new IntegracaoLojaService(
            stores.Object,
            users.Object,
            accounts.Object,
            auth.Object,
            AccountPrep(users),
            Production());

        var result = await service.LinkAsync(1, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.Amazon,
            TrackingId = "sualoja-20",
            FriendlyName = "Loja Amazon"
        });

        Assert.True(result.Status);
        Assert.Contains("Amazon", result.Descricao, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("ul-am-1-loja-amazon", saved!.ShopId);
        Assert.Equal(MarketplaceType.Amazon, saved.PlatformType);
        Assert.Equal("sualoja-20", saved.AffiliateTrackingId);
        Assert.Equal(MarketplaceType.Amazon, savedAccount!.MarketplaceType);
        auth.Verify(
            s => s.CallbackAndGenerateTokensAsync(
                It.IsAny<MarketplaceType>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()),
            Times.Never);
    }

    [Fact]
    public async Task LinkAsync_ShouldPersistMagazineLuizaAccount_WithFriendlyNameAndPartnerStore()
    {
        var user = new UserAccount
        {
            Id = 1,
            Name = "Demo",
            Email = "demo@tecso.local",
            PasswordHash = "hash",
            TenantId = Guid.NewGuid()
        };
        var users = new Mock<IUserAccountRepository>();
        users.Setup(repository => repository.GetByIdAsync(1)).ReturnsAsync(user);

        var accounts = new Mock<IMarketplaceAccountRepository>();
        accounts.Setup(repository => repository.GetByShopAsync("ul-mg-1-loja-magalu", MarketplaceType.MagazineLuiza))
            .ReturnsAsync((MarketplaceAccount?)null);
        MarketplaceAccount? savedAccount = null;
        accounts.Setup(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()))
            .Callback<MarketplaceAccount>(account => savedAccount = account)
            .Returns(Task.CompletedTask);

        IntegracaoLoja? saved = null;
        var stores = new Mock<IIntegracaoLojaRepository>();
        stores.Setup(repository => repository.GetByUserShopPlatformAsync(
                1, "ul-mg-1-loja-magalu", MarketplaceType.MagazineLuiza, It.IsAny<CancellationToken>()))
            .ReturnsAsync((IntegracaoLoja?)null);
        stores.Setup(repository => repository.AddAsync(It.IsAny<IntegracaoLoja>(), It.IsAny<CancellationToken>()))
            .Callback<IntegracaoLoja, CancellationToken>((entity, _) => saved = entity)
            .Returns(Task.CompletedTask);

        var auth = new Mock<IMarketplaceAuthService>();
        var service = new IntegracaoLojaService(
            stores.Object,
            users.Object,
            accounts.Object,
            auth.Object,
            AccountPrep(users),
            Production());

        var result = await service.LinkAsync(1, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.MagazineLuiza,
            TrackingId = "magazinematos",
            FriendlyName = "Loja Magalu"
        });

        Assert.True(result.Status);
        Assert.Contains("Magazine Luiza", result.Descricao, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("ul-mg-1-loja-magalu", saved!.ShopId);
        Assert.Equal(MarketplaceType.MagazineLuiza, saved.PlatformType);
        Assert.Equal("magazinematos", saved.AffiliateTrackingId);
        Assert.Equal(MarketplaceType.MagazineLuiza, savedAccount!.MarketplaceType);
        auth.Verify(
            s => s.CallbackAndGenerateTokensAsync(
                It.IsAny<MarketplaceType>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()),
            Times.Never);
    }

    [Fact]
    public async Task LinkAsync_ShouldPersistKabumAccount_WithFriendlyNameAndTrackingId()
    {
        var user = new UserAccount
        {
            Id = 1,
            Name = "Demo",
            Email = "demo@tecso.local",
            PasswordHash = "hash",
            TenantId = Guid.NewGuid()
        };
        var users = new Mock<IUserAccountRepository>();
        users.Setup(repository => repository.GetByIdAsync(1)).ReturnsAsync(user);

        var accounts = new Mock<IMarketplaceAccountRepository>();
        accounts.Setup(repository => repository.GetByShopAsync("ul-kb-1-loja-kabum", MarketplaceType.Kabum))
            .ReturnsAsync((MarketplaceAccount?)null);
        MarketplaceAccount? savedAccount = null;
        accounts.Setup(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()))
            .Callback<MarketplaceAccount>(account => savedAccount = account)
            .Returns(Task.CompletedTask);

        IntegracaoLoja? saved = null;
        var stores = new Mock<IIntegracaoLojaRepository>();
        stores.Setup(repository => repository.GetByUserShopPlatformAsync(
                1, "ul-kb-1-loja-kabum", MarketplaceType.Kabum, It.IsAny<CancellationToken>()))
            .ReturnsAsync((IntegracaoLoja?)null);
        stores.Setup(repository => repository.AddAsync(It.IsAny<IntegracaoLoja>(), It.IsAny<CancellationToken>()))
            .Callback<IntegracaoLoja, CancellationToken>((entity, _) => saved = entity)
            .Returns(Task.CompletedTask);

        var auth = new Mock<IMarketplaceAuthService>();
        var service = new IntegracaoLojaService(
            stores.Object,
            users.Object,
            accounts.Object,
            auth.Object,
            AccountPrep(users),
            Production());

        var result = await service.LinkAsync(1, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.Kabum,
            TrackingId = "tecflow_kabum",
            FriendlyName = "Loja Kabum"
        });

        Assert.True(result.Status);
        Assert.Contains("Kabum", result.Descricao, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("ul-kb-1-loja-kabum", saved!.ShopId);
        Assert.Equal(MarketplaceType.Kabum, saved.PlatformType);
        Assert.Equal("tecflow_kabum", saved.AffiliateTrackingId);
        Assert.Equal(MarketplaceType.Kabum, savedAccount!.MarketplaceType);
        auth.Verify(
            s => s.CallbackAndGenerateTokensAsync(
                It.IsAny<MarketplaceType>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()),
            Times.Never);
    }

    [Fact]
    public async Task LinkAsync_ShouldPersistCasasBahiaAccount_WithFriendlyNameAndParceiroId()
    {
        var user = new UserAccount
        {
            Id = 1,
            Name = "Demo",
            Email = "demo@tecso.local",
            PasswordHash = "hash",
            TenantId = Guid.NewGuid()
        };
        var users = new Mock<IUserAccountRepository>();
        users.Setup(repository => repository.GetByIdAsync(1)).ReturnsAsync(user);

        var accounts = new Mock<IMarketplaceAccountRepository>();
        accounts.Setup(repository => repository.GetByShopAsync("ul-cb-1-loja-cb", MarketplaceType.CasasBahia))
            .ReturnsAsync((MarketplaceAccount?)null);
        MarketplaceAccount? savedAccount = null;
        accounts.Setup(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()))
            .Callback<MarketplaceAccount>(account => savedAccount = account)
            .Returns(Task.CompletedTask);

        IntegracaoLoja? saved = null;
        var stores = new Mock<IIntegracaoLojaRepository>();
        stores.Setup(repository => repository.GetByUserShopPlatformAsync(
                1, "ul-cb-1-loja-cb", MarketplaceType.CasasBahia, It.IsAny<CancellationToken>()))
            .ReturnsAsync((IntegracaoLoja?)null);
        stores.Setup(repository => repository.AddAsync(It.IsAny<IntegracaoLoja>(), It.IsAny<CancellationToken>()))
            .Callback<IntegracaoLoja, CancellationToken>((entity, _) => saved = entity)
            .Returns(Task.CompletedTask);

        var auth = new Mock<IMarketplaceAuthService>();
        var service = new IntegracaoLojaService(
            stores.Object,
            users.Object,
            accounts.Object,
            auth.Object,
            AccountPrep(users),
            Production());

        var result = await service.LinkAsync(1, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.CasasBahia,
            TrackingId = "tecflow_cb",
            FriendlyName = "Loja CB"
        });

        Assert.True(result.Status);
        Assert.Contains("Casas Bahia", result.Descricao, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("ul-cb-1-loja-cb", saved!.ShopId);
        Assert.Equal(MarketplaceType.CasasBahia, saved.PlatformType);
        Assert.Equal("tecflow_cb", saved.AffiliateTrackingId);
        Assert.Equal(MarketplaceType.CasasBahia, savedAccount!.MarketplaceType);
        auth.Verify(
            s => s.CallbackAndGenerateTokensAsync(
                It.IsAny<MarketplaceType>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()),
            Times.Never);
    }

    [Fact]
    public async Task LinkAsync_ShouldFailWithoutThrowing_WhenDtoIsNull()
    {
        var users = new Mock<IUserAccountRepository>();
        var service = new IntegracaoLojaService(
            new Mock<IIntegracaoLojaRepository>().Object,
            users.Object,
            new Mock<IMarketplaceAccountRepository>().Object,
            new Mock<IMarketplaceAuthService>().Object,
            AccountPrep(users),
            Production());

        var result = await service.LinkAsync(1, null!);

        Assert.False(result.Status);
        Assert.Equal("Payload de vinculação inválido.", result.Descricao);
    }

    [Fact]
    public async Task LinkAsync_ShouldPersistShopeeAccount_WhenAuthorizationCodeIsBlank()
    {
        var (service, stores, _, _) = CreateShopeeLinkMocks(userId: 1, shopKey: "ul-1-loja-homolog");
        IntegracaoLoja? saved = null;
        stores.Setup(repository => repository.AddAsync(It.IsAny<IntegracaoLoja>(), It.IsAny<CancellationToken>()))
            .Callback<IntegracaoLoja, CancellationToken>((entity, _) => saved = entity)
            .Returns(Task.CompletedTask);

        var result = await service.LinkAsync(1, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.Shopee,
            AuthorizationCode = "   ",
            ShopId = null!,
            FriendlyName = "Loja Homolog"
        });

        Assert.True(result.Status);
        Assert.Equal("ul-1-loja-homolog", saved!.ShopId);
    }

    [Fact]
    public async Task LinkAsync_ShouldIgnoreSwappedShopId_WhenShopeeUniversalLink()
    {
        var (service, stores, auth, _) = CreateShopeeLinkMocks(userId: 1, shopKey: "ul-1-loja-homolog");
        IntegracaoLoja? saved = null;
        stores.Setup(repository => repository.AddAsync(It.IsAny<IntegracaoLoja>(), It.IsAny<CancellationToken>()))
            .Callback<IntegracaoLoja, CancellationToken>((entity, _) => saved = entity)
            .Returns(Task.CompletedTask);

        var result = await service.LinkAsync(1, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.Shopee,
            AuthorizationCode = "123456",
            ShopId = "code_teste",
            FriendlyName = "Loja Homolog"
        });

        Assert.True(result.Status);
        Assert.Equal("ul-1-loja-homolog", saved!.ShopId);
        Assert.True(string.IsNullOrWhiteSpace(saved.AffiliateTrackingId));
        auth.Verify(
            s => s.CallbackAndGenerateTokensAsync(
                It.IsAny<MarketplaceType>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()),
            Times.Never);
    }

    [Fact]
    public async Task LinkAsync_ShouldAcceptSwappedStubPayload_WhenHomologacao()
    {
        var (service, stores, auth, _) = CreateShopeeLinkMocks(userId: 1, shopKey: "code_teste", homolog: true);
        stores.Setup(repository => repository.AddAsync(It.IsAny<IntegracaoLoja>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var result = await service.LinkAsync(1, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.Shopee,
            AuthorizationCode = "123456",
            ShopId = "code_teste",
            FriendlyName = "Loja Homolog"
        });

        Assert.True(result.Status);
        auth.Verify(
            s => s.CallbackAndGenerateTokensAsync(
                It.IsAny<MarketplaceType>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()),
            Times.Never);
    }

    [Fact]
    public async Task ListByUserAsync_ShouldReturnMarketplaceAccountsForUser()
    {
        var accounts = new Mock<IMarketplaceAccountRepository>();
        accounts.Setup(repository => repository.ListByUserIdAsync("7", It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new MarketplaceAccount
                {
                    Id = 21,
                    UserId = "7",
                    TenantId = Guid.NewGuid(),
                    ShopId = "123456",
                    FriendlyName = "Loja Homolog",
                    ShopName = "Loja Homolog",
                    MarketplaceType = MarketplaceType.Shopee,
                    IsActive = true,
                    AccessToken = "token",
                    ExpiresAt = DateTime.UtcNow.AddDays(1),
                    CreatedAt = DateTime.UtcNow
                }
            ]);

        var stores = new Mock<IIntegracaoLojaRepository>();
        stores.Setup(repository => repository.ListByUserIdAsync(7, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<IntegracaoLoja>());

        var users = new Mock<IUserAccountRepository>();
        var service = new IntegracaoLojaService(
            stores.Object,
            users.Object,
            accounts.Object,
            new Mock<IMarketplaceAuthService>().Object,
            AccountPrep(users),
            Production());

        var result = await service.ListByUserAsync(7, new IntegracaoLojaFilter { Page = 1, PageSize = 20 });

        Assert.True(result.Status);
        Assert.NotNull(result.DataList);
        Assert.Single(result.DataList);
        Assert.Equal("123456", result.DataList![0].ShopId);
        Assert.Equal("Loja Homolog", result.DataList[0].FriendlyName);
    }

    [Fact]
    public async Task LinkAsync_EmHomologacao_ShouldUseFirstExistingUser_WhenJwtUserIdIsMissing()
    {
        var fallbackUser = new UserAccount
        {
            Id = 3,
            Name = "Homolog",
            Email = "demo@tecso.local",
            PasswordHash = "hash",
            TenantId = Guid.NewGuid()
        };

        var users = new Mock<IUserAccountRepository>();
        users.Setup(repository => repository.GetByIdIgnoringFiltersAsync(99)).ReturnsAsync((UserAccount?)null);
        users.Setup(repository => repository.GetByIdAsync(99)).ReturnsAsync((UserAccount?)null);
        users.Setup(repository => repository.GetByIdIgnoringFiltersAsync(1)).ReturnsAsync((UserAccount?)null);
        users.Setup(repository => repository.GetByIdAsync(1)).ReturnsAsync((UserAccount?)null);
        users.Setup(repository => repository.GetFirstIgnoringFiltersAsync()).ReturnsAsync(fallbackUser);

        MarketplaceAccount? savedAccount = null;
        var accounts = new Mock<IMarketplaceAccountRepository>();
        accounts.Setup(repository => repository.GetByShopAsync("ul-3-achadinhos-de-aaz", MarketplaceType.Shopee))
            .ReturnsAsync((MarketplaceAccount?)null);
        accounts.Setup(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()))
            .Callback<MarketplaceAccount>(account => savedAccount = account)
            .Returns(Task.CompletedTask);

        IntegracaoLoja? saved = null;
        var stores = new Mock<IIntegracaoLojaRepository>();
        stores.Setup(repository => repository.GetByUserShopPlatformAsync(
                3, "ul-3-achadinhos-de-aaz", MarketplaceType.Shopee, It.IsAny<CancellationToken>()))
            .ReturnsAsync((IntegracaoLoja?)null);
        stores.Setup(repository => repository.AddAsync(It.IsAny<IntegracaoLoja>(), It.IsAny<CancellationToken>()))
            .Callback<IntegracaoLoja, CancellationToken>((entity, _) => saved = entity)
            .Returns(Task.CompletedTask);

        var service = new IntegracaoLojaService(
            stores.Object,
            users.Object,
            accounts.Object,
            new Mock<IMarketplaceAuthService>().Object,
            AccountPrep(users),
            Homolog());

        var result = await service.LinkAsync(99, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.Shopee,
            FriendlyName = "@Achadinhos de Aaz",
            TrackingId = "6512300000"
        });

        Assert.True(result.Status);
        Assert.NotNull(savedAccount);
        Assert.Equal("3", savedAccount!.UserId);
        Assert.Equal("@Achadinhos de Aaz", savedAccount.FriendlyName);
        Assert.Equal("6512300000", savedAccount.TrackingId);
        Assert.Equal("6512300000", savedAccount.AffiliateTrackingId);
        Assert.Equal(3, saved!.UserId);
        Assert.Equal(fallbackUser.TenantId, savedAccount.TenantId);
        Assert.NotEqual(Guid.Empty, savedAccount.TenantId);
    }

    [Fact]
    public async Task UnlinkAsync_ShouldInactivateAccountById_WithoutUpsert()
    {
        var user = new UserAccount
        {
            Id = 7,
            Name = "Demo",
            Email = "demo@tecso.local",
            PasswordHash = "hash",
            TenantId = Guid.NewGuid()
        };

        var users = new Mock<IUserAccountRepository>();
        users.Setup(repository => repository.GetByIdIgnoringFiltersAsync(7)).ReturnsAsync(user);
        users.Setup(repository => repository.GetByIdAsync(7)).ReturnsAsync(user);

        var account = new MarketplaceAccount
        {
            UserId = "7",
            ShopId = "ul-7-loja-homolog",
            MarketplaceType = MarketplaceType.Shopee,
            IsActive = true,
            TenantId = user.TenantId,
            ExpiresAt = DateTime.UtcNow.AddDays(30),
            CreatedAt = DateTime.UtcNow
        };

        var db = CreateMemoryContext();
        db.Tenants.Add(new Tenant { Id = user.TenantId, Name = "Tenant Principal", IsActive = true });
        db.MarketplaceAccounts.Add(account);
        await db.SaveChangesAsync();
        var accountId = account.Id;

        var accounts = new Mock<IMarketplaceAccountRepository>();
        accounts.Setup(repository => repository.GetByIdAsync(accountId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(account);

        var stores = new Mock<IIntegracaoLojaRepository>();
        stores.Setup(repository => repository.GetByIdAsync(accountId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((IntegracaoLoja?)null);

        var service = new IntegracaoLojaService(
            stores.Object,
            users.Object,
            accounts.Object,
            new Mock<IMarketplaceAuthService>().Object,
            AccountPrep(users, accounts, db),
            Production());

        var result = await service.UnlinkAsync(7, accountId);

        Assert.True(result.Status);
        Assert.Equal("Loja desconectada com sucesso!", result.Descricao);
        Assert.False((await db.MarketplaceAccounts.FindAsync(accountId))!.IsActive);
        accounts.Verify(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()), Times.Never);
    }

    [Fact]
    public async Task UpdateAsync_ShouldUpdateExistingStore_WithoutCreatingNewRecord()
    {
        var (service, stores, accounts, account, integration) = CreateUpdateMocks(userId: 7, accountUserId: "7");

        var result = await service.UpdateAsync(7, account.Id, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.Shopee,
            ShopId = account.ShopId,
            FriendlyName = "@Achadinhos de Aaz",
            TrackingId = "18325850271"
        });

        Assert.True(result.Status, result.Descricao);
        Assert.Equal("Loja atualizada com sucesso.", result.Descricao);
        Assert.Equal("ul-7-loja-antiga", account.ShopId);
        Assert.Equal("@Achadinhos de Aaz", account.FriendlyName);
        Assert.Equal("18325850271", account.AffiliateTrackingId);
        Assert.Equal("18325850271", account.TrackingId);
        Assert.Equal("@Achadinhos de Aaz", integration.FriendlyName);
        Assert.Equal("18325850271", integration.AffiliateTrackingId);
        Assert.Equal(account.Id, result.Data!.Id);
        accounts.Verify(repository => repository.UpsertAsync(account), Times.Once);
        stores.Verify(repository => repository.UpdateAsync(integration, It.IsAny<CancellationToken>()), Times.Once);
        stores.Verify(repository => repository.AddAsync(It.IsAny<IntegracaoLoja>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdateAsync_ShouldFail_WhenStoreBelongsToAnotherUser()
    {
        var (service, stores, accounts, account, _) = CreateUpdateMocks(userId: 7, accountUserId: "99", withIntegration: false);

        var result = await service.UpdateAsync(7, account.Id, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.Shopee,
            ShopId = account.ShopId,
            FriendlyName = "Invasor",
            TrackingId = "18325850271"
        });

        Assert.False(result.Status);
        Assert.Equal("Loja antiga", account.FriendlyName);
        accounts.Verify(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()), Times.Never);
        stores.Verify(repository => repository.UpdateAsync(It.IsAny<IntegracaoLoja>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdateAsync_ShouldFail_WhenIdDoesNotMatchStore()
    {
        var (service, _, accounts, account, _) = CreateUpdateMocks(userId: 7, accountUserId: "7");

        var result = await service.UpdateAsync(7, 999, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.Shopee,
            ShopId = account.ShopId,
            FriendlyName = "Outro nome",
            TrackingId = "18325850271"
        });

        Assert.False(result.Status);
        accounts.Verify(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()), Times.Never);
    }

    [Fact]
    public async Task UpdateAsync_ShouldFail_WhenTrackingIdAlreadyActiveOnAnotherStore()
    {
        var (service, _, accounts, account, _) = CreateUpdateMocks(userId: 7, accountUserId: "7");
        accounts.Setup(repository => repository.ExistsActiveTrackingIdAsync(
                MarketplaceType.Shopee,
                "18325850271",
                account.Id,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var result = await service.UpdateAsync(7, account.Id, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.Shopee,
            ShopId = account.ShopId,
            FriendlyName = "Loja antiga",
            TrackingId = "18325850271"
        });

        Assert.False(result.Status);
        Assert.Equal(AffiliateTrackingIdValidator.DuplicateTrackingIdMessage(MarketplaceType.Shopee), result.Descricao);
        accounts.Verify(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()), Times.Never);
    }

    [Fact]
    public async Task UpdateAsync_ShouldKeepTrackingId_WhenFieldIsEmpty()
    {
        var (service, _, _, account, integration) = CreateUpdateMocks(userId: 7, accountUserId: "7");

        var result = await service.UpdateAsync(7, account.Id, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.Shopee,
            ShopId = account.ShopId,
            FriendlyName = "Novo apelido",
            TrackingId = null
        });

        Assert.True(result.Status, result.Descricao);
        Assert.Equal("Novo apelido", account.FriendlyName);
        Assert.Equal("6512300000", account.AffiliateTrackingId);
        Assert.Equal("6512300000", integration.AffiliateTrackingId);
    }

    private static (
        IntegracaoLojaService Service,
        Mock<IIntegracaoLojaRepository> Stores,
        Mock<IMarketplaceAccountRepository> Accounts,
        MarketplaceAccount Account,
        IntegracaoLoja Integration)
        CreateUpdateMocks(int userId, string accountUserId, bool withIntegration = true)
    {
        const string shopKey = "ul-7-loja-antiga";
        var user = new UserAccount
        {
            Id = userId,
            Name = "Demo",
            Email = "demo@tecso.local",
            PasswordHash = "hash",
            TenantId = Guid.NewGuid()
        };

        var users = new Mock<IUserAccountRepository>();
        users.Setup(repository => repository.GetByIdAsync(userId)).ReturnsAsync(user);

        var account = new MarketplaceAccount
        {
            Id = 10,
            UserId = accountUserId,
            TenantId = user.TenantId,
            ShopId = shopKey,
            MarketplaceType = MarketplaceType.Shopee,
            FriendlyName = "Loja antiga",
            ShopName = "Loja antiga",
            AffiliateTrackingId = "6512300000",
            TrackingId = "6512300000",
            IsActive = true,
            ExpiresAt = DateTime.UtcNow.AddYears(1)
        };

        var integration = new IntegracaoLoja
        {
            Id = 3,
            UserId = userId,
            TenantId = user.TenantId,
            PlatformType = MarketplaceType.Shopee,
            ShopId = shopKey,
            FriendlyName = "Loja antiga",
            AffiliateTrackingId = "6512300000",
            ExpiresAt = DateTime.UtcNow.AddYears(1),
            CreatedAt = DateTime.UtcNow
        };

        var accounts = new Mock<IMarketplaceAccountRepository>();
        accounts.Setup(repository => repository.GetByShopAsync(shopKey, MarketplaceType.Shopee))
            .ReturnsAsync(account);
        accounts.Setup(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()))
            .Returns(Task.CompletedTask);

        var stores = new Mock<IIntegracaoLojaRepository>();
        stores.Setup(repository => repository.GetByUserShopPlatformAsync(
                userId, shopKey, MarketplaceType.Shopee, It.IsAny<CancellationToken>()))
            .ReturnsAsync(withIntegration ? integration : null);
        stores.Setup(repository => repository.UpdateAsync(It.IsAny<IntegracaoLoja>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var service = new IntegracaoLojaService(
            stores.Object,
            users.Object,
            accounts.Object,
            new Mock<IMarketplaceAuthService>().Object,
            AccountPrep(users, accounts),
            Production());

        return (service, stores, accounts, account, integration);
    }

    private static MarketplaceAccountService AccountPrep(
        Mock<IUserAccountRepository> users,
        Mock<IMarketplaceAccountRepository>? accounts = null,
        AppDbContext? context = null)
    {
        var tenants = new Mock<ITenantProvisioningService>();
        tenants.Setup(service => service.EnsureTenantForUserAsync(It.IsAny<UserAccount>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((UserAccount user, CancellationToken _) =>
            {
                if (user.TenantId == Guid.Empty)
                {
                    user.TenantId = TenantProvisioningService.DefaultTenantId;
                }

                return new Tenant
                {
                    Id = user.TenantId,
                    Name = "Tenant Principal",
                    IsActive = true
                };
            });
        tenants.Setup(service => service.EnsurePersistedTenantAsync(It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid? preferred, CancellationToken _) => new Tenant
            {
                Id = preferred is { } id && id != Guid.Empty ? id : TenantProvisioningService.DefaultTenantId,
                Name = "Tenant Principal",
                IsActive = true
            });

        return new MarketplaceAccountService(
            tenants.Object,
            users.Object,
            (accounts ?? new Mock<IMarketplaceAccountRepository>()).Object,
            context ?? CreateMemoryContext(),
            NullLogger<MarketplaceAccountService>.Instance);
    }

    private static AppDbContext CreateMemoryContext()
    {
        var encryption = new Mock<IEncryptionService>();
        encryption.Setup(service => service.Encrypt(It.IsAny<string>())).Returns<string>(value => value ?? string.Empty);
        encryption.Setup(service => service.Decrypt(It.IsAny<string>())).Returns<string>(value => value ?? string.Empty);
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options, encryption.Object, new NullCurrentTenantService());
    }

    private static (
        IntegracaoLojaService Service,
        Mock<IIntegracaoLojaRepository> Stores,
        Mock<IMarketplaceAuthService> Auth,
        Mock<IMarketplaceAccountRepository> Accounts)
        CreateShopeeLinkMocks(int userId, string shopKey, bool homolog = false)
    {
        var user = new UserAccount
        {
            Id = userId,
            Name = "Demo",
            Email = "demo@tecso.local",
            PasswordHash = "hash",
            TenantId = Guid.NewGuid()
        };

        var users = new Mock<IUserAccountRepository>();
        users.Setup(repository => repository.GetByIdAsync(userId)).ReturnsAsync(user);

        var auth = new Mock<IMarketplaceAuthService>();
        var accounts = new Mock<IMarketplaceAccountRepository>();
        accounts.Setup(repository => repository.GetByShopAsync(shopKey, MarketplaceType.Shopee))
            .ReturnsAsync((MarketplaceAccount?)null);
        accounts.Setup(repository => repository.UpsertAsync(It.IsAny<MarketplaceAccount>()))
            .Returns(Task.CompletedTask);

        var stores = new Mock<IIntegracaoLojaRepository>();
        stores.Setup(repository => repository.GetByUserShopPlatformAsync(
                userId, shopKey, MarketplaceType.Shopee, It.IsAny<CancellationToken>()))
            .ReturnsAsync((IntegracaoLoja?)null);

        var service = new IntegracaoLojaService(
            stores.Object,
            users.Object,
            accounts.Object,
            auth.Object,
            AccountPrep(users, accounts),
            homolog ? Homolog() : Production());

        return (service, stores, auth, accounts);
    }

    [Fact]
    public async Task LinkAsync_EmProducao_UsuarioInexistente_NaoGravaEmOutraConta()
    {
        var admin = new UserAccount { Id = HomologMarketplaceAuth.FallbackUserId, Name = "Admin", Email = "admin@ofertio.com.br", PasswordHash = "hash" };
        var users = new Mock<IUserAccountRepository>();
        users.Setup(repository => repository.GetByIdAsync(HomologMarketplaceAuth.FallbackUserId)).ReturnsAsync(admin);
        users.Setup(repository => repository.GetByIdIgnoringFiltersAsync(HomologMarketplaceAuth.FallbackUserId)).ReturnsAsync(admin);
        users.Setup(repository => repository.GetFirstIgnoringFiltersAsync()).ReturnsAsync(admin);
        var stores = new Mock<IIntegracaoLojaRepository>();

        var service = new IntegracaoLojaService(
            stores.Object,
            users.Object,
            new Mock<IMarketplaceAccountRepository>().Object,
            new Mock<IMarketplaceAuthService>().Object,
            AccountPrep(users),
            Production());

        var result = await service.LinkAsync(999, new IntegracaoLojaDto
        {
            PlatformType = MarketplaceType.Shopee,
            TrackingId = "6512300000",
            FriendlyName = "Loja"
        });

        Assert.False(result.Status);
        Assert.Equal("Usuário não encontrado.", result.Descricao);
        stores.Verify(repository => repository.AddAsync(It.IsAny<IntegracaoLoja>(), It.IsAny<CancellationToken>()), Times.Never);
        users.Verify(repository => repository.GetByIdIgnoringFiltersAsync(HomologMarketplaceAuth.FallbackUserId), Times.Never);
        users.Verify(repository => repository.CreateAsync(It.IsAny<UserAccount>()), Times.Never);
    }

    [Fact]
    public async Task ListByUserAsync_EmHomologacao_UsuarioInexistente_MantemFallbackDeHomologacao()
    {
        var demo = new UserAccount { Id = HomologMarketplaceAuth.FallbackUserId, Name = "Demo", Email = "demo@tecso.local", PasswordHash = "hash" };
        var users = new Mock<IUserAccountRepository>();
        users.Setup(repository => repository.GetByIdIgnoringFiltersAsync(HomologMarketplaceAuth.FallbackUserId)).ReturnsAsync(demo);
        var accounts = new Mock<IMarketplaceAccountRepository>();
        accounts.Setup(repository => repository.ListByUserIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        var stores = new Mock<IIntegracaoLojaRepository>();
        stores.Setup(repository => repository.ListByUserIdAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var service = new IntegracaoLojaService(
            stores.Object,
            users.Object,
            accounts.Object,
            new Mock<IMarketplaceAuthService>().Object,
            AccountPrep(users, accounts),
            Homolog());

        await service.ListByUserAsync(999, new IntegracaoLojaFilter());

        stores.Verify(repository => repository.ListByUserIdAsync(HomologMarketplaceAuth.FallbackUserId, It.IsAny<CancellationToken>()), Times.Once);
    }

    private static IHostEnvironment Production() => Environment("Production");

    private static IHostEnvironment Homolog() => Environment("Homologacao");

    private static IHostEnvironment Environment(string name)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(item => item.EnvironmentName).Returns(name);
        return environment.Object;
    }
}
