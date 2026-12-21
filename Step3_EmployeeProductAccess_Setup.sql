-- =====================================================================================
-- Script Name: Step3_EmployeeProductAccess_Setup.sql
-- Description: Step 3 of Products & Subscriptions:
--              1. Creates dbo.Client_Employee_Master (product-agnostic global employee
--                 directory keyed by Client_Id / Customer_Code + Employee_Code).
--              2. Creates dbo.Employee_Product_Access for per-company, per-employee
--                 product access and role mapping.
--              3. Backfills existing dbo.User_Mobile_Detail rows into Client_Employee_Master.
--              4. Seeds '/employee-product-access' in dbo.MenuMaster under ADMIN suite.
-- Execution:   Run in SSMS against TESTPayroll_CRM
-- =====================================================================================

SET NOCOUNT ON;
GO

-- -------------------------------------------------------------------------------------
-- 1. Global Customer Employee Directory (Product-Agnostic)
-- -------------------------------------------------------------------------------------
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Client_Employee_Master]') AND type IN (N'U'))
BEGIN
    CREATE TABLE [dbo].[Client_Employee_Master] (
        [Client_Emp_Id]       INT IDENTITY(1,1) NOT NULL,
        [Client_Id]           INT               NOT NULL,
        [Customer_Code]       NVARCHAR(50)      NOT NULL,
        [Emp_Id]              INT               NOT NULL,
        [Employee_Code]       NVARCHAR(60)      NOT NULL,
        [Full_Name]           NVARCHAR(150)     NOT NULL,
        [Mobile_No]           NVARCHAR(30)      NULL,
        [Email]               NVARCHAR(150)     NULL,
        [Department]          NVARCHAR(100)     NULL,
        [Designation]         NVARCHAR(100)     NULL,
        [Source_Product_Code] NVARCHAR(50)      NOT NULL DEFAULT ('ERP'),
        [Is_Active]           BIT               NOT NULL DEFAULT (1),
        [Last_Synced_At]      DATETIME          NULL,
        [Created_By]          INT               NULL,
        [Created_Date]        DATETIME          NOT NULL DEFAULT (GETUTCDATE()),
        [Modified_By]         INT               NULL,
        [Modified_Date]       DATETIME          NULL,
        CONSTRAINT [PK_Client_Employee_Master] PRIMARY KEY CLUSTERED ([Client_Emp_Id] ASC),
        CONSTRAINT [UQ_Client_Employee_Master_Code] UNIQUE ([Client_Id], [Employee_Code])
    );

    CREATE NONCLUSTERED INDEX [IX_Client_Employee_Master_Customer]
    ON [dbo].[Client_Employee_Master] ([Customer_Code], [Employee_Code]);

    CREATE NONCLUSTERED INDEX [IX_Client_Employee_Master_Mobile]
    ON [dbo].[Client_Employee_Master] ([Client_Id], [Mobile_No]);

    PRINT 'Created table [dbo].[Client_Employee_Master].';
END
ELSE
BEGIN
    PRINT 'Table [dbo].[Client_Employee_Master] already exists.';
END
GO

-- -------------------------------------------------------------------------------------
-- 2. Employee Product Access Mapping Table
-- -------------------------------------------------------------------------------------
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Employee_Product_Access]') AND type IN (N'U'))
BEGIN
    CREATE TABLE [dbo].[Employee_Product_Access] (
        [Access_Id]      INT IDENTITY(1,1) NOT NULL,
        [Client_Id]      INT               NOT NULL,
        [Customer_Code]  NVARCHAR(50)      NULL,
        [Emp_Id]         INT               NOT NULL,
        [Employee_Code]  NVARCHAR(60)      NULL,
        [Product_Code]   NVARCHAR(50)      NOT NULL,
        [Assigned_Role]  NVARCHAR(80)      NOT NULL DEFAULT ('User'),
        [Access_Status]  NVARCHAR(30)      NOT NULL DEFAULT ('Active'),
        [Effective_From] DATE              NULL,
        [Effective_To]   DATE              NULL,
        [Employee_Name]  NVARCHAR(120)     NULL,
        [Email]          NVARCHAR(150)     NULL,
        [Department]     NVARCHAR(100)     NULL,
        [Designation]    NVARCHAR(100)     NULL,
        [Created_By]     INT               NULL,
        [Created_Date]   DATETIME          NOT NULL DEFAULT (GETUTCDATE()),
        [Modified_By]    INT               NULL,
        [Modified_Date]  DATETIME          NULL,
        CONSTRAINT [PK_Employee_Product_Access] PRIMARY KEY CLUSTERED ([Access_Id] ASC),
        CONSTRAINT [UQ_Employee_Product_Access] UNIQUE ([Client_Id], [Emp_Id], [Product_Code])
    );

    CREATE NONCLUSTERED INDEX [IX_Employee_Product_Access_ClientEmp]
    ON [dbo].[Employee_Product_Access] ([Client_Id], [Emp_Id]);

    PRINT 'Created table [dbo].[Employee_Product_Access].';
