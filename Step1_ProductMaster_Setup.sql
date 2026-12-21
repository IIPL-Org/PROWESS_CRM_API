-- =====================================================================================
-- Script Name: Step1_ProductMaster_Setup.sql
-- Description: Step 1 of Products & Subscriptions:
--              1. Extends dbo.Product_Master with permanent Product_Identifier, Category,
--                 Product_Type, Is_Standalone, Is_Suite_App, App_Identifier, Current_Version.
--              2. Creates dbo.Platform_Audit_Log for immutable before/after audit trails.
--              3. Seeds the 6 sellable products (BST-001, ERP-001, CRM-001, SRV-001, PLN-001, HRM-001).
--              4. Seeds '/products-master' in dbo.MenuMaster under ADMIN suite.
-- Execution:   Run in SSMS against TESTPayroll_CRM
-- =====================================================================================

SET NOCOUNT ON;
GO

-- -------------------------------------------------------------------------------------
-- 1. Extend [dbo].[Product_Master]
-- -------------------------------------------------------------------------------------
IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Product_Master]') AND type IN (N'U'))
BEGIN
    IF COL_LENGTH('dbo.Product_Master', 'Product_Identifier') IS NULL
        ALTER TABLE [dbo].[Product_Master] ADD [Product_Identifier] NVARCHAR(30) NULL;

    IF COL_LENGTH('dbo.Product_Master', 'Category') IS NULL
        ALTER TABLE [dbo].[Product_Master] ADD [Category] NVARCHAR(80) NULL;

    IF COL_LENGTH('dbo.Product_Master', 'Product_Type') IS NULL
        ALTER TABLE [dbo].[Product_Master] ADD [Product_Type] NVARCHAR(80) NULL;

    IF COL_LENGTH('dbo.Product_Master', 'Is_Standalone') IS NULL
        ALTER TABLE [dbo].[Product_Master] ADD [Is_Standalone] BIT NOT NULL CONSTRAINT [DF_Product_Master_Is_Standalone] DEFAULT (1);

    IF COL_LENGTH('dbo.Product_Master', 'Is_Suite_App') IS NULL
        ALTER TABLE [dbo].[Product_Master] ADD [Is_Suite_App] BIT NOT NULL CONSTRAINT [DF_Product_Master_Is_Suite_App] DEFAULT (1);

    IF COL_LENGTH('dbo.Product_Master', 'App_Identifier') IS NULL
        ALTER TABLE [dbo].[Product_Master] ADD [App_Identifier] NVARCHAR(150) NULL;

    IF COL_LENGTH('dbo.Product_Master', 'Current_Version') IS NULL
        ALTER TABLE [dbo].[Product_Master] ADD [Current_Version] NVARCHAR(30) NULL;

    IF COL_LENGTH('dbo.Product_Master', 'Updated_Date') IS NULL
        ALTER TABLE [dbo].[Product_Master] ADD [Updated_Date] DATETIME NULL;

    IF COL_LENGTH('dbo.Product_Master', 'Updated_By') IS NULL
        ALTER TABLE [dbo].[Product_Master] ADD [Updated_By] INT NULL;

    PRINT 'Extended [dbo].[Product_Master] columns.';
END
GO

-- Unique filtered index on Product_Identifier
IF EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[dbo].[Product_Master]') AND name = N'Product_Identifier')
   AND NOT EXISTS (SELECT * FROM sys.indexes WHERE name = N'UX_Product_Master_Identifier' AND object_id = OBJECT_ID(N'[dbo].[Product_Master]'))
BEGIN
    CREATE UNIQUE NONCLUSTERED INDEX [UX_Product_Master_Identifier]
    ON [dbo].[Product_Master] ([Product_Identifier])
    WHERE [Product_Identifier] IS NOT NULL;
    PRINT 'Created unique index [UX_Product_Master_Identifier].';
END
GO

