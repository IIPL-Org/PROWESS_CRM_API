-- =====================================================================================
-- Script Name: RoleMaster_Setup.sql
-- Description: Creates dbo.RoleMaster table, seeds standard roles, links dbo.UserMaster.RoleId,
--              and migrates dbo.MenuMaster.AllowedRoles strings to AllowedRoleIds.
-- Execution:   Run in SSMS against your database (TESTPayroll_CRM)
-- =====================================================================================

-- -------------------------------------------------------------------------------------
-- 1. Create [dbo].[RoleMaster] Table
-- -------------------------------------------------------------------------------------
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[RoleMaster]') AND type IN (N'U'))
BEGIN
    CREATE TABLE [dbo].[RoleMaster] (
        [RoleId]      INT IDENTITY(1,1) NOT NULL,
        [RoleCode]    NVARCHAR(50)  NOT NULL,
        [RoleName]    NVARCHAR(100) NOT NULL,
        [Description] NVARCHAR(255) NULL,
        [BadgeColor]  NVARCHAR(30)  NULL CONSTRAINT DF_RoleMaster_BadgeColor DEFAULT ('badge-indigo'),
        [IsActive]    BIT           NOT NULL CONSTRAINT DF_RoleMaster_IsActive DEFAULT (1),
        [CreatedAt]   DATETIME      NOT NULL CONSTRAINT DF_RoleMaster_CreatedAt DEFAULT (GETUTCDATE()),
        CONSTRAINT [PK_RoleMaster] PRIMARY KEY CLUSTERED ([RoleId] ASC),
        CONSTRAINT [UQ_RoleMaster_RoleCode] UNIQUE ([RoleCode]),
        CONSTRAINT [UQ_RoleMaster_RoleName] UNIQUE ([RoleName])
    );
    PRINT 'Created table [dbo].[RoleMaster].';
END
ELSE
BEGIN
    PRINT 'Table [dbo].[RoleMaster] already exists.';
END
GO

-- -------------------------------------------------------------------------------------
-- 2. Seed Standard Roles
-- -------------------------------------------------------------------------------------
MERGE INTO [dbo].[RoleMaster] AS target
USING (VALUES
    ('ADMIN',     'Admin',       'Full system, user management, and client registration (Part 1 & Part 2) access', 'badge-purple',  1),
    ('SALES',     'CRM / Sales', 'Client registration Part 1 (Basic, Statutory, Contacts, Branches, Subscriptions)', 'badge-info',    1),
    ('ACCOUNTS',  'Accounts',    'Client registration Part 1 (Commercial & Accounts, Subscriptions)',               'badge-warning', 1),
    ('TECHNICAL', 'Technical',   'Client registration Part 2 (Technical setup, deployment & final activation)',    'badge-indigo',  1),
    ('SUPPORT',   'Support',     'Customer support, ticketing, and read-only technical view',                      'badge-success', 1),
    ('HR',        'HR',          'HR Specialist - HRMS & workforce operations',                                   'badge-info',    1),
    ('MANAGER',   'Manager',     'Payroll & operations manager',                                                  'badge-warning', 1),
    ('USER',      'User',        'Standard user with basic read access',                                          'badge-indigo',  1)
) AS source ([RoleCode], [RoleName], [Description], [BadgeColor], [IsActive])
ON target.[RoleCode] = source.[RoleCode]
WHEN MATCHED THEN
    UPDATE SET
        target.[RoleName]    = source.[RoleName],
        target.[Description] = source.[Description],
        target.[BadgeColor]  = source.[BadgeColor],
        target.[IsActive]    = source.[IsActive]
WHEN NOT MATCHED THEN
    INSERT ([RoleCode], [RoleName], [Description], [BadgeColor], [IsActive])
    VALUES (source.[RoleCode], source.[RoleName], source.[Description], source.[BadgeColor], source.[IsActive]);

PRINT 'Seeded standard roles into [dbo].[RoleMaster].';
GO

