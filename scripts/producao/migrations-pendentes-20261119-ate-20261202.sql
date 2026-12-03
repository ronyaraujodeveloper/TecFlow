BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202214144_AddAffiliateConversions'
)
BEGIN
    CREATE TABLE [AffiliateConversions] (
        [Id] int NOT NULL IDENTITY,
        [TenantId] uniqueidentifier NOT NULL,
        [UserId] int NOT NULL,
        [MarketplaceType] int NOT NULL,
        [MarketplaceAccountId] int NOT NULL,
        [LinkGroupId] uniqueidentifier NULL,
        [AffiliateLinkId] uniqueidentifier NULL,
        [ConversionId] nvarchar(64) NOT NULL,
        [OrderId] nvarchar(64) NOT NULL,
        [OrderStatus] nvarchar(32) NOT NULL,
        [OrderAmount] decimal(18,2) NOT NULL,
        [Commission] decimal(18,2) NOT NULL,
        [UtmContent] nvarchar(256) NULL,
        [PurchaseTimeUtc] datetime2 NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NULL,
        CONSTRAINT [PK_AffiliateConversions] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202214144_AddAffiliateConversions'
)
BEGIN
    CREATE INDEX [IX_AffiliateConversions_LinkGroupId] ON [AffiliateConversions] ([LinkGroupId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202214144_AddAffiliateConversions'
)
BEGIN
    CREATE UNIQUE INDEX [IX_AffiliateConversions_MarketplaceType_MarketplaceAccountId_ConversionId_OrderId] ON [AffiliateConversions] ([MarketplaceType], [MarketplaceAccountId], [ConversionId], [OrderId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202214144_AddAffiliateConversions'
)
BEGIN
    CREATE INDEX [IX_AffiliateConversions_UserId_PurchaseTimeUtc] ON [AffiliateConversions] ([UserId], [PurchaseTimeUtc]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202214144_AddAffiliateConversions'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261202214144_AddAffiliateConversions', N'8.0.8');
END;
GO

COMMIT;
GO

