-- ============================================================================
-- Common Email SMTP Configuration & Common OTP Verification Tables
-- ============================================================================

IF OBJECT_ID('dbo.Email_Smtp_Config', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Email_Smtp_Config (
        Smtp_Config_Id INT IDENTITY(1,1) PRIMARY KEY,
        Purpose_Code   VARCHAR(50)   NOT NULL,              -- e.g. 'TRIAL_OTP', 'LOGIN_OTP', 'MOBILE_APP', 'SUBSCRIPTION', 'GENERAL'
        Product_Code   VARCHAR(20)   NULL,                  -- NULL = shared across all products, or 'HRMS', 'ERP', 'TICKET'
        Display_Name   NVARCHAR(100) NULL,
        Smtp_Host      NVARCHAR(200) NOT NULL,
        Smtp_Port      INT           NOT NULL DEFAULT 587,
        Enable_Ssl     BIT           NOT NULL DEFAULT 1,
        Smtp_Username  NVARCHAR(200) NULL,
        Smtp_Password  NVARCHAR(500) NULL,                  -- Encrypted with TechnicalConfigEncryptionHelper
        From_Email     NVARCHAR(200) NOT NULL,
        From_Name      NVARCHAR(150) NULL,
        Is_Default     BIT           NOT NULL DEFAULT 0,
        Is_Active      CHAR(1)       NOT NULL DEFAULT 'Y',
        Created_By     INT           NULL,
        Created_Date   DATETIME      NOT NULL DEFAULT GETDATE(),
        Modified_By    INT           NULL,
        Modified_Date  DATETIME      NULL
    );

    CREATE INDEX IX_Email_Smtp_Config_Lookup
        ON dbo.Email_Smtp_Config (Purpose_Code, Product_Code, Is_Active, Is_Default);
END;

IF OBJECT_ID('dbo.Common_Otp_Verification', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Common_Otp_Verification (
        Otp_Id             INT IDENTITY(1,1) PRIMARY KEY,
        Purpose_Code       VARCHAR(50)   NOT NULL DEFAULT 'GENERAL',
        Product_Code       VARCHAR(20)   NULL,
        Target_Type        VARCHAR(20)   NOT NULL,          -- 'EMAIL' or 'MOBILE'
        Target_Value       NVARCHAR(200) NOT NULL,
        Otp_Hash           VARCHAR(128)  NOT NULL,
        Is_Verified        BIT           NOT NULL DEFAULT 0,
        Attempt_Count      INT           NOT NULL DEFAULT 0,
        Verification_Token VARCHAR(100)  NULL,
        Expires_At         DATETIME      NOT NULL,
        Verified_At        DATETIME      NULL,
        Created_Date       DATETIME      NOT NULL DEFAULT GETDATE()
    );

    CREATE INDEX IX_Common_Otp_Verification_Lookup
        ON dbo.Common_Otp_Verification (Purpose_Code, Target_Type, Target_Value, Otp_Id DESC);
END;
