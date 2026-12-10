IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127153823_InitialQuoteRequests'
)
BEGIN
    CREATE TABLE [QuoteRequests] (
        [Id] uniqueidentifier NOT NULL,
        [ReceivedAt] datetimeoffset NOT NULL,
        [Service] nvarchar(100) NOT NULL,
        [Property] nvarchar(100) NOT NULL,
        [Bedrooms] int NOT NULL,
        [Bathrooms] int NOT NULL,
        [SquareFeet] nvarchar(100) NOT NULL,
        [Frequency] nvarchar(100) NOT NULL,
        [Name] nvarchar(120) NOT NULL,
        [Phone] nvarchar(40) NULL,
        [Email] nvarchar(254) NULL,
        [Zip] nvarchar(10) NULL,
        [Notes] nvarchar(2000) NULL,
        [NotifiedAt] datetimeoffset NULL,
        [NotificationError] nvarchar(1000) NULL,
        CONSTRAINT [PK_QuoteRequests] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127153823_InitialQuoteRequests'
)
BEGIN
    CREATE INDEX [IX_QuoteRequests_ReceivedAt] ON [QuoteRequests] ([ReceivedAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127153823_InitialQuoteRequests'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261127153823_InitialQuoteRequests', N'10.0.15');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    EXEC(N'
    DECLARE @badRooms int = (SELECT COUNT(*) FROM [QuoteRequests] WHERE [Bedrooms] NOT BETWEEN 0 AND 9 OR [Bathrooms] NOT BETWEEN 1 AND 9);
    DECLARE @noContact int = (SELECT COUNT(*) FROM [QuoteRequests] WHERE [Phone] IS NULL AND [Email] IS NULL);
    DECLARE @tooMany int = CASE WHEN (SELECT COUNT(*) FROM [QuoteRequests]) > 99999999 THEN 1 ELSE 0 END;
    IF @badRooms + @noContact + @tooMany > 0
    BEGIN
        DECLARE @msg nvarchar(400) = CONCAT(N''MopBoss migration preflight failed: '', @badRooms,
            N'' row(s) with bedrooms/bathrooms out of range, '', @noContact,
            N'' row(s) without phone or email'', CASE WHEN @tooMany = 1 THEN N'', and too many rows for legacy references'' ELSE N'''' END,
            N''. Fix or remove those rows, then rerun. Nothing was changed.'');
        THROW 50001, @msg, 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    DROP INDEX [IX_QuoteRequests_ReceivedAt] ON [QuoteRequests];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    EXEC sp_rename N'[QuoteRequests].[ReceivedAt]', N'CreatedAtUtc', 'COLUMN';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    ALTER TABLE [QuoteRequests] ADD [UpdatedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME());
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    EXEC(N'UPDATE [QuoteRequests] SET [UpdatedAtUtc] = [CreatedAtUtc];');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    ALTER TABLE [QuoteRequests] ADD [IdempotencyKey] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    ALTER TABLE [QuoteRequests] ADD [PayloadHash] char(64) NOT NULL DEFAULT '';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    ALTER TABLE [QuoteRequests] ADD [Status] varchar(20) NOT NULL DEFAULT 'New';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    ALTER TABLE [QuoteRequests] ADD [Reference] varchar(12) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    EXEC(N'
    WITH numbered AS (
        SELECT [Reference], ROW_NUMBER() OVER (ORDER BY [CreatedAtUtc], [Id]) AS n
        FROM [QuoteRequests] WHERE [Reference] IS NULL)
    UPDATE numbered SET [Reference] = ''MB-L'' + RIGHT(''00000000'' + CAST(n AS varchar(8)), 8);');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    DECLARE @var nvarchar(max);
    SELECT @var = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[QuoteRequests]') AND [c].[name] = N'Reference');
    IF @var IS NOT NULL EXEC(N'ALTER TABLE [QuoteRequests] DROP CONSTRAINT ' + @var + ';');
    ALTER TABLE [QuoteRequests] ALTER COLUMN [Reference] varchar(12) NOT NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    CREATE TABLE [NotificationOutbox] (
        [Id] uniqueidentifier NOT NULL,
        [QuoteRequestId] uniqueidentifier NOT NULL,
        [Kind] varchar(40) NOT NULL,
        [Status] varchar(20) NOT NULL,
        [Attempts] int NOT NULL,
        [NextAttemptAtUtc] datetimeoffset NOT NULL,
        [LockedUntilUtc] datetimeoffset NULL,
        [LockToken] uniqueidentifier NULL,
        [SentAtUtc] datetimeoffset NULL,
        [LastError] nvarchar(200) NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL,
        [UpdatedAtUtc] datetimeoffset NOT NULL,
        [ConcurrencyStamp] uniqueidentifier NOT NULL,
        CONSTRAINT [PK_NotificationOutbox] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_NotificationOutbox_Attempts] CHECK ([Attempts] >= 0),
        CONSTRAINT [CK_NotificationOutbox_Status] CHECK ([Status] IN ('Pending','Sent','Failed')),
        CONSTRAINT [FK_NotificationOutbox_QuoteRequests_QuoteRequestId] FOREIGN KEY ([QuoteRequestId]) REFERENCES [QuoteRequests] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    EXEC(N'
    INSERT INTO [NotificationOutbox]
        ([Id], [QuoteRequestId], [Kind], [Status], [Attempts], [NextAttemptAtUtc], [SentAtUtc],
         [LastError], [CreatedAtUtc], [UpdatedAtUtc], [ConcurrencyStamp])
    SELECT NEWID(), q.[Id], ''QuoteReceived'',
           CASE WHEN q.[NotifiedAt] IS NULL THEN ''Pending'' ELSE ''Sent'' END,
           CASE WHEN q.[NotifiedAt] IS NULL THEN 0 ELSE 1 END,
           SYSUTCDATETIME(), q.[NotifiedAt],
           CASE WHEN q.[NotifiedAt] IS NULL AND q.[NotificationError] IS NOT NULL THEN ''Legacy'' ELSE NULL END,
           q.[CreatedAtUtc], SYSUTCDATETIME(), NEWID()
    FROM [QuoteRequests] q;');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    DECLARE @var1 nvarchar(max);
    SELECT @var1 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[QuoteRequests]') AND [c].[name] = N'NotificationError');
    IF @var1 IS NOT NULL EXEC(N'ALTER TABLE [QuoteRequests] DROP CONSTRAINT ' + @var1 + ';');
    ALTER TABLE [QuoteRequests] DROP COLUMN [NotificationError];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    DECLARE @var2 nvarchar(max);
    SELECT @var2 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[QuoteRequests]') AND [c].[name] = N'NotifiedAt');
    IF @var2 IS NOT NULL EXEC(N'ALTER TABLE [QuoteRequests] DROP CONSTRAINT ' + @var2 + ';');
    ALTER TABLE [QuoteRequests] DROP COLUMN [NotifiedAt];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    CREATE INDEX [IX_QuoteRequests_CreatedAtUtc] ON [QuoteRequests] ([CreatedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_QuoteRequests_IdempotencyKey] ON [QuoteRequests] ([IdempotencyKey]) WHERE [IdempotencyKey] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    CREATE INDEX [IX_QuoteRequests_PayloadHash_CreatedAtUtc] ON [QuoteRequests] ([PayloadHash], [CreatedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    CREATE UNIQUE INDEX [IX_QuoteRequests_Reference] ON [QuoteRequests] ([Reference]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    CREATE INDEX [IX_QuoteRequests_Status_CreatedAtUtc] ON [QuoteRequests] ([Status], [CreatedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    EXEC(N'ALTER TABLE [QuoteRequests] ADD CONSTRAINT [CK_QuoteRequests_Bathrooms] CHECK ([Bathrooms] BETWEEN 1 AND 9)');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    EXEC(N'ALTER TABLE [QuoteRequests] ADD CONSTRAINT [CK_QuoteRequests_Bedrooms] CHECK ([Bedrooms] BETWEEN 0 AND 9)');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    EXEC(N'ALTER TABLE [QuoteRequests] ADD CONSTRAINT [CK_QuoteRequests_ContactRoute] CHECK ([Phone] IS NOT NULL OR [Email] IS NOT NULL)');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    EXEC(N'ALTER TABLE [QuoteRequests] ADD CONSTRAINT [CK_QuoteRequests_Status] CHECK ([Status] IN (''New'',''Contacted'',''Quoted'',''Scheduled'',''Completed'',''Cancelled''))');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    CREATE UNIQUE INDEX [IX_NotificationOutbox_QuoteRequestId] ON [NotificationOutbox] ([QuoteRequestId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    CREATE INDEX [IX_NotificationOutbox_Status_NextAttemptAtUtc] ON [NotificationOutbox] ([Status], [NextAttemptAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127155840_QuoteLifecycleAndNotificationOutbox'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261127155840_QuoteLifecycleAndNotificationOutbox', N'10.0.15');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127171743_DurableIdempotencyKeys'
)
BEGIN
    CREATE TABLE [IdempotencyKeys] (
        [Key] uniqueidentifier NOT NULL,
        [QuoteRequestId] uniqueidentifier NOT NULL,
        [PayloadHash] char(64) NOT NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL,
        CONSTRAINT [PK_IdempotencyKeys] PRIMARY KEY ([Key]),
        CONSTRAINT [FK_IdempotencyKeys_QuoteRequests_QuoteRequestId] FOREIGN KEY ([QuoteRequestId]) REFERENCES [QuoteRequests] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127171743_DurableIdempotencyKeys'
)
BEGIN
    EXEC(N'INSERT INTO [IdempotencyKeys] ([Key], [QuoteRequestId], [PayloadHash], [CreatedAtUtc]) SELECT [IdempotencyKey], [Id], [PayloadHash], [CreatedAtUtc] FROM [QuoteRequests] WHERE [IdempotencyKey] IS NOT NULL;');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127171743_DurableIdempotencyKeys'
)
BEGIN
    CREATE INDEX [IX_IdempotencyKeys_QuoteRequestId] ON [IdempotencyKeys] ([QuoteRequestId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127171743_DurableIdempotencyKeys'
)
BEGIN
    DROP INDEX [IX_QuoteRequests_IdempotencyKey] ON [QuoteRequests];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127171743_DurableIdempotencyKeys'
)
BEGIN
    DECLARE @var3 nvarchar(max);
    SELECT @var3 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[QuoteRequests]') AND [c].[name] = N'IdempotencyKey');
    IF @var3 IS NOT NULL EXEC(N'ALTER TABLE [QuoteRequests] DROP CONSTRAINT ' + @var3 + ';');
    ALTER TABLE [QuoteRequests] DROP COLUMN [IdempotencyKey];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127171743_DurableIdempotencyKeys'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261127171743_DurableIdempotencyKeys', N'10.0.15');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127172444_NotificationResolutionStatuses'
)
BEGIN
    ALTER TABLE [NotificationOutbox] DROP CONSTRAINT [CK_NotificationOutbox_Status];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127172444_NotificationResolutionStatuses'
)
BEGIN
    EXEC(N'ALTER TABLE [NotificationOutbox] ADD CONSTRAINT [CK_NotificationOutbox_Status] CHECK ([Status] IN (''Pending'',''Sent'',''Failed'',''HandledManually'',''Suppressed''))');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127172444_NotificationResolutionStatuses'
)
BEGIN
    EXEC(N'UPDATE [NotificationOutbox] SET [Status] = ''HandledManually'' WHERE [Status] = ''Failed'' AND [LastError] = ''HandledManually'';');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127172444_NotificationResolutionStatuses'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261127172444_NotificationResolutionStatuses', N'10.0.15');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    CREATE TABLE [AdminAuditEvents] (
        [Id] bigint NOT NULL IDENTITY,
        [OccurredAtUtc] datetimeoffset NOT NULL,
        [ActorUserId] uniqueidentifier NULL,
        [Action] varchar(60) NOT NULL,
        [TargetType] varchar(60) NULL,
        [TargetId] varchar(60) NULL,
        [Summary] nvarchar(400) NULL,
        [Succeeded] bit NOT NULL,
        [Network] varchar(45) NULL,
        CONSTRAINT [PK_AdminAuditEvents] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    CREATE TABLE [AspNetRoles] (
        [Id] uniqueidentifier NOT NULL,
        [Name] nvarchar(256) NULL,
        [NormalizedName] nvarchar(256) NULL,
        [ConcurrencyStamp] nvarchar(max) NULL,
        CONSTRAINT [PK_AspNetRoles] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    CREATE TABLE [AspNetUsers] (
        [Id] uniqueidentifier NOT NULL,
        [DisplayName] nvarchar(80) NOT NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL,
        [UserName] nvarchar(256) NULL,
        [NormalizedUserName] nvarchar(256) NULL,
        [Email] nvarchar(256) NULL,
        [NormalizedEmail] nvarchar(256) NULL,
        [EmailConfirmed] bit NOT NULL,
        [PasswordHash] nvarchar(max) NULL,
        [SecurityStamp] nvarchar(max) NULL,
        [ConcurrencyStamp] nvarchar(max) NULL,
        [PhoneNumber] nvarchar(max) NULL,
        [PhoneNumberConfirmed] bit NOT NULL,
        [TwoFactorEnabled] bit NOT NULL,
        [LockoutEnd] datetimeoffset NULL,
        [LockoutEnabled] bit NOT NULL,
        [AccessFailedCount] int NOT NULL,
        CONSTRAINT [PK_AspNetUsers] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    CREATE TABLE [DataProtectionKeys] (
        [Id] int NOT NULL IDENTITY,
        [FriendlyName] nvarchar(max) NULL,
        [Xml] nvarchar(max) NULL,
        CONSTRAINT [PK_DataProtectionKeys] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    CREATE TABLE [AspNetRoleClaims] (
        [Id] int NOT NULL IDENTITY,
        [RoleId] uniqueidentifier NOT NULL,
        [ClaimType] nvarchar(max) NULL,
        [ClaimValue] nvarchar(max) NULL,
        CONSTRAINT [PK_AspNetRoleClaims] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AspNetRoleClaims_AspNetRoles_RoleId] FOREIGN KEY ([RoleId]) REFERENCES [AspNetRoles] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    CREATE TABLE [AdminSessions] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL,
        [LastSeenAtUtc] datetimeoffset NOT NULL,
        [RevokedAtUtc] datetimeoffset NULL,
        [Device] nvarchar(80) NOT NULL,
        [Network] varchar(45) NULL,
        CONSTRAINT [PK_AdminSessions] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AdminSessions_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    CREATE TABLE [AspNetUserClaims] (
        [Id] int NOT NULL IDENTITY,
        [UserId] uniqueidentifier NOT NULL,
        [ClaimType] nvarchar(max) NULL,
        [ClaimValue] nvarchar(max) NULL,
        CONSTRAINT [PK_AspNetUserClaims] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AspNetUserClaims_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    CREATE TABLE [AspNetUserLogins] (
        [LoginProvider] nvarchar(450) NOT NULL,
        [ProviderKey] nvarchar(450) NOT NULL,
        [ProviderDisplayName] nvarchar(max) NULL,
        [UserId] uniqueidentifier NOT NULL,
        CONSTRAINT [PK_AspNetUserLogins] PRIMARY KEY ([LoginProvider], [ProviderKey]),
        CONSTRAINT [FK_AspNetUserLogins_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    CREATE TABLE [AspNetUserRoles] (
        [UserId] uniqueidentifier NOT NULL,
        [RoleId] uniqueidentifier NOT NULL,
        CONSTRAINT [PK_AspNetUserRoles] PRIMARY KEY ([UserId], [RoleId]),
        CONSTRAINT [FK_AspNetUserRoles_AspNetRoles_RoleId] FOREIGN KEY ([RoleId]) REFERENCES [AspNetRoles] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_AspNetUserRoles_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    CREATE TABLE [AspNetUserTokens] (
        [UserId] uniqueidentifier NOT NULL,
        [LoginProvider] nvarchar(450) NOT NULL,
        [Name] nvarchar(450) NOT NULL,
        [Value] nvarchar(max) NULL,
        CONSTRAINT [PK_AspNetUserTokens] PRIMARY KEY ([UserId], [LoginProvider], [Name]),
        CONSTRAINT [FK_AspNetUserTokens_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'ConcurrencyStamp', N'Name', N'NormalizedName') AND [object_id] = OBJECT_ID(N'[AspNetRoles]'))
        SET IDENTITY_INSERT [AspNetRoles] ON;
    EXEC(N'INSERT INTO [AspNetRoles] ([Id], [ConcurrencyStamp], [Name], [NormalizedName])
    VALUES (''8d4f6a52-1f0e-4c4b-9a55-0b1d3c7e2a01'', N''1f6c7a0e-owner'', N''Owner'', N''OWNER''),
    (''8d4f6a52-1f0e-4c4b-9a55-0b1d3c7e2a02'', N''1f6c7a0e-staff'', N''Staff'', N''STAFF'')');
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'ConcurrencyStamp', N'Name', N'NormalizedName') AND [object_id] = OBJECT_ID(N'[AspNetRoles]'))
        SET IDENTITY_INSERT [AspNetRoles] OFF;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    CREATE INDEX [IX_AdminAuditEvents_ActorUserId_Id] ON [AdminAuditEvents] ([ActorUserId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    CREATE INDEX [IX_AdminAuditEvents_OccurredAtUtc] ON [AdminAuditEvents] ([OccurredAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    CREATE INDEX [IX_AdminAuditEvents_TargetType_TargetId] ON [AdminAuditEvents] ([TargetType], [TargetId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    CREATE INDEX [IX_AdminSessions_UserId_RevokedAtUtc] ON [AdminSessions] ([UserId], [RevokedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    CREATE INDEX [IX_AspNetRoleClaims_RoleId] ON [AspNetRoleClaims] ([RoleId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [RoleNameIndex] ON [AspNetRoles] ([NormalizedName]) WHERE [NormalizedName] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    CREATE INDEX [IX_AspNetUserClaims_UserId] ON [AspNetUserClaims] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    CREATE INDEX [IX_AspNetUserLogins_UserId] ON [AspNetUserLogins] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    CREATE INDEX [IX_AspNetUserRoles_RoleId] ON [AspNetUserRoles] ([RoleId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    CREATE INDEX [EmailIndex] ON [AspNetUsers] ([NormalizedEmail]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UserNameIndex] ON [AspNetUsers] ([NormalizedUserName]) WHERE [NormalizedUserName] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127204806_CommandCenterIdentity'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261127204806_CommandCenterIdentity', N'10.0.15');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127211932_QuoteManagement'
)
BEGIN
    ALTER TABLE [QuoteRequests] ADD [CancelReason] nvarchar(200) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127211932_QuoteManagement'
)
BEGIN
    ALTER TABLE [QuoteRequests] ADD [FollowUpDueUtc] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127211932_QuoteManagement'
)
BEGIN
    ALTER TABLE [QuoteRequests] ADD [QuotedPrice] decimal(10,2) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127211932_QuoteManagement'
)
BEGIN
    ALTER TABLE [QuoteRequests] ADD [RowVersion] rowversion NOT NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127211932_QuoteManagement'
)
BEGIN
    ALTER TABLE [QuoteRequests] ADD [ScheduledForUtc] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127211932_QuoteManagement'
)
BEGIN
    CREATE TABLE [QuoteActivity] (
        [Id] bigint NOT NULL IDENTITY,
        [QuoteRequestId] uniqueidentifier NOT NULL,
        [Kind] varchar(20) NOT NULL,
        [FromStatus] varchar(20) NULL,
        [ToStatus] varchar(20) NULL,
        [Text] nvarchar(2000) NULL,
        [Amount] decimal(10,2) NULL,
        [ActorUserId] uniqueidentifier NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL,
        CONSTRAINT [PK_QuoteActivity] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_QuoteActivity_Amount] CHECK ([Amount] IS NULL OR [Amount] >= 0),
        CONSTRAINT [FK_QuoteActivity_QuoteRequests_QuoteRequestId] FOREIGN KEY ([QuoteRequestId]) REFERENCES [QuoteRequests] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127211932_QuoteManagement'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_QuoteRequests_FollowUpDueUtc] ON [QuoteRequests] ([FollowUpDueUtc]) WHERE [FollowUpDueUtc] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127211932_QuoteManagement'
)
BEGIN
    CREATE INDEX [IX_QuoteActivity_CreatedAtUtc] ON [QuoteActivity] ([CreatedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127211932_QuoteManagement'
)
BEGIN
    CREATE INDEX [IX_QuoteActivity_QuoteRequestId_Id] ON [QuoteActivity] ([QuoteRequestId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127211932_QuoteManagement'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261127211932_QuoteManagement', N'10.0.15');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127213837_WebsiteContent'
)
BEGIN
    CREATE TABLE [ContentRevisions] (
        [Id] bigint NOT NULL IDENTITY,
        [DocumentKey] varchar(40) NOT NULL,
        [Version] int NOT NULL,
        [State] varchar(12) NOT NULL,
        [BodyJson] nvarchar(max) NOT NULL,
        [BasedOnVersion] int NULL,
        [CreatedBy] uniqueidentifier NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL,
        [UpdatedBy] uniqueidentifier NULL,
        [UpdatedAtUtc] datetimeoffset NOT NULL,
        [PublishedBy] uniqueidentifier NULL,
        [PublishedAtUtc] datetimeoffset NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_ContentRevisions] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127213837_WebsiteContent'
)
BEGIN
    CREATE UNIQUE INDEX [IX_ContentRevisions_DocumentKey_Version] ON [ContentRevisions] ([DocumentKey], [Version]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127213837_WebsiteContent'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UX_ContentRevisions_Published] ON [ContentRevisions] ([DocumentKey]) WHERE [State] = ''Published''');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127213837_WebsiteContent'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261127213837_WebsiteContent', N'10.0.15');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127222048_ServiceKeys'
)
BEGIN
    ALTER TABLE [QuoteRequests] ADD [ServiceKey] varchar(40) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127222048_ServiceKeys'
)
BEGIN
    EXEC(N'UPDATE dbo.QuoteRequests SET ServiceKey = CASE Service
        WHEN N''Residential Cleaning'' THEN ''residential''
        WHEN N''Deep Cleaning'' THEN ''deep''
        WHEN N''Move-In / Move-Out'' THEN ''move-in-move-out''
        WHEN N''Recurring Housekeeping'' THEN ''recurring''
        WHEN N''Specialty Cleaning'' THEN ''specialty''
    END
    WHERE ServiceKey IS NULL;');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127222048_ServiceKeys'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261127222048_ServiceKeys', N'10.0.15');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127224146_MediaLibrary'
)
BEGIN
    CREATE TABLE [MediaAssets] (
        [Id] uniqueidentifier NOT NULL,
        [PublicId] varchar(22) NOT NULL,
        [FileName] nvarchar(120) NOT NULL,
        [Width] int NOT NULL,
        [Height] int NOT NULL,
        [Bytes] bigint NOT NULL,
        [Variants] varchar(40) NOT NULL,
        [AltText] nvarchar(200) NOT NULL,
        [PermissionConfirmed] bit NOT NULL,
        [PermissionConfirmedBy] uniqueidentifier NULL,
        [PermissionConfirmedAtUtc] datetimeoffset NULL,
        [CreatedBy] uniqueidentifier NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL,
        [UpdatedBy] uniqueidentifier NULL,
        [UpdatedAtUtc] datetimeoffset NOT NULL,
        [ArchivedAtUtc] datetimeoffset NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_MediaAssets] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127224146_MediaLibrary'
)
BEGIN
    CREATE INDEX [IX_MediaAssets_CreatedAtUtc] ON [MediaAssets] ([CreatedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127224146_MediaLibrary'
)
BEGIN
    CREATE UNIQUE INDEX [IX_MediaAssets_PublicId] ON [MediaAssets] ([PublicId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127224146_MediaLibrary'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261127224146_MediaLibrary', N'10.0.15');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128191417_SuperAdminRole'
)
BEGIN
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'ConcurrencyStamp', N'Name', N'NormalizedName') AND [object_id] = OBJECT_ID(N'[AspNetRoles]'))
        SET IDENTITY_INSERT [AspNetRoles] ON;
    EXEC(N'INSERT INTO [AspNetRoles] ([Id], [ConcurrencyStamp], [Name], [NormalizedName])
    VALUES (''8d4f6a52-1f0e-4c4b-9a55-0b1d3c7e2a03'', N''1f6c7a0e-superadmin'', N''SuperAdmin'', N''SUPERADMIN'')');
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'ConcurrencyStamp', N'Name', N'NormalizedName') AND [object_id] = OBJECT_ID(N'[AspNetRoles]'))
        SET IDENTITY_INSERT [AspNetRoles] OFF;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128191417_SuperAdminRole'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261128191417_SuperAdminRole', N'10.0.15');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202225343_ContactFirstInquiries'
)
BEGIN
    ALTER TABLE [QuoteRequests] DROP CONSTRAINT [CK_QuoteRequests_Status];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202225343_ContactFirstInquiries'
)
BEGIN
    DECLARE @var4 nvarchar(max);
    SELECT @var4 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[QuoteRequests]') AND [c].[name] = N'SquareFeet');
    IF @var4 IS NOT NULL EXEC(N'ALTER TABLE [QuoteRequests] DROP CONSTRAINT ' + @var4 + ';');
    ALTER TABLE [QuoteRequests] ALTER COLUMN [SquareFeet] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202225343_ContactFirstInquiries'
)
BEGIN
    DECLARE @var5 nvarchar(max);
    SELECT @var5 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[QuoteRequests]') AND [c].[name] = N'Property');
    IF @var5 IS NOT NULL EXEC(N'ALTER TABLE [QuoteRequests] DROP CONSTRAINT ' + @var5 + ';');
    ALTER TABLE [QuoteRequests] ALTER COLUMN [Property] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202225343_ContactFirstInquiries'
)
BEGIN
    DECLARE @var6 nvarchar(max);
    SELECT @var6 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[QuoteRequests]') AND [c].[name] = N'Frequency');
    IF @var6 IS NOT NULL EXEC(N'ALTER TABLE [QuoteRequests] DROP CONSTRAINT ' + @var6 + ';');
    ALTER TABLE [QuoteRequests] ALTER COLUMN [Frequency] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202225343_ContactFirstInquiries'
)
BEGIN
    DECLARE @var7 nvarchar(max);
    SELECT @var7 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[QuoteRequests]') AND [c].[name] = N'Bedrooms');
    IF @var7 IS NOT NULL EXEC(N'ALTER TABLE [QuoteRequests] DROP CONSTRAINT ' + @var7 + ';');
    ALTER TABLE [QuoteRequests] ALTER COLUMN [Bedrooms] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202225343_ContactFirstInquiries'
)
BEGIN
    DECLARE @var8 nvarchar(max);
    SELECT @var8 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[QuoteRequests]') AND [c].[name] = N'Bathrooms');
    IF @var8 IS NOT NULL EXEC(N'ALTER TABLE [QuoteRequests] DROP CONSTRAINT ' + @var8 + ';');
    ALTER TABLE [QuoteRequests] ALTER COLUMN [Bathrooms] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202225343_ContactFirstInquiries'
)
BEGIN
    ALTER TABLE [QuoteRequests] ADD [AppointmentDetails] nvarchar(500) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202225343_ContactFirstInquiries'
)
BEGIN
    ALTER TABLE [QuoteRequests] ADD [InspectionNotes] nvarchar(2000) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202225343_ContactFirstInquiries'
)
BEGIN
    ALTER TABLE [QuoteRequests] ADD [Location] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202225343_ContactFirstInquiries'
)
BEGIN
    ALTER TABLE [QuoteRequests] ADD [PreferredContact] varchar(10) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202225343_ContactFirstInquiries'
)
BEGIN
    ALTER TABLE [QuoteRequests] ADD [PropertyAddress] nvarchar(300) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202225343_ContactFirstInquiries'
)
BEGIN
    ALTER TABLE [QuoteRequests] ADD [WalkthroughAtUtc] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202225343_ContactFirstInquiries'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_QuoteRequests_WalkthroughAtUtc] ON [QuoteRequests] ([WalkthroughAtUtc]) WHERE [WalkthroughAtUtc] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202225343_ContactFirstInquiries'
)
BEGIN
    EXEC(N'ALTER TABLE [QuoteRequests] ADD CONSTRAINT [CK_QuoteRequests_PreferredContact] CHECK ([PreferredContact] IS NULL OR [PreferredContact] IN (''Call'',''Text'',''Email''))');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202225343_ContactFirstInquiries'
)
BEGIN
    EXEC(N'ALTER TABLE [QuoteRequests] ADD CONSTRAINT [CK_QuoteRequests_Status] CHECK ([Status] IN (''New'',''Contacted'',''WalkthroughScheduled'',''WalkthroughCompleted'',''Quoted'',''Scheduled'',''Completed'',''Cancelled''))');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202225343_ContactFirstInquiries'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261202225343_ContactFirstInquiries', N'10.0.15');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210192306_JobApplications'
)
BEGIN
    CREATE TABLE [JobApplications] (
        [Id] uniqueidentifier NOT NULL,
        [Reference] varchar(12) NOT NULL,
        [IdempotencyKey] uniqueidentifier NOT NULL,
        [PayloadHash] char(64) NOT NULL,
        [Status] varchar(20) NOT NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL,
        [UpdatedAtUtc] datetimeoffset NOT NULL,
        [Name] nvarchar(120) NOT NULL,
        [Phone] nvarchar(40) NOT NULL,
        [Email] nvarchar(254) NULL,
        [PreferredContact] varchar(10) NOT NULL,
        [Location] nvarchar(100) NOT NULL,
        [Availability] nvarchar(100) NOT NULL,
        [Experience] nvarchar(100) NOT NULL,
        [HasTransportation] bit NOT NULL,
        [About] nvarchar(2000) NOT NULL,
        [EmailStatus] varchar(20) NOT NULL,
        [EmailAttempts] int NOT NULL,
        [NextEmailAtUtc] datetimeoffset NOT NULL,
        [EmailLockedUntilUtc] datetimeoffset NULL,
        [EmailSentAtUtc] datetimeoffset NULL,
        [EmailError] varchar(200) NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_JobApplications] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_JobApplications_PreferredContact] CHECK ([PreferredContact] IN ('Call','Text','Email')),
        CONSTRAINT [CK_JobApplications_Status] CHECK ([Status] IN ('New','Contacted','Hired','NotAFit'))
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210192306_JobApplications'
)
BEGIN
    CREATE INDEX [IX_JobApplications_CreatedAtUtc] ON [JobApplications] ([CreatedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210192306_JobApplications'
)
BEGIN
    CREATE INDEX [IX_JobApplications_EmailStatus_NextEmailAtUtc] ON [JobApplications] ([EmailStatus], [NextEmailAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210192306_JobApplications'
)
BEGIN
    CREATE UNIQUE INDEX [IX_JobApplications_IdempotencyKey] ON [JobApplications] ([IdempotencyKey]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210192306_JobApplications'
)
BEGIN
    CREATE INDEX [IX_JobApplications_PayloadHash_CreatedAtUtc] ON [JobApplications] ([PayloadHash], [CreatedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210192306_JobApplications'
)
BEGIN
    CREATE UNIQUE INDEX [IX_JobApplications_Reference] ON [JobApplications] ([Reference]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210192306_JobApplications'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261210192306_JobApplications', N'10.0.15');
END;

COMMIT;
GO