-- -------------------------------------------------------------------------------------
-- 2. Seed / Update the 6 Official Sellable Products
-- -------------------------------------------------------------------------------------
IF EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[dbo].[Product_Master]') AND name = N'Product_Identifier')
BEGIN
    MERGE INTO [dbo].[Product_Master] AS target
    USING (VALUES
        ('BST',          'BST-001', 'Prowess Business Suite', 'Umbrella Suite',   'Umbrella application', 0, 1, 'in.prowess.businesssuite', '2.0.0', 'Umbrella mobile launcher for all entitled Prowess products', 'MdApps',          '#0f172a', 1, 1, 1),
        ('ERP',          'ERP-001', 'Prowess ERP',            'Core ERP',         'Standalone product',   1, 1, 'in.prowess.erp',           '6.4.2', 'Core Enterprise Resource Planning, Accounts & Operations',   'MdPayments',      '#7c3aed', 2, 1, 1),
        ('ERP_CRM',      'CRM-001', 'Prowess CRM',            'CRM & Sales',      'Standalone product',   1, 1, 'in.prowess.crm',           '3.8.0', 'Customer Relationship Management & Sales Pipeline',          'MdTrendingUp',    '#2563eb', 3, 1, 1),
        ('ERP_SERVICES', 'SRV-001', 'Prowess Service',        'Field Service',    'Standalone product',   1, 1, 'in.prowess.service',       '1.2.0', 'Service Tickets, AMC & Field Operations',                    'MdBuild',         '#0d9488', 4, 1, 1),
        ('ERP_PLANNING', 'PLN-001', 'Prowess Planning',       'Planning',         'Standalone product',   1, 1, 'in.prowess.planning',      '1.0.4', 'Production & Resource Planning',                             'MdCalendarMonth', '#d97706', 5, 1, 1),
        ('HRMS',         'HRM-001', 'Prowess HRMS',           'HRMS & Payroll',   'Standalone product',   1, 1, 'in.prowess.hrms',          '2.4.0', 'Human Resource Management, Workforce Ops & Payroll',         'MdPeople',        '#059669', 6, 1, 1)
    ) AS src (
        [Product_Code], [Product_Identifier], [Product_Name], [Category], [Product_Type],
        [Is_Standalone], [Is_Suite_App], [App_Identifier], [Current_Version],
        [Description], [Icon_Name], [Theme_Color], [Sort_Order], [Is_Active], [Is_Sellable]
    )
    ON UPPER(target.[Product_Code]) = UPPER(src.[Product_Code])
    WHEN MATCHED THEN
        UPDATE SET
            target.[Product_Identifier] = COALESCE(target.[Product_Identifier], src.[Product_Identifier]),
            target.[Product_Name]       = src.[Product_Name],
            target.[Category]           = COALESCE(target.[Category], src.[Category]),
            target.[Product_Type]       = COALESCE(target.[Product_Type], src.[Product_Type]),
            target.[Is_Standalone]      = src.[Is_Standalone],
            target.[Is_Suite_App]       = src.[Is_Suite_App],
            target.[App_Identifier]     = COALESCE(target.[App_Identifier], src.[App_Identifier]),
            target.[Current_Version]    = COALESCE(target.[Current_Version], src.[Current_Version]),
            target.[Is_Sellable]        = src.[Is_Sellable]
    WHEN NOT MATCHED THEN
        INSERT (
            [Product_Code], [Product_Identifier], [Product_Name], [Category], [Product_Type],
            [Is_Standalone], [Is_Suite_App], [App_Identifier], [Current_Version],
            [Description], [Icon_Name], [Theme_Color], [Sort_Order], [Is_Active], [Is_Sellable]
        )
        VALUES (
            src.[Product_Code], src.[Product_Identifier], src.[Product_Name], src.[Category], src.[Product_Type],
            src.[Is_Standalone], src.[Is_Suite_App], src.[App_Identifier], src.[Current_Version],
            src.[Description], src.[Icon_Name], src.[Theme_Color], src.[Sort_Order], src.[Is_Active], src.[Is_Sellable]
        );

    PRINT 'Seeded/updated 6 official sellable products in [dbo].[Product_Master].';

    -- Deactivate/hide any legacy or duplicate product codes (e.g. PAYROLL, PW_PAYROLL, ADMIN, CRM, TICKET, ESPORTAL)
    UPDATE [dbo].[Product_Master]
    SET [Is_Sellable] = 0,
        [Is_Active]   = 0
    WHERE UPPER([Product_Code]) IN ('ADMIN', 'CRM', 'TICKET', 'ESPORTAL', 'PAYROLL', 'PW_PAYROLL');
END
GO

-- -------------------------------------------------------------------------------------
-- 3. Create [dbo].[Platform_Audit_Log]
-- -------------------------------------------------------------------------------------
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Platform_Audit_Log]') AND type IN (N'U'))
BEGIN
    CREATE TABLE [dbo].[Platform_Audit_Log] (
        [Audit_Id]             BIGINT IDENTITY(1,1) NOT NULL,
        [Entity_Type]          NVARCHAR(80)         NOT NULL,
        [Entity_Id]            NVARCHAR(80)         NOT NULL,
        [Action]               NVARCHAR(50)         NOT NULL,
        [Before_Json]          NVARCHAR(MAX)        NULL,
        [After_Json]           NVARCHAR(MAX)        NULL,
        [Performed_By_User_Id] INT                  NULL,
        [Performed_By_Name]    NVARCHAR(120)        NULL,
        [Performed_At]         DATETIME             NOT NULL DEFAULT (GETUTCDATE()),
        CONSTRAINT [PK_Platform_Audit_Log] PRIMARY KEY CLUSTERED ([Audit_Id] ASC)
    );

    CREATE NONCLUSTERED INDEX [IX_Platform_Audit_Log_Entity]
    ON [dbo].[Platform_Audit_Log] ([Entity_Type], [Entity_Id], [Performed_At] DESC);

    PRINT 'Created table [dbo].[Platform_Audit_Log].';
END
GO

-- -------------------------------------------------------------------------------------
-- 4. Seed '/product-master' Menu in [dbo].[MenuMaster] under ADMIN Suite
-- -------------------------------------------------------------------------------------
IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[MenuMaster]') AND type IN (N'U'))
BEGIN
    IF NOT EXISTS (SELECT 1 FROM [dbo].[MenuMaster] WHERE [MenuPath] = '/product-master')
    BEGIN
        DECLARE @AdminMgmtRoleIds NVARCHAR(200) = NULL;
        IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[RoleMaster]') AND type IN (N'U'))
        BEGIN
            SELECT @AdminMgmtRoleIds = STRING_AGG(CAST(RoleId AS NVARCHAR(20)), ',') WITHIN GROUP (ORDER BY RoleId)
            FROM [dbo].[RoleMaster]
            WHERE IsActive = 1;
        END

        INSERT INTO [dbo].[MenuMaster] (
            [MenuName], [MenuLabel], [MenuPath], [MenuIcon], [ParentMenuId], [SortOrder],
            [AllowedRoles], [AllowedRoleIds], [IsActive], [CreatedAt], [Product_Code], [Is_Common]
        )
        VALUES (
            'ProductMaster', 'Product Master', '/product-master', 'MdInventory2', NULL, 25,
            'Admin,Manager,Sales,Technical,Support,Accounts,HR,User', @AdminMgmtRoleIds, 1, GETUTCDATE(), 'ADMIN', 0
        );
        PRINT 'Added /product-master menu to [dbo].[MenuMaster].';
    END
END
GO
