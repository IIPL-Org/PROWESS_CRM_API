-- =====================================================================================
-- Script Name: CrmSuite_Separation_Setup.sql
-- Description: Separates Prowess360 Internal Staff Suites (dbo.Crm_Suite_Master + dbo.User_Suites)
--              from Sellable Customer Products (dbo.Product_Master).
-- Execution:   Run in SSMS against your database (TESTPayroll_CRM)
-- =====================================================================================

SET NOCOUNT ON;
GO

-- -------------------------------------------------------------------------------------
-- 1. Create [dbo].[Crm_Suite_Master] for Prowess360 Internal Staff Access
-- -------------------------------------------------------------------------------------
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Crm_Suite_Master]') AND type IN (N'U'))
BEGIN
    CREATE TABLE [dbo].[Crm_Suite_Master] (
        [Suite_Id]     INT IDENTITY(1,1) NOT NULL,
        [Suite_Code]   NVARCHAR(50)      NOT NULL,
        [Suite_Name]   NVARCHAR(100)     NOT NULL,
        [Description]  NVARCHAR(255)     NULL,
        [Icon_Name]    NVARCHAR(50)      NOT NULL DEFAULT ('MdLayers'),
        [Theme_Color]  NVARCHAR(20)      NOT NULL DEFAULT ('#2563eb'),
        [Sort_Order]   INT               NOT NULL DEFAULT (0),
        [Is_Active]    BIT               NOT NULL DEFAULT (1),
        [Created_Date] DATETIME          NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_Crm_Suite_Master] PRIMARY KEY CLUSTERED ([Suite_Id] ASC),
        CONSTRAINT [UQ_Crm_Suite_Master_Code] UNIQUE ([Suite_Code])
    );
    PRINT 'Created table [dbo].[Crm_Suite_Master].';
END
ELSE
BEGIN
    PRINT 'Table [dbo].[Crm_Suite_Master] already exists.';
END
GO

-- -------------------------------------------------------------------------------------
-- 2. Seed the 4 Official Prowess360 Internal Suites
-- -------------------------------------------------------------------------------------
IF NOT EXISTS (SELECT 1 FROM [dbo].[Crm_Suite_Master])
BEGIN
    SET IDENTITY_INSERT [dbo].[Crm_Suite_Master] ON;

    INSERT INTO [dbo].[Crm_Suite_Master] ([Suite_Id], [Suite_Code], [Suite_Name], [Description], [Icon_Name], [Theme_Color], [Sort_Order], [Is_Active])
    VALUES
        (1, 'ADMIN',  'Admin Suit',           'Central Administration, Client Management & Licensing',          'MdAdminPanelSettings', '#2563eb', 1, 1),
        (2, 'HRMS',   'Prowess HRMS Connect', 'Human Resource Management, Workforce Ops & Payroll Processing',  'MdPeople',             '#059669', 2, 1),
        (3, 'ERP',    'Prowess ERP Connect',  'Enterprise Resource Planning, Accounts & Business Operations',   'MdPayments',           '#7c3aed', 3, 1),
        (4, 'TICKET', 'Prowess Ticket',       'Helpdesk, Ticketing & Support Management',                       'MdConfirmationNumber', '#d97706', 4, 1);

    SET IDENTITY_INSERT [dbo].[Crm_Suite_Master] OFF;
    PRINT 'Seeded official Prowess360 suites into [dbo].[Crm_Suite_Master].';
END
ELSE
BEGIN
    MERGE INTO [dbo].[Crm_Suite_Master] AS target
    USING (VALUES
        ('ADMIN',  'Admin Suit',           'Central Administration, Client Management & Licensing',          'MdAdminPanelSettings', '#2563eb', 1, 1),
        ('HRMS',   'Prowess HRMS Connect', 'Human Resource Management, Workforce Ops & Payroll Processing',  'MdPeople',             '#059669', 2, 1),
        ('ERP',    'Prowess ERP Connect',  'Enterprise Resource Planning, Accounts & Business Operations',   'MdPayments',           '#7c3aed', 3, 1),
        ('TICKET', 'Prowess Ticket',       'Helpdesk, Ticketing & Support Management',                       'MdConfirmationNumber', '#d97706', 4, 1)
    ) AS source ([Suite_Code], [Suite_Name], [Description], [Icon_Name], [Theme_Color], [Sort_Order], [Is_Active])
    ON target.[Suite_Code] = source.[Suite_Code]
    WHEN MATCHED THEN
        UPDATE SET
            target.[Suite_Name]  = source.[Suite_Name],
            target.[Description] = source.[Description],
            target.[Icon_Name]   = source.[Icon_Name],
            target.[Theme_Color] = source.[Theme_Color],
            target.[Sort_Order]  = source.[Sort_Order],
            target.[Is_Active]   = source.[Is_Active]
    WHEN NOT MATCHED THEN
        INSERT ([Suite_Code], [Suite_Name], [Description], [Icon_Name], [Theme_Color], [Sort_Order], [Is_Active])
        VALUES (source.[Suite_Code], source.[Suite_Name], source.[Description], source.[Icon_Name], source.[Theme_Color], source.[Sort_Order], source.[Is_Active]);

    PRINT 'Synced official Prowess360 suites in [dbo].[Crm_Suite_Master].';
