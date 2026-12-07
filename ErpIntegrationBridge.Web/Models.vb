Imports System.Collections.Generic

Namespace Models
    Public Class MasterAccountDto
        Public Property AccountNo As String = ""
        Public Property AccountName As String = ""
        Public Property AccountType As String = ""
    End Class

    Public Class StagingLineDto
        Public Property LineID As Integer
        Public Property ExternalDocNo As String = ""
        Public Property LineNo As Integer
        Public Property GLAccountNo As String = ""
        Public Property LineAmount As Decimal
        Public Property TaxAmount As Decimal
    End Class

    Public Class StagingInvoiceDto
        Public Property StagingID As Integer
        Public Property ExternalDocNo As String = ""
        Public Property CustomerNo As String = ""
        Public Property PostingDate As String = ""
        Public Property TotalAmount As Decimal
        Public Property CalculatedLineTotal As Decimal
        Public Property SyncStatus As String = "Pending"
        Public Property ErrorMessage As String
        Public Property Lines As New List(Of StagingLineDto)()
    End Class

    Public Class AuditLogDto
        Public Property LogID As Integer
        Public Property ExternalDocNo As String = ""
        Public Property Direction As String = "Outbound"
        Public Property LoggedAt As String = ""
        Public Property HTTPStatus As Integer
        Public Property PayloadJSON As String = ""
    End Class

    Public Class DashboardSummaryDto
        Public Property TotalInvoices As Integer
        Public Property PendingCount As Integer
        Public Property ValidatedCount As Integer
        Public Property ErrorCount As Integer
        Public Property SyncedCount As Integer
        Public Property AuditLogCount As Integer
    End Class

    Public Class DashboardMetadataDto
        Public Property ActiveServer As String = ""
        Public Property ActiveDatabase As String = ""
        Public Property Customers As New List(Of String)()
        Public Property AccountTypes As New List(Of String)()
        Public Property StoredProcedures As New List(Of String)()
        Public Property Tables As New List(Of String)()
    End Class

    Public Class DashboardResponseDto
        Public Property Summary As New DashboardSummaryDto()
        Public Property Invoices As New List(Of StagingInvoiceDto)()
        Public Property MasterAccounts As New List(Of MasterAccountDto)()
        Public Property AuditLogs As New List(Of AuditLogDto)()
        Public Property Metadata As New DashboardMetadataDto()
    End Class

    Public Class CreateLineInput
        Public Property LineNo As Integer
        Public Property GLAccountNo As String = ""
        Public Property LineAmount As Decimal
        Public Property TaxAmount As Decimal
    End Class

    Public Class CreateInvoiceRequest
        Public Property ExternalDocNo As String = ""
        Public Property CustomerNo As String = ""
        Public Property PostingDate As String = ""
        Public Property TotalAmount As Decimal
        Public Property Lines As New List(Of CreateLineInput)()
    End Class

    Public Class RepairLineInput
        Public Property LineID As Integer
        Public Property LineNo As Integer
        Public Property GLAccountNo As String = ""
        Public Property LineAmount As Decimal
        Public Property TaxAmount As Decimal
    End Class

    Public Class RepairInvoiceRequest
        Public Property CustomerNo As String
        Public Property PostingDate As String
        Public Property TotalAmount As Decimal?
        Public Property RevalidateImmediately As Boolean
        Public Property Lines As New List(Of RepairLineInput)()
    End Class

    Public Class SyncResultItemDto
        Public Property ExternalDocNo As String = ""
        Public Property HttpStatus As Integer
        Public Property PayloadJson As String = ""
    End Class

    Public Class SyncResponseDto
        Public Property SyncedCount As Integer
        Public Property Message As String = ""
        Public Property Payloads As New List(Of SyncResultItemDto)()
    End Class

    Public Class ActionResponseDto
        Public Property Success As Boolean
        Public Property Message As String = ""
        Public Property SqlCommand As String = ""
    End Class

    Public Class BridgeRuntimeSettings
        Public Property SqlServer As String = ""
        Public Property Database As String = ""
        Public Property UseIntegratedSecurity As Boolean = True
        Public Property SqlUsername As String = ""
        Public Property SqlPassword As String = ""
        Public Property BcTargetMode As String = "MockLocal"
        Public Property BcTargetUrl As String = ""
        Public Property BcBearerToken As String = ""
        Public Property DefaultLineType As String = "Account"
        Public Property DefaultCurrencyCode As String = ""
        Public Property IncludeDocumentDate As Boolean = False
        Public Property DocNoPrefix As String = "POS-"
        Public Property CustomerPrefix As String = "CUST-"
        Public Property DefaultTaxRatePercent As Decimal = 5D
        Public Property LineSequenceStep As Integer = 10000
        Public Property PollIntervalMs As Integer = 3000
        Public Property ValidationProcName As String = "dbo.sp_ValidateStagingBatch"
        Public Property MockBcStatusCode As Integer = 201
        Public Property MockBcDocPrefix As String = "BC-SI-"
        Public Property PayloadFieldMap As New Dictionary(Of String, String)()
        Public Property CustomPayloadFields As New Dictionary(Of String, String)()
    End Class

    Public Class BridgeSettingsViewDto
        Public Property SqlServer As String = ""
        Public Property Database As String = ""
        Public Property UseIntegratedSecurity As Boolean
        Public Property SqlUsername As String = ""
        Public Property HasSqlPassword As Boolean
        Public Property BcTargetMode As String = "MockLocal"
        Public Property BcTargetUrl As String = ""
        Public Property HasBearerToken As Boolean
        Public Property DefaultLineType As String = "Account"
        Public Property DefaultCurrencyCode As String = ""
        Public Property IncludeDocumentDate As Boolean
        Public Property DocNoPrefix As String = "POS-"
        Public Property CustomerPrefix As String = "CUST-"
        Public Property DefaultTaxRatePercent As Decimal
        Public Property LineSequenceStep As Integer
        Public Property PollIntervalMs As Integer
        Public Property ValidationProcName As String = ""
        Public Property MockBcStatusCode As Integer
        Public Property MockBcDocPrefix As String = ""
        Public Property PayloadFieldMap As New Dictionary(Of String, String)()
        Public Property CustomPayloadFields As New Dictionary(Of String, String)()
    End Class

    Public Class UpdateSettingsRequest
        Public Property SqlServer As String = ""
        Public Property Database As String = ""
        Public Property UseIntegratedSecurity As Boolean = True
        Public Property SqlUsername As String = ""
        Public Property SqlPassword As String = ""
        Public Property BcTargetMode As String = "MockLocal"
        Public Property BcTargetUrl As String = ""
        Public Property BcBearerToken As String = ""
        Public Property ClearBearerToken As Boolean = False
        Public Property DefaultLineType As String = "Account"
        Public Property DefaultCurrencyCode As String = ""
        Public Property IncludeDocumentDate As Boolean = False
        Public Property DocNoPrefix As String = "POS-"
        Public Property CustomerPrefix As String = "CUST-"
        Public Property DefaultTaxRatePercent As Decimal = 5D
        Public Property LineSequenceStep As Integer = 10000
        Public Property PollIntervalMs As Integer = 3000
        Public Property ValidationProcName As String = "dbo.sp_ValidateStagingBatch"
        Public Property MockBcStatusCode As Integer = 201
        Public Property MockBcDocPrefix As String = "BC-SI-"
        Public Property PayloadFieldMap As Dictionary(Of String, String)
        Public Property CustomPayloadFields As Dictionary(Of String, String)
    End Class

    Public Class BulkImportRequest
        Public Property Format As String = "csv"
        Public Property Content As String = ""
        Public Property ValidateImmediately As Boolean = False
        Public Property HasHeaderRow As Boolean?
        Public Property ColumnMap As Dictionary(Of String, Integer)
    End Class

    Public Class DemoSeedRequest
        Public Property InvoiceCount As Integer = 3
        Public Property BaseLineAmount As Decimal = 150D
        Public Property IncludeErrorInvoice As Boolean = True
        Public Property SyncFirstInvoice As Boolean = True
    End Class

    Public Class MockBcInvoiceRecord
        Public Property Id As String = ""
        Public Property Number As String = ""
        Public Property ExternalDocumentNumber As String = ""
        Public Property CustomerNumber As String = ""
        Public Property TotalAmountIncludingTax As Decimal
        Public Property HttpStatus As Integer
        Public Property ReceivedAt As String = ""
        Public Property RawJson As String = ""
    End Class
End Namespace
