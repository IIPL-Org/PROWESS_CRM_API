-- =====================================================================================
-- Script Name: TrialManagement_Setup.sql
-- Description: Non-destructive migration script for Customer Trial Registration Portal
--              and Product-Wise Dummy Database Integration in the EXISTING CRM Database.
-- Tables:      1. dbo.Product_Database_Config
--              2. dbo.Client_Trial_Details
--              3. Seed 'Trial' in dbo.Customer_Status_Master (if exists)
--              4. Seed '/trial-management' in dbo.MenuMaster (if exists)
-- =====================================================================================

SET NOCOUNT ON;
GO

-- -------------------------------------------------------------------------------------
-- 1. Create [dbo].[Product_Database_Config]
--    Maps each product to its logical trial/demo Database_Key (NO credentials stored)
-- -------------------------------------------------------------------------------------
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Product_Database_Config]') AND type IN (N'U'))
BEGIN
    CREATE TABLE [dbo].[Product_Database_Config] (
        [Config_Id]        INT IDENTITY(1,1) NOT NULL,
        [Product_Id]       INT NOT NULL,
        [Database_Key]     NVARCHAR(100) NOT NULL,
        [Environment_Type] NVARCHAR(30) NOT NULL CONSTRAINT [DF_ProdDbCfg_EnvType] DEFAULT ('TRIAL'),
        [Is_Active]        BIT NOT NULL CONSTRAINT [DF_ProdDbCfg_IsActive] DEFAULT (1),
        [Created_Date]     DATETIME NOT NULL CONSTRAINT [DF_ProdDbCfg_CreatedDate] DEFAULT (GETDATE()),
        [Modified_Date]    DATETIME NULL,
        CONSTRAINT [PK_Product_Database_Config] PRIMARY KEY CLUSTERED ([Config_Id] ASC),
        CONSTRAINT [FK_Product_Database_Config_Product] FOREIGN KEY ([Product_Id])
            REFERENCES [dbo].[Product_Master] ([Product_Id]),
        CONSTRAINT [UQ_Product_Database_Config_Prod_Env] UNIQUE ([Product_Id], [Environment_Type]),
        CONSTRAINT [CK_Product_Database_Config_EnvType] CHECK ([Environment_Type] IN ('TRIAL', 'DEMO', 'SANDBOX'))
    );

    CREATE NONCLUSTERED INDEX [IX_Product_Database_Config_Key]
        ON [dbo].[Product_Database_Config] ([Database_Key]);

    PRINT 'Created table [dbo].[Product_Database_Config].';
END
ELSE
BEGIN
    PRINT 'Table [dbo].[Product_Database_Config] already exists.';
END
GO

-- Seed default TRIAL mappings for customer-facing trial products only (exclude internal ADMIN & TICKET)
IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Product_Master]') AND type IN (N'U'))
BEGIN
    INSERT INTO [dbo].[Product_Database_Config] ([Product_Id], [Database_Key], [Environment_Type], [Is_Active])
    SELECT
        p.[Product_Id],
        UPPER(LTRIM(RTRIM(p.[Product_Code]))) + '_DEMO',
        'TRIAL',
        1
    FROM [dbo].[Product_Master] p
    WHERE p.[Is_Active] = 1
      AND UPPER(LTRIM(RTRIM(p.[Product_Code]))) NOT IN ('ADMIN', 'CRM', 'TICKET')
      AND NOT EXISTS (
          SELECT 1
          FROM [dbo].[Product_Database_Config] c
          WHERE c.[Product_Id] = p.[Product_Id]
            AND c.[Environment_Type] = 'TRIAL'
      );

    -- Ensure internal products (ADMIN, TICKET) are not marked active for public trials
    UPDATE c
    SET c.[Is_Active] = 0,
        c.[Modified_Date] = GETDATE()
    FROM [dbo].[Product_Database_Config] c
    INNER JOIN [dbo].[Product_Master] p ON p.[Product_Id] = c.[Product_Id]
    WHERE c.[Environment_Type] = 'TRIAL'
      AND UPPER(LTRIM(RTRIM(p.[Product_Code]))) IN ('ADMIN', 'CRM', 'TICKET');

    PRINT 'Seeded default TRIAL database keys for customer-facing products in [dbo].[Product_Database_Config].';
