Imports System
Imports System.Collections.Generic
Imports System.Data
Imports System.Globalization
Imports System.IO
Imports System.Text.Json
Imports Microsoft.Data.SqlClient

Module Program
    Private Class ConsoleSettings
        Public Property ConnectionString As String = ""
        Public Property ValidationProcName As String = "dbo.sp_ValidateStagingBatch"
        Public Property LineSequenceStep As Integer = 10000
        Public Property DefaultLineType As String = "Account"
        Public Property HttpStatusCode As Integer = 201
        Public Property DocNoPrefix As String = "POS-"
        Public Property CustomerPrefix As String = "CUST-"
        Public Property PayloadFieldMap As New Dictionary(Of String, String) From {
            {"externalDocumentNumber", "externalDocumentNumber"},
            {"customerNumber", "customerNumber"},
            {"postingDate", "postingDate"},
            {"totalAmountIncludingTax", "totalAmountIncludingTax"},
            {"salesInvoiceLines", "salesInvoiceLines"},
            {"sequence", "sequence"},
            {"lineType", "lineType"},
            {"accountNumber", "accountNumber"},
            {"amountExcludingTax", "amountExcludingTax"},
            {"totalTaxAmount", "totalTaxAmount"}
        }
    End Class

    Private Function ResolveRepoFile(fileName As String) As String
        Dim p1 = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "ErpIntegrationBridge.Web", fileName))
        If File.Exists(p1) Then Return p1
        Dim p2 = Path.Combine(Directory.GetCurrentDirectory(), "ErpIntegrationBridge.Web", fileName)
        If File.Exists(p2) Then Return p2
        Return Nothing
    End Function

    Private Function LoadDynamicSettings() As ConsoleSettings
        Dim cfg As New ConsoleSettings()
        Dim envConn = Environment.GetEnvironmentVariable("ERP_BRIDGE_CONN")

        Dim appSettingsPath = ResolveRepoFile("appsettings.json")
        If appSettingsPath IsNot Nothing Then
            Using doc = JsonDocument.Parse(File.ReadAllText(appSettingsPath))
                Dim root = doc.RootElement
                Dim csEl As JsonElement
                If root.TryGetProperty("ConnectionStrings", csEl) AndAlso csEl.TryGetProperty("DefaultConnection", csEl) Then
                    cfg.ConnectionString = If(csEl.GetString(), "")
                End If
                Dim defEl As JsonElement
                If root.TryGetProperty("BridgeDefaults", defEl) Then
                    ReadOptionalString(defEl, "ValidationProcName", cfg.ValidationProcName)
                    ReadOptionalString(defEl, "DefaultLineType", cfg.DefaultLineType)
                    ReadOptionalString(defEl, "DocNoPrefix", cfg.DocNoPrefix)
                    ReadOptionalString(defEl, "CustomerPrefix", cfg.CustomerPrefix)
                    ReadOptionalInt(defEl, "LineSequenceStep", cfg.LineSequenceStep)
                    ReadOptionalInt(defEl, "MockBcStatusCode", cfg.HttpStatusCode)
                End If
            End Using
        End If

        Dim runtimePath = ResolveRepoFile("bridge-settings.json")
        If runtimePath IsNot Nothing Then
            Using doc = JsonDocument.Parse(File.ReadAllText(runtimePath))
                Dim root = doc.RootElement
                Dim srv = ReadRequiredString(root, "SqlServer")
                Dim db = ReadRequiredString(root, "Database")
                Dim integrated = ReadRequiredBoolean(root, "UseIntegratedSecurity")
                Dim b As New SqlConnectionStringBuilder() With {
                    .DataSource = srv,
                    .InitialCatalog = db,
                    .IntegratedSecurity = integrated,
                    .TrustServerCertificate = True
                }
                If Not integrated Then
                    b.UserID = ReadRequiredString(root, "SqlUsername")
                    b.Password = ReadRequiredString(root, "SqlPassword")
                End If
                cfg.ConnectionString = b.ConnectionString

                ReadOptionalString(root, "ValidationProcName", cfg.ValidationProcName)
                ReadOptionalString(root, "DefaultLineType", cfg.DefaultLineType)
                ReadOptionalString(root, "DocNoPrefix", cfg.DocNoPrefix)
                ReadOptionalString(root, "CustomerPrefix", cfg.CustomerPrefix)
                ReadOptionalInt(root, "LineSequenceStep", cfg.LineSequenceStep)
                ReadOptionalInt(root, "MockBcStatusCode", cfg.HttpStatusCode)

                Dim mapEl As JsonElement
                If root.TryGetProperty("PayloadFieldMap", mapEl) AndAlso mapEl.ValueKind = JsonValueKind.Object Then
                    For Each prop In mapEl.EnumerateObject()
                        If prop.Value.ValueKind = JsonValueKind.String AndAlso Not String.IsNullOrWhiteSpace(prop.Value.GetString()) Then
                            cfg.PayloadFieldMap(prop.Name) = prop.Value.GetString()
                        End If
                    Next
                End If
            End Using
        End If

        If Not String.IsNullOrWhiteSpace(envConn) Then
            cfg.ConnectionString = envConn
        End If
        If String.IsNullOrWhiteSpace(cfg.ConnectionString) Then
            Throw New InvalidOperationException("No SQL connection string found. Configure ERP_BRIDGE_CONN or ErpIntegrationBridge.Web/appsettings.json.")
        End If

        Return cfg
    End Function

    Private Sub ReadOptionalString(root As JsonElement, propName As String, ByRef target As String)
        Dim el As JsonElement
        If root.TryGetProperty(propName, el) AndAlso el.ValueKind = JsonValueKind.String AndAlso Not String.IsNullOrWhiteSpace(el.GetString()) Then
            target = el.GetString()
        End If
    End Sub

    Private Sub ReadOptionalInt(root As JsonElement, propName As String, ByRef target As Integer)
        Dim el As JsonElement
        If root.TryGetProperty(propName, el) AndAlso el.ValueKind = JsonValueKind.Number Then
            target = el.GetInt32()
        End If
    End Sub

    Private Function ReadRequiredString(root As JsonElement, propertyName As String) As String
        Dim value As JsonElement
        If Not root.TryGetProperty(propertyName, value) OrElse value.ValueKind <> JsonValueKind.String Then
            Throw New InvalidOperationException($"'{propertyName}' must be a string.")
        End If
        Dim result = value.GetString()
        If String.IsNullOrWhiteSpace(result) Then
            Throw New InvalidOperationException($"'{propertyName}' must not be empty.")
        End If
        Return result
    End Function

    Private Function ReadRequiredBoolean(root As JsonElement, propertyName As String) As Boolean
        Dim value As JsonElement
        If Not root.TryGetProperty(propertyName, value) OrElse
           (value.ValueKind <> JsonValueKind.True AndAlso value.ValueKind <> JsonValueKind.False) Then
            Throw New InvalidOperationException($"'{propertyName}' must be a Boolean.")
        End If
        Return value.GetBoolean()
    End Function

    Private Function ReadInput(prompt As String) As String
        Console.Write(prompt)
        Dim value = Console.ReadLine()
        If value Is Nothing Then Throw New EndOfStreamException("Console input has ended.")
        Return value.Trim()
    End Function

    Private Function ReadRequiredInput(prompt As String) As String
        While True
            Dim value = ReadInput(prompt)
            If Not String.IsNullOrWhiteSpace(value) Then Return value
            Console.WriteLine("A value is required.")
        End While
        Return String.Empty
    End Function

    Private Function ReadDecimalInput(prompt As String) As Decimal
        While True
            Dim input = ReadRequiredInput(prompt)
            Dim value As Decimal
            If Decimal.TryParse(input, NumberStyles.Number, CultureInfo.CurrentCulture, value) Then Return value
            Console.WriteLine("Enter a valid amount using the current culture's number format.")
        End While
        Return 0D
    End Function

    Private Function ReadYesNo(prompt As String) As Boolean
        While True
            Dim answer = ReadInput(prompt)
            If answer.Equals("y", StringComparison.OrdinalIgnoreCase) Then Return True
            If answer.Equals("n", StringComparison.OrdinalIgnoreCase) Then Return False
            Console.WriteLine("Enter y or n.")
        End While
        Return False
    End Function

    Sub Main(args As String())
        While True
            Dim cfg = LoadDynamicSettings()
            Console.WriteLine(vbCrLf & "====================================================")
            Console.WriteLine("   ERP INTEGRATION BRIDGE - DYNAMIC CONSOLE")
            Console.WriteLine("====================================================")
            Console.WriteLine($"1. Run SQL Validation ({cfg.ValidationProcName})")
            Console.WriteLine("2. View Staging Table Statuses")
            Console.WriteLine("3. Repair Pending/Failed Invoice (Dynamic Picker)")
            Console.WriteLine("4. Sync Validated Invoices to BC JSON & Audit Log")
            Console.WriteLine("5. View Integration Audit Log")
            Console.WriteLine("6. Ingest New POS Invoice")
            Console.WriteLine("0. Exit")
            Console.Write("Select an option: ")

            Dim choice As String = Console.ReadLine()
            If choice Is Nothing Then Exit While
            choice = choice.Trim()
            Console.WriteLine()

            Try
                Select Case choice
                    Case "1" : RunSqlValidation(cfg)
                    Case "2" : PrintStagingSummary(cfg)
                    Case "3" : RepairInvoiceDynamic(cfg)
                    Case "4" : SyncValidatedInvoices(cfg)
                    Case "5" : ViewAuditLog(cfg)
                    Case "6" : IngestNewInvoice(cfg)
                    Case "0" : Exit While
                    Case Else : Console.WriteLine("Invalid option. Try 0-6.")
                End Select
            Catch ex As EndOfStreamException
                Exit While
            Catch ex As SqlException
                Console.Error.WriteLine($"Database error {ex.Number}: {ex.Message}")
            Catch ex As Exception
                Console.Error.WriteLine($"Operation failed ({ex.GetType().Name}): {ex.Message}")
            End Try
        End While
    End Sub

    Private Function ResolveVerifiedProc(conn As SqlConnection, procName As String) As String
        Dim schemaPart = "dbo"
        Dim namePart = procName.Trim()
        If namePart.Contains("."c) Then
            Dim pieces = namePart.Split("."c, 2)
            schemaPart = pieces(0).Trim("["c, "]"c, " "c)
            namePart = pieces(1).Trim("["c, "]"c, " "c)
        End If
        Using cmd As New SqlCommand("SELECT QUOTENAME(SPECIFIC_SCHEMA) + '.' + QUOTENAME(SPECIFIC_NAME) FROM INFORMATION_SCHEMA.ROUTINES WHERE ROUTINE_TYPE = 'PROCEDURE' AND SPECIFIC_SCHEMA = @Schema AND SPECIFIC_NAME = @Name", conn)
            cmd.Parameters.AddWithValue("@Schema", schemaPart)
            cmd.Parameters.AddWithValue("@Name", namePart)
            Dim verified = TryCast(cmd.ExecuteScalar(), String)
            If String.IsNullOrWhiteSpace(verified) Then
                Throw New InvalidOperationException($"Stored procedure '{procName}' not found.")
            End If
            Return verified
        End Using
    End Function

    Private Sub RunSqlValidation(cfg As ConsoleSettings)
        Using conn As New SqlConnection(cfg.ConnectionString)
            conn.Open()
            Dim proc = ResolveVerifiedProc(conn, cfg.ValidationProcName)
            Using cmd As New SqlCommand(proc, conn)
                cmd.CommandType = CommandType.StoredProcedure
                cmd.ExecuteNonQuery()
            End Using
        End Using
        Console.WriteLine($"[OK] Executed {cfg.ValidationProcName}.")
        PrintStagingSummary(cfg)
    End Sub

    Private Sub PrintStagingSummary(cfg As ConsoleSettings)
        Using conn As New SqlConnection(cfg.ConnectionString)
            conn.Open()
            Dim sql As String = "SELECT ExternalDocNo, CustomerNo, TotalAmount, SyncStatus, ISNULL(ErrorMessage, 'OK') AS Msg FROM Staging_Invoices ORDER BY StagingID"
            Using cmd As New SqlCommand(sql, conn)
                Using rdr As SqlDataReader = cmd.ExecuteReader()
                    Console.WriteLine($"{"DocNo",-12} | {"Customer",-10} | {"Total",10} | {"Status",-10} | {"Message"}")
                    Console.WriteLine(New String("-"c, 75))
                    While rdr.Read()
                        Console.WriteLine($"{rdr("ExternalDocNo"),-12} | {rdr("CustomerNo"),-10} | {Convert.ToDecimal(rdr("TotalAmount")),10:N2} | {rdr("SyncStatus"),-10} | {rdr("Msg")}")
                    End While
                End Using
            End Using
        End Using
    End Sub

    Private Sub PrintMasterAccounts(conn As SqlConnection)
        Console.WriteLine("--- Available Master_Accounts ---")
        Using cmd As New SqlCommand("SELECT AccountNo, AccountName, AccountType FROM Master_Accounts ORDER BY AccountNo", conn)
            Using rdr = cmd.ExecuteReader()
                While rdr.Read()
                    Console.WriteLine($"  {rdr("AccountNo"),-8} | {rdr("AccountName"),-28} | {rdr("AccountType")}")
                End While
            End Using
        End Using
    End Sub

    Private Sub RepairInvoiceDynamic(cfg As ConsoleSettings)
        Using conn As New SqlConnection(cfg.ConnectionString)
            conn.Open()

            Dim listSql = "SELECT ExternalDocNo, CustomerNo, TotalAmount, SyncStatus, ISNULL(ErrorMessage, 'OK') AS Msg FROM Staging_Invoices WHERE SyncStatus IN ('Error', 'Pending') ORDER BY StagingID"
            Dim candidates As New List(Of String)()
            Using cmd As New SqlCommand(listSql, conn)
                Using rdr = cmd.ExecuteReader()
                    Console.WriteLine("--- Repairable Invoices (Error / Pending) ---")
                    While rdr.Read()
                        Dim doc = rdr("ExternalDocNo").ToString()
                        candidates.Add(doc)
                        Console.WriteLine($"  {doc,-12} | {rdr("CustomerNo"),-10} | {Convert.ToDecimal(rdr("TotalAmount")),10:N2} | {rdr("SyncStatus"),-8} | {rdr("Msg")}")
                    End While
                End Using
            End Using

            If candidates.Count = 0 Then
                Console.WriteLine("No Pending or Error invoices to repair.")
                Return
            End If

            Dim docNo As String = ReadInput($"Enter Document No to repair [{candidates(0)}]: ")
            If String.IsNullOrWhiteSpace(docNo) Then docNo = candidates(0)
            If Not candidates.Exists(Function(candidate) String.Equals(candidate, docNo, StringComparison.OrdinalIgnoreCase)) Then
                Console.WriteLine("That document is not in the repairable list.")
                Return
            End If

            Console.WriteLine(vbCrLf & "--- Current Lines for " & docNo & " ---")
            Using lineCmd As New SqlCommand("SELECT LineID, [LineNo], GLAccountNo, LineAmount, TaxAmount FROM Staging_InvoiceLines WHERE ExternalDocNo = @DocNo ORDER BY [LineNo]", conn)
                lineCmd.Parameters.AddWithValue("@DocNo", docNo)
                Using rdr = lineCmd.ExecuteReader()
                    While rdr.Read()
                        Console.WriteLine($"  LineID={rdr("LineID")} | Seq={rdr("LineNo")} | GL={rdr("GLAccountNo")} | Amt={Convert.ToDecimal(rdr("LineAmount")):N2} | Tax={Convert.ToDecimal(rdr("TaxAmount")):N2}")
                    End While
                End Using
            End Using

            PrintMasterAccounts(conn)

            Dim glAccount As String = ReadRequiredInput("Enter G/L Account No: ")
            Dim lineAmt As Decimal = ReadDecimalInput("Enter corrected Line Amount: ")
            Dim taxAmt As Decimal = ReadDecimalInput("Enter corrected Tax Amount: ")
            Dim syncHdr = ReadYesNo("Update Header TotalAmount to match (Line + Tax)? (y/n): ")

            Dim fixSql As String = If(syncHdr,
                "UPDATE Staging_InvoiceLines SET GLAccountNo = @GL, LineAmount = @LineAmt, TaxAmount = @TaxAmt WHERE ExternalDocNo = @DocNo; UPDATE Staging_Invoices SET TotalAmount = (@LineAmt + @TaxAmt), SyncStatus = 'Pending', ErrorMessage = NULL WHERE ExternalDocNo = @DocNo;",
                "UPDATE Staging_InvoiceLines SET GLAccountNo = @GL, LineAmount = @LineAmt, TaxAmount = @TaxAmt WHERE ExternalDocNo = @DocNo; UPDATE Staging_Invoices SET SyncStatus = 'Pending', ErrorMessage = NULL WHERE ExternalDocNo = @DocNo;")

            Using cmd As New SqlCommand(fixSql, conn)
                cmd.Parameters.AddWithValue("@GL", glAccount)
                cmd.Parameters.AddWithValue("@LineAmt", lineAmt)
                cmd.Parameters.AddWithValue("@TaxAmt", taxAmt)
                cmd.Parameters.AddWithValue("@DocNo", docNo)
                Dim rows As Integer = cmd.ExecuteNonQuery()
                Console.WriteLine($"[OK] Updated {rows} record(s) for {docNo}. Run Option 1 to re-validate.")
            End Using
        End Using
    End Sub

    Private Sub IngestNewInvoice(cfg As ConsoleSettings)
        Using conn As New SqlConnection(cfg.ConnectionString)
            conn.Open()
            PrintMasterAccounts(conn)

            Dim docNo = ReadRequiredInput($"Enter External Doc No (e.g., {cfg.DocNoPrefix}1004): ")
            Dim custNo = ReadRequiredInput($"Enter Customer No (e.g., {cfg.CustomerPrefix}04): ")
            Dim hdrTotal = ReadDecimalInput("Enter Header Total Amount: ")
            Dim gl = ReadRequiredInput("Enter Line G/L Account No: ")
            Dim lineAmt = ReadDecimalInput("Enter Line Amount: ")
            Dim taxAmt = ReadDecimalInput("Enter Tax Amount: ")

            Using tx = conn.BeginTransaction()
                Using hdrCmd As New SqlCommand("INSERT INTO Staging_Invoices (ExternalDocNo, CustomerNo, PostingDate, TotalAmount, SyncStatus, ErrorMessage) VALUES (@DocNo, @CustNo, @PostDate, @Total, 'Pending', NULL)", conn, tx)
                    hdrCmd.Parameters.AddWithValue("@DocNo", docNo)
                    hdrCmd.Parameters.AddWithValue("@CustNo", custNo)
                    hdrCmd.Parameters.AddWithValue("@PostDate", DateTime.Today)
                    hdrCmd.Parameters.AddWithValue("@Total", hdrTotal)
                    hdrCmd.ExecuteNonQuery()
                End Using

                Using lineCmd As New SqlCommand("INSERT INTO Staging_InvoiceLines (ExternalDocNo, [LineNo], GLAccountNo, LineAmount, TaxAmount) VALUES (@DocNo, @Seq, @GL, @LineAmt, @TaxAmt)", conn, tx)
                    lineCmd.Parameters.AddWithValue("@DocNo", docNo)
                    lineCmd.Parameters.AddWithValue("@Seq", cfg.LineSequenceStep)
                    lineCmd.Parameters.AddWithValue("@GL", gl)
                    lineCmd.Parameters.AddWithValue("@LineAmt", lineAmt)
                    lineCmd.Parameters.AddWithValue("@TaxAmt", taxAmt)
                    lineCmd.ExecuteNonQuery()
                End Using

                tx.Commit()
                Console.WriteLine($"[OK] Staged {docNo} as Pending.")
            End Using
        End Using
    End Sub

    Private Sub SyncValidatedInvoices(cfg As ConsoleSettings)
        Dim map = cfg.PayloadFieldMap
        Using conn As New SqlConnection(cfg.ConnectionString)
            conn.Open()
            Dim headers As New List(Of (DocNo As String, CustNo As String, PostDate As Date, Total As Decimal))()
            Dim hdrSql As String = "SELECT ExternalDocNo, CustomerNo, PostingDate, TotalAmount FROM Staging_Invoices WHERE SyncStatus = 'Validated'"
            Using hdrCmd As New SqlCommand(hdrSql, conn)
                Using rdr As SqlDataReader = hdrCmd.ExecuteReader()
                    While rdr.Read()
                        headers.Add((rdr("ExternalDocNo").ToString(), rdr("CustomerNo").ToString(), Convert.ToDateTime(rdr("PostingDate")), Convert.ToDecimal(rdr("TotalAmount"))))
                    End While
                End Using
            End Using

            If headers.Count = 0 Then
                Console.WriteLine("No 'Validated' invoices ready to sync.")
                Return
            End If

            For Each h In headers
                Dim lines As New List(Of Dictionary(Of String, Object))()
                Dim lineSql As String = "SELECT [LineNo], GLAccountNo, LineAmount, TaxAmount FROM Staging_InvoiceLines WHERE ExternalDocNo = @DocNo"
                Using lineCmd As New SqlCommand(lineSql, conn)
                    lineCmd.Parameters.AddWithValue("@DocNo", h.DocNo)
                    Using lineRdr As SqlDataReader = lineCmd.ExecuteReader()
                        While lineRdr.Read()
                            lines.Add(New Dictionary(Of String, Object) From {
                                {map("sequence"), Convert.ToInt32(lineRdr("LineNo"))},
                                {map("lineType"), cfg.DefaultLineType},
                                {map("accountNumber"), lineRdr("GLAccountNo").ToString()},
                                {map("amountExcludingTax"), Convert.ToDecimal(lineRdr("LineAmount"))},
                                {map("totalTaxAmount"), Convert.ToDecimal(lineRdr("TaxAmount"))}
                            })
                        End While
                    End Using
                End Using

                Dim bcPayload As New Dictionary(Of String, Object) From {
                    {map("externalDocumentNumber"), h.DocNo},
                    {map("customerNumber"), h.CustNo},
                    {map("postingDate"), h.PostDate.ToString("yyyy-MM-dd")},
                    {map("totalAmountIncludingTax"), h.Total},
                    {map("salesInvoiceLines"), lines}
                }

                Dim jsonOutput As String = JsonSerializer.Serialize(bcPayload, New JsonSerializerOptions With {.WriteIndented = True})
                Using tx = conn.BeginTransaction()
                    Using statusCmd As New SqlCommand("UPDATE Staging_Invoices SET SyncStatus = 'Synced' WHERE ExternalDocNo = @DocNo AND SyncStatus = 'Validated'", conn, tx)
                        statusCmd.Parameters.AddWithValue("@DocNo", h.DocNo)
                        If statusCmd.ExecuteNonQuery() <> 1 Then
                            Console.WriteLine($"[SKIP] {h.DocNo} is no longer Validated.")
                            Continue For
                        End If
                    End Using

                    Using logCmd As New SqlCommand("INSERT INTO Integration_AuditLog (ExternalDocNo, Direction, PayloadJSON, HTTPStatus) VALUES (@DocNo, 'Outbound', @Json, @HttpStatus)", conn, tx)
                        logCmd.Parameters.AddWithValue("@DocNo", h.DocNo)
                        logCmd.Parameters.AddWithValue("@Json", jsonOutput)
                        logCmd.Parameters.AddWithValue("@HttpStatus", cfg.HttpStatusCode)
                        logCmd.ExecuteNonQuery()
                    End Using
                    tx.Commit()
                End Using

                Console.WriteLine($"--- Outbound BC Payload: {h.DocNo} ---")
                Console.WriteLine(jsonOutput)
                Console.WriteLine($"[OK] {h.DocNo} logged to Integration_AuditLog and marked 'Synced'.")
            Next
        End Using
    End Sub

    Private Sub ViewAuditLog(cfg As ConsoleSettings)
        Using conn As New SqlConnection(cfg.ConnectionString)
            conn.Open()
            Dim sql As String = "SELECT LogID, ExternalDocNo, LoggedAt, HTTPStatus, LEFT(PayloadJSON, 60) + '...' AS Preview FROM Integration_AuditLog ORDER BY LogID"
            Using cmd As New SqlCommand(sql, conn)
                Using rdr As SqlDataReader = cmd.ExecuteReader()
                    While rdr.Read()
                        Console.WriteLine($"Log #{rdr("LogID")} | {rdr("ExternalDocNo")} | {rdr("LoggedAt")} | HTTP {rdr("HTTPStatus")} | {rdr("Preview")}")
                    End While
                End Using
            End Using
        End Using
    End Sub
End Module