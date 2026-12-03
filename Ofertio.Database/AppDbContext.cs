using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Ofertio.Core.Abstractions;
using Ofertio.Core.Entities;
using Ofertio.Core.Enums;
using Ofertio.Database.Entity;
using Ofertio.Database.MultiTenancy;
using Ofertio.Util.Security;
using Ofertio.Util.Security.EntityFramework;

namespace Ofertio.Database;

public class AppDbContext : DbContext
{
    private readonly IEncryptionService _encryptionService;
    private readonly ICurrentTenantService _currentTenant;
    private readonly ISecurityEncryptionService? _securityEncryption;

    /// <param name="securityEncryption">
    /// Data Protection dos tokens de <see cref="MarketplaceAccount"/>; sem ele (design-time, testes) os campos seguem no AES legado.
    /// </param>
    public AppDbContext(
        DbContextOptions<AppDbContext> options,
        IEncryptionService encryptionService,
        ICurrentTenantService currentTenant,
        ISecurityEncryptionService? securityEncryption = null)
        : base(options)
    {
        _encryptionService = encryptionService ?? throw new ArgumentNullException(nameof(encryptionService));
        _currentTenant = currentTenant ?? throw new ArgumentNullException(nameof(currentTenant));
        _securityEncryption = securityEncryption;
    }

    public DbSet<Tenant> Tenants { get; set; } = null!;
    public DbSet<MarketplaceAccount> MarketplaceAccounts { get; set; } = null!;
    public DbSet<Affiliate> Affiliates { get; set; } = null!;
    public DbSet<Campaign> Campaigns { get; set; } = null!;
    public DbSet<Metric> Metrics { get; set; } = null!;
    public DbSet<Product> Products { get; set; } = null!;
    public DbSet<Content> Contents { get; set; } = null!;
    public DbSet<Conversion> Conversions { get; set; } = null!;
    public DbSet<UserAccount> UserAccounts { get; set; } = null!;
    public DbSet<UserExternalLogin> UserExternalLogins { get; set; } = null!;
    public DbSet<MarketplaceToken> MarketplaceTokens { get; set; } = null!;
    public DbSet<MarketplaceOrder> MarketplaceOrders { get; set; } = null!;
    public DbSet<MarketplaceOrderLine> MarketplaceOrderLines { get; set; } = null!;
    public DbSet<UserDeviceToken> UserDeviceTokens { get; set; } = null!;
    public DbSet<GlobalAdvertisingProduct> GlobalAdvertisingProducts { get; set; } = null!;
    public DbSet<MarketplaceAffiliateLink> MarketplaceAffiliateLinks { get; set; } = null!;
    public DbSet<Customer> Customers { get; set; } = null!;
    public DbSet<SalesOrder> SalesOrders { get; set; } = null!;
    public DbSet<SalesOrderItem> SalesOrderItems { get; set; } = null!;
    public DbSet<Inventory> Inventories { get; set; } = null!;
    public DbSet<InventoryMovement> InventoryMovements { get; set; } = null!;
    public DbSet<IntegracaoLoja> IntegracaoLojas { get; set; } = null!;
    public DbSet<ShortAffiliateLink> ShortAffiliateLinks { get; set; } = null!;
    public DbSet<AffiliateConversion> AffiliateConversions { get; set; } = null!;
    public DbSet<ShortAffiliateLinkAccount> ShortAffiliateLinkAccounts { get; set; } = null!;
    public DbSet<LinkClickLog> LinkClickLogs { get; set; } = null!;
    public DbSet<PublicConverterPage> PublicConverterPages { get; set; } = null!;
    public DbSet<PublicPageProfile> PublicPageProfiles { get; set; } = null!;
    public DbSet<PublicPageJoinLink> PublicPageJoinLinks { get; set; } = null!;
    public DbSet<PublicPageEvent> PublicPageEvents { get; set; } = null!;
    public DbSet<Country> Countries { get; set; } = null!;
    public DbSet<State> States { get; set; } = null!;
    public DbSet<City> Cities { get; set; } = null!;
    public DbSet<WhatsAppIntegration> WhatsAppIntegrations { get; set; } = null!;
    public DbSet<WhatsAppGroup> WhatsAppGroups { get; set; } = null!;
    public DbSet<WhatsAppBroadcastCampaign> WhatsAppBroadcastCampaigns { get; set; } = null!;
    public DbSet<TelegramIntegration> TelegramIntegrations { get; set; } = null!;
    public DbSet<TelegramBroadcastCampaign> TelegramBroadcastCampaigns { get; set; } = null!;
    public DbSet<TelegramGroup> TelegramGroups { get; set; } = null!;
    public DbSet<GroupCapturedMessage> GroupCapturedMessages { get; set; } = null!;
    public DbSet<ProductTag> ProductTags { get; set; } = null!;
    public DbSet<AffiliateMiningProfile> AffiliateMiningProfiles { get; set; } = null!;
    public DbSet<ProductPriceSnapshot> ProductPriceSnapshots { get; set; } = null!;
    public DbSet<OfferRadarItem> OfferRadarItems { get; set; } = null!;
    public DbSet<IndexedCatalogOffer> IndexedCatalogOffers { get; set; } = null!;
    public DbSet<OfferHealthAlert> OfferHealthAlerts { get; set; } = null!;
    public DbSet<EvergreenOffer> EvergreenOffers { get; set; } = null!;
    public DbSet<PreFlightNotification> PreFlightNotifications { get; set; } = null!;
    public DbSet<ProductPriceHistory> ProductPriceHistories { get; set; } = null!;
    public DbSet<TenantCredit> TenantCredits { get; set; } = null!;
    public DbSet<CreditTransaction> CreditTransactions { get; set; } = null!;
    public DbSet<GlobalTrendingDeal> GlobalTrendingDeals { get; set; } = null!;
    public DbSet<TenantDealUnlock> TenantDealUnlocks { get; set; } = null!;
    public DbSet<MasterAuditLog> MasterAuditLogs { get; set; } = null!;
    public DbSet<SystemSetting> SystemSettings { get; set; } = null!;
    public DbSet<SaasPlan> SaasPlans { get; set; } = null!;
    public DbSet<SaasPayment> SaasPayments { get; set; } = null!;
    public DbSet<UserProfile> UserProfiles { get; set; } = null!;
    public DbSet<PlanCheckout> PlanCheckouts { get; set; } = null!;
    public DbSet<SystemBanner> SystemBanners { get; set; } = null!;
    public DbSet<TenantNotification> TenantNotifications { get; set; } = null!;
    public DbSet<ProductChangelogEntry> ProductChangelogEntries { get; set; } = null!;
    public DbSet<MenuItem> MenuItems { get; set; } = null!;
    public DbSet<PlanMenuPermission> PlanMenuPermissions { get; set; } = null!;
    public DbSet<SystemDeveloperAccount> SystemDeveloperAccounts { get; set; } = null!;
    public DbSet<GlobalIntegrationToken> GlobalIntegrationTokens { get; set; } = null!;
    public DbSet<TermsVersion> TermsVersions { get; set; } = null!;
    public DbSet<UserTermsAcceptance> UserTermsAcceptances { get; set; } = null!;
    public DbSet<PasswordResetToken> PasswordResetTokens { get; set; } = null!;