END
GO

-- -------------------------------------------------------------------------------------
-- 3. Create [dbo].[User_Suites] & Migrate Existing [dbo].[User_Products] Assignments
-- -------------------------------------------------------------------------------------
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[User_Suites]') AND type IN (N'U'))
BEGIN
    CREATE TABLE [dbo].[User_Suites] (
        [User_Id]       INT      NOT NULL,
        [Suite_Id]      INT      NOT NULL,
        [Is_Default]    BIT      NOT NULL DEFAULT (0),
        [Assigned_Date] DATETIME NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_User_Suites] PRIMARY KEY CLUSTERED ([User_Id] ASC, [Suite_Id] ASC),
        CONSTRAINT [FK_User_Suites_Crm_Suite_Master]
            FOREIGN KEY ([Suite_Id]) REFERENCES [dbo].[Crm_Suite_Master] ([Suite_Id]) ON DELETE CASCADE
    );
    PRINT 'Created table [dbo].[User_Suites].';
END
ELSE
BEGIN
    PRINT 'Table [dbo].[User_Suites] already exists.';
END
GO

-- Backfill User_Suites from User_Products (matching by Suite_Code = Product_Code)
IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[User_Products]') AND type IN (N'U'))
   AND EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Product_Master]') AND type IN (N'U'))
BEGIN
    INSERT INTO [dbo].[User_Suites] ([User_Id], [Suite_Id], [Is_Default], [Assigned_Date])
    SELECT
        up.[User_Id],
        s.[Suite_Id],
        up.[Is_Default],
        up.[Assigned_Date]
    FROM [dbo].[User_Products] up
    INNER JOIN [dbo].[Product_Master] p ON up.[Product_Id] = p.[Product_Id]
    INNER JOIN [dbo].[Crm_Suite_Master] s
        ON s.[Suite_Code] = CASE
            WHEN UPPER(p.[Product_Code]) = 'CRM' THEN 'ADMIN'
            WHEN UPPER(p.[Product_Code]) = 'PAYROLL' THEN 'ERP'
            WHEN UPPER(p.[Product_Code]) = 'ESPORTAL' THEN 'TICKET'
            ELSE UPPER(p.[Product_Code])
        END
    WHERE NOT EXISTS (
        SELECT 1
        FROM [dbo].[User_Suites] us
        WHERE us.[User_Id] = up.[User_Id] AND us.[Suite_Id] = s.[Suite_Id]
    );

    PRINT 'Backfilled [dbo].[User_Suites] from [dbo].[User_Products].';
END
GO

-- -------------------------------------------------------------------------------------
-- 4. Mark [dbo].[Product_Master] as Sellable Customer Products Only
-- -------------------------------------------------------------------------------------
IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Product_Master]') AND type IN (N'U'))
BEGIN
    IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[dbo].[Product_Master]') AND name = N'Is_Sellable')
    BEGIN
        ALTER TABLE [dbo].[Product_Master]
        ADD [Is_Sellable] BIT NOT NULL CONSTRAINT [DF_Product_Master_Is_Sellable] DEFAULT (1);
        PRINT 'Added [Is_Sellable] column to [dbo].[Product_Master].';
    END
END
GO

IF EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[dbo].[Product_Master]') AND name = N'Is_Sellable')
BEGIN
    -- ADMIN and TICKET are internal Prowess360 control-plane suites, not sellable customer products
    UPDATE [dbo].[Product_Master]
    SET [Is_Sellable] = 0
    WHERE UPPER([Product_Code]) IN ('ADMIN', 'CRM', 'TICKET', 'ESPORTAL');

    PRINT 'Marked internal ADMIN and TICKET suites as Is_Sellable = 0 in [dbo].[Product_Master].';
END
GO