END
ELSE
BEGIN
    IF COL_LENGTH('dbo.Employee_Product_Access', 'Customer_Code') IS NULL
        ALTER TABLE [dbo].[Employee_Product_Access] ADD [Customer_Code] NVARCHAR(50) NULL;
    IF COL_LENGTH('dbo.Employee_Product_Access', 'Employee_Code') IS NULL
        ALTER TABLE [dbo].[Employee_Product_Access] ADD [Employee_Code] NVARCHAR(60) NULL;
END
GO

-- -------------------------------------------------------------------------------------
-- 3. Backfill existing User_Mobile_Detail rows into Client_Employee_Master
-- -------------------------------------------------------------------------------------
IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[User_Mobile_Detail]') AND type IN (N'U'))
   AND EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Client_Master]') AND type IN (N'U'))
BEGIN
    INSERT INTO [dbo].[Client_Employee_Master] (
        [Client_Id], [Customer_Code], [Emp_Id], [Employee_Code], [Full_Name],
        [Mobile_No], [Source_Product_Code], [Is_Active], [Created_Date]
    )
    SELECT
        u.[Client_Id],
        COALESCE(NULLIF(LTRIM(RTRIM(c.[Customer_Code])), ''), 'CUST-' + RIGHT('000' + CAST(u.[Client_Id] AS VARCHAR(10)), 3)),
        u.[Emp_Id],
        'EMP-' + CAST(u.[Emp_Id] AS VARCHAR(20)),
        'Employee #' + CAST(u.[Emp_Id] AS VARCHAR(20)),
        MAX(u.[Client_Mobile]),
        COALESCE(NULLIF(UPPER(MAX(u.[Product_Code])), ''), 'HRMS'),
        MAX(CASE WHEN u.[Is_Active] = 'Y' THEN 1 ELSE 0 END),
        GETUTCDATE()
    FROM [dbo].[User_Mobile_Detail] u
    INNER JOIN [dbo].[Client_Master] c ON c.[Client_Id] = u.[Client_Id]
    WHERE NOT EXISTS (
        SELECT 1 FROM [dbo].[Client_Employee_Master] cem
        WHERE cem.[Client_Id] = u.[Client_Id]
          AND (cem.[Emp_Id] = u.[Emp_Id] OR cem.[Employee_Code] = 'EMP-' + CAST(u.[Emp_Id] AS VARCHAR(20)))
    )
    GROUP BY u.[Client_Id], c.[Customer_Code], u.[Emp_Id];

    PRINT 'Backfilled [dbo].[User_Mobile_Detail] into [dbo].[Client_Employee_Master].';
END
GO

-- -------------------------------------------------------------------------------------
-- 4. Seed '/employee-product-access' Menu in [dbo].[MenuMaster]
-- -------------------------------------------------------------------------------------
IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[MenuMaster]') AND type IN (N'U'))
BEGIN
    IF NOT EXISTS (SELECT 1 FROM [dbo].[MenuMaster] WHERE [MenuPath] = '/employee-product-access')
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
            'EmployeeProductAccess', 'Employee Product Access', '/employee-product-access', 'MdBadge', NULL, 27,
            'Admin,Manager,Sales,Technical,Support,Accounts,HR,User', @AllRoleIds, 1, GETUTCDATE(), 'ADMIN', 0
        );
        PRINT 'Added /employee-product-access menu to [dbo].[MenuMaster].';
    END
END
GO