-- -------------------------------------------------------------------------------------
-- 3. Add [RoleId] to [dbo].[UserMaster] and backfill from [Role] string
-- -------------------------------------------------------------------------------------
IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[UserMaster]') AND type IN (N'U'))
BEGIN
    IF COL_LENGTH('dbo.UserMaster', 'RoleId') IS NULL
    BEGIN
        ALTER TABLE [dbo].[UserMaster] ADD [RoleId] INT NULL;
        PRINT 'Added column [RoleId] to [dbo].[UserMaster].';
    END
END
GO

IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[UserMaster]') AND type IN (N'U'))
   AND COL_LENGTH('dbo.UserMaster', 'RoleId') IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE name = N'FK_UserMaster_RoleMaster')
    BEGIN
        ALTER TABLE [dbo].[UserMaster] WITH CHECK
        ADD CONSTRAINT [FK_UserMaster_RoleMaster] FOREIGN KEY ([RoleId]) REFERENCES [dbo].[RoleMaster]([RoleId]);
        PRINT 'Added foreign key [FK_UserMaster_RoleMaster].';
    END

    -- Backfill RoleId for existing users based on Role string
    UPDATE u
    SET u.[RoleId] = r.[RoleId]
    FROM [dbo].[UserMaster] u
    INNER JOIN [dbo].[RoleMaster] r
        ON LOWER(LTRIM(RTRIM(u.[Role]))) = LOWER(r.[RoleName])
        OR LOWER(LTRIM(RTRIM(u.[Role]))) = LOWER(r.[RoleCode])
        OR (LOWER(LTRIM(RTRIM(u.[Role]))) IN ('administrator') AND r.[RoleCode] = 'ADMIN')
        OR (LOWER(LTRIM(RTRIM(u.[Role]))) IN ('hr specialist') AND r.[RoleCode] = 'HR')
        OR (LOWER(LTRIM(RTRIM(u.[Role]))) IN ('sales', 'crm') AND r.[RoleCode] = 'SALES')
        OR (LOWER(LTRIM(RTRIM(u.[Role]))) IN ('tech') AND r.[RoleCode] = 'TECHNICAL')
    WHERE u.[RoleId] IS NULL;

    -- Default any remaining unmatched users to USER role
    UPDATE u
    SET u.[RoleId] = (SELECT TOP 1 [RoleId] FROM [dbo].[RoleMaster] WHERE [RoleCode] = 'USER')
    FROM [dbo].[UserMaster] u
    WHERE u.[RoleId] IS NULL;

    PRINT 'Backfilled [RoleId] on [dbo].[UserMaster].';
END
GO

-- -------------------------------------------------------------------------------------
-- 4. Add [AllowedRoleIds] to [dbo].[MenuMaster] and backfill from [AllowedRoles]
-- -------------------------------------------------------------------------------------
IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[MenuMaster]') AND type IN (N'U'))
BEGIN
    IF COL_LENGTH('dbo.MenuMaster', 'AllowedRoleIds') IS NULL
    BEGIN
        ALTER TABLE [dbo].[MenuMaster] ADD [AllowedRoleIds] NVARCHAR(200) NULL;
        PRINT 'Added column [AllowedRoleIds] to [dbo].[MenuMaster].';
    END
END
GO

IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[MenuMaster]') AND type IN (N'U'))
   AND COL_LENGTH('dbo.MenuMaster', 'AllowedRoleIds') IS NOT NULL
