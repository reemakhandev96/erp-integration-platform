-- ERP Integration Bridge Database Schema
-- Compatible with SQL Server 2019+, SQL Server Express, and Azure SQL Database.

IF OBJECT_ID('dbo.Master_Accounts', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Master_Accounts (
        AccountNo   VARCHAR(20)  NOT NULL PRIMARY KEY,
        AccountName VARCHAR(100) NOT NULL,
        AccountType VARCHAR(20)  NOT NULL
    );
END;
GO

IF OBJECT_ID('dbo.Staging_Invoices', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Staging_Invoices (
        StagingID     INT            IDENTITY(1,1) NOT NULL PRIMARY KEY,
        ExternalDocNo VARCHAR(50)    NOT NULL,
        CustomerNo    VARCHAR(20)    NOT NULL,
        PostingDate   DATE           NOT NULL,
        TotalAmount   DECIMAL(18, 2) NOT NULL,
        SyncStatus    VARCHAR(20)    NULL CONSTRAINT DF_Staging_Invoices_SyncStatus DEFAULT ('Pending'),
        ErrorMessage  VARCHAR(255)   NULL
    );
END;
GO

IF OBJECT_ID('dbo.Staging_InvoiceLines', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Staging_InvoiceLines (
        LineID        INT            IDENTITY(1,1) NOT NULL PRIMARY KEY,
        ExternalDocNo VARCHAR(50)    NOT NULL,
        [LineNo]      INT            NOT NULL,
        GLAccountNo   VARCHAR(20)    NOT NULL,
        LineAmount    DECIMAL(18, 2) NOT NULL,
        TaxAmount     DECIMAL(18, 2) NOT NULL
    );
END;
GO

IF OBJECT_ID('dbo.Integration_AuditLog', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Integration_AuditLog (
        LogID         INT           IDENTITY(1,1) NOT NULL PRIMARY KEY,
        ExternalDocNo VARCHAR(50)   NOT NULL,
        LoggedAt      DATETIME      NULL CONSTRAINT DF_Integration_AuditLog_LoggedAt DEFAULT (GETDATE()),
        Direction     VARCHAR(20)   NOT NULL,
        PayloadJSON   NVARCHAR(MAX) NULL,
        HTTPStatus    INT           NULL
    );
END;
GO

CREATE OR ALTER PROCEDURE dbo.sp_ValidateStagingBatch
AS
BEGIN
    SET NOCOUNT ON;

    UPDATE Staging_Invoices
    SET SyncStatus = 'Pending', ErrorMessage = NULL
    WHERE SyncStatus IN ('Pending', 'Error');

    UPDATE h
    SET h.SyncStatus = 'Error',
        h.ErrorMessage = 'Invalid G/L Account: ' + l.GLAccountNo
    FROM Staging_Invoices h
    INNER JOIN Staging_InvoiceLines l ON h.ExternalDocNo = l.ExternalDocNo
    LEFT JOIN Master_Accounts m ON l.GLAccountNo = m.AccountNo
    WHERE h.SyncStatus = 'Pending' AND m.AccountNo IS NULL;

    UPDATE h
    SET h.SyncStatus = 'Error',
        h.ErrorMessage = 'Header/Line balance mismatch'
    FROM Staging_Invoices h
    INNER JOIN (
        SELECT ExternalDocNo, SUM(LineAmount + TaxAmount) AS CalcTotal
        FROM Staging_InvoiceLines
        GROUP BY ExternalDocNo
    ) l ON h.ExternalDocNo = l.ExternalDocNo
    WHERE h.SyncStatus = 'Pending' AND h.TotalAmount <> l.CalcTotal;

    UPDATE Staging_Invoices
    SET SyncStatus = 'Validated'
    WHERE SyncStatus = 'Pending';
END;
GO