END
GO

-- -------------------------------------------------------------------------------------
-- 2. Create [dbo].[Client_Trial_Details]
--    Maintains product-wise trial records linked to dbo.Client_Master
-- -------------------------------------------------------------------------------------
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Client_Trial_Details]') AND type IN (N'U'))
BEGIN
    CREATE TABLE [dbo].[Client_Trial_Details] (
        [Trial_Id]            INT IDENTITY(1,1) NOT NULL,
        [Client_Id]           INT NOT NULL,
        [Product_Id]          INT NOT NULL,
        [Subscription_Id]     INT NULL,
        [Trial_Code]          NVARCHAR(30) NOT NULL,
        [Requested_Edition]   NVARCHAR(50) NULL,
        [Requested_Modules]   NVARCHAR(500) NULL,
        [Expected_Users]      INT NOT NULL CONSTRAINT [DF_ClientTrial_Users] DEFAULT (10),
        [Expected_Branches]   INT NOT NULL CONSTRAINT [DF_ClientTrial_Branches] DEFAULT (1),
        [Expected_Employees]  INT NULL,
        [Trial_Start_Date]    DATETIME NULL,
        [Trial_End_Date]      DATETIME NULL,
        [Trial_Status]        NVARCHAR(30) NOT NULL CONSTRAINT [DF_ClientTrial_Status] DEFAULT ('PENDING'),
        [Approval_Status]     NVARCHAR(30) NOT NULL CONSTRAINT [DF_ClientTrial_Approval] DEFAULT ('PENDING'),
        [Approved_By]         INT NULL,
        [Approved_Date]       DATETIME NULL,
        [Rejection_Reason]    NVARCHAR(500) NULL,
        [Activated_Date]      DATETIME NULL,
        [Expired_Date]        DATETIME NULL,
        [Trial_Database_Key]  NVARCHAR(100) NULL,
        [Trial_Database_Name] NVARCHAR(128) NULL,
        [Provisioning_Status] NVARCHAR(30) NOT NULL CONSTRAINT [DF_ClientTrial_ProvStatus] DEFAULT ('NOT_PROVISIONED'),
        [Provisioning_Message] NVARCHAR(500) NULL,
        [Idempotency_Key]     NVARCHAR(100) NULL,
        [Terms_Accepted]      BIT NOT NULL CONSTRAINT [DF_ClientTrial_Terms] DEFAULT (0),
        [Privacy_Accepted]    BIT NOT NULL CONSTRAINT [DF_ClientTrial_Privacy] DEFAULT (0),
        [Accuracy_Confirmed]  BIT NOT NULL CONSTRAINT [DF_ClientTrial_Accuracy] DEFAULT (0),
        [Created_Date]        DATETIME NOT NULL CONSTRAINT [DF_ClientTrial_Created] DEFAULT (GETDATE()),
        [Modified_Date]       DATETIME NULL,
        [Created_By]          INT NULL,
        CONSTRAINT [PK_Client_Trial_Details] PRIMARY KEY CLUSTERED ([Trial_Id] ASC),
        CONSTRAINT [FK_Client_Trial_Details_Client] FOREIGN KEY ([Client_Id])
            REFERENCES [dbo].[Client_Master] ([Client_Id]),
        CONSTRAINT [FK_Client_Trial_Details_Product] FOREIGN KEY ([Product_Id])
            REFERENCES [dbo].[Product_Master] ([Product_Id]),
        CONSTRAINT [FK_Client_Trial_Details_Subscription] FOREIGN KEY ([Subscription_Id])
            REFERENCES [dbo].[Client_Subscription] ([Subscription_Id]),
        CONSTRAINT [UQ_Client_Trial_Details_Code] UNIQUE ([Trial_Code]),
        CONSTRAINT [CK_Client_Trial_Details_Status] CHECK ([Trial_Status] IN ('PENDING', 'APPROVED', 'ACTIVE', 'REJECTED', 'EXPIRED', 'CONVERTED', 'SUSPENDED')),
        CONSTRAINT [CK_Client_Trial_Details_Approval] CHECK ([Approval_Status] IN ('PENDING', 'APPROVED', 'REJECTED')),
        CONSTRAINT [CK_Client_Trial_Details_ProvStatus] CHECK ([Provisioning_Status] IN ('NOT_PROVISIONED', 'PROVISIONED', 'FAILED', 'UNAVAILABLE'))
    );

    CREATE NONCLUSTERED INDEX [IX_Client_Trial_Details_Client_Product]
        ON [dbo].[Client_Trial_Details] ([Client_Id], [Product_Id]);

    CREATE NONCLUSTERED INDEX [IX_Client_Trial_Details_Status_EndDate]
        ON [dbo].[Client_Trial_Details] ([Trial_Status], [Trial_End_Date]);

    CREATE NONCLUSTERED INDEX [IX_Client_Trial_Details_Idempotency]
        ON [dbo].[Client_Trial_Details] ([Idempotency_Key])
        WHERE [Idempotency_Key] IS NOT NULL;

    PRINT 'Created table [dbo].[Client_Trial_Details].';