BEGIN
    DECLARE @AllRoleIds       NVARCHAR(200);
    DECLARE @AdminOnlyIds     NVARCHAR(200);
    DECLARE @AdminMgmtIds     NVARCHAR(200);
    DECLARE @AccountsErpIds   NVARCHAR(200);
    DECLARE @TechnicalIds     NVARCHAR(200);
    DECLARE @HrRoleIds        NVARCHAR(200);
    DECLARE @SupportTicketIds NVARCHAR(200);

    SELECT @AllRoleIds = STRING_AGG(CAST(RoleId AS NVARCHAR(20)), ',') WITHIN GROUP (ORDER BY RoleId)
    FROM [dbo].[RoleMaster] WHERE IsActive = 1;

    SELECT @AdminOnlyIds = STRING_AGG(CAST(RoleId AS NVARCHAR(20)), ',') WITHIN GROUP (ORDER BY RoleId)
    FROM [dbo].[RoleMaster] WHERE RoleCode IN ('ADMIN') AND IsActive = 1;

    SELECT @AdminMgmtIds = STRING_AGG(CAST(RoleId AS NVARCHAR(20)), ',') WITHIN GROUP (ORDER BY RoleId)
    FROM [dbo].[RoleMaster] WHERE RoleCode IN ('ADMIN', 'MANAGER') AND IsActive = 1;

    SELECT @AccountsErpIds = STRING_AGG(CAST(RoleId AS NVARCHAR(20)), ',') WITHIN GROUP (ORDER BY RoleId)
    FROM [dbo].[RoleMaster] WHERE RoleCode IN ('ADMIN', 'ACCOUNTS', 'MANAGER') AND IsActive = 1;

    SELECT @TechnicalIds = STRING_AGG(CAST(RoleId AS NVARCHAR(20)), ',') WITHIN GROUP (ORDER BY RoleId)
    FROM [dbo].[RoleMaster] WHERE RoleCode IN ('ADMIN', 'TECHNICAL', 'MANAGER') AND IsActive = 1;

    SELECT @HrRoleIds = STRING_AGG(CAST(RoleId AS NVARCHAR(20)), ',') WITHIN GROUP (ORDER BY RoleId)
    FROM [dbo].[RoleMaster] WHERE RoleCode IN ('ADMIN', 'HR', 'MANAGER') AND IsActive = 1;

    SELECT @SupportTicketIds = STRING_AGG(CAST(RoleId AS NVARCHAR(20)), ',') WITHIN GROUP (ORDER BY RoleId)
    FROM [dbo].[RoleMaster] WHERE RoleCode IN ('ADMIN', 'SUPPORT', 'TECHNICAL', 'USER') AND IsActive = 1;

    -- 1) Common workspace & Client Register routes: accessible to all active roles
    UPDATE [dbo].[MenuMaster]
    SET [AllowedRoleIds] = @AllRoleIds
    WHERE MenuPath IN ('/dashboard', '/clients', '/client-register', '/client-employees');

    -- 2) User Management: Admin only
    UPDATE [dbo].[MenuMaster]
    SET [AllowedRoleIds] = @AdminOnlyIds
    WHERE MenuPath IN ('/users');

    -- 3) Admin Overview & Settings: Admin + Manager
    UPDATE [dbo].[MenuMaster]
    SET [AllowedRoleIds] = @AdminMgmtIds
    WHERE MenuPath IN ('/admin', '/settings');

    -- 4) Accounts / Payroll / ERP: Admin + Accounts + Manager
    UPDATE [dbo].[MenuMaster]
    SET [AllowedRoleIds] = @AccountsErpIds
    WHERE MenuPath IN ('/payroll', '/reports', '/salary-slips', '/erp');

    -- 5) Technical / Module Setup / API-Only Access: Admin + Technical + Manager
    UPDATE [dbo].[MenuMaster]
    SET [AllowedRoleIds] = @TechnicalIds
    WHERE MenuPath IN (
        '/client-modules', '/client-es-modules', '/prowess-modules',
        '/api-only-access', '/api-only-access/api-master', '/api-only-access/api-customer-mapping',
        '/api-only-access/api-error-logs', '/api-only-access/api-usage'
    );

    -- 6) HR / Workforce routes: Admin + HR + Manager
    UPDATE [dbo].[MenuMaster]
    SET [AllowedRoleIds] = @HrRoleIds
    WHERE MenuPath IN ('/employees', '/attendance', '/shifts', '/leaves');

    -- 7) Support & Ticketing routes: Admin + Support + Technical + User
    UPDATE [dbo].[MenuMaster]
    SET [AllowedRoleIds] = @SupportTicketIds
    WHERE MenuPath IN ('/tickets', '/support');

    -- 8) Fallback for any remaining menus: resolve AllowedRoles names against RoleMaster
    UPDATE m
    SET m.[AllowedRoleIds] = resolved.[RoleIds]
    FROM [dbo].[MenuMaster] m
    CROSS APPLY (
        SELECT STRING_AGG(CAST(r.[RoleId] AS NVARCHAR(20)), ',') WITHIN GROUP (ORDER BY r.[RoleId]) AS [RoleIds]
        FROM (
            SELECT DISTINCT r2.[RoleId]
            FROM STRING_SPLIT(ISNULL(m.[AllowedRoles], ''), ',') s
            INNER JOIN [dbo].[RoleMaster] r2
                ON LOWER(LTRIM(RTRIM(s.[value]))) = LOWER(r2.[RoleName])
                OR LOWER(LTRIM(RTRIM(s.[value]))) = LOWER(r2.[RoleCode])
                OR (LOWER(LTRIM(RTRIM(s.[value]))) IN ('administrator') AND r2.[RoleCode] = 'ADMIN')
                OR (LOWER(LTRIM(RTRIM(s.[value]))) IN ('hr specialist') AND r2.[RoleCode] = 'HR')
                OR (LOWER(LTRIM(RTRIM(s.[value]))) IN ('sales', 'crm') AND r2.[RoleCode] = 'SALES')
                OR (LOWER(LTRIM(RTRIM(s.[value]))) IN ('tech') AND r2.[RoleCode] = 'TECHNICAL')
        ) r
    ) resolved
    WHERE (m.[AllowedRoleIds] IS NULL OR LTRIM(RTRIM(m.[AllowedRoleIds])) = '')
      AND resolved.[RoleIds] IS NOT NULL;

    PRINT 'Populated [AllowedRoleIds] on [dbo].[MenuMaster] as per RoleMaster roles.';
