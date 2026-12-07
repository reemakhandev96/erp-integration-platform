Imports System
Imports System.Collections.Generic
Imports System.Threading.Tasks
Imports ErpIntegrationBridge.Web.Data
Imports ErpIntegrationBridge.Web.Models
Imports ErpIntegrationBridge.Web.Services
Imports Microsoft.AspNetCore.Mvc

Namespace Controllers
    <ApiController>
    <Route("api")>
    Public Class BridgeController
        Inherits ControllerBase

        Private ReadOnly _repo As BridgeRepository
        Private ReadOnly _settings As BridgeSettingsService

        Public Sub New(repo As BridgeRepository, settings As BridgeSettingsService)
            _repo = repo
            _settings = settings
        End Sub

        <HttpGet("health")>
        Public Async Function Health() As Task(Of IActionResult)
            Try
                Dim db = Await _repo.TestConnectionAsync()
                Dim s = _settings.GetSafePublicView()
                Return Ok(New With {.status = "connected", .database = db, .server = s.SqlServer, .bcTargetMode = s.BcTargetMode})
            Catch ex As Exception
                Return StatusCode(500, New With {.status = "error", .message = ex.Message})
            End Try
        End Function

        <HttpGet("dashboard")>
        Public Async Function GetDashboard() As Task(Of IActionResult)
            Try
                Dim data = Await _repo.GetDashboardDataAsync()
                Return Ok(data)
            Catch ex As Exception
                Return StatusCode(500, New With {.message = ex.Message})
            End Try
        End Function

        <HttpPost("validate")>
        Public Async Function RunValidation() As Task(Of IActionResult)
            Try
                Dim res = Await _repo.RunValidationAsync()
                Return Ok(res)
            Catch ex As Exception
                Return StatusCode(500, New With {.message = ex.Message})
            End Try
        End Function

        <HttpPost("invoices")>
        Public Async Function CreateInvoice(<FromBody> req As CreateInvoiceRequest) As Task(Of IActionResult)
            Try
                Dim res = Await _repo.CreateInvoiceAsync(req)
                Return Ok(res)
            Catch ex As ArgumentException
                Return BadRequest(New With {.message = ex.Message})
            Catch ex As InvalidOperationException
                Return Conflict(New With {.message = ex.Message})
            Catch ex As Exception
                Return StatusCode(500, New With {.message = ex.Message})
            End Try
        End Function

        <HttpPost("import")>
        Public Async Function BulkImport(<FromBody> req As BulkImportRequest) As Task(Of IActionResult)
            Try
                Dim res = Await _repo.BulkImportAsync(req)
                Return Ok(res)
            Catch ex As ArgumentException
                Return BadRequest(New With {.message = ex.Message})
            Catch ex As InvalidOperationException
                Return Conflict(New With {.message = ex.Message})
            Catch ex As FormatException
                Return BadRequest(New With {.message = "Numeric/Date format error in import data: " & ex.Message})
            Catch ex As Exception
                Return StatusCode(500, New With {.message = ex.Message})
            End Try
        End Function

        <HttpPut("invoices/{docNo}/repair")>
        Public Async Function RepairInvoice(docNo As String, <FromBody> req As RepairInvoiceRequest) As Task(Of IActionResult)
            Try
                Dim res = Await _repo.RepairInvoiceAsync(docNo, req)
                Return Ok(res)
            Catch ex As ArgumentException
                Return BadRequest(New With {.message = ex.Message})
            Catch ex As KeyNotFoundException
                Return NotFound(New With {.message = ex.Message})
            Catch ex As Exception
                Return StatusCode(500, New With {.message = ex.Message})
            End Try
        End Function

        <HttpGet("invoices/{docNo}/preview")>
        Public Async Function PreviewPayload(docNo As String) As Task(Of IActionResult)
            Try
                Dim json = Await _repo.PreviewBcPayloadAsync(docNo)
                Return Ok(New With {.externalDocNo = docNo, .payloadJson = json})
            Catch ex As KeyNotFoundException
                Return NotFound(New With {.message = ex.Message})
            Catch ex As Exception
                Return StatusCode(500, New With {.message = ex.Message})
            End Try
        End Function

        <HttpPost("sync")>
        Public Async Function SyncInvoices(<FromQuery> Optional docNo As String = Nothing) As Task(Of IActionResult)
            Try
                Dim localBase = $"{Request.Scheme}://{Request.Host}"
                Dim res = Await _repo.SyncValidatedInvoicesAsync(localBase, docNo)
                Return Ok(res)
            Catch ex As InvalidOperationException
                Return BadRequest(New With {.message = ex.Message})
            Catch ex As Exception
                Return StatusCode(500, New With {.message = ex.Message})
            End Try
        End Function

        <HttpDelete("invoices/{docNo}")>
        Public Async Function DeleteInvoice(docNo As String) As Task(Of IActionResult)
            Try
                Dim res = Await _repo.DeleteInvoiceAsync(docNo)
                Return Ok(res)
            Catch ex As KeyNotFoundException
                Return NotFound(New With {.message = ex.Message})
            Catch ex As Exception
                Return StatusCode(500, New With {.message = ex.Message})
            End Try
        End Function

        <HttpDelete("invoices")>
        Public Async Function DeleteAllInvoices() As Task(Of IActionResult)
            Try
                Dim res = Await _repo.DeleteAllInvoicesAsync()
                Return Ok(res)
            Catch ex As Exception
                Return StatusCode(500, New With {.message = ex.Message})
            End Try
        End Function

        <HttpPost("accounts")>
        Public Async Function AddAccount(<FromBody> req As MasterAccountDto) As Task(Of IActionResult)
            Try
                Dim res = Await _repo.AddMasterAccountAsync(req)
                Return Ok(res)
            Catch ex As ArgumentException
                Return BadRequest(New With {.message = ex.Message})
            Catch ex As InvalidOperationException
                Return Conflict(New With {.message = ex.Message})
            Catch ex As Exception
                Return StatusCode(500, New With {.message = ex.Message})
            End Try
        End Function

        <HttpDelete("accounts/{accountNo}")>
        Public Async Function DeleteAccount(accountNo As String) As Task(Of IActionResult)
            Try
                Dim res = Await _repo.DeleteMasterAccountAsync(accountNo)
                Return Ok(res)
            Catch ex As KeyNotFoundException
                Return NotFound(New With {.message = ex.Message})
            Catch ex As Exception
                Return StatusCode(500, New With {.message = ex.Message})
            End Try
        End Function

        <HttpGet("settings")>
        Public Function GetSettings() As IActionResult
            Return Ok(_settings.GetSafePublicView())
        End Function

        <HttpPost("settings/test")>
        Public Async Function TestSettingsConnection(<FromBody> req As UpdateSettingsRequest) As Task(Of IActionResult)
            Try
                Dim db = Await _repo.TestConnectionAsync(req)
                Return Ok(New With {.success = True, .message = $"Connected successfully to database '{db}'."})
            Catch ex As Exception
                Return BadRequest(New With {.success = False, .message = ex.Message})
            End Try
        End Function

        <HttpPost("settings/databases")>
        Public Async Function ListDatabases(<FromBody> Optional req As UpdateSettingsRequest = Nothing) As Task(Of IActionResult)
            Try
                Dim dbs = Await _repo.ListDatabasesAsync(req)
                Return Ok(New With {.databases = dbs})
            Catch ex As Exception
                Return BadRequest(New With {.message = ex.Message})
            End Try
        End Function

        <HttpPut("settings")>
        Public Async Function UpdateSettings(<FromBody> req As UpdateSettingsRequest) As Task(Of IActionResult)
            Try
                Dim db = Await _repo.TestConnectionAsync(req)
                _settings.Update(req)
                Return Ok(New With {
                    .success = True,
                    .message = $"Runtime settings applied (DB: {db}, Target: {req.BcTargetMode}).",
                    .settings = _settings.GetSafePublicView()
                })
            Catch ex As ArgumentException
                Return BadRequest(New With {.message = ex.Message})
            Catch ex As Exception
                Return BadRequest(New With {.message = "Connection validation failed: " & ex.Message})
            End Try
        End Function

        <HttpPost("demo/reset")>
        Public Async Function ResetDemo(<FromBody> Optional req As DemoSeedRequest = Nothing) As Task(Of IActionResult)
            Try
                Dim res = Await _repo.ResetDemoDataAsync(req)
                Return Ok(res)
            Catch ex As InvalidOperationException
                Return BadRequest(New With {.message = ex.Message})
            Catch ex As Exception
                Return StatusCode(500, New With {.message = ex.Message})
            End Try
        End Function
    End Class
End Namespace
