Imports System
Imports System.Collections.Concurrent
Imports System.Linq
Imports System.Text.Json
Imports ErpIntegrationBridge.Web.Models
Imports ErpIntegrationBridge.Web.Services
Imports Microsoft.AspNetCore.Mvc

Namespace Controllers
    <ApiController>
    <Route("api/mock-bc")>
    Public Class MockBcController
        Inherits ControllerBase

        Private Shared ReadOnly ReceivedInvoices As New ConcurrentQueue(Of MockBcInvoiceRecord)()
        Private Shared _sequence As Integer = 1000
        Private ReadOnly _settings As BridgeSettingsService

        Public Sub New(settings As BridgeSettingsService)
            _settings = settings
        End Sub

        <HttpGet("salesInvoices")>
        Public Function GetReceivedInvoices() As IActionResult
            Return Ok(ReceivedInvoices.Reverse().ToList())
        End Function

        <HttpPost("salesInvoices")>
        Public Function PostSalesInvoice(<FromBody> payload As JsonElement) As IActionResult
            Dim cfg = _settings.GetCurrent()
            Dim docKey = cfg.PayloadFieldMap("externalDocumentNumber")
            Dim custKey = cfg.PayloadFieldMap("customerNumber")
            Dim totalKey = cfg.PayloadFieldMap("totalAmountIncludingTax")

            Dim docEl As JsonElement
            Dim extDoc = If(payload.TryGetProperty(docKey, docEl), docEl.GetString(), "")
            Dim custEl As JsonElement
            Dim custNo = If(payload.TryGetProperty(custKey, custEl), custEl.GetString(), "")
            Dim totalAmt As Decimal = 0D
            Dim totalEl As JsonElement
            If payload.TryGetProperty(totalKey, totalEl) AndAlso totalEl.ValueKind = JsonValueKind.Number Then
                totalAmt = totalEl.GetDecimal()
            End If

            If String.IsNullOrWhiteSpace(extDoc) Then
                Return BadRequest(New With {.error = New With {.code = "BadRequest", .message = $"'{docKey}' is required"}})
            End If

            Dim nextNum = System.Threading.Interlocked.Increment(_sequence)
            Dim bcId = Guid.NewGuid().ToString()
            Dim bcNumber = $"{cfg.MockBcDocPrefix}{nextNum}"
            Dim statusCodeToReturn = cfg.MockBcStatusCode

            Dim record As New MockBcInvoiceRecord With {
                .Id = bcId,
                .Number = bcNumber,
                .ExternalDocumentNumber = extDoc,
                .CustomerNumber = custNo,
                .TotalAmountIncludingTax = totalAmt,
                .HttpStatus = statusCodeToReturn,
                .ReceivedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                .RawJson = JsonSerializer.Serialize(payload, New JsonSerializerOptions With {.WriteIndented = True})
            }

            ReceivedInvoices.Enqueue(record)
            While ReceivedInvoices.Count > 50
                Dim discarded As MockBcInvoiceRecord = Nothing
                ReceivedInvoices.TryDequeue(discarded)
            End While

            If statusCodeToReturn >= 400 Then
                Return StatusCode(statusCodeToReturn, New With {
                    .error = New With {
                        .code = $"SimulatedHttp{statusCodeToReturn}",
                        .message = $"Simulated ERP rejection (HTTP {statusCodeToReturn}) for {extDoc}"
                    }
                })
            End If

            Return StatusCode(statusCodeToReturn, New With {
                .id = bcId,
                .number = bcNumber,
                .externalDocumentNumber = extDoc,
                .status = "Draft"
            })
        End Function

        <HttpDelete("salesInvoices")>
        Public Function ClearReceived() As IActionResult
            Dim item As MockBcInvoiceRecord = Nothing
            While ReceivedInvoices.TryDequeue(item)
            End While
            Return Ok(New With {.cleared = True})
        End Function
    End Class
End Namespace