END
GO

-- -------------------------------------------------------------------------------------
-- 5. Create [dbo].[User_Roles] Multi-Role Mapping Table & Backfill from UserMaster
-- -------------------------------------------------------------------------------------
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[User_Roles]') AND type IN (N'U'))
BEGIN
    CREATE TABLE [dbo].[User_Roles] (
        [UserId]       INT      NOT NULL,
        [RoleId]       INT      NOT NULL,
        [IsPrimary]    BIT      NOT NULL CONSTRAINT DF_User_Roles_IsPrimary DEFAULT (0),
        [AssignedDate] DATETIME NOT NULL CONSTRAINT DF_User_Roles_AssignedDate DEFAULT (GETUTCDATE()),
        CONSTRAINT [PK_User_Roles] PRIMARY KEY CLUSTERED ([UserId] ASC, [RoleId] ASC),
        CONSTRAINT [FK_User_Roles_RoleMaster] FOREIGN KEY ([RoleId]) REFERENCES [dbo].[RoleMaster]([RoleId]) ON DELETE CASCADE
    );
    PRINT 'Created table [dbo].[User_Roles].';
END
GO

IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[User_Roles]') AND type IN (N'U'))
   AND EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[UserMaster]') AND type IN (N'U'))
   AND COL_LENGTH('dbo.UserMaster', 'RoleId') IS NOT NULL
BEGIN
    INSERT INTO [dbo].[User_Roles] ([UserId], [RoleId], [IsPrimary])
    SELECT u.[UserId], u.[RoleId], 1
    FROM [dbo].[UserMaster] u
    WHERE u.[RoleId] IS NOT NULL
      AND NOT EXISTS (
          SELECT 1 FROM [dbo].[User_Roles] ur
          WHERE ur.[UserId] = u.[UserId] AND ur.[RoleId] = u.[RoleId]
      );
    PRINT 'Backfilled [dbo].[User_Roles] from [dbo].[UserMaster].RoleId.';
END
GO
