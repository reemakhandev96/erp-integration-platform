Imports System
Imports System.Collections.Generic
Imports System.Data
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Net.Http
Imports System.Net.Http.Headers
Imports System.Text
Imports System.Text.Json
Imports System.Threading.Tasks
Imports ErpIntegrationBridge.Web.Models
Imports ErpIntegrationBridge.Web.Services
Imports Microsoft.Data.SqlClient
Imports Microsoft.VisualBasic.FileIO

Namespace Data
    Public Class BridgeRepository
        Private ReadOnly _settings As BridgeSettingsService
        Private ReadOnly _httpFactory As IHttpClientFactory
        Private Shared ReadOnly JsonOpts As New JsonSerializerOptions With {
            .WriteIndented = True,
            .PropertyNameCaseInsensitive = True
        }

        Public Sub New(settings As BridgeSettingsService, httpFactory As IHttpClientFactory)
            _settings = settings
            _httpFactory = httpFactory
        End Sub

        Private Function GetConnectionString() As String
            Return _settings.BuildConnectionString()
        End Function

        Public Async Function TestConnectionAsync(Optional candidate As UpdateSettingsRequest = Nothing) As Task(Of String)
            Dim cs = _settings.BuildConnectionString(candidate)
            Using conn As New SqlConnection(cs)
                Await conn.OpenAsync()
                Using cmd As New SqlCommand("SELECT DB_NAME()", conn)
                    Dim dbName = Convert.ToString(Await cmd.ExecuteScalarAsync())
                    Return If(String.IsNullOrWhiteSpace(dbName), "Connected", dbName)
                End Using
            End Using
        End Function

        Public Async Function ListDatabasesAsync(Optional candidate As UpdateSettingsRequest = Nothing) As Task(Of List(Of String))
            Dim dbs As New List(Of String)()
            Dim cs = _settings.BuildConnectionString(candidate, "master")
            Using conn As New SqlConnection(cs)
                Await conn.OpenAsync()
                Using cmd As New SqlCommand("SELECT name FROM sys.databases WHERE state_desc = 'ONLINE' AND database_id > 4 ORDER BY name", conn)
                    Using rdr = Await cmd.ExecuteReaderAsync()
                        While Await rdr.ReadAsync()
                            dbs.Add(rdr("name").ToString())
                        End While
                    End Using
                End Using
            End Using
            Return dbs
        End Function

        Public Async Function GetDashboardDataAsync() As Task(Of DashboardResponseDto)
            Dim response As New DashboardResponseDto()
            Dim cfg = _settings.GetCurrent()
            response.Metadata.ActiveServer = cfg.SqlServer
            response.Metadata.ActiveDatabase = cfg.Database

            Using conn As New SqlConnection(GetConnectionString())
                Await conn.OpenAsync()

                ' 1. Master Accounts
                Dim accTypes As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                Dim masterSql = "SELECT AccountNo, AccountName, AccountType FROM Master_Accounts ORDER BY AccountNo"
                Using cmd As New SqlCommand(masterSql, conn)
                    Using rdr = Await cmd.ExecuteReaderAsync()
                        While Await rdr.ReadAsync()
                            Dim accType = rdr("AccountType").ToString()
                            accTypes.Add(accType)
                            response.MasterAccounts.Add(New MasterAccountDto With {
                                .AccountNo = rdr("AccountNo").ToString(),
                                .AccountName = rdr("AccountName").ToString(),
                                .AccountType = accType
                            })
                        End While
                    End Using
                End Using
                response.Metadata.AccountTypes = accTypes.OrderBy(Function(t) t).ToList()

                ' 2. Staging Invoices
                Dim customers As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                Dim invMap As New Dictionary(Of String, StagingInvoiceDto)(StringComparer.OrdinalIgnoreCase)
                Dim invSql = "SELECT StagingID, ExternalDocNo, CustomerNo, PostingDate, TotalAmount, ISNULL(SyncStatus, 'Pending') AS SyncStatus, ErrorMessage FROM Staging_Invoices ORDER BY StagingID DESC"
                Using cmd As New SqlCommand(invSql, conn)
                    Using rdr = Await cmd.ExecuteReaderAsync()
                        While Await rdr.ReadAsync()
                            Dim status = rdr("SyncStatus").ToString()
                            Dim cust = rdr("CustomerNo").ToString()
                            customers.Add(cust)
                            Dim errMsg As String = If(rdr("ErrorMessage") Is DBNull.Value, Nothing, rdr("ErrorMessage").ToString())
                            Dim dto As New StagingInvoiceDto With {
                                .StagingID = Convert.ToInt32(rdr("StagingID")),
                                .ExternalDocNo = rdr("ExternalDocNo").ToString(),
                                .CustomerNo = cust,
                                .PostingDate = Convert.ToDateTime(rdr("PostingDate")).ToString("yyyy-MM-dd"),
                                .TotalAmount = Convert.ToDecimal(rdr("TotalAmount")),
                                .SyncStatus = status,
                                .ErrorMessage = errMsg
                            }
                            response.Invoices.Add(dto)
                            If Not invMap.ContainsKey(dto.ExternalDocNo) Then
                                invMap(dto.ExternalDocNo) = dto
                            End If
                        End While
                    End Using
                End Using
                response.Metadata.Customers = customers.OrderBy(Function(c) c).ToList()

                ' 3. Staging Invoice Lines
                Dim lineSql = "SELECT LineID, ExternalDocNo, [LineNo], GLAccountNo, LineAmount, TaxAmount FROM Staging_InvoiceLines ORDER BY ExternalDocNo, [LineNo], LineID"
                Using cmd As New SqlCommand(lineSql, conn)
                    Using rdr = Await cmd.ExecuteReaderAsync()
                        While Await rdr.ReadAsync()
                            Dim docNo = rdr("ExternalDocNo").ToString()
                            Dim lineDto As New StagingLineDto With {
                                .LineID = Convert.ToInt32(rdr("LineID")),
                                .ExternalDocNo = docNo,
                                .LineNo = Convert.ToInt32(rdr("LineNo")),
                                .GLAccountNo = rdr("GLAccountNo").ToString(),
                                .LineAmount = Convert.ToDecimal(rdr("LineAmount")),
                                .TaxAmount = Convert.ToDecimal(rdr("TaxAmount"))
                            }
                            Dim parent As StagingInvoiceDto = Nothing
                            If invMap.TryGetValue(docNo, parent) Then
                                parent.Lines.Add(lineDto)
                                parent.CalculatedLineTotal += (lineDto.LineAmount + lineDto.TaxAmount)
                            End If
                        End While
                    End Using
                End Using

                ' 4. Integration Audit Log
                Dim logSql = "SELECT LogID, ExternalDocNo, Direction, LoggedAt, ISNULL(HTTPStatus, 0) AS HTTPStatus, ISNULL(PayloadJSON, '') AS PayloadJSON FROM Integration_AuditLog ORDER BY LogID DESC"
                Using cmd As New SqlCommand(logSql, conn)
                    Using rdr = Await cmd.ExecuteReaderAsync()
                        While Await rdr.ReadAsync()
                            Dim loggedAtStr = If(rdr("LoggedAt") Is DBNull.Value, "", Convert.ToDateTime(rdr("LoggedAt")).ToString("yyyy-MM-dd HH:mm:ss"))
                            response.AuditLogs.Add(New AuditLogDto With {
                                .LogID = Convert.ToInt32(rdr("LogID")),
                                .ExternalDocNo = rdr("ExternalDocNo").ToString(),
                                .Direction = rdr("Direction").ToString(),
                                .LoggedAt = loggedAtStr,
                                .HTTPStatus = Convert.ToInt32(rdr("HTTPStatus")),
                                .PayloadJSON = rdr("PayloadJSON").ToString()
                            })
                        End While
                    End Using
                End Using

                ' 5. Dynamic SQL Schema Metadata (Tables & Stored Procedures)
                Dim metaSql = "
                    SELECT TABLE_SCHEMA + '.' + TABLE_NAME AS ObjName, 'TABLE' AS ObjType FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_TYPE = 'BASE TABLE'
                    UNION ALL
                    SELECT SPECIFIC_SCHEMA + '.' + SPECIFIC_NAME AS ObjName, 'PROC' AS ObjType FROM INFORMATION_SCHEMA.ROUTINES WHERE ROUTINE_TYPE = 'PROCEDURE'
                    ORDER BY ObjType, ObjName"
                Using cmd As New SqlCommand(metaSql, conn)
                    Using rdr = Await cmd.ExecuteReaderAsync()
                        While Await rdr.ReadAsync()
                            Dim objName = rdr("ObjName").ToString()
                            If rdr("ObjType").ToString() = "TABLE" Then
                                response.Metadata.Tables.Add(objName)
                            Else
                                response.Metadata.StoredProcedures.Add(objName)
                            End If
                        End While
                    End Using
                End Using
            End Using

            response.Summary.TotalInvoices = response.Invoices.Count
            response.Summary.PendingCount = response.Invoices.Where(Function(i) String.Equals(i.SyncStatus, "Pending", StringComparison.OrdinalIgnoreCase)).Count()
            response.Summary.ValidatedCount = response.Invoices.Where(Function(i) String.Equals(i.SyncStatus, "Validated", StringComparison.OrdinalIgnoreCase)).Count()
            response.Summary.ErrorCount = response.Invoices.Where(Function(i) String.Equals(i.SyncStatus, "Error", StringComparison.OrdinalIgnoreCase)).Count()
            response.Summary.SyncedCount = response.Invoices.Where(Function(i) String.Equals(i.SyncStatus, "Synced", StringComparison.OrdinalIgnoreCase)).Count()
            response.Summary.AuditLogCount = response.AuditLogs.Count

            Return response
        End Function

        Private Async Function ResolveVerifiedProcedureNameAsync(conn As SqlConnection, configuredName As String) As Task(Of String)
            Dim raw = If(configuredName, "").Trim()
            Dim schemaPart = "dbo"
            Dim procPart = raw
            If raw.Contains("."c) Then
                Dim pieces = raw.Split("."c, 2)
                schemaPart = pieces(0).Trim("["c, "]"c, " "c)
                procPart = pieces(1).Trim("["c, "]"c, " "c)
            End If

            Dim checkSql = "SELECT QUOTENAME(SPECIFIC_SCHEMA) + '.' + QUOTENAME(SPECIFIC_NAME) FROM INFORMATION_SCHEMA.ROUTINES WHERE ROUTINE_TYPE = 'PROCEDURE' AND SPECIFIC_SCHEMA = @Schema AND SPECIFIC_NAME = @Name"
            Using cmd As New SqlCommand(checkSql, conn)
                cmd.Parameters.AddWithValue("@Schema", schemaPart)
                cmd.Parameters.AddWithValue("@Name", procPart)
                Dim verified = TryCast(Await cmd.ExecuteScalarAsync(), String)
                If String.IsNullOrWhiteSpace(verified) Then
                    Throw New InvalidOperationException($"Configured stored procedure '{configuredName}' was not found in the database.")
                End If
                Return verified
            End Using
        End Function

        Public Async Function RunValidationAsync() As Task(Of ActionResponseDto)
            Dim cfg = _settings.GetCurrent()
            Dim executedProc As String

            Using conn As New SqlConnection(GetConnectionString())
                Await conn.OpenAsync()
                executedProc = Await ResolveVerifiedProcedureNameAsync(conn, cfg.ValidationProcName)
                Using cmd As New SqlCommand(executedProc, conn)
                    cmd.CommandType = CommandType.StoredProcedure
                    Await cmd.ExecuteNonQueryAsync()
                End Using
            End Using

            Return New ActionResponseDto With {
                .Success = True,
                .Message = $"Executed {cfg.ValidationProcName} across Pending and Error invoices.",
                .SqlCommand = $"EXEC {executedProc}"
            }
        End Function

        Public Async Function CreateInvoiceAsync(req As CreateInvoiceRequest) As Task(Of ActionResponseDto)
            If req Is Nothing OrElse String.IsNullOrWhiteSpace(req.ExternalDocNo) Then
                Throw New ArgumentException("ExternalDocNo is required.")
            End If
            If String.IsNullOrWhiteSpace(req.CustomerNo) Then
                Throw New ArgumentException("CustomerNo is required.")
            End If
            If req.Lines Is Nothing OrElse req.Lines.Count = 0 Then
                Throw New ArgumentException("At least one invoice line is required.")
            End If

            Using conn As New SqlConnection(GetConnectionString())
                Await conn.OpenAsync()
                Using tx = conn.BeginTransaction()
                    Try
                        Await InsertSingleInvoiceInTxAsync(conn, tx, req)
                        tx.Commit()
                    Catch
                        tx.Rollback()
                        Throw
                    End Try
                End Using
            End Using

            Return New ActionResponseDto With {
                .Success = True,
                .Message = $"Ingested POS invoice {req.ExternalDocNo.Trim()} with {req.Lines.Count} line(s) as Pending.",
                .SqlCommand = $"INSERT INTO Staging_Invoices / Staging_InvoiceLines (@DocNo = '{req.ExternalDocNo.Trim()}')"
            }
        End Function

        Public Async Function BulkImportAsync(req As BulkImportRequest) As Task(Of ActionResponseDto)
            If req Is Nothing OrElse String.IsNullOrWhiteSpace(req.Content) Then
                Throw New ArgumentException("Import content cannot be empty.")
            End If

            Dim cfg = _settings.GetCurrent()
            Dim items As List(Of CreateInvoiceRequest)
            If String.Equals(req.Format, "json", StringComparison.OrdinalIgnoreCase) Then
                items = ParseJsonImport(req.Content)
            ElseIf String.Equals(req.Format, "csv", StringComparison.OrdinalIgnoreCase) Then
                items = ParseCsvImport(req.Content, cfg.LineSequenceStep, req.ColumnMap, req.HasHeaderRow)
            Else
                Throw New ArgumentException("Unsupported import format. Use 'csv' or 'json'.")
            End If

            If items.Count = 0 Then
                Throw New ArgumentException("No valid invoice rows were found in the import payload.")
            End If

            Dim totalLines = items.Sum(Function(x) x.Lines.Count)

            Using conn As New SqlConnection(GetConnectionString())
                Await conn.OpenAsync()
                Using tx = conn.BeginTransaction()
                    Try
                        For Each item In items
                            Await InsertSingleInvoiceInTxAsync(conn, tx, item)
                        Next
                        tx.Commit()
                    Catch
                        tx.Rollback()
                        Throw
                    End Try
                End Using

                If req.ValidateImmediately Then
                    Dim procName = Await ResolveVerifiedProcedureNameAsync(conn, cfg.ValidationProcName)
                    Using valCmd As New SqlCommand(procName, conn)
                        valCmd.CommandType = CommandType.StoredProcedure
                        Await valCmd.ExecuteNonQueryAsync()
                    End Using
                End If
            End Using

            Return New ActionResponseDto With {
                .Success = True,
                .Message = $"Imported {items.Count} invoice(s) ({totalLines} line(s))" & If(req.ValidateImmediately, $" and executed {cfg.ValidationProcName}.", " as Pending."),
                .SqlCommand = $"Bulk INSERT {items.Count} Staging_Invoices / {totalLines} Staging_InvoiceLines"
            }
        End Function

        Private Async Function GetDefaultAccountFromDbAsync(conn As SqlConnection, tx As SqlTransaction) As Task(Of String)
            Using cmd As New SqlCommand("SELECT TOP 1 AccountNo FROM Master_Accounts ORDER BY CASE WHEN AccountType = 'Revenue' THEN 0 ELSE 1 END, AccountNo", conn, tx)
                Dim acc = TryCast(Await cmd.ExecuteScalarAsync(), String)
                Return acc
            End Using
        End Function

        Private Async Function InsertSingleInvoiceInTxAsync(conn As SqlConnection, tx As SqlTransaction, req As CreateInvoiceRequest) As Task
            Dim cfg = _settings.GetCurrent()
            Dim cleanDocNo = req.ExternalDocNo.Trim()
            Dim cleanCust = req.CustomerNo.Trim()
            Dim postDate As DateTime
            If Not DateTime.TryParse(req.PostingDate, CultureInfo.InvariantCulture, DateTimeStyles.None, postDate) Then
                postDate = DateTime.Today
            End If

            Using checkCmd As New SqlCommand("SELECT COUNT(1) FROM Staging_Invoices WHERE ExternalDocNo = @DocNo", conn, tx)
                checkCmd.Parameters.AddWithValue("@DocNo", cleanDocNo)
                Dim existsCount = Convert.ToInt32(Await checkCmd.ExecuteScalarAsync())
                If existsCount > 0 Then
                    Throw New InvalidOperationException($"Document '{cleanDocNo}' already exists in Staging_Invoices.")
                End If
            End Using

            Dim hdrSql = "INSERT INTO Staging_Invoices (ExternalDocNo, CustomerNo, PostingDate, TotalAmount, SyncStatus, ErrorMessage) VALUES (@DocNo, @CustNo, @PostDate, @TotalAmt, 'Pending', NULL)"
            Using hdrCmd As New SqlCommand(hdrSql, conn, tx)
                hdrCmd.Parameters.AddWithValue("@DocNo", cleanDocNo)
                hdrCmd.Parameters.AddWithValue("@CustNo", cleanCust)
                hdrCmd.Parameters.AddWithValue("@PostDate", postDate.Date)
                hdrCmd.Parameters.AddWithValue("@TotalAmt", req.TotalAmount)
                Await hdrCmd.ExecuteNonQueryAsync()
            End Using

            Dim seqIdx = 1
            For Each line In req.Lines
                Dim lineNumber = If(line.LineNo > 0, line.LineNo, seqIdx * cfg.LineSequenceStep)
                Dim gl = If(line.GLAccountNo, "").Trim()
                If String.IsNullOrWhiteSpace(gl) Then
                    Throw New ArgumentException($"GLAccountNo is required on line {seqIdx}.")
                End If

                Dim lineSql = "INSERT INTO Staging_InvoiceLines (ExternalDocNo, [LineNo], GLAccountNo, LineAmount, TaxAmount) VALUES (@DocNo, @LineNo, @GL, @LineAmt, @TaxAmt)"
                Using lineCmd As New SqlCommand(lineSql, conn, tx)
                    lineCmd.Parameters.AddWithValue("@DocNo", cleanDocNo)
                    lineCmd.Parameters.AddWithValue("@LineNo", lineNumber)
                    lineCmd.Parameters.AddWithValue("@GL", gl)
                    lineCmd.Parameters.AddWithValue("@LineAmt", line.LineAmount)
                    lineCmd.Parameters.AddWithValue("@TaxAmt", line.TaxAmount)
                    Await lineCmd.ExecuteNonQueryAsync()
                End Using
                seqIdx += 1
            Next
        End Function

        Private Shared Function ParseJsonImport(content As String) As List(Of CreateInvoiceRequest)
            Dim trimmed = content.Trim()
            If trimmed.StartsWith("[") Then
                Dim list = JsonSerializer.Deserialize(Of List(Of CreateInvoiceRequest))(trimmed, JsonOpts)
                Return If(list, New List(Of CreateInvoiceRequest)())
            Else
                Dim singleItem = JsonSerializer.Deserialize(Of CreateInvoiceRequest)(trimmed, JsonOpts)
                Dim res As New List(Of CreateInvoiceRequest)()
                If singleItem IsNot Nothing Then res.Add(singleItem)
                Return res
            End If
        End Function

        Private Shared Function NormalizeCsvHeader(raw As String) As String
            If raw Is Nothing Then Return ""
            Dim sb As New StringBuilder()
            For Each ch In raw.Trim().ToLowerInvariant()
                If Char.IsLetterOrDigit(ch) Then sb.Append(ch)
            Next
            Return sb.ToString()
        End Function

        Private Shared Function ParseFlexibleDecimal(raw As String, fieldName As String, rowNum As Integer) As Decimal
            Dim cleaned = If(raw, "").Trim().Replace("$", "").Replace("€", "").Replace("£", "")
            Dim val As Decimal
            If Decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, val) Then Return val
            If Decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.CurrentCulture, val) Then Return val
            Throw New FormatException($"CSV row {rowNum}: invalid decimal '{raw}' for {fieldName}.")
        End Function

        Private Shared Function DetectCsvDelimiter(firstNonEmptyLine As String) As String
            Dim commaCount = firstNonEmptyLine.Count(Function(c) c = ","c)
            Dim semiCount = firstNonEmptyLine.Count(Function(c) c = ";"c)
            Dim tabCount = firstNonEmptyLine.Count(Function(c) c = ControlChars.Tab)
            If tabCount > commaCount AndAlso tabCount >= semiCount Then Return vbTab
            If semiCount > commaCount Then Return ";"
            Return ","
        End Function

        Private Shared Function ParseCsvImport(content As String, defaultSeqStep As Integer, Optional explicitMap As Dictionary(Of String, Integer) = Nothing, Optional hasHeaderRow As Boolean? = Nothing) As List(Of CreateInvoiceRequest)
            Dim cleanedContent = If(content, "").TrimStart(ChrW(&HFEFF)).Trim()
            If String.IsNullOrWhiteSpace(cleanedContent) Then
                Return New List(Of CreateInvoiceRequest)()
            End If

            Dim firstLine = cleanedContent.Split({vbCrLf, vbLf, vbCr}, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()
            Dim delimiter = DetectCsvDelimiter(If(firstLine, ""))

            Dim rows As New List(Of String())()
            Using reader As New StringReader(cleanedContent)
                Using parser As New TextFieldParser(reader)
                    parser.TextFieldType = FieldType.Delimited
                    parser.SetDelimiters(delimiter)
                    parser.HasFieldsEnclosedInQuotes = True
                    parser.TrimWhiteSpace = True
                    While Not parser.EndOfData
                        Dim fields = parser.ReadFields()
                        If fields IsNot Nothing AndAlso fields.Any(Function(f) Not String.IsNullOrWhiteSpace(f)) Then
                            rows.Add(fields)
                        End If
                    End While
                End Using
            End Using

            If rows.Count = 0 Then Return New List(Of CreateInvoiceRequest)()

            Dim colIdx As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
            Dim useMappedColumns = False
            Dim startRow = 0

            If explicitMap IsNot Nothing AndAlso explicitMap.Count > 0 Then
                For Each kvp In explicitMap
                    If kvp.Value >= 0 Then
                        colIdx(kvp.Key) = kvp.Value
                    End If
                Next
                If Not colIdx.ContainsKey("doc") OrElse Not colIdx.ContainsKey("cust") OrElse Not colIdx.ContainsKey("gl") OrElse Not colIdx.ContainsKey("lineamt") Then
                    Throw New ArgumentException("Please map at least: Invoice/Doc No, Customer No, G/L Account, and Line Amount from your CSV.")
                End If
                useMappedColumns = True
                If hasHeaderRow.HasValue Then
                    startRow = If(hasHeaderRow.Value, 1, 0)
                Else
                    ' Auto-detect if row 0 is a header by checking whether the mapped LineAmount cell parses as a number
                    Dim amtIdx = colIdx("lineamt")
                    Dim dummyDec As Decimal
                    Dim firstAmt = If(amtIdx < rows(0).Length, rows(0)(amtIdx).Trim().Replace("$", "").Replace("€", "").Replace("£", ""), "")
                    startRow = If(Decimal.TryParse(firstAmt, NumberStyles.Any, CultureInfo.InvariantCulture, dummyDec), 0, 1)
                End If
            Else
                Dim firstRowNorm = rows(0).Select(AddressOf NormalizeCsvHeader).ToArray()
                Dim looksLikeHeader = firstRowNorm.Any(Function(h)
                                                           Return h = "externaldocno" OrElse h = "docno" OrElse h = "invoiceno" OrElse h = "documentno" OrElse
                                                                  h = "customerno" OrElse h = "glaccountno" OrElse h = "glaccount" OrElse h = "lineamount"
                                                       End Function)

                If looksLikeHeader Then
                    useMappedColumns = True
                    startRow = 1
                    For i = 0 To firstRowNorm.Length - 1
                        Select Case firstRowNorm(i)
                            Case "externaldocno", "docno", "invoiceno", "documentno", "externaldocumentnumber", "invoice"
                                If Not colIdx.ContainsKey("doc") Then colIdx("doc") = i
                            Case "customerno", "customer", "customernumber", "custno"
                                If Not colIdx.ContainsKey("cust") Then colIdx("cust") = i
                            Case "postingdate", "date", "invoicedate", "postdate"
                                If Not colIdx.ContainsKey("date") Then colIdx("date") = i
                            Case "totalamount", "headertotal", "total", "totalamountincludingtax", "invoicetotal"
                                If Not colIdx.ContainsKey("total") Then colIdx("total") = i
                            Case "lineno", "sequence", "seq", "linenumber"
                                If Not colIdx.ContainsKey("lineno") Then colIdx("lineno") = i
                            Case "glaccountno", "glaccount", "gl", "accountno", "accountnumber", "account"
                                If Not colIdx.ContainsKey("gl") Then colIdx("gl") = i
                            Case "lineamount", "amountexcludingtax", "netamount", "subtotal", "amount"
                                If Not colIdx.ContainsKey("lineamt") Then colIdx("lineamt") = i
                            Case "taxamount", "totaltaxamount", "tax", "vat", "vatamount"
                                If Not colIdx.ContainsKey("tax") Then colIdx("tax") = i
                        End Select
                    Next

                    If Not colIdx.ContainsKey("doc") OrElse Not colIdx.ContainsKey("cust") OrElse Not colIdx.ContainsKey("gl") OrElse Not colIdx.ContainsKey("lineamt") Then
                        Throw New ArgumentException("CSV header must include at least: ExternalDocNo, CustomerNo, GLAccountNo, and LineAmount.")
                    End If
                End If
            End If

            Dim grouped As New Dictionary(Of String, CreateInvoiceRequest)(StringComparer.OrdinalIgnoreCase)
            Dim autoComputeHeaderTotal As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

            For rIdx = startRow To rows.Count - 1
                Dim parts = rows(rIdx)
                Dim displayRow = rIdx + 1

                Dim docNo As String = ""
                Dim custNo As String = ""
                Dim postDate As String = DateTime.Today.ToString("yyyy-MM-dd")
                Dim hdrTotal As Decimal? = Nothing
                Dim seqNo As Integer = 0
                Dim gl As String = ""
                Dim lineAmt As Decimal = 0D
                Dim taxAmt As Decimal = 0D

                If useMappedColumns Then
                    Dim getVal = Function(key As String) As String
                                     Dim idx As Integer
                                     If colIdx.TryGetValue(key, idx) AndAlso idx < parts.Length Then
                                         Return parts(idx).Trim()
                                     End If
                                     Return ""
                                 End Function

                    docNo = getVal("doc")
                    custNo = getVal("cust")
                    Dim rawDate = getVal("date")
                    If Not String.IsNullOrWhiteSpace(rawDate) Then postDate = rawDate
                    Dim rawTotal = getVal("total")
                    If Not String.IsNullOrWhiteSpace(rawTotal) Then hdrTotal = ParseFlexibleDecimal(rawTotal, "TotalAmount", displayRow)
                    Dim rawSeq = getVal("lineno")
                    If Not String.IsNullOrWhiteSpace(rawSeq) Then Integer.TryParse(rawSeq, NumberStyles.Integer, CultureInfo.InvariantCulture, seqNo)
                    gl = getVal("gl")
                    lineAmt = ParseFlexibleDecimal(getVal("lineamt"), "LineAmount", displayRow)
                    Dim rawTax = getVal("tax")
                    If Not String.IsNullOrWhiteSpace(rawTax) Then taxAmt = ParseFlexibleDecimal(rawTax, "TaxAmount", displayRow)
                ElseIf parts.Length >= 8 Then
                    docNo = parts(0).Trim()
                    custNo = parts(1).Trim()
                    postDate = If(String.IsNullOrWhiteSpace(parts(2)), postDate, parts(2).Trim())
                    hdrTotal = ParseFlexibleDecimal(parts(3), "TotalAmount", displayRow)
                    Integer.TryParse(parts(4).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, seqNo)
                    gl = parts(5).Trim()
                    lineAmt = ParseFlexibleDecimal(parts(6), "LineAmount", displayRow)
                    taxAmt = If(String.IsNullOrWhiteSpace(parts(7)), 0D, ParseFlexibleDecimal(parts(7), "TaxAmount", displayRow))
                ElseIf parts.Length = 7 Then
                    docNo = parts(0).Trim()
                    custNo = parts(1).Trim()
                    Dim p2 = parts(2).Trim()
                    Dim dummyDec As Decimal
                    Dim parsedDt As DateTime
                    If Not Decimal.TryParse(p2, NumberStyles.Any, CultureInfo.InvariantCulture, dummyDec) AndAlso DateTime.TryParse(p2, parsedDt) Then
                        ' Format: DocNo, CustomerNo, PostingDate, TotalAmount, GLAccountNo, LineAmount, TaxAmount
                        postDate = p2
                        hdrTotal = ParseFlexibleDecimal(parts(3), "TotalAmount", displayRow)
                        gl = parts(4).Trim()
                        lineAmt = ParseFlexibleDecimal(parts(5), "LineAmount", displayRow)
                        taxAmt = If(String.IsNullOrWhiteSpace(parts(6)), 0D, ParseFlexibleDecimal(parts(6), "TaxAmount", displayRow))
                    Else
                        ' Format: DocNo, CustomerNo, TotalAmount, LineNo, GLAccountNo, LineAmount, TaxAmount
                        hdrTotal = ParseFlexibleDecimal(p2, "TotalAmount", displayRow)
                        Integer.TryParse(parts(3).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, seqNo)
                        gl = parts(4).Trim()
                        lineAmt = ParseFlexibleDecimal(parts(5), "LineAmount", displayRow)
                        taxAmt = If(String.IsNullOrWhiteSpace(parts(6)), 0D, ParseFlexibleDecimal(parts(6), "TaxAmount", displayRow))
                    End If
                ElseIf parts.Length = 6 Then
                    docNo = parts(0).Trim()
                    custNo = parts(1).Trim()
                    hdrTotal = ParseFlexibleDecimal(parts(2), "TotalAmount", displayRow)
                    gl = parts(3).Trim()
                    lineAmt = ParseFlexibleDecimal(parts(4), "LineAmount", displayRow)
                    taxAmt = If(String.IsNullOrWhiteSpace(parts(5)), 0D, ParseFlexibleDecimal(parts(5), "TaxAmount", displayRow))
                ElseIf parts.Length = 5 Then
                    docNo = parts(0).Trim()
                    custNo = parts(1).Trim()
                    gl = parts(2).Trim()
                    lineAmt = ParseFlexibleDecimal(parts(3), "LineAmount", displayRow)
                    taxAmt = If(String.IsNullOrWhiteSpace(parts(4)), 0D, ParseFlexibleDecimal(parts(4), "TaxAmount", displayRow))
                ElseIf parts.Length = 4 Then
                    docNo = parts(0).Trim()
                    custNo = parts(1).Trim()
                    gl = parts(2).Trim()
                    lineAmt = ParseFlexibleDecimal(parts(3), "LineAmount", displayRow)
                Else
                    Throw New ArgumentException($"CSV row {displayRow} has {parts.Length} column(s). Expected 4 to 8 columns or a header row.")
                End If

                If String.IsNullOrWhiteSpace(docNo) Then Throw New ArgumentException($"CSV row {displayRow}: ExternalDocNo cannot be blank.")
                If String.IsNullOrWhiteSpace(custNo) Then Throw New ArgumentException($"CSV row {displayRow}: CustomerNo cannot be blank.")
                If String.IsNullOrWhiteSpace(gl) Then Throw New ArgumentException($"CSV row {displayRow}: GLAccountNo cannot be blank.")

                Dim inv As CreateInvoiceRequest = Nothing
                If Not grouped.TryGetValue(docNo, inv) Then
                    inv = New CreateInvoiceRequest With {
                        .ExternalDocNo = docNo,
                        .CustomerNo = custNo,
                        .PostingDate = postDate,
                        .TotalAmount = If(hdrTotal.HasValue, hdrTotal.Value, 0D)
                    }
                    If Not hdrTotal.HasValue Then autoComputeHeaderTotal.Add(docNo)
                    grouped(docNo) = inv
                End If

                If seqNo <= 0 Then seqNo = (inv.Lines.Count + 1) * defaultSeqStep
                inv.Lines.Add(New CreateLineInput With {
                    .LineNo = seqNo,
                    .GLAccountNo = gl,
                    .LineAmount = lineAmt,
                    .TaxAmount = taxAmt
                })
            Next

            For Each docKey In autoComputeHeaderTotal
                Dim inv = grouped(docKey)
                inv.TotalAmount = inv.Lines.Sum(Function(l) l.LineAmount + l.TaxAmount)
            Next

            Return grouped.Values.ToList()
        End Function

        Public Async Function RepairInvoiceAsync(docNo As String, req As RepairInvoiceRequest) As Task(Of ActionResponseDto)
            If String.IsNullOrWhiteSpace(docNo) Then
                Throw New ArgumentException("Document number is required.")
            End If
            If req Is Nothing OrElse req.Lines Is Nothing OrElse req.Lines.Count = 0 Then
                Throw New ArgumentException("At least one line is required.")
            End If

            Dim cleanDocNo = docNo.Trim()
            Dim cfg = _settings.GetCurrent()

            Using conn As New SqlConnection(GetConnectionString())
                Await conn.OpenAsync()
                Using tx = conn.BeginTransaction()
                    Try
                        ' Track existing LineIDs so removed lines are deleted and LineID <= 0 inserts new lines
                        Dim keepIds As New List(Of Integer)()
                        Dim seqIdx = 1
                        For Each line In req.Lines
                            Dim seqVal = If(line.LineNo > 0, line.LineNo, seqIdx * cfg.LineSequenceStep)
                            If line.LineID > 0 Then
                                keepIds.Add(line.LineID)
                                Dim updLineSql = "UPDATE Staging_InvoiceLines SET [LineNo] = @LineNo, GLAccountNo = @GL, LineAmount = @LineAmt, TaxAmount = @TaxAmt WHERE LineID = @LineID AND ExternalDocNo = @DocNo"
                                Using lineCmd As New SqlCommand(updLineSql, conn, tx)
                                    lineCmd.Parameters.AddWithValue("@LineNo", seqVal)
                                    lineCmd.Parameters.AddWithValue("@GL", line.GLAccountNo.Trim())
                                    lineCmd.Parameters.AddWithValue("@LineAmt", line.LineAmount)
                                    lineCmd.Parameters.AddWithValue("@TaxAmt", line.TaxAmount)
                                    lineCmd.Parameters.AddWithValue("@LineID", line.LineID)
                                    lineCmd.Parameters.AddWithValue("@DocNo", cleanDocNo)
                                    Await lineCmd.ExecuteNonQueryAsync()
                                End Using
                            Else
                                Dim insLineSql = "INSERT INTO Staging_InvoiceLines (ExternalDocNo, [LineNo], GLAccountNo, LineAmount, TaxAmount) VALUES (@DocNo, @LineNo, @GL, @LineAmt, @TaxAmt); SELECT CAST(SCOPE_IDENTITY() AS INT);"
                                Using insCmd As New SqlCommand(insLineSql, conn, tx)
                                    insCmd.Parameters.AddWithValue("@DocNo", cleanDocNo)
                                    insCmd.Parameters.AddWithValue("@LineNo", seqVal)
                                    insCmd.Parameters.AddWithValue("@GL", line.GLAccountNo.Trim())
                                    insCmd.Parameters.AddWithValue("@LineAmt", line.LineAmount)
                                    insCmd.Parameters.AddWithValue("@TaxAmt", line.TaxAmount)
                                    Dim newId = Convert.ToInt32(Await insCmd.ExecuteScalarAsync())
                                    keepIds.Add(newId)
                                End Using
                            End If
                            seqIdx += 1
                        Next

                        ' Delete any lines removed in the UI
                        Dim existingIds As New List(Of Integer)()
                        Using getIdsCmd As New SqlCommand("SELECT LineID FROM Staging_InvoiceLines WHERE ExternalDocNo = @DocNo", conn, tx)
                            getIdsCmd.Parameters.AddWithValue("@DocNo", cleanDocNo)
                            Using rdr = Await getIdsCmd.ExecuteReaderAsync()
                                While Await rdr.ReadAsync()
                                    existingIds.Add(Convert.ToInt32(rdr("LineID")))
                                End While
                            End Using
                        End Using

                        For Each eid In existingIds
                            If Not keepIds.Contains(eid) Then
                                Using delCmd As New SqlCommand("DELETE FROM Staging_InvoiceLines WHERE LineID = @LineID AND ExternalDocNo = @DocNo", conn, tx)
                                    delCmd.Parameters.AddWithValue("@LineID", eid)
                                    delCmd.Parameters.AddWithValue("@DocNo", cleanDocNo)
                                    Await delCmd.ExecuteNonQueryAsync()
                                End Using
                            End If
                        Next

                        ' Dynamically update header fields provided
                        Dim setClauses As New List(Of String) From {"SyncStatus = 'Pending'", "ErrorMessage = NULL"}
                        If Not String.IsNullOrWhiteSpace(req.CustomerNo) Then setClauses.Add("CustomerNo = @CustNo")
                        Dim parsedDate As DateTime
                        Dim hasValidDate = Not String.IsNullOrWhiteSpace(req.PostingDate) AndAlso DateTime.TryParse(req.PostingDate, CultureInfo.InvariantCulture, DateTimeStyles.None, parsedDate)
                        If hasValidDate Then setClauses.Add("PostingDate = @PostDate")
                        If req.TotalAmount.HasValue Then setClauses.Add("TotalAmount = @TotalAmt")

                        Dim hdrSql = $"UPDATE Staging_Invoices SET {String.Join(", ", setClauses)} WHERE ExternalDocNo = @DocNo"
                        Using hdrCmd As New SqlCommand(hdrSql, conn, tx)
                            hdrCmd.Parameters.AddWithValue("@DocNo", cleanDocNo)
                            If Not String.IsNullOrWhiteSpace(req.CustomerNo) Then hdrCmd.Parameters.AddWithValue("@CustNo", req.CustomerNo.Trim())
                            If hasValidDate Then hdrCmd.Parameters.AddWithValue("@PostDate", parsedDate.Date)
                            If req.TotalAmount.HasValue Then hdrCmd.Parameters.AddWithValue("@TotalAmt", req.TotalAmount.Value)
                            Dim affected = Await hdrCmd.ExecuteNonQueryAsync()
                            If affected = 0 Then
                                Throw New KeyNotFoundException($"Invoice '{cleanDocNo}' not found in Staging_Invoices.")
                            End If
                        End Using

                        tx.Commit()
                    Catch
                        tx.Rollback()
                        Throw
                    End Try
                End Using

                If req.RevalidateImmediately Then
                    Dim procName = Await ResolveVerifiedProcedureNameAsync(conn, cfg.ValidationProcName)
                    Using valCmd As New SqlCommand(procName, conn)
                        valCmd.CommandType = CommandType.StoredProcedure
                        Await valCmd.ExecuteNonQueryAsync()
                    End Using
                End If
            End Using

            Dim msg = If(req.RevalidateImmediately,
                $"Updated {cleanDocNo} and executed {cfg.ValidationProcName}.",
                $"Updated {cleanDocNo} and reset SyncStatus to Pending.")
            Dim sqlNote = If(req.RevalidateImmediately,
                $"UPDATE/SYNC Staging_InvoiceLines & Staging_Invoices; EXEC {cfg.ValidationProcName}",
                $"UPDATE/SYNC Staging_InvoiceLines & Staging_Invoices (@DocNo = '{cleanDocNo}')")

            Return New ActionResponseDto With {
                .Success = True,
                .Message = msg,
                .SqlCommand = sqlNote
            }
        End Function

        Public Async Function PreviewBcPayloadAsync(docNo As String) As Task(Of String)
            Using conn As New SqlConnection(GetConnectionString())
                Await conn.OpenAsync()
                Dim hdrSql = "SELECT ExternalDocNo, CustomerNo, PostingDate, TotalAmount FROM Staging_Invoices WHERE ExternalDocNo = @DocNo"
                Using hdrCmd As New SqlCommand(hdrSql, conn)
                    hdrCmd.Parameters.AddWithValue("@DocNo", docNo.Trim())
                    Using rdr = Await hdrCmd.ExecuteReaderAsync()
                        If Not Await rdr.ReadAsync() Then
                            Throw New KeyNotFoundException($"Invoice '{docNo}' not found.")
                        End If
                        Dim extDoc = rdr("ExternalDocNo").ToString()
                        Dim custNo = rdr("CustomerNo").ToString()
                        Dim postDate = Convert.ToDateTime(rdr("PostingDate"))
                        Dim total = Convert.ToDecimal(rdr("TotalAmount"))
                        Await rdr.CloseAsync()

                        Return Await BuildBcJsonPayloadAsync(conn, Nothing, extDoc, custNo, postDate, total)
                    End Using
                End Using
            End Using
        End Function

        Public Async Function SyncValidatedInvoicesAsync(localBaseUrl As String, Optional singleDocNo As String = Nothing) As Task(Of SyncResponseDto)
            Dim result As New SyncResponseDto()
            Dim cfg = _settings.GetCurrent()

            Dim targetUrl As String
            If String.Equals(cfg.BcTargetMode, "CustomUrl", StringComparison.OrdinalIgnoreCase) Then
                If String.IsNullOrWhiteSpace(cfg.BcTargetUrl) Then
                    Throw New InvalidOperationException("Custom BC Target URL is selected in Settings, but no URL is configured.")
                End If
                targetUrl = cfg.BcTargetUrl.Trim()
            Else
                targetUrl = localBaseUrl.TrimEnd("/"c) & "/api/mock-bc/salesInvoices"
            End If

            Using conn As New SqlConnection(GetConnectionString())
                Await conn.OpenAsync()

                Dim headers As New List(Of (DocNo As String, CustNo As String, PostDate As DateTime, Total As Decimal))()
                Dim hdrSql As String
                If String.IsNullOrWhiteSpace(singleDocNo) Then
                    hdrSql = "SELECT ExternalDocNo, CustomerNo, PostingDate, TotalAmount FROM Staging_Invoices WHERE SyncStatus = 'Validated' ORDER BY StagingID"
                Else
                    hdrSql = "SELECT ExternalDocNo, CustomerNo, PostingDate, TotalAmount FROM Staging_Invoices WHERE SyncStatus = 'Validated' AND ExternalDocNo = @DocNo"
                End If

                Using hdrCmd As New SqlCommand(hdrSql, conn)
                    If Not String.IsNullOrWhiteSpace(singleDocNo) Then
                        hdrCmd.Parameters.AddWithValue("@DocNo", singleDocNo.Trim())
                    End If
                    Using rdr = Await hdrCmd.ExecuteReaderAsync()
                        While Await rdr.ReadAsync()
                            headers.Add((
                                rdr("ExternalDocNo").ToString(),
                                rdr("CustomerNo").ToString(),
                                Convert.ToDateTime(rdr("PostingDate")),
                                Convert.ToDecimal(rdr("TotalAmount"))
                            ))
                        End While
                    End Using
                End Using

                If headers.Count = 0 Then
                    result.SyncedCount = 0
                    result.Message = If(String.IsNullOrWhiteSpace(singleDocNo),
                        "No 'Validated' invoices ready to sync.",
                        $"Invoice '{singleDocNo}' is not in 'Validated' status.")
                    Return result
                End If

                Dim http = _httpFactory.CreateClient()
                http.Timeout = TimeSpan.FromSeconds(15)

                For Each h In headers
                    Dim jsonOutput = Await BuildBcJsonPayloadAsync(conn, Nothing, h.DocNo, h.CustNo, h.PostDate, h.Total)
                    Dim httpStatus As Integer = 0
                    Dim errText As String = Nothing

                    Try
                        Using reqMsg As New HttpRequestMessage(HttpMethod.Post, targetUrl)
                            reqMsg.Content = New StringContent(jsonOutput, Encoding.UTF8, "application/json")
                            If String.Equals(cfg.BcTargetMode, "CustomUrl", StringComparison.OrdinalIgnoreCase) AndAlso Not String.IsNullOrWhiteSpace(cfg.BcBearerToken) Then
                                reqMsg.Headers.Authorization = New AuthenticationHeaderValue("Bearer", cfg.BcBearerToken)
                            End If
                            Using resp = Await http.SendAsync(reqMsg)
                                httpStatus = CInt(resp.StatusCode)
                                If Not resp.IsSuccessStatusCode Then
                                    errText = $"Target ERP returned HTTP {httpStatus}"
                                End If
                            End Using
                        End Using
                    Catch ex As Exception
                        httpStatus = 502
                        errText = $"HTTP POST failed: {ex.Message}"
                    End Try

                    Using tx = conn.BeginTransaction()
                        Try
                            Dim logSql = "INSERT INTO Integration_AuditLog (ExternalDocNo, Direction, PayloadJSON, HTTPStatus) VALUES (@DocNo, 'Outbound', @Json, @Status)"
                            Using logCmd As New SqlCommand(logSql, conn, tx)
                                logCmd.Parameters.AddWithValue("@DocNo", h.DocNo)
                                logCmd.Parameters.AddWithValue("@Json", jsonOutput)
                                logCmd.Parameters.AddWithValue("@Status", httpStatus)
                                Await logCmd.ExecuteNonQueryAsync()
                            End Using

                            If httpStatus >= 200 AndAlso httpStatus < 300 Then
                                Using updCmd As New SqlCommand("UPDATE Staging_Invoices SET SyncStatus = 'Synced', ErrorMessage = NULL WHERE ExternalDocNo = @DocNo", conn, tx)
                                    updCmd.Parameters.AddWithValue("@DocNo", h.DocNo)
                                    Await updCmd.ExecuteNonQueryAsync()
                                End Using
                                result.Payloads.Add(New SyncResultItemDto With {
                                    .ExternalDocNo = h.DocNo,
                                    .HttpStatus = httpStatus,
                                    .PayloadJson = jsonOutput
                                })
                            Else
                                Using errCmd As New SqlCommand("UPDATE Staging_Invoices SET SyncStatus = 'Error', ErrorMessage = @Err WHERE ExternalDocNo = @DocNo", conn, tx)
                                    errCmd.Parameters.AddWithValue("@DocNo", h.DocNo)
                                    errCmd.Parameters.AddWithValue("@Err", If(errText, $"HTTP {httpStatus}"))
                                    Await errCmd.ExecuteNonQueryAsync()
                                End Using
                            End If

                            tx.Commit()
                        Catch
                            tx.Rollback()
                            Throw
                        End Try
                    End Using
                Next
            End Using

            result.SyncedCount = result.Payloads.Count
            If result.SyncedCount > 0 Then
                result.Message = $"POSTed {result.SyncedCount} validated invoice(s) to {targetUrl} and logged to Integration_AuditLog."
            Else
                result.Message = $"Sync attempted to {targetUrl}, but target ERP did not return 2xx. Check Staging ErrorMessage & Audit Log."
            End If
            Return result
        End Function

        Private Async Function BuildBcJsonPayloadAsync(conn As SqlConnection, tx As SqlTransaction, docNo As String, custNo As String, postDate As DateTime, total As Decimal) As Task(Of String)
            Dim cfg = _settings.GetCurrent()
            Dim map = cfg.PayloadFieldMap
            Dim lineTypeVal = If(String.IsNullOrWhiteSpace(cfg.DefaultLineType), "Account", cfg.DefaultLineType)

            Dim lines As New List(Of Dictionary(Of String, Object))()
            Dim lineSql = "SELECT [LineNo], GLAccountNo, LineAmount, TaxAmount FROM Staging_InvoiceLines WHERE ExternalDocNo = @DocNo ORDER BY [LineNo], LineID"
            Using lineCmd As New SqlCommand(lineSql, conn, tx)
                lineCmd.Parameters.AddWithValue("@DocNo", docNo)
                Using lineRdr = Await lineCmd.ExecuteReaderAsync()
                    While Await lineRdr.ReadAsync()
                        Dim lineObj As New Dictionary(Of String, Object) From {
                            {map("sequence"), Convert.ToInt32(lineRdr("LineNo"))},
                            {map("lineType"), lineTypeVal},
                            {map("accountNumber"), lineRdr("GLAccountNo").ToString()},
                            {map("amountExcludingTax"), Convert.ToDecimal(lineRdr("LineAmount"))},
                            {map("totalTaxAmount"), Convert.ToDecimal(lineRdr("TaxAmount"))}
                        }
                        lines.Add(lineObj)
                    End While
                End Using
            End Using

            Dim bcPayload As New Dictionary(Of String, Object) From {
                {map("externalDocumentNumber"), docNo},
                {map("customerNumber"), custNo},
                {map("postingDate"), postDate.ToString("yyyy-MM-dd")}
            }

            If cfg.IncludeDocumentDate Then
                bcPayload(map("documentDate")) = postDate.ToString("yyyy-MM-dd")
            End If
            If Not String.IsNullOrWhiteSpace(cfg.DefaultCurrencyCode) Then
                bcPayload(map("currencyCode")) = cfg.DefaultCurrencyCode
            End If
            For Each customField In cfg.CustomPayloadFields
                If Not String.IsNullOrWhiteSpace(customField.Key) Then
                    bcPayload(customField.Key) = customField.Value
                End If
            Next

            bcPayload(map("totalAmountIncludingTax")) = total
            bcPayload(map("salesInvoiceLines")) = lines

            Return JsonSerializer.Serialize(bcPayload, JsonOpts)
        End Function

        Public Async Function DeleteInvoiceAsync(docNo As String) As Task(Of ActionResponseDto)
            If String.IsNullOrWhiteSpace(docNo) Then
                Throw New ArgumentException("Document number is required.")
            End If
            Dim cleanDocNo = docNo.Trim()

            Using conn As New SqlConnection(GetConnectionString())
                Await conn.OpenAsync()
                Using tx = conn.BeginTransaction()
                    Try
                        Using delLines As New SqlCommand("DELETE FROM Staging_InvoiceLines WHERE ExternalDocNo = @DocNo", conn, tx)
                            delLines.Parameters.AddWithValue("@DocNo", cleanDocNo)
                            Await delLines.ExecuteNonQueryAsync()
                        End Using

                        Using delHdr As New SqlCommand("DELETE FROM Staging_Invoices WHERE ExternalDocNo = @DocNo", conn, tx)
                            delHdr.Parameters.AddWithValue("@DocNo", cleanDocNo)
                            Dim rows = Await delHdr.ExecuteNonQueryAsync()
                            If rows = 0 Then
                                Throw New KeyNotFoundException($"Invoice '{cleanDocNo}' not found.")
                            End If
                        End Using
                        tx.Commit()
                    Catch
                        tx.Rollback()
                        Throw
                    End Try
                End Using
            End Using

            Return New ActionResponseDto With {
                .Success = True,
                .Message = $"Deleted staging invoice '{cleanDocNo}' and its lines.",
                .SqlCommand = $"DELETE FROM Staging_InvoiceLines / Staging_Invoices (@DocNo = '{cleanDocNo}')"
            }
        End Function

        Public Async Function DeleteAllInvoicesAsync() As Task(Of ActionResponseDto)
            Dim deletedCount As Integer = 0
            Using conn As New SqlConnection(GetConnectionString())
                Await conn.OpenAsync()
                Using tx = conn.BeginTransaction()
                    Try
                        Using delLines As New SqlCommand("DELETE FROM Staging_InvoiceLines", conn, tx)
                            Await delLines.ExecuteNonQueryAsync()
                        End Using
                        Using delHdr As New SqlCommand("DELETE FROM Staging_Invoices", conn, tx)
                            deletedCount = Await delHdr.ExecuteNonQueryAsync()
                        End Using
                        tx.Commit()
                    Catch
                        tx.Rollback()
                        Throw
                    End Try
                End Using
            End Using

            Return New ActionResponseDto With {
                .Success = True,
                .Message = $"Deleted all {deletedCount} invoice(s) and their lines from staging.",
                .SqlCommand = "DELETE FROM Staging_InvoiceLines; DELETE FROM Staging_Invoices;"
            }
        End Function

        Public Async Function AddMasterAccountAsync(req As MasterAccountDto) As Task(Of ActionResponseDto)
            If req Is Nothing OrElse String.IsNullOrWhiteSpace(req.AccountNo) OrElse String.IsNullOrWhiteSpace(req.AccountName) OrElse String.IsNullOrWhiteSpace(req.AccountType) Then
                Throw New ArgumentException("AccountNo, AccountName, and AccountType are required.")
            End If

            Using conn As New SqlConnection(GetConnectionString())
                Await conn.OpenAsync()
                Using checkCmd As New SqlCommand("SELECT COUNT(1) FROM Master_Accounts WHERE AccountNo = @AccNo", conn)
                    checkCmd.Parameters.AddWithValue("@AccNo", req.AccountNo.Trim())
                    If Convert.ToInt32(Await checkCmd.ExecuteScalarAsync()) > 0 Then
                        Throw New InvalidOperationException($"G/L Account '{req.AccountNo.Trim()}' already exists.")
                    End If
                End Using

                Dim sql = "INSERT INTO Master_Accounts (AccountNo, AccountName, AccountType) VALUES (@AccNo, @Name, @Type)"
                Using cmd As New SqlCommand(sql, conn)
                    cmd.Parameters.AddWithValue("@AccNo", req.AccountNo.Trim())
                    cmd.Parameters.AddWithValue("@Name", req.AccountName.Trim())
                    cmd.Parameters.AddWithValue("@Type", req.AccountType.Trim())
                    Await cmd.ExecuteNonQueryAsync()
                End Using
            End Using

            Return New ActionResponseDto With {
                .Success = True,
                .Message = $"Added G/L Account {req.AccountNo.Trim()} ({req.AccountName.Trim()}) to Master_Accounts.",
                .SqlCommand = $"INSERT INTO Master_Accounts VALUES ('{req.AccountNo.Trim()}', ...)"
            }
        End Function

        Public Async Function DeleteMasterAccountAsync(accountNo As String) As Task(Of ActionResponseDto)
            If String.IsNullOrWhiteSpace(accountNo) Then
                Throw New ArgumentException("AccountNo is required.")
            End If
            Dim cleanAcc = accountNo.Trim()

            Using conn As New SqlConnection(GetConnectionString())
                Await conn.OpenAsync()
                Using cmd As New SqlCommand("DELETE FROM Master_Accounts WHERE AccountNo = @AccNo", conn)
                    cmd.Parameters.AddWithValue("@AccNo", cleanAcc)
                    Dim rows = Await cmd.ExecuteNonQueryAsync()
                    If rows = 0 Then
                        Throw New KeyNotFoundException($"G/L Account '{cleanAcc}' not found.")
                    End If
                End Using
            End Using

            Return New ActionResponseDto With {
                .Success = True,
                .Message = $"Deleted G/L Account '{cleanAcc}' from Master_Accounts.",
                .SqlCommand = $"DELETE FROM Master_Accounts WHERE AccountNo = '{cleanAcc}'"
            }
        End Function

        Public Async Function ResetDemoDataAsync(Optional seedReq As DemoSeedRequest = Nothing) As Task(Of ActionResponseDto)
            Dim cfg = _settings.GetCurrent()
            Dim opts = If(seedReq, New DemoSeedRequest())
            Dim invCount = Math.Max(1, Math.Min(25, opts.InvoiceCount))
            Dim baseAmt = If(opts.BaseLineAmount > 0D, opts.BaseLineAmount, 150D)
            Dim taxRate = cfg.DefaultTaxRatePercent / 100D
            Dim today = DateTime.Today

            Using conn As New SqlConnection(GetConnectionString())
                Await conn.OpenAsync()

                ' Dynamically read valid G/L accounts from Master_Accounts
                Dim validAccounts As New List(Of String)()
                Using accCmd As New SqlCommand("SELECT AccountNo FROM Master_Accounts ORDER BY CASE WHEN AccountType = 'Revenue' THEN 0 ELSE 1 END, AccountNo", conn)
                    Using rdr = Await accCmd.ExecuteReaderAsync()
                        While Await rdr.ReadAsync()
                            validAccounts.Add(rdr("AccountNo").ToString())
                        End While
                    End Using
                End Using

                If validAccounts.Count = 0 Then
                    Throw New InvalidOperationException("Cannot generate dynamic demo batch because Master_Accounts has no accounts.")
                End If

                ' Find a G/L code guaranteed NOT to exist in Master_Accounts for the error test case
                Dim invalidGlCode = "ERR-GL"
                Dim probe = 9999
                While validAccounts.Contains(probe.ToString(), StringComparer.OrdinalIgnoreCase)
                    probe -= 1
                End While
                invalidGlCode = probe.ToString()

                Using tx = conn.BeginTransaction()
                    Try
                        Using clearCmd As New SqlCommand("TRUNCATE TABLE Integration_AuditLog; TRUNCATE TABLE Staging_InvoiceLines; TRUNCATE TABLE Staging_Invoices;", conn, tx)
                            Await clearCmd.ExecuteNonQueryAsync()
                        End Using

                        For idx = 1 To invCount
                            Dim docNo = $"{cfg.DocNoPrefix}{1000 + idx}"
                            Dim custNo = $"{cfg.CustomerPrefix}{idx:00}"
                            Dim lineAmt = Math.Round(baseAmt * idx, 2)
                            Dim taxAmt = Math.Round(lineAmt * taxRate, 2)
                            Dim hdrTotal = lineAmt + taxAmt
                            Dim gl = validAccounts((idx - 1) Mod validAccounts.Count)
                            Dim status = "Pending"

                            If idx = 1 AndAlso opts.SyncFirstInvoice Then
                                status = "Synced"
                            ElseIf idx = 2 AndAlso opts.IncludeErrorInvoice Then
                                gl = invalidGlCode
                                hdrTotal = Math.Round(hdrTotal + 60D, 2)
                            End If

                            Dim hdrSql = "INSERT INTO Staging_Invoices (ExternalDocNo, CustomerNo, PostingDate, TotalAmount, SyncStatus, ErrorMessage) VALUES (@DocNo, @CustNo, @PostDate, @TotalAmt, @Status, NULL)"
                            Using hdrCmd As New SqlCommand(hdrSql, conn, tx)
                                hdrCmd.Parameters.AddWithValue("@DocNo", docNo)
                                hdrCmd.Parameters.AddWithValue("@CustNo", custNo)
                                hdrCmd.Parameters.AddWithValue("@PostDate", today)
                                hdrCmd.Parameters.AddWithValue("@TotalAmt", hdrTotal)
                                hdrCmd.Parameters.AddWithValue("@Status", status)
                                Await hdrCmd.ExecuteNonQueryAsync()
                            End Using

                            Dim lineSql = "INSERT INTO Staging_InvoiceLines (ExternalDocNo, [LineNo], GLAccountNo, LineAmount, TaxAmount) VALUES (@DocNo, @LineNo, @GL, @LineAmt, @TaxAmt)"
                            Using lineCmd As New SqlCommand(lineSql, conn, tx)
                                lineCmd.Parameters.AddWithValue("@DocNo", docNo)
                                lineCmd.Parameters.AddWithValue("@LineNo", cfg.LineSequenceStep)
                                lineCmd.Parameters.AddWithValue("@GL", gl)
                                lineCmd.Parameters.AddWithValue("@LineAmt", lineAmt)
                                lineCmd.Parameters.AddWithValue("@TaxAmt", taxAmt)
                                Await lineCmd.ExecuteNonQueryAsync()
                            End Using

                            If status = "Synced" Then
                                Dim jsonPayload = Await BuildBcJsonPayloadAsync(conn, tx, docNo, custNo, today, hdrTotal)
                                Using logCmd As New SqlCommand("INSERT INTO Integration_AuditLog (ExternalDocNo, Direction, PayloadJSON, HTTPStatus) VALUES (@DocNo, 'Outbound', @Json, @Code)", conn, tx)
                                    logCmd.Parameters.AddWithValue("@DocNo", docNo)
                                    logCmd.Parameters.AddWithValue("@Json", jsonPayload)
                                    logCmd.Parameters.AddWithValue("@Code", cfg.MockBcStatusCode)
                                    Await logCmd.ExecuteNonQueryAsync()
                                End Using
                            End If
                        Next

                        tx.Commit()
                    Catch
                        tx.Rollback()
                        Throw
                    End Try
                End Using
            End Using

            Return New ActionResponseDto With {
                .Success = True,
                .Message = $"Generated dynamic {invCount}-invoice batch using Master_Accounts and {cfg.DefaultTaxRatePercent}% tax rate.",
                .SqlCommand = $"TRUNCATE + Dynamic Seed ({invCount} invoices, prefix '{cfg.DocNoPrefix}')"
            }
        End Function
    End Class
End Namespace