    /// <summary>Usuários oficiais do ecossistema Ofertio (tabela users).</summary>
    public DbSet<UserEntity> Users { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        ConfigureSensitiveData(modelBuilder);
        ApplyTenantQueryFilters(modelBuilder);

        foreach (var relationship in modelBuilder.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()))
        {
            relationship.DeleteBehavior = DeleteBehavior.Restrict;
        }

        modelBuilder.Entity<Tenant>(entity =>
        {
            entity.HasIndex(t => t.Name);
            entity.HasIndex(t => t.Status);
            entity.Property(t => t.Status).HasDefaultValue("Ativo");
            entity.Property(t => t.BillingCycle).HasDefaultValue("Mensal");
        });

        modelBuilder.Entity<UserAccount>(entity =>
        {
            entity.Property(u => u.Role).HasDefaultValue("TenantUser");
            entity.Property(u => u.IsActive).HasDefaultValue(true);
            entity.Property(u => u.TermsAcceptedVersion).HasMaxLength(16);
            entity.Property(u => u.TermsAcceptedIp).HasMaxLength(64);
            entity.HasIndex(u => u.Role);
        });

        modelBuilder.Entity<PasswordResetToken>(entity =>
        {
            entity.ToTable("PasswordResetTokens");
            entity.Property(item => item.TokenHash).HasMaxLength(64).IsRequired();
            entity.HasIndex(item => item.TokenHash).IsUnique();
            entity.HasIndex(item => item.UserId);
            entity.HasOne(item => item.User)
                .WithMany()
                .HasForeignKey(item => item.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        ConfigureMasterBackoffice(modelBuilder);

        modelBuilder.Entity<MarketplaceAccount>(entity =>
        {
            entity.ToTable("MarketplaceAccounts");
            entity.HasKey(account => account.Id);
            entity.Property(account => account.UserId).HasMaxLength(128);
            entity.Property(account => account.FriendlyName).HasMaxLength(256);
            entity.Property(account => account.ShopId).HasMaxLength(128);
            entity.Property(account => account.ShopName).HasMaxLength(256);
            entity.Property(account => account.TrackingId).HasMaxLength(64);
            entity.Property(account => account.AffiliateTrackingId).HasMaxLength(64);
            entity.Property(account => account.AppKey).HasMaxLength(256);
            entity.Property(account => account.AppSecret).HasMaxLength(512);
            entity.Property(account => account.IsActive).HasDefaultValue(true);
            entity.Property(account => account.MarketplaceType).HasConversion<int>();
            entity.HasIndex(account => new { account.TenantId, account.ShopId, account.MarketplaceType })
                .IsUnique();
            entity.HasIndex(account => new { account.MarketplaceType, account.TrackingId })
                .IsUnique()
                .HasFilter("[IsActive] = 1 AND [TrackingId] IS NOT NULL AND [TrackingId] <> N''");
            entity.HasOne(account => account.Tenant)
                .WithMany(tenant => tenant.MarketplaceAccounts)
                .HasForeignKey(account => account.TenantId);
        });

        modelBuilder.Entity<UserAccount>()
            .HasOne(u => u.Tenant)
            .WithMany()
            .HasForeignKey(u => u.TenantId);

        modelBuilder.Entity<UserExternalLogin>(entity =>
        {
            entity.ToTable("AspNetUserLogins");
            entity.HasKey(login => new { login.LoginProvider, login.ProviderKey });
            entity.HasIndex(login => login.UserId);
            entity.Property(login => login.LoginProvider).HasMaxLength(128);
            entity.Property(login => login.ProviderKey).HasMaxLength(128);
            entity.Property(login => login.ProviderDisplayName).HasMaxLength(256);
            entity.HasOne(login => login.User)
                .WithMany(user => user.ExternalLogins)
                .HasForeignKey(login => login.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<IntegracaoLoja>(entity =>
        {
            entity.ToTable("IntegracaoLoja");
            entity.HasIndex(i => new { i.UserId, i.ShopId, i.PlatformType }).IsUnique();
            entity.Property(i => i.AffiliateTrackingId).HasMaxLength(64);
            entity.HasOne(i => i.User)
                .WithMany()
                .HasForeignKey(i => i.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(i => i.Tenant)
                .WithMany()
                .HasForeignKey(i => i.TenantId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Campaign>()
            .HasIndex(c => c.LojaId);

        modelBuilder.Entity<Metric>()
            .HasIndex(m => m.LojaId);

        modelBuilder.Entity<Campaign>()
            .HasOne<IntegracaoLoja>()
            .WithMany()
            .HasForeignKey(c => c.LojaId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Metric>()
            .HasOne<IntegracaoLoja>()
            .WithMany()
            .HasForeignKey(m => m.LojaId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Conversion>().Property(c => c.SaleAmount).HasPrecision(18, 2);
        modelBuilder.Entity<Affiliate>().Property(a => a.Commission).HasPrecision(18, 2);
        modelBuilder.Entity<Campaign>().Property(c => c.Budget).HasPrecision(18, 2);
        modelBuilder.Entity<Content>().Property(c => c.Budget).HasPrecision(18, 2);
        modelBuilder.Entity<Product>().Property(p => p.Price).HasPrecision(18, 2);
        modelBuilder.Entity<Product>().Property(p => p.SalesVolume).HasPrecision(18, 2);
        modelBuilder.Entity<Metric>().Property(m => m.Investment).HasPrecision(18, 2);
        modelBuilder.Entity<Metric>().Property(m => m.Revenue).HasPrecision(18, 2);

        modelBuilder.Entity<Metric>()
            .HasOne(m => m.Campaign)
            .WithMany()
            .HasForeignKey(m => m.CampaignId);

        modelBuilder.Entity<Metric>()
            .HasOne<Metric>()
            .WithMany(m => m.ChildMetrics)
            .HasForeignKey(m => m.ParentMetricId);

        modelBuilder.Entity<Affiliate>()
            .HasOne(a => a.Campaign)
            .WithMany(c => c.Affiliates)
            .HasForeignKey(a => a.CampaignId);

        modelBuilder.Entity<Affiliate>()
            .HasOne(a => a.Content)
            .WithMany(c => c.Affiliates)
            .HasForeignKey(a => a.ContentId);

        modelBuilder.Entity<MarketplaceToken>()
            .HasIndex(t => new { t.TenantId, t.ShopId, t.MarketplaceType })
            .IsUnique();

        modelBuilder.Entity<MarketplaceOrder>()
            .HasIndex(o => new { o.TenantId, o.ExternalOrderId, o.MarketplaceType, o.ShopId })
            .IsUnique();

        modelBuilder.Entity<MarketplaceOrder>()
            .HasMany(o => o.Lines)
            .WithOne(l => l.MarketplaceOrder)
            .HasForeignKey(l => l.MarketplaceOrderId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Product>()
            .HasIndex(p => new { p.TenantId, p.SkuCode, p.MarketplaceSource, p.MarketplaceShopId })
            .HasFilter(Database.IsSqlServer()
                ? "[SkuCodigo] IS NOT NULL AND [MarketplaceOrigem] IS NOT NULL"
                : "\"SkuCodigo\" IS NOT NULL AND \"MarketplaceOrigem\" IS NOT NULL");

        modelBuilder.Entity<UserDeviceToken>()
            .HasIndex(t => new { t.TenantId, t.OwnerId, t.Token })
            .IsUnique();

        modelBuilder.Entity<UserDeviceToken>()
            .Property(t => t.Token)
            .HasMaxLength(512);

        modelBuilder.Entity<UserDeviceToken>()
            .Property(t => t.Platform)
            .HasMaxLength(32);

        modelBuilder.Entity<UserDeviceToken>()
            .Property(t => t.DeviceId)
            .HasMaxLength(128);

        modelBuilder.Entity<GlobalAdvertisingProduct>()
            .Property(p => p.AveragePrice)
            .HasPrecision(18, 2);

        modelBuilder.Entity<GlobalAdvertisingProduct>()
            .HasIndex(p => new { p.TenantId, p.GlobalProductUid })
            .IsUnique();

        modelBuilder.Entity<GlobalAdvertisingProduct>()
            .HasMany(p => p.MarketplaceLinks)
            .WithOne(l => l.GlobalProduct)
            .HasForeignKey(l => l.GlobalProductId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<MarketplaceAffiliateLink>()
            .HasIndex(l => new { l.GlobalProductId, l.MarketplaceType })
            .IsUnique();

        modelBuilder.Entity<Customer>()
            .HasIndex(c => new { c.TenantId, c.DocumentNumber });

        modelBuilder.Entity<Customer>()
            .HasOne(c => c.City)
            .WithMany()
            .HasForeignKey(c => c.CityId)
            .OnDelete(DeleteBehavior.NoAction);

        modelBuilder.Entity<SalesOrder>()
            .Property(o => o.TotalAmount)
            .HasPrecision(18, 2);

        modelBuilder.Entity<SalesOrder>()
            .Property(o => o.DiscountAmount)
            .HasPrecision(18, 2);

        modelBuilder.Entity<SalesOrder>()
            .Property(o => o.FreightAmount)
            .HasPrecision(18, 2);

        modelBuilder.Entity<SalesOrder>()
            .HasIndex(o => new { o.TenantId, o.OrderNumber })
            .IsUnique();

        modelBuilder.Entity<SalesOrder>()
            .HasOne(o => o.Customer)
            .WithMany(c => c.Orders)
            .HasForeignKey(o => o.CustomerId);

        modelBuilder.Entity<SalesOrder>()
            .HasMany(o => o.Items)
            .WithOne(i => i.Order)
            .HasForeignKey(i => i.OrderId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<SalesOrderItem>()
            .Property(i => i.UnitPrice)
            .HasPrecision(18, 2);

        modelBuilder.Entity<SalesOrderItem>()
            .Property(i => i.TotalPrice)
            .HasPrecision(18, 2);

        modelBuilder.Entity<SalesOrderItem>()
            .HasOne(i => i.Product)
            .WithMany()
            .HasForeignKey(i => i.ProductId);

        modelBuilder.Entity<Inventory>()
            .HasIndex(i => new { i.TenantId, i.ProductId })
            .IsUnique();

        modelBuilder.Entity<Inventory>()
            .HasOne(i => i.Product)
            .WithMany()
            .HasForeignKey(i => i.ProductId);

        modelBuilder.Entity<InventoryMovement>()
            .HasIndex(m => new { m.TenantId, m.SalesOrderId, m.MovementType });

        modelBuilder.Entity<InventoryMovement>()
            .HasOne(m => m.Inventory)
            .WithMany(i => i.Movements)
            .HasForeignKey(m => m.InventoryId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ShortAffiliateLink>(entity =>
        {
            entity.HasIndex(link => link.ShortCode).IsUnique();
            entity.HasIndex(link => link.AffiliateLinkId).IsUnique();
            entity.HasIndex(link => new { link.UserId, link.CreatedAt });
            entity.HasIndex(link => link.LinkGroupId);
            entity.Property(link => link.AffiliateUrl).HasMaxLength(2048);
            entity.Property(link => link.Source).HasMaxLength(32);
            entity.Property(link => link.SourceGroup).HasMaxLength(256);
            entity.HasOne<MarketplaceAccount>()
                .WithMany()
                .HasForeignKey(link => link.MarketplaceAccountId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasMany(link => link.AccountLinks)
                .WithOne(account => account.AffiliateLink)
                .HasForeignKey(account => account.ShortAffiliateLinkId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AffiliateConversion>(entity =>
        {
            entity.ToTable("AffiliateConversions");
            entity.HasIndex(c => new { c.MarketplaceType, c.MarketplaceAccountId, c.ConversionId, c.OrderId }).IsUnique();
            entity.HasIndex(c => c.LinkGroupId);
            entity.HasIndex(c => new { c.UserId, c.PurchaseTimeUtc });
            entity.Property(c => c.ConversionId).HasMaxLength(64);
            entity.Property(c => c.OrderId).HasMaxLength(64);
            entity.Property(c => c.OrderStatus).HasMaxLength(32);
            entity.Property(c => c.UtmContent).HasMaxLength(256);
            entity.Property(c => c.OrderAmount).HasPrecision(18, 2);
            entity.Property(c => c.Commission).HasPrecision(18, 2);
        });

        modelBuilder.Entity<ShortAffiliateLinkAccount>(entity =>
        {
            entity.ToTable("ShortAffiliateLinkAccounts");
            entity.Property(account => account.IsActive).HasDefaultValue(true);
            entity.HasIndex(account => account.LinkGroupId);
            entity.HasIndex(account => new { account.LinkGroupId, account.IntegracaoLojaId }).IsUnique();
        });

        modelBuilder.Entity<PublicConverterPage>(entity =>
        {
            entity.ToTable("PublicConverterPages");
            entity.Property(page => page.Slug).HasMaxLength(64).IsRequired();
            entity.Property(page => page.DisplayName).HasMaxLength(128);
            entity.Property(page => page.IsActive).HasDefaultValue(true);
            entity.HasIndex(page => page.Slug).IsUnique();
            entity.HasIndex(page => page.PublicCode);
            entity.HasIndex(page => new { page.UserId, page.IsActive });
        });

        modelBuilder.Entity<PublicPageProfile>(entity =>
        {
            entity.Property(profile => profile.AvatarUrl).HasMaxLength(300);
            entity.HasIndex(profile => profile.UserId).IsUnique();
        });

        modelBuilder.Entity<PublicPageJoinLink>(entity =>
        {
            entity.Property(link => link.Channel).HasMaxLength(16).IsRequired();
            entity.Property(link => link.Label).HasMaxLength(80).IsRequired();
            entity.Property(link => link.InviteUrl).HasMaxLength(512).IsRequired();
            entity.Property(link => link.SourceGroupId).HasMaxLength(160);
            entity.Property(link => link.Status).HasMaxLength(16).IsRequired();
            entity.Property(link => link.StatusReason).HasMaxLength(200);
            entity.HasIndex(link => new { link.UserId, link.Status });
            entity.HasIndex(link => new { link.Status, link.LastCheckedAt });
        });

        modelBuilder.Entity<PublicPageEvent>(entity =>
        {
            entity.Property(item => item.Kind).HasMaxLength(12).IsRequired();
            entity.Property(item => item.Channel).HasMaxLength(16);
            entity.Property(item => item.IpMasked).HasMaxLength(64);
            entity.Property(item => item.UserAgent).HasMaxLength(512);
            entity.Property(item => item.DeviceType).HasMaxLength(32);
            entity.Property(item => item.Country).HasMaxLength(64);
            entity.Property(item => item.Region).HasMaxLength(64);
            entity.Property(item => item.City).HasMaxLength(96);
            entity.HasIndex(item => new { item.TenantId, item.UserId, item.CreatedAt });
            entity.HasIndex(item => new { item.TenantId, item.Kind, item.CreatedAt });
            entity.HasOne<Country>().WithMany().HasForeignKey(item => item.CountryId).OnDelete(DeleteBehavior.NoAction);
            entity.HasOne<State>().WithMany().HasForeignKey(item => item.StateId).OnDelete(DeleteBehavior.NoAction);
            entity.HasOne<City>().WithMany().HasForeignKey(item => item.CityId).OnDelete(DeleteBehavior.NoAction);
        });

        // Tabelas de referência de localização: o nome fica uma vez só aqui e os destinos guardam o ID.
        modelBuilder.Entity<Country>(entity =>
        {
            entity.Property(item => item.IsoCode).HasMaxLength(2).IsFixedLength().IsUnicode(false).IsRequired();
            entity.Property(item => item.Name).HasMaxLength(80).IsRequired();
            entity.HasIndex(item => item.IsoCode).IsUnique();
        });

        modelBuilder.Entity<State>(entity =>
        {
            entity.Property(item => item.Code).HasMaxLength(2).IsFixedLength().IsUnicode(false).IsRequired();
            entity.Property(item => item.Name).HasMaxLength(40).IsRequired();
            entity.HasIndex(item => new { item.CountryId, item.Code }).IsUnique();
            entity.HasIndex(item => item.IbgeCode).IsUnique();
            entity.HasOne(item => item.Country).WithMany().HasForeignKey(item => item.CountryId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<City>(entity =>
        {
            entity.Property(item => item.Name).HasMaxLength(80).IsRequired();
            entity.Property(item => item.NormalizedName).HasMaxLength(80).IsRequired();
            entity.HasIndex(item => item.IbgeCode).IsUnique();
            entity.HasIndex(item => new { item.StateId, item.NormalizedName });
            entity.HasOne(item => item.State).WithMany().HasForeignKey(item => item.StateId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<WhatsAppIntegration>(entity =>
        {
            entity.ToTable("WhatsAppIntegrations");
            entity.Property(item => item.InstanceName).HasMaxLength(128).IsRequired();
            entity.Property(item => item.ConnectionStatus).HasMaxLength(32).IsRequired();
            entity.Property(item => item.PhoneNumber).HasMaxLength(32);
            entity.Property(item => item.ProfileName).HasMaxLength(128);
            entity.Property(item => item.ProfilePictureUrl).HasMaxLength(512);
            entity.Property(item => item.IsActive).HasDefaultValue(true);
            entity.Property(item => item.EnableAutoConvertBot).HasDefaultValue(true);
            entity.Property(item => item.ReplyToPrivateMessages).HasDefaultValue(true);
            entity.Property(item => item.ReplyToGroupMessages).HasDefaultValue(false);
            entity.Property(item => item.Token).HasColumnType("nvarchar(max)");
            entity.Property(item => item.ApiKey).HasColumnType("nvarchar(max)");
            entity.Property(item => item.SessionData).HasColumnType("nvarchar(max)");
            entity.HasIndex(item => item.UserId);
            entity.HasIndex(item => item.InstanceName).IsUnique();
        });

        modelBuilder.Entity<TelegramIntegration>(entity =>
        {
            entity.ToTable("TelegramIntegrations");
            entity.Property(item => item.Token).HasColumnType("nvarchar(max)");
            entity.Property(item => item.ApiKey).HasColumnType("nvarchar(max)");
            entity.Property(item => item.SessionData).HasColumnType("nvarchar(max)");
            entity.Property(item => item.UserBotApiHash).HasColumnType("nvarchar(max)");
            entity.Property(item => item.UserBotPhone).HasMaxLength(32);
            entity.Property(item => item.ChatId).HasMaxLength(64);
            entity.Property(item => item.BotUsername).HasMaxLength(128);
            entity.Property(item => item.IsActive).HasDefaultValue(true);
            entity.HasIndex(item => item.UserId);
        });

        modelBuilder.Entity<TelegramBroadcastCampaign>(entity =>
        {
            entity.ToTable("TelegramBroadcastCampaigns");
            entity.Property(item => item.Title).HasMaxLength(128).IsRequired();
            entity.Property(item => item.MessageText).IsRequired();
            entity.Property(item => item.ImageUrl).HasMaxLength(512);
            entity.Property(item => item.TargetChatId).HasMaxLength(64).IsRequired();
            entity.Property(item => item.TargetChatIdsJson).IsRequired();
            entity.Property(item => item.IntervalSeconds).HasDefaultValue(30);
            entity.Property(item => item.Status).HasMaxLength(32).IsRequired();
            entity.HasIndex(item => new { item.Status, item.ScheduledAt });
            entity.HasIndex(item => item.UserId);
        });

        modelBuilder.Entity<TelegramGroup>(entity =>
        {
            entity.ToTable("TelegramGroups");
            entity.Property(item => item.ChatId).HasMaxLength(64).IsRequired();
            entity.Property(item => item.Name).HasMaxLength(256).IsRequired();
            entity.Property(item => item.IsActive).HasDefaultValue(true);
            entity.HasIndex(item => new { item.UserId, item.ChatId }).IsUnique();
        });

        modelBuilder.Entity<GroupCapturedMessage>(entity =>
        {
            entity.ToTable("GroupCapturedMessages");
            entity.Property(item => item.Channel).HasMaxLength(16).IsRequired();
            entity.Property(item => item.GroupKey).HasMaxLength(160).IsRequired();
            entity.Property(item => item.GroupName).HasMaxLength(256).IsRequired();
            entity.Property(item => item.ExternalMessageId).HasMaxLength(128);
            entity.Property(item => item.MediaUrl).HasMaxLength(500);
            entity.Property(item => item.ProductImageUrl).HasMaxLength(500);
            entity.Property(item => item.OriginalUrl).HasMaxLength(1000).IsRequired();
            entity.Property(item => item.ProductName).HasMaxLength(255);
            entity.Property(item => item.CouponCode).HasMaxLength(64);
            entity.Property(item => item.PrimaryProductUrl).HasMaxLength(1000);
            entity.Property(item => item.PlatformName).HasMaxLength(64);
            entity.Property(item => item.OfferStatus).HasMaxLength(32).IsRequired();
            entity.Property(item => item.HasDirectProductUrl).HasDefaultValue(false);
            entity.Property(item => item.IsIgnored).HasDefaultValue(false);
            entity.Property(item => item.IsAvailable).HasDefaultValue(true);
            entity.HasIndex(item => new { item.UserId, item.Type, item.IsIgnored, item.ReceivedAt });
            entity.HasIndex(item => new { item.UserId, item.IsIgnored, item.ReceivedAt });
            entity.HasIndex(item => new { item.UserId, item.IsAvailable, item.ReceivedAt });
            entity.HasIndex(item => new { item.UserId, item.ReceivedAt });
            entity.HasIndex(item => new { item.UserId, item.GroupKey, item.ReceivedAt });
            entity.HasIndex(item => new { item.UserId, item.Channel, item.ExternalMessageId, item.OriginalUrl });
            entity.HasMany(item => item.Tags)
                .WithMany(tag => tag.Offers)
                .UsingEntity<Dictionary<string, object>>(
                    "OfferTags",
                    right => right.HasOne<ProductTag>().WithMany().HasForeignKey("ProductTagId").OnDelete(DeleteBehavior.Cascade),
                    left => left.HasOne<GroupCapturedMessage>().WithMany().HasForeignKey("OfferId").OnDelete(DeleteBehavior.Cascade),
                    join =>
                    {
                        join.ToTable("OfferTags");
                        join.HasKey("OfferId", "ProductTagId");
                        join.HasIndex("ProductTagId");
                    });
        });

        modelBuilder.Entity<ProductTag>(entity =>
        {
            entity.ToTable("ProductTags");
            entity.Property(tag => tag.Name).HasMaxLength(64).IsRequired();
            entity.Property(tag => tag.Slug).HasMaxLength(64).IsRequired();
            entity.Property(tag => tag.IsActive).HasDefaultValue(true);
            entity.HasIndex(tag => tag.Slug).IsUnique();
            entity.HasData(ProductTagCatalog.Seed
                .Select(seed => (object)new { seed.Id, seed.Name, seed.Slug, IsActive = true })
                .ToArray());
        });

        modelBuilder.Entity<AffiliateMiningProfile>(entity =>
        {
            entity.ToTable("AffiliateMiningProfiles");
            entity.Property(item => item.NichesCsv).HasMaxLength(1000);
            entity.Property(item => item.AutoPilotChannel).HasMaxLength(16);
            entity.HasIndex(item => item.UserId).IsUnique();
        });

        modelBuilder.Entity<ProductPriceSnapshot>(entity =>
        {
            entity.ToTable("ProductPriceSnapshots");
            entity.Property(item => item.ProductKey).HasMaxLength(160).IsRequired();
            entity.Property(item => item.SourceUrl).HasMaxLength(1000);
            entity.HasIndex(item => new { item.UserId, item.ProductKey, item.CapturedAt });
        });

        modelBuilder.Entity<OfferRadarItem>(entity =>
        {
            entity.ToTable("OfferRadarItems");
            entity.Property(item => item.ProductName).HasMaxLength(255).IsRequired();
            entity.Property(item => item.ProductImageUrl).HasMaxLength(500);
            entity.Property(item => item.OriginalUrl).HasMaxLength(1000).IsRequired();
            entity.Property(item => item.AffiliateUrl).HasMaxLength(2048);
            entity.Property(item => item.PlatformName).HasMaxLength(64);
            entity.Property(item => item.CouponCode).HasMaxLength(32);
            entity.Property(item => item.Source).HasMaxLength(32).IsRequired();
            entity.HasIndex(item => new { item.UserId, item.AttractivenessScore, item.ReceivedAt });
            entity.HasIndex(item => new { item.UserId, item.OriginalUrl, item.ReceivedAt });
        });

        modelBuilder.Entity<IndexedCatalogOffer>(entity =>
        {
            entity.ToTable("IndexedCatalogOffers");
            entity.Property(item => item.SearchTerm).HasMaxLength(120).IsRequired();
            entity.Property(item => item.ProductModel).HasMaxLength(80);
            entity.Property(item => item.ProductName).HasMaxLength(255).IsRequired();
            entity.Property(item => item.ProductImageUrl).HasMaxLength(500);
            entity.Property(item => item.SourceUrl).HasMaxLength(1000).IsRequired();
            entity.Property(item => item.PlatformName).HasMaxLength(64);
            entity.Property(item => item.Shipping).HasMaxLength(120);
            entity.Property(item => item.Price).HasColumnType("decimal(18,2)");
            entity.Property(item => item.CommissionPercent).HasColumnType("decimal(5,2)");
            entity.Property(item => item.EstimatedCommission).HasColumnType("decimal(18,2)");
            entity.HasIndex(item => new { item.UserId, item.SearchTerm, item.IndexedAt });
            entity.HasIndex(item => new { item.UserId, item.IndexedAt });
        });

        modelBuilder.Entity<OfferHealthAlert>(entity =>
        {
            entity.ToTable("OfferHealthAlerts");
            entity.Property(item => item.Channel).HasMaxLength(16);
            entity.Property(item => item.ProductUrl).HasMaxLength(1000);
            entity.Property(item => item.CouponCode).HasMaxLength(32);
            entity.Property(item => item.AlertType).HasMaxLength(32).IsRequired();
            entity.Property(item => item.Message).HasMaxLength(500).IsRequired();
            entity.HasIndex(item => new { item.UserId, item.CreatedAt });
        });

        modelBuilder.Entity<EvergreenOffer>(entity =>
        {
            entity.ToTable("EvergreenOffers");
            entity.Property(item => item.ProductName).HasMaxLength(255).IsRequired();
            entity.Property(item => item.ProductImageUrl).HasMaxLength(500);
            entity.Property(item => item.AffiliateUrl).HasMaxLength(2048).IsRequired();
            entity.Property(item => item.OriginalUrl).HasMaxLength(1000);
            entity.Property(item => item.PlatformName).HasMaxLength(64);
            entity.HasIndex(item => new { item.UserId, item.ChampionScore });
        });

        modelBuilder.Entity<PreFlightNotification>(entity =>
        {
            entity.ToTable("PreFlightNotifications");
            entity.Property(item => item.Channel).HasMaxLength(16).IsRequired();
            entity.Property(item => item.CampaignTitle).HasMaxLength(128);
            entity.Property(item => item.ProductUrl).HasMaxLength(1000);
            entity.Property(item => item.CouponCode).HasMaxLength(32);
            entity.Property(item => item.AlertType).HasMaxLength(32).IsRequired();
            entity.Property(item => item.Message).HasMaxLength(500).IsRequired();
            entity.Property(item => item.SubstituteUrl).HasMaxLength(2048);
            entity.Property(item => item.SubstituteName).HasMaxLength(255);
            entity.HasIndex(item => new { item.UserId, item.IsResolved, item.CreatedAt });
        });

        modelBuilder.Entity<ProductPriceHistory>(entity =>
        {
            entity.ToTable("ProductPriceHistory");
            entity.Property(item => item.Platform).HasMaxLength(32).IsRequired();
            entity.Property(item => item.PlatformProductId).HasMaxLength(80).IsRequired();
            entity.Property(item => item.SourceUrl).HasMaxLength(1000);
            entity.Property(item => item.CouponCode).HasMaxLength(64);
            entity.HasIndex(item => new { item.Platform, item.PlatformProductId, item.CapturedAt });
        });

        modelBuilder.Entity<TenantCredit>(entity =>
        {
            entity.ToTable("TenantCredits");
            entity.HasIndex(item => item.TenantId).IsUnique();
        });

        modelBuilder.Entity<CreditTransaction>(entity =>
        {
            entity.ToTable("CreditTransactions");
            entity.Property(item => item.Kind).HasMaxLength(32).IsRequired();
            entity.HasIndex(item => new { item.TenantId, item.CreatedAt });
        });

        modelBuilder.Entity<GlobalTrendingDeal>(entity =>
        {
            entity.ToTable("GlobalTrendingDeals");
            entity.Property(item => item.Platform).HasMaxLength(32).IsRequired();
            entity.Property(item => item.PlatformProductId).HasMaxLength(80).IsRequired();
            entity.Property(item => item.ProductName).HasMaxLength(255).IsRequired();
            entity.Property(item => item.ProductImageUrl).HasMaxLength(500);
            entity.Property(item => item.OriginalUrl).HasMaxLength(1000).IsRequired();
            entity.HasIndex(item => new { item.Platform, item.PlatformProductId }).IsUnique();
            entity.HasIndex(item => new { item.IsActive, item.PriceDropPercent });
        });

        modelBuilder.Entity<TenantDealUnlock>(entity =>
        {
            entity.ToTable("TenantDealUnlocks");
            entity.HasIndex(item => new { item.TenantId, item.DealId }).IsUnique();
        });

        modelBuilder.Entity<WhatsAppGroup>(entity =>
        {
            entity.ToTable("WhatsAppGroups");
            entity.Property(item => item.Jid).HasMaxLength(128).IsRequired();
            entity.Property(item => item.Name).HasMaxLength(256).IsRequired();
            entity.Property(item => item.IsActive).HasDefaultValue(true);
            entity.HasIndex(item => new { item.UserId, item.Jid }).IsUnique();
        });

        modelBuilder.Entity<WhatsAppBroadcastCampaign>(entity =>
        {
            entity.ToTable("WhatsAppBroadcastCampaigns");
            entity.Property(item => item.Title).HasMaxLength(128).IsRequired();
            entity.Property(item => item.MessageText).IsRequired();
            entity.Property(item => item.ImageUrl).HasMaxLength(512);
            entity.Property(item => item.TargetGroupJidsJson).IsRequired();
            entity.Property(item => item.Status).HasMaxLength(32).IsRequired();
            entity.Property(item => item.IntervalSeconds).HasDefaultValue(30);
            entity.HasIndex(item => new { item.Status, item.ScheduledAt });
            entity.HasIndex(item => item.UserId);
        });

        modelBuilder.Entity<LinkClickLog>(entity =>
        {
            entity.HasIndex(log => log.AffiliateLinkId);
            entity.HasIndex(log => log.ClickedAt);
            entity.HasIndex(log => log.CreatedAt);
            entity.HasIndex(log => log.TenantId);
            entity.Property(log => log.EventKind).HasMaxLength(32).IsRequired();
            entity.Property(log => log.SourceChannel).HasMaxLength(16);
            entity.Property(log => log.SourceGroup).HasMaxLength(160);
            entity.Property(log => log.SubId).HasMaxLength(64);
            entity.Property(log => log.Channel).HasMaxLength(16);
            entity.Property(log => log.ChannelOrigin).HasMaxLength(12);
            entity.Property(log => log.GroupKey).HasMaxLength(16);
            entity.Property(log => log.Country).HasMaxLength(64);
            entity.Property(log => log.Region).HasMaxLength(64);
            entity.Property(log => log.City).HasMaxLength(96);
            entity.HasOne<Country>().WithMany().HasForeignKey(log => log.CountryId).OnDelete(DeleteBehavior.NoAction);
            entity.HasOne<State>().WithMany().HasForeignKey(log => log.StateId).OnDelete(DeleteBehavior.NoAction);
            entity.HasOne<City>().WithMany().HasForeignKey(log => log.CityId).OnDelete(DeleteBehavior.NoAction);
            entity.HasIndex(log => new { log.TenantId, log.ClickedAt });
            entity.HasIndex(log => new { log.TenantId, log.Channel, log.ClickedAt });
            entity.Property(log => log.Platform).HasMaxLength(32).IsRequired();
            entity.Property(log => log.ShopId).HasMaxLength(128).IsRequired();
            entity.HasOne(log => log.AffiliateLink)
                .WithMany()
                .HasForeignKey(log => log.AffiliateLinkId)
                .HasPrincipalKey(link => link.AffiliateLinkId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        GuardImmutableAuditTrail();
        ApplyTenantIdentifiers();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        GuardImmutableAuditTrail();
        ApplyTenantIdentifiers();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void GuardImmutableAuditTrail()
    {
        if (ChangeTracker.Entries<MasterAuditLog>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
        {
            throw new InvalidOperationException("A trilha de auditoria master é imutável: registros não podem ser alterados ou excluídos.");
        }
    }

    private static void ConfigureMasterBackoffice(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MasterAuditLog>(entity =>
        {
            entity.ToTable("MasterAuditLogs");
            entity.Property(item => item.ActorEmail).HasMaxLength(256).IsRequired();
            entity.Property(item => item.ActorRole).HasMaxLength(32).IsRequired();
            entity.Property(item => item.Action).HasMaxLength(64).IsRequired();
            entity.Property(item => item.TargetType).HasMaxLength(64).IsRequired();
            entity.Property(item => item.TargetId).HasMaxLength(128);
            entity.Property(item => item.IpAddress).HasMaxLength(64);
            entity.HasIndex(item => item.CreatedAt);
            entity.HasIndex(item => new { item.Action, item.CreatedAt });
        });

        modelBuilder.Entity<SystemSetting>(entity =>
        {
            entity.ToTable("SystemSettings");
            entity.Property(item => item.Key).HasMaxLength(160).IsRequired();
            entity.Property(item => item.Category).HasMaxLength(64).IsRequired();
            entity.Property(item => item.Value).HasColumnType("nvarchar(max)");
            entity.Property(item => item.UpdatedBy).HasMaxLength(256);
            entity.HasIndex(item => item.Key).IsUnique();
        });

        modelBuilder.Entity<SaasPlan>(entity =>
        {
            entity.ToTable("SaasPlans");
            entity.Property(item => item.Code).HasMaxLength(32).IsRequired();
            entity.Property(item => item.Name).HasMaxLength(64).IsRequired();
            entity.Property(item => item.MonthlyPrice).HasPrecision(18, 2);
            entity.Property(item => item.AnnualPrice).HasPrecision(18, 2);
            entity.Property(item => item.Highlights).HasMaxLength(2000);
            entity.Property(item => item.IsActive).HasDefaultValue(true);
            entity.Property(item => item.PostTrialPlanCode).HasMaxLength(32);
            entity.HasIndex(item => item.Code).IsUnique();
        });

        modelBuilder.Entity<UserProfile>(entity =>
        {
            entity.Property(item => item.Document).HasMaxLength(512);
            entity.HasIndex(item => item.UserId).IsUnique();
            entity.HasOne(item => item.City).WithMany().HasForeignKey(item => item.CityId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<PlanCheckout>(entity =>
        {
            entity.Property(item => item.Amount).HasPrecision(18, 2);
            entity.HasIndex(item => new { item.UserId, item.CreatedAt });
        });

        modelBuilder.Entity<SaasPayment>(entity =>
        {
            entity.ToTable("SaasPayments");
            entity.Property(item => item.GatewayPaymentId).HasMaxLength(64).IsRequired();
            entity.Property(item => item.Status).HasMaxLength(32).IsRequired();
            entity.Property(item => item.BillingType).HasMaxLength(24);
            entity.Property(item => item.Amount).HasPrecision(18, 2);
            entity.Property(item => item.NetAmount).HasPrecision(18, 2);
            entity.HasIndex(item => item.GatewayPaymentId).IsUnique();
            entity.HasIndex(item => new { item.TenantId, item.PaidAt });
        });

        modelBuilder.Entity<SystemBanner>(entity =>
        {
            entity.ToTable("SystemBanners");
            entity.Property(item => item.Title).HasMaxLength(128).IsRequired();
            entity.Property(item => item.Message).HasMaxLength(1000).IsRequired();
            entity.Property(item => item.Severity).HasMaxLength(16).IsRequired();
            entity.Property(item => item.CreatedBy).HasMaxLength(256);
            entity.HasIndex(item => new { item.IsActive, item.StartsAt, item.EndsAt });
        });

        modelBuilder.Entity<TenantNotification>(entity =>
        {
            entity.ToTable("TenantNotifications");
            entity.Property(item => item.Title).HasMaxLength(128).IsRequired();
            entity.Property(item => item.Message).HasMaxLength(2000).IsRequired();
            entity.Property(item => item.Segment).HasMaxLength(64).IsRequired();
            entity.HasIndex(item => new { item.TenantId, item.CreatedAt });
        });

        modelBuilder.Entity<ProductChangelogEntry>(entity =>
        {
            entity.ToTable("ProductChangelogEntries");
            entity.Property(item => item.Version).HasMaxLength(32).IsRequired();
            entity.Property(item => item.Title).HasMaxLength(160).IsRequired();
            entity.Property(item => item.Body).IsRequired();
            entity.HasIndex(item => new { item.IsPublished, item.PublishedAt });
        });

        modelBuilder.Entity<MenuItem>(entity =>
        {
            entity.ToTable("MenuItems");
            entity.Property(item => item.Key).HasMaxLength(64).IsRequired();
            entity.Property(item => item.Title).HasMaxLength(96).IsRequired();
            entity.Property(item => item.Route).HasMaxLength(160);
            entity.Property(item => item.Icon).HasMaxLength(64);
            entity.Property(item => item.Badge).HasMaxLength(30);
            entity.Property(item => item.Kind).HasDefaultValue(MenuItemKind.Page);
            entity.Property(item => item.ComponentType).HasMaxLength(24);
            entity.Property(item => item.IsActive).HasDefaultValue(true);
            entity.HasIndex(item => item.Key).IsUnique();
            entity.HasIndex(item => new { item.ParentId, item.OrderIndex });
            entity.HasOne(item => item.Parent).WithMany().HasForeignKey(item => item.ParentId);
        });

        modelBuilder.Entity<PlanMenuPermission>(entity =>
        {
            entity.ToTable("PlanMenuPermissions");
            entity.HasIndex(item => new { item.PlanId, item.MenuItemId }).IsUnique();
            entity.HasOne(item => item.Plan).WithMany().HasForeignKey(item => item.PlanId);
            entity.HasOne(item => item.MenuItem).WithMany().HasForeignKey(item => item.MenuItemId);
        });

        modelBuilder.Entity<GlobalIntegrationToken>(entity =>
        {
            entity.ToTable("GlobalIntegrationTokens");
            entity.Property(item => item.AccessToken).HasColumnType("nvarchar(max)").IsRequired();
            entity.Property(item => item.RefreshToken).HasColumnType("nvarchar(max)");
            entity.Property(item => item.LastError).HasMaxLength(512);
            entity.Property(item => item.AuthorizedBy).HasMaxLength(256);
            entity.Property(item => item.ExternalAccountId).HasMaxLength(128);
            entity.Property(item => item.ExternalAccountName).HasMaxLength(256);
            entity.HasIndex(item => item.Provider).IsUnique();
        });

        modelBuilder.Entity<TermsVersion>(entity =>
        {
            entity.ToTable("TermsVersions");
            entity.Property(item => item.DocumentKind).HasMaxLength(16).IsRequired();
            entity.Property(item => item.Version).HasMaxLength(16).IsRequired();
            entity.Property(item => item.Content).IsRequired();
            entity.HasIndex(item => new { item.DocumentKind, item.Version }).IsUnique();
            entity.HasIndex(item => item.DocumentKind)
                .IsUnique()
                .HasFilter("[IsActive] = 1");
        });

        modelBuilder.Entity<UserTermsAcceptance>(entity =>
        {
            entity.ToTable("UserTermsAcceptances");
            entity.Property(item => item.DocumentKind).HasMaxLength(16).IsRequired();
            entity.Property(item => item.Version).HasMaxLength(16).IsRequired();
            entity.Property(item => item.AcceptedIp).HasMaxLength(64);
            entity.Property(item => item.Purpose).HasMaxLength(16).IsRequired();
            entity.HasIndex(item => new { item.UserId, item.DocumentKind, item.AcceptedAt });
            entity.HasOne(item => item.User)
                .WithMany()
                .HasForeignKey(item => item.UserId);
        });

        modelBuilder.Entity<SystemDeveloperAccount>(entity =>
        {
            entity.ToTable("SystemDeveloperAccounts");
            entity.Property(item => item.Platform).HasMaxLength(32).IsRequired();
            entity.Property(item => item.Kind).HasMaxLength(16).IsRequired();
            entity.Property(item => item.Label).HasMaxLength(128).IsRequired();
            entity.Property(item => item.Environment).HasMaxLength(16).IsRequired();
            entity.Property(item => item.ClientId).HasMaxLength(256);
            entity.Property(item => item.Extra).HasMaxLength(512);
            entity.Property(item => item.TestUsername).HasMaxLength(256);
            entity.Property(item => item.Notes).HasMaxLength(1000);
            entity.Property(item => item.LastCheckMessage).HasMaxLength(1000);
            entity.Property(item => item.UpdatedBy).HasMaxLength(256);
            entity.HasIndex(item => new { item.Platform, item.Kind });
        });
    }

    /// <summary>
    /// Valores lidos a cada query. O EF religa estes membros ao AppDbContext da requisição
    /// (não captura o ICurrentTenantService do primeiro request que montou o modelo).
    /// </summary>
    internal bool TenantFilterBypass => _currentTenant.BypassTenantFilters;

    internal Guid? CurrentTenantId => _currentTenant.TenantId;

    internal string? CurrentShopId => _currentTenant.ShopId;

    private void ApplyTenantQueryFilters(ModelBuilder modelBuilder)
    {
        var tenantOnly = typeof(AppDbContext).GetMethod(
            nameof(ApplyTenantOnlyFilter),
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var tenantAndShop = typeof(AppDbContext).GetMethod(
            nameof(ApplyTenantAndShopFilter),
            BindingFlags.Instance | BindingFlags.NonPublic)!;

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var clrType = entityType.ClrType;
            if (clrType == typeof(Tenant) || !typeof(ITenantScopedEntity).IsAssignableFrom(clrType))
            {
                continue;
            }

            if (clrType == typeof(Product))
            {
                ApplyProductFilter(modelBuilder);
                continue;
            }

            if (typeof(IShopScopedEntity).IsAssignableFrom(clrType))
            {
                tenantAndShop.MakeGenericMethod(clrType).Invoke(this, [modelBuilder]);
                continue;
            }

            tenantOnly.MakeGenericMethod(clrType).Invoke(this, [modelBuilder]);
        }
    }

    private void ApplyTenantOnlyFilter<TEntity>(ModelBuilder modelBuilder)
        where TEntity : class, ITenantScopedEntity
    {
        modelBuilder.Entity<TEntity>().HasQueryFilter(e =>
            TenantFilterBypass
            || CurrentTenantId == null
            || CurrentTenantId == e.TenantId);
    }

    private void ApplyTenantAndShopFilter<TEntity>(ModelBuilder modelBuilder)
        where TEntity : class, ITenantScopedEntity, IShopScopedEntity
    {
        modelBuilder.Entity<TEntity>().HasQueryFilter(e =>
            (TenantFilterBypass || CurrentTenantId == null || CurrentTenantId == e.TenantId)
            && (CurrentShopId == null || e.ShopId == CurrentShopId));
    }

    private void ApplyProductFilter(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Product>().HasQueryFilter(e =>
            (TenantFilterBypass || CurrentTenantId == null || CurrentTenantId == e.TenantId)
            && (CurrentShopId == null || e.MarketplaceShopId == null || e.MarketplaceShopId == CurrentShopId));
    }

    private void ApplyTenantIdentifiers()
    {
        if (_currentTenant.BypassTenantFilters || _currentTenant.TenantId is null)
        {
            return;
        }

        var tenantId = _currentTenant.TenantId.Value;

        foreach (var entry in ChangeTracker.Entries<ITenantScopedEntity>())
        {
            if (entry.State is EntityState.Added or EntityState.Modified)
            {
                if (entry.State == EntityState.Added || entry.Entity.TenantId == Guid.Empty)
                {
                    entry.Entity.TenantId = tenantId;
                }
            }
        }
    }

    private void ConfigureSensitiveData(ModelBuilder modelBuilder)
    {
        var encryptedString = EncryptedStringConverter.Create(_encryptionService);
        var encryptedNullableString = EncryptedStringConverter.CreateNullable(_encryptionService);

        var userAccount = modelBuilder.Entity<UserAccount>();

        userAccount.Property(u => u.PasswordHash)
            .HasConversion(encryptedString);

        userAccount.Property(u => u.TikTokShopAccessToken)
            .HasConversion(encryptedNullableString);

        userAccount.Property(u => u.TikTokRefreshToken)
            .HasConversion(encryptedNullableString);

        modelBuilder.Entity<UserProfile>().Property(p => p.Document)
            .HasConversion(encryptedNullableString);

        var marketplaceToken = modelBuilder.Entity<MarketplaceToken>();

        marketplaceToken.Property(t => t.AccessToken)
            .HasConversion(encryptedString);

        marketplaceToken.Property(t => t.RefreshToken)
            .HasConversion(encryptedNullableString);

        var marketplaceAccount = modelBuilder.Entity<MarketplaceAccount>();
        if (_securityEncryption is not null)
        {
            var protectedString = EncryptedStringConverter.CreateProtected(_securityEncryption);
            marketplaceAccount.Property(a => a.AccessToken).HasConversion(protectedString);
            marketplaceAccount.Property(a => a.AppSecret).HasConversion(protectedString);
            marketplaceAccount.Property(a => a.RefreshToken).HasConversion(protectedString);
        }
        else
        {
            marketplaceAccount.Property(a => a.AccessToken).HasConversion(encryptedNullableString);
            marketplaceAccount.Property(a => a.AppSecret).HasConversion(encryptedNullableString);
            marketplaceAccount.Property(a => a.RefreshToken).HasConversion(encryptedNullableString);
        }

        var integracaoLoja = modelBuilder.Entity<IntegracaoLoja>();

        integracaoLoja.Property(i => i.AccessToken)
            .HasConversion(encryptedNullableString);

        integracaoLoja.Property(i => i.RefreshToken)
            .HasConversion(encryptedNullableString);

        var user = modelBuilder.Entity<UserEntity>();

        user.Property(u => u.PasswordHash)
            .HasConversion(encryptedString);

        user.HasIndex(u => u.Email)
            .IsUnique();

        var whatsApp = modelBuilder.Entity<WhatsAppIntegration>();
        whatsApp.Property(item => item.Token).HasConversion(encryptedNullableString);
        whatsApp.Property(item => item.ApiKey).HasConversion(encryptedNullableString);
        whatsApp.Property(item => item.SessionData).HasConversion(encryptedNullableString);

        var telegram = modelBuilder.Entity<TelegramIntegration>();
        telegram.Property(item => item.Token).HasConversion(encryptedNullableString);
        telegram.Property(item => item.ApiKey).HasConversion(encryptedNullableString);
        telegram.Property(item => item.SessionData).HasConversion(encryptedNullableString);
        telegram.Property(item => item.UserBotApiHash).HasConversion(encryptedNullableString);

        modelBuilder.Entity<SystemSetting>().Property(item => item.Value).HasConversion(encryptedString);

        var developerAccount = modelBuilder.Entity<SystemDeveloperAccount>();
        developerAccount.Property(item => item.ClientSecret).HasConversion(encryptedNullableString);
        developerAccount.Property(item => item.TestPassword).HasConversion(encryptedNullableString);

        var globalToken = modelBuilder.Entity<GlobalIntegrationToken>();
        globalToken.Property(item => item.AccessToken).HasConversion(encryptedString);
        globalToken.Property(item => item.RefreshToken).HasConversion(encryptedNullableString);
    }
}