END
ELSE
BEGIN
    IF COL_LENGTH('dbo.Client_Trial_Details', 'Trial_Database_Name') IS NULL
    BEGIN
        ALTER TABLE [dbo].[Client_Trial_Details] ADD [Trial_Database_Name] NVARCHAR(128) NULL;
        PRINT 'Added column [Trial_Database_Name] to [dbo].[Client_Trial_Details].';
    END
    IF COL_LENGTH('dbo.Client_Trial_Details', 'Expected_Employees') IS NULL
    BEGIN
        ALTER TABLE [dbo].[Client_Trial_Details] ADD [Expected_Employees] INT NULL;
        PRINT 'Added column [Expected_Employees] to [dbo].[Client_Trial_Details].';
    END
    PRINT 'Table [dbo].[Client_Trial_Details] already exists.';
END
GO

-- -------------------------------------------------------------------------------------
-- 3. Ensure 'Trial' exists in [dbo].[Customer_Status_Master] (if table exists)
-- -------------------------------------------------------------------------------------
IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Customer_Status_Master]') AND type IN (N'U'))
BEGIN
    IF NOT EXISTS (SELECT 1 FROM [dbo].[Customer_Status_Master] WHERE UPPER(LTRIM(RTRIM([Customer_Status_Name]))) = 'TRIAL')
    BEGIN
        INSERT INTO [dbo].[Customer_Status_Master] ([Customer_Status_Name], [Sort_Order], [Is_Active])
        VALUES ('Trial', 2, 'Y');
        PRINT 'Added Trial status to [dbo].[Customer_Status_Master].';
    END
END
GO

-- -------------------------------------------------------------------------------------
-- 4. Seed '/trial-management' menu in [dbo].[MenuMaster] (if table exists)
-- -------------------------------------------------------------------------------------
IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[MenuMaster]') AND type IN (N'U'))
BEGIN
    IF NOT EXISTS (SELECT 1 FROM [dbo].[MenuMaster] WHERE [MenuPath] = '/trial-management')
    BEGIN
        INSERT INTO [dbo].[MenuMaster] (
            [MenuName], [MenuLabel], [MenuPath], [MenuIcon],
            [ParentMenuId], [SortOrder], [AllowedRoles], [IsActive],
            [CreatedAt], [Product_Code], [Is_Common]
        )
        VALUES (
            'trial-management', 'Trial Management', '/trial-management', 'MdScience',
            NULL, 6, 'Admin,Manager,Sales,Accounts,Technical,Support', 1,
            GETDATE(), NULL, 1
        );
        PRINT 'Added /trial-management menu to [dbo].[MenuMaster].';
    END
END
GO

