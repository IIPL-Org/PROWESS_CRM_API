-- =====================================================================================
-- Script Name: Step2_CustomerSubscriptions_Setup.sql
-- Description: Step 2 of Products & Subscriptions:
--              1. Extends dbo.Client_Subscription with Subscription_Code, Subscription_Mode,
--                 Env_Reference, and Activated_Date.
--              2. Backfills Subscription_Code & Env_Reference for existing subscriptions.
--              3. Seeds '/customer-subscriptions' in dbo.MenuMaster under ADMIN suite.
-- Execution:   Run in SSMS against TESTPayroll_CRM
-- =====================================================================================

SET NOCOUNT ON;
GO

IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Client_Subscription]') AND type IN (N'U'))
BEGIN
    IF COL_LENGTH('dbo.Client_Subscription', 'Subscription_Code') IS NULL
        ALTER TABLE [dbo].[Client_Subscription] ADD [Subscription_Code] NVARCHAR(40) NULL;

    IF COL_LENGTH('dbo.Client_Subscription', 'Subscription_Mode') IS NULL
        ALTER TABLE [dbo].[Client_Subscription] ADD [Subscription_Mode] NVARCHAR(40) NULL;

    IF COL_LENGTH('dbo.Client_Subscription', 'Env_Reference') IS NULL
        ALTER TABLE [dbo].[Client_Subscription] ADD [Env_Reference] NVARCHAR(80) NULL;

    IF COL_LENGTH('dbo.Client_Subscription', 'Activated_Date') IS NULL
        ALTER TABLE [dbo].[Client_Subscription] ADD [Activated_Date] DATETIME NULL;

    PRINT 'Extended [dbo].[Client_Subscription] columns.';
END
GO

-- Backfill Subscription_Code, Env_Reference, and Activated_Date on existing rows
IF EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[dbo].[Client_Subscription]') AND name = N'Subscription_Code')
BEGIN
    UPDATE cs
    SET
        cs.[Subscription_Code] = COALESCE(NULLIF(LTRIM(RTRIM(cs.[Subscription_Code])), ''), 'SUB-' + RIGHT('000' + CAST(cs.[Client_Id] AS VARCHAR(10)), 3) + '-' + UPPER(LEFT(REPLACE(cs.[Product_Code], 'ERP_', ''), 3))),
        cs.[Env_Reference]     = COALESCE(NULLIF(LTRIM(RTRIM(cs.[Env_Reference])), ''), 'ENV-CUST' + RIGHT('000' + CAST(cs.[Client_Id] AS VARCHAR(10)), 3) + '-' + UPPER(LEFT(REPLACE(cs.[Product_Code], 'ERP_', ''), 3))),
        cs.[Subscription_Mode] = COALESCE(NULLIF(LTRIM(RTRIM(cs.[Subscription_Mode])), ''),
            CASE
                WHEN UPPER(cs.[Product_Code]) = 'BST' THEN 'Umbrella app'
                WHEN UPPER(cs.[Product_Code]) = 'ERP' THEN 'Core'
                WHEN UPPER(cs.[Product_Code]) IN ('ERP_CRM', 'ERP_SERVICES', 'ERP_PLANNING') THEN 'Integrated with ERP'
                ELSE 'Individual'
            END),
        cs.[Activated_Date]    = COALESCE(cs.[Activated_Date], cs.[Created_Date])
    FROM [dbo].[Client_Subscription] cs;

    PRINT 'Backfilled Subscription_Code, Env_Reference, Subscription_Mode on [dbo].[Client_Subscription].';
END
GO

-- Seed '/customer-subscriptions' menu in dbo.MenuMaster under ADMIN Suite
IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[MenuMaster]') AND type IN (N'U'))
BEGIN
    IF NOT EXISTS (SELECT 1 FROM [dbo].[MenuMaster] WHERE [MenuPath] = '/customer-subscriptions')
    BEGIN
        DECLARE @AllRoleIds NVARCHAR(200) = NULL;
        IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[RoleMaster]') AND type IN (N'U'))
        BEGIN
            SELECT @AllRoleIds = STRING_AGG(CAST(RoleId AS NVARCHAR(20)), ',') WITHIN GROUP (ORDER BY RoleId)
            FROM [dbo].[RoleMaster]
            WHERE IsActive = 1;
        END

        INSERT INTO [dbo].[MenuMaster] (
            [MenuName], [MenuLabel], [MenuPath], [MenuIcon], [ParentMenuId], [SortOrder],
            [AllowedRoles], [AllowedRoleIds], [IsActive], [CreatedAt], [Product_Code], [Is_Common]
        )
        VALUES (
            'CustomerSubscriptions', 'Customer Subscriptions', '/customer-subscriptions', 'MdSubscriptions', NULL, 26,
            'Admin,Manager,Sales,Technical,Support,Accounts,HR,User', @AllRoleIds, 1, GETUTCDATE(), 'ADMIN', 0
        );
        PRINT 'Added /customer-subscriptions menu to [dbo].[MenuMaster].';
    END
END
GO
