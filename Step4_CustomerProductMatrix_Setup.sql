-- =====================================================================================
-- Script Name: Step4_CustomerProductMatrix_Setup.sql
-- Description: Step 4 of Products & Subscriptions:
--              Seeds '/customer-product-matrix' in dbo.MenuMaster under ADMIN suite.
-- Execution:   Run in SSMS against TESTPayroll_CRM
-- =====================================================================================

SET NOCOUNT ON;
GO

IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[MenuMaster]') AND type IN (N'U'))
BEGIN
    IF NOT EXISTS (SELECT 1 FROM [dbo].[MenuMaster] WHERE [MenuPath] = '/customer-product-matrix')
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
            'CustomerProductMatrix', 'Customer Product Matrix', '/customer-product-matrix', 'MdGridOn', NULL, 28,
            'Admin,Manager,Sales,Technical,Support,Accounts,HR,User', @AllRoleIds, 1, GETUTCDATE(), 'ADMIN', 0
        );
        PRINT 'Added /customer-product-matrix menu to [dbo].[MenuMaster].';
    END
END
GO