-- -------------------------------------------------------------------------------------
-- 5. Create [dbo].[Trial_Verification_Otp] for Email & Mobile OTP verification
-- -------------------------------------------------------------------------------------
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Trial_Verification_Otp]') AND type IN (N'U'))
BEGIN
    CREATE TABLE [dbo].[Trial_Verification_Otp] (
        [Otp_Id]             INT IDENTITY(1,1) NOT NULL,
        [Target_Type]        NVARCHAR(20) NOT NULL,
        [Target_Value]       NVARCHAR(150) NOT NULL,
        [Otp_Hash]           NVARCHAR(128) NOT NULL,
        [Verification_Token] NVARCHAR(100) NULL,
        [Is_Verified]        BIT NOT NULL CONSTRAINT [DF_TrialOtp_IsVerified] DEFAULT (0),
        [Attempt_Count]      INT NOT NULL CONSTRAINT [DF_TrialOtp_Attempts] DEFAULT (0),
        [Expires_At]         DATETIME NOT NULL,
        [Verified_At]        DATETIME NULL,
        [Created_Date]       DATETIME NOT NULL CONSTRAINT [DF_TrialOtp_Created] DEFAULT (GETDATE()),
        CONSTRAINT [PK_Trial_Verification_Otp] PRIMARY KEY CLUSTERED ([Otp_Id] ASC),
        CONSTRAINT [CK_Trial_Verification_Otp_Type] CHECK ([Target_Type] IN ('EMAIL', 'MOBILE'))
    );

    CREATE NONCLUSTERED INDEX [IX_Trial_Verification_Otp_Lookup]
        ON [dbo].[Trial_Verification_Otp] ([Target_Type], [Target_Value], [Is_Verified], [Otp_Id] DESC);

    PRINT 'Created table [dbo].[Trial_Verification_Otp].';
END
GO

-- -------------------------------------------------------------------------------------
-- 6. Create [dbo].[Subscription_Plan_Pricing] for configurable subscription plan prices
-- -------------------------------------------------------------------------------------
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Subscription_Plan_Pricing]') AND type IN (N'U'))
BEGIN
    CREATE TABLE [dbo].[Subscription_Plan_Pricing] (
        [Pricing_Id]      INT IDENTITY(1,1) NOT NULL,
        [Product_Code]    NVARCHAR(30) NOT NULL,
        [Plan_Code]       NVARCHAR(50) NOT NULL,
        [Plan_Name]       NVARCHAR(100) NOT NULL,
        [Amount]          DECIMAL(18,2) NOT NULL,
        [Currency]        NVARCHAR(10) NOT NULL CONSTRAINT [DF_PlanPricing_Currency] DEFAULT ('INR'),
        [Duration_Months] INT NOT NULL,
        [Is_Active]       CHAR(1) NOT NULL CONSTRAINT [DF_PlanPricing_IsActive] DEFAULT ('Y'),
        [Updated_By]      INT NULL,
        [Updated_Date]    DATETIME NOT NULL CONSTRAINT [DF_PlanPricing_Updated] DEFAULT (GETDATE()),
        CONSTRAINT [PK_Subscription_Plan_Pricing] PRIMARY KEY CLUSTERED ([Pricing_Id] ASC)
    );

    CREATE UNIQUE NONCLUSTERED INDEX [UX_Subscription_Plan_Pricing]
        ON [dbo].[Subscription_Plan_Pricing] ([Product_Code], [Plan_Code]);

    INSERT INTO [dbo].[Subscription_Plan_Pricing] ([Product_Code], [Plan_Code], [Plan_Name], [Amount], [Currency], [Duration_Months], [Is_Active])
    VALUES
        ('HRMS', 'Monthly', 'HRMS Monthly Plan', 2999.00, 'INR', 1, 'Y'),
        ('HRMS', 'Annual', 'HRMS Annual Plan', 29990.00, 'INR', 12, 'Y'),
        ('HRMS', 'Multi-Year', 'HRMS Multi-Year (3 Yr)', 79990.00, 'INR', 36, 'Y'),
        ('HRMS', 'Perpetual + AMC', 'HRMS Perpetual + AMC', 149990.00, 'INR', 120, 'Y'),
        ('ERP', 'Monthly', 'ERP Monthly Plan', 4999.00, 'INR', 1, 'Y'),
        ('ERP', 'Annual', 'ERP Annual Plan', 49990.00, 'INR', 12, 'Y'),
        ('ERP', 'Multi-Year', 'ERP Multi-Year (3 Yr)', 129990.00, 'INR', 36, 'Y'),
        ('ERP', 'Perpetual + AMC', 'ERP Perpetual + AMC', 249990.00, 'INR', 120, 'Y');

    PRINT 'Created and seeded table [dbo].[Subscription_Plan_Pricing].';
