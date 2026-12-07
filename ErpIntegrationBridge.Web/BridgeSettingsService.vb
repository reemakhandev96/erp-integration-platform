Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Text.Json
Imports ErpIntegrationBridge.Web.Models
Imports Microsoft.Data.SqlClient
Imports Microsoft.Extensions.Configuration
Imports Microsoft.Extensions.Hosting

Namespace Services
    Public Class BridgeSettingsService
        Private ReadOnly _settingsFilePath As String
        Private ReadOnly _lock As New Object()
        Private _current As BridgeRuntimeSettings
        Private Shared ReadOnly JsonOpts As New JsonSerializerOptions With {.WriteIndented = True}

        Public Shared Function CreateDefaultFieldMap() As Dictionary(Of String, String)
            Return New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {
                {"externalDocumentNumber", "externalDocumentNumber"},
                {"customerNumber", "customerNumber"},
                {"postingDate", "postingDate"},
                {"documentDate", "documentDate"},
                {"currencyCode", "currencyCode"},
                {"totalAmountIncludingTax", "totalAmountIncludingTax"},
                {"salesInvoiceLines", "salesInvoiceLines"},
                {"sequence", "sequence"},
                {"lineType", "lineType"},
                {"accountNumber", "accountNumber"},
                {"amountExcludingTax", "amountExcludingTax"},
                {"totalTaxAmount", "totalTaxAmount"}
            }
        End Function

        Public Sub New(configuration As IConfiguration, env As IHostEnvironment)
            _settingsFilePath = Path.Combine(env.ContentRootPath, "bridge-settings.json")
            _current = LoadInitialSettings(configuration)
        End Sub

        Private Function LoadInitialSettings(configuration As IConfiguration) As BridgeRuntimeSettings
            Dim s As BridgeRuntimeSettings = Nothing
            If File.Exists(_settingsFilePath) Then
                Try
                    s = JsonSerializer.Deserialize(Of BridgeRuntimeSettings)(File.ReadAllText(_settingsFilePath))
                Catch
                    s = Nothing
                End Try
            End If

            If s Is Nothing Then
                Dim cs = configuration.GetConnectionString("DefaultConnection")
                If String.IsNullOrWhiteSpace(cs) Then
                    cs = Environment.GetEnvironmentVariable("ERP_BRIDGE_CONN")
                End If
                Dim builder As New SqlConnectionStringBuilder(If(String.IsNullOrWhiteSpace(cs), "", cs))

                s = New BridgeRuntimeSettings With {
                    .SqlServer = builder.DataSource,
                    .Database = builder.InitialCatalog,
                    .UseIntegratedSecurity = builder.IntegratedSecurity,
                    .SqlUsername = If(builder.UserID, ""),
                    .SqlPassword = If(builder.Password, "")
                }

                Dim defaults = configuration.GetSection("BridgeDefaults")
                If defaults.Exists() Then
                    If Not String.IsNullOrWhiteSpace(defaults("DocNoPrefix")) Then s.DocNoPrefix = defaults("DocNoPrefix")
                    If Not String.IsNullOrWhiteSpace(defaults("CustomerPrefix")) Then s.CustomerPrefix = defaults("CustomerPrefix")
                    If Not String.IsNullOrWhiteSpace(defaults("DefaultLineType")) Then s.DefaultLineType = defaults("DefaultLineType")
                    If Not String.IsNullOrWhiteSpace(defaults("ValidationProcName")) Then s.ValidationProcName = defaults("ValidationProcName")
                    If Not String.IsNullOrWhiteSpace(defaults("MockBcDocPrefix")) Then s.MockBcDocPrefix = defaults("MockBcDocPrefix")
                    Dim taxVal As Decimal
                    If Decimal.TryParse(defaults("DefaultTaxRatePercent"), taxVal) Then s.DefaultTaxRatePercent = taxVal
                    Dim stepVal As Integer
                    If Integer.TryParse(defaults("LineSequenceStep"), stepVal) AndAlso stepVal > 0 Then s.LineSequenceStep = stepVal
                    Dim pollVal As Integer
                    If Integer.TryParse(defaults("PollIntervalMs"), pollVal) AndAlso pollVal >= 1000 Then s.PollIntervalMs = pollVal
                    Dim codeVal As Integer
                    If Integer.TryParse(defaults("MockBcStatusCode"), codeVal) AndAlso codeVal >= 100 Then s.MockBcStatusCode = codeVal
                End If
            End If

            EnsureDefaults(s)
            Return s
        End Function

        Private Shared Sub EnsureDefaults(s As BridgeRuntimeSettings)
            If String.IsNullOrWhiteSpace(s.BcTargetMode) Then s.BcTargetMode = "MockLocal"
            If String.IsNullOrWhiteSpace(s.DefaultLineType) Then s.DefaultLineType = "Account"
            If String.IsNullOrWhiteSpace(s.DocNoPrefix) Then s.DocNoPrefix = "POS-"
            If String.IsNullOrWhiteSpace(s.CustomerPrefix) Then s.CustomerPrefix = "CUST-"
            If String.IsNullOrWhiteSpace(s.ValidationProcName) Then s.ValidationProcName = "dbo.sp_ValidateStagingBatch"
            If String.IsNullOrWhiteSpace(s.MockBcDocPrefix) Then s.MockBcDocPrefix = "BC-SI-"
            If s.LineSequenceStep <= 0 Then s.LineSequenceStep = 10000
            If s.PollIntervalMs < 1000 Then s.PollIntervalMs = 3000
            If s.MockBcStatusCode < 100 OrElse s.MockBcStatusCode > 599 Then s.MockBcStatusCode = 201

            Dim baseMap = CreateDefaultFieldMap()
            If s.PayloadFieldMap Is Nothing Then
                s.PayloadFieldMap = baseMap
            Else
                For Each kvp In baseMap
                    If Not s.PayloadFieldMap.ContainsKey(kvp.Key) OrElse String.IsNullOrWhiteSpace(s.PayloadFieldMap(kvp.Key)) Then
                        s.PayloadFieldMap(kvp.Key) = kvp.Value
                    End If
                Next
            End If
            If s.CustomPayloadFields Is Nothing Then
                s.CustomPayloadFields = New Dictionary(Of String, String)()
            End If
        End Sub

        Public Function GetCurrent() As BridgeRuntimeSettings
            SyncLock _lock
                Return New BridgeRuntimeSettings With {
                    .SqlServer = _current.SqlServer,
                    .Database = _current.Database,
                    .UseIntegratedSecurity = _current.UseIntegratedSecurity,
                    .SqlUsername = _current.SqlUsername,
                    .SqlPassword = _current.SqlPassword,
                    .BcTargetMode = _current.BcTargetMode,
                    .BcTargetUrl = _current.BcTargetUrl,
                    .BcBearerToken = _current.BcBearerToken,
                    .DefaultLineType = _current.DefaultLineType,
                    .DefaultCurrencyCode = _current.DefaultCurrencyCode,
                    .IncludeDocumentDate = _current.IncludeDocumentDate,
                    .DocNoPrefix = _current.DocNoPrefix,
                    .CustomerPrefix = _current.CustomerPrefix,
                    .DefaultTaxRatePercent = _current.DefaultTaxRatePercent,
                    .LineSequenceStep = _current.LineSequenceStep,
                    .PollIntervalMs = _current.PollIntervalMs,
                    .ValidationProcName = _current.ValidationProcName,
                    .MockBcStatusCode = _current.MockBcStatusCode,
                    .MockBcDocPrefix = _current.MockBcDocPrefix,
                    .PayloadFieldMap = New Dictionary(Of String, String)(_current.PayloadFieldMap),
                    .CustomPayloadFields = New Dictionary(Of String, String)(_current.CustomPayloadFields)
                }
            End SyncLock
        End Function

        Public Function GetSafePublicView() As BridgeSettingsViewDto
            Dim s = GetCurrent()
            Return New BridgeSettingsViewDto With {
                .SqlServer = s.SqlServer,
                .Database = s.Database,
                .UseIntegratedSecurity = s.UseIntegratedSecurity,
                .SqlUsername = s.SqlUsername,
                .HasSqlPassword = Not String.IsNullOrWhiteSpace(s.SqlPassword),
                .BcTargetMode = s.BcTargetMode,
                .BcTargetUrl = s.BcTargetUrl,
                .HasBearerToken = Not String.IsNullOrWhiteSpace(s.BcBearerToken),
                .DefaultLineType = s.DefaultLineType,
                .DefaultCurrencyCode = s.DefaultCurrencyCode,
                .IncludeDocumentDate = s.IncludeDocumentDate,
                .DocNoPrefix = s.DocNoPrefix,
                .CustomerPrefix = s.CustomerPrefix,
                .DefaultTaxRatePercent = s.DefaultTaxRatePercent,
                .LineSequenceStep = s.LineSequenceStep,
                .PollIntervalMs = s.PollIntervalMs,
                .ValidationProcName = s.ValidationProcName,
                .MockBcStatusCode = s.MockBcStatusCode,
                .MockBcDocPrefix = s.MockBcDocPrefix,
                .PayloadFieldMap = s.PayloadFieldMap,
                .CustomPayloadFields = s.CustomPayloadFields
            }
        End Function

        Public Function BuildConnectionString(Optional candidate As UpdateSettingsRequest = Nothing, Optional overrideDatabase As String = Nothing) As String
            Dim s = GetCurrent()
            Dim server = If(candidate IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(candidate.SqlServer), candidate.SqlServer.Trim(), s.SqlServer)
            Dim db = If(overrideDatabase IsNot Nothing, overrideDatabase,
                If(candidate IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(candidate.Database), candidate.Database.Trim(), s.Database))
            Dim integrated = If(candidate IsNot Nothing, candidate.UseIntegratedSecurity, s.UseIntegratedSecurity)
            Dim user = If(candidate IsNot Nothing AndAlso candidate.SqlUsername IsNot Nothing, candidate.SqlUsername.Trim(), s.SqlUsername)
            Dim pwd = s.SqlPassword
            If candidate IsNot Nothing AndAlso Not String.IsNullOrEmpty(candidate.SqlPassword) Then
                pwd = candidate.SqlPassword
            End If

            Dim b As New SqlConnectionStringBuilder() With {
                .DataSource = server,
                .InitialCatalog = db,
                .IntegratedSecurity = integrated,
                .TrustServerCertificate = True,
                .ConnectTimeout = 5
            }

            If Not integrated Then
                b.UserID = user
                b.Password = pwd
            End If

            Return b.ConnectionString
        End Function

        Public Sub Update(req As UpdateSettingsRequest)
            If req Is Nothing Then Throw New ArgumentException("Settings payload is required.")
            If String.IsNullOrWhiteSpace(req.SqlServer) Then Throw New ArgumentException("SQL Server instance is required.")
            If String.IsNullOrWhiteSpace(req.Database) Then Throw New ArgumentException("Database name is required.")

            SyncLock _lock
                _current.SqlServer = req.SqlServer.Trim()
                _current.Database = req.Database.Trim()
                _current.UseIntegratedSecurity = req.UseIntegratedSecurity
                _current.SqlUsername = If(req.SqlUsername, "").Trim()
                If Not String.IsNullOrEmpty(req.SqlPassword) Then
                    _current.SqlPassword = req.SqlPassword
                End If

                _current.BcTargetMode = If(String.Equals(req.BcTargetMode, "CustomUrl", StringComparison.OrdinalIgnoreCase), "CustomUrl", "MockLocal")
                _current.BcTargetUrl = If(req.BcTargetUrl, "").Trim()
                If req.ClearBearerToken Then
                    _current.BcBearerToken = ""
                ElseIf Not String.IsNullOrEmpty(req.BcBearerToken) Then
                    _current.BcBearerToken = req.BcBearerToken.Trim()
                End If

                _current.DefaultLineType = If(String.IsNullOrWhiteSpace(req.DefaultLineType), "Account", req.DefaultLineType.Trim())
                _current.DefaultCurrencyCode = If(req.DefaultCurrencyCode, "").Trim().ToUpperInvariant()
                _current.IncludeDocumentDate = req.IncludeDocumentDate
                _current.DocNoPrefix = If(String.IsNullOrWhiteSpace(req.DocNoPrefix), "POS-", req.DocNoPrefix.Trim())
                _current.CustomerPrefix = If(String.IsNullOrWhiteSpace(req.CustomerPrefix), "CUST-", req.CustomerPrefix.Trim())
                _current.DefaultTaxRatePercent = If(req.DefaultTaxRatePercent < 0D, 0D, req.DefaultTaxRatePercent)
                _current.LineSequenceStep = If(req.LineSequenceStep > 0, req.LineSequenceStep, 10000)
                _current.PollIntervalMs = If(req.PollIntervalMs >= 1000, req.PollIntervalMs, 3000)
                _current.ValidationProcName = If(String.IsNullOrWhiteSpace(req.ValidationProcName), "dbo.sp_ValidateStagingBatch", req.ValidationProcName.Trim())
                _current.MockBcStatusCode = If(req.MockBcStatusCode >= 100 AndAlso req.MockBcStatusCode <= 599, req.MockBcStatusCode, 201)
                _current.MockBcDocPrefix = If(String.IsNullOrWhiteSpace(req.MockBcDocPrefix), "BC-SI-", req.MockBcDocPrefix.Trim())

                If req.PayloadFieldMap IsNot Nothing Then
                    Dim merged = CreateDefaultFieldMap()
                    For Each kvp In req.PayloadFieldMap
                        If merged.ContainsKey(kvp.Key) AndAlso Not String.IsNullOrWhiteSpace(kvp.Value) Then
                            merged(kvp.Key) = kvp.Value.Trim()
                        End If
                    Next
                    _current.PayloadFieldMap = merged
                End If

                If req.CustomPayloadFields IsNot Nothing Then
                    Dim cleaned As New Dictionary(Of String, String)()
                    For Each kvp In req.CustomPayloadFields
                        If Not String.IsNullOrWhiteSpace(kvp.Key) Then
                            cleaned(kvp.Key.Trim()) = If(kvp.Value, "").Trim()
                        End If
                    Next
                    _current.CustomPayloadFields = cleaned
                End If

                File.WriteAllText(_settingsFilePath, JsonSerializer.Serialize(_current, JsonOpts))
            End SyncLock
        End Sub
    End Class
End Namespace
