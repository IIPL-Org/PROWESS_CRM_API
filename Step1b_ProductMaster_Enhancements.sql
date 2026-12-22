-- =====================================================================================
-- Script Name: Step1b_ProductMaster_Enhancements.sql
-- Description: Enhances dbo.Product_Master with Android_Package, Ios_Bundle,
--              Web_Publish_Ref, Mobile_Publish_Ref, and Product_Status (Active, Draft, Inactive, Planned).
-- Execution:   Run in SSMS against TESTPayroll_CRM
-- =====================================================================================

SET NOCOUNT ON;
GO

IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Product_Master]') AND type IN (N'U'))
BEGIN
    IF COL_LENGTH('dbo.Product_Master', 'Android_Package') IS NULL
        ALTER TABLE [dbo].[Product_Master] ADD [Android_Package] NVARCHAR(150) NULL;

    IF COL_LENGTH('dbo.Product_Master', 'Ios_Bundle') IS NULL
        ALTER TABLE [dbo].[Product_Master] ADD [Ios_Bundle] NVARCHAR(150) NULL;

    IF COL_LENGTH('dbo.Product_Master', 'Web_Publish_Ref') IS NULL
        ALTER TABLE [dbo].[Product_Master] ADD [Web_Publish_Ref] NVARCHAR(200) NULL;

    IF COL_LENGTH('dbo.Product_Master', 'Mobile_Publish_Ref') IS NULL
        ALTER TABLE [dbo].[Product_Master] ADD [Mobile_Publish_Ref] NVARCHAR(200) NULL;

    IF COL_LENGTH('dbo.Product_Master', 'Product_Status') IS NULL
        ALTER TABLE [dbo].[Product_Master] ADD [Product_Status] NVARCHAR(30) NULL;

    PRINT 'Added Product Master Section 4 columns.';
END
GO

IF EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[dbo].[Product_Master]') AND name = N'Product_Status')
BEGIN
    UPDATE [dbo].[Product_Master]
    SET [Product_Status] = CASE WHEN [Is_Active] = 1 THEN 'Active' ELSE 'Inactive' END
    WHERE [Product_Status] IS NULL;

    UPDATE [dbo].[Product_Master]
    SET
        [Android_Package]    = COALESCE([Android_Package], [App_Identifier]),
        [Ios_Bundle]         = COALESCE([Ios_Bundle], [App_Identifier]),
        [Web_Publish_Ref]    = COALESCE([Web_Publish_Ref], 'pub://web/' + LOWER(REPLACE([Product_Code], 'ERP_', '')) + '/' + ISNULL([Current_Version], '1.0.0')),
        [Mobile_Publish_Ref] = COALESCE([Mobile_Publish_Ref], 'pub://mobile/' + LOWER(REPLACE([Product_Code], 'ERP_', '')) + '/' + ISNULL([Current_Version], '1.0.0'))
    WHERE [Is_Sellable] = 1;

    PRINT 'Backfilled Product_Status and publish/package references.';
END
GO