END
GO

-- -------------------------------------------------------------------------------------
-- 7. Create [dbo].[Client_Subscription_Payment] for self-service checkout & webhooks
-- -------------------------------------------------------------------------------------
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Client_Subscription_Payment]') AND type IN (N'U'))
BEGIN
    CREATE TABLE [dbo].[Client_Subscription_Payment] (
        [Payment_Id]         INT IDENTITY(1,1) NOT NULL,
        [Client_Id]          INT NOT NULL,
        [Customer_Code]      NVARCHAR(50) NOT NULL,
        [Product_Code]       NVARCHAR(30) NOT NULL,
        [Plan_Code]          NVARCHAR(50) NOT NULL,
        [Amount]             DECIMAL(18,2) NOT NULL,
        [Currency]           NVARCHAR(10) NOT NULL CONSTRAINT [DF_ClientSubPay_Currency] DEFAULT ('INR'),
        [Order_Ref]          NVARCHAR(100) NOT NULL,
        [Gateway_Order_Id]   NVARCHAR(150) NULL,
        [Gateway_Payment_Id] NVARCHAR(150) NULL,
        [Payment_Status]     NVARCHAR(30) NOT NULL CONSTRAINT [DF_ClientSubPay_Status] DEFAULT ('PENDING'),
        [Checkout_Url]       NVARCHAR(1000) NULL,
        [Return_Url]         NVARCHAR(1000) NULL,
        [Webhook_Payload]    NVARCHAR(MAX) NULL,
        [Paid_Date]          DATETIME NULL,
        [Created_Date]       DATETIME NOT NULL CONSTRAINT [DF_ClientSubPay_Created] DEFAULT (GETDATE()),
        [Updated_Date]       DATETIME NULL,
        CONSTRAINT [PK_Client_Subscription_Payment] PRIMARY KEY CLUSTERED ([Payment_Id] ASC)
    );

    CREATE UNIQUE NONCLUSTERED INDEX [UX_Client_Subscription_Payment_OrderRef]
        ON [dbo].[Client_Subscription_Payment] ([Order_Ref]);

    PRINT 'Created table [dbo].[Client_Subscription_Payment].';
END
GO

-- -------------------------------------------------------------------------------------
-- 8. Create [dbo].[Client_Biometric_Devices] for multi-tenant biometric routing
-- -------------------------------------------------------------------------------------
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Client_Biometric_Devices]') AND type IN (N'U'))
BEGIN
    CREATE TABLE [dbo].[Client_Biometric_Devices] (
        [Mapping_Id]        INT IDENTITY(1,1) NOT NULL,
        [Client_Id]         INT NOT NULL,
        [Customer_Code]     VARCHAR(50) NULL,
        [Product_Code]      VARCHAR(20) NOT NULL CONSTRAINT [DF_ClientBioDev_Product] DEFAULT ('HRMS'),
        [Device_Serial]     NVARCHAR(200) NOT NULL,
        [Normalized_Serial] NVARCHAR(200) NOT NULL,
        [Is_Active]         CHAR(1) NOT NULL CONSTRAINT [DF_ClientBioDev_IsActive] DEFAULT ('Y'),
        [Created_Date]      DATETIME NOT NULL CONSTRAINT [DF_ClientBioDev_Created] DEFAULT (GETDATE()),
        [Modified_Date]     DATETIME NULL,
        CONSTRAINT [PK_Client_Biometric_Devices] PRIMARY KEY CLUSTERED ([Mapping_Id] ASC)
    );

    CREATE UNIQUE NONCLUSTERED INDEX [UX_Client_Biometric_Devices_ActiveSerial]
        ON [dbo].[Client_Biometric_Devices] ([Product_Code], [Normalized_Serial])
        WHERE [Is_Active] = 'Y';

    PRINT 'Created table [dbo].[Client_Biometric_Devices].';
END
GO
