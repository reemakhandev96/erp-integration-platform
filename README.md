# ERP Integration Bridge (.NET 8)

A dynamic **.NET 8 (VB.NET)** middleware portal and console application bridging POS / source invoice batches through SQL Server staging and validation (`sp_ValidateStagingBatch`) into **Dynamics 365 Business Central** JSON payloads and `Integration_AuditLog`.

## Solution Structure

- `ErpIntegrationBridge.sln` — Visual Studio / .NET 8 solution
- `ErpIntegrationBridge.vbproj` / `Program.vb` — Dynamic VB.NET Console Middleware
- `ErpIntegrationBridge.Web/` — ASP.NET Core (.NET 8, VB.NET) Web API & 4-Step Guided Portal:
  1. **Add Invoices** — Manual entry or dynamic CSV/JSON bulk upload with interactive column mapping
  2. **Validate & Fix** — Executes `dbo.sp_ValidateStagingBatch` and surfaces inline error-repair cards
  3. **Send to ERP** — Live Business Central JSON preview and `HttpClient` outbound `POST` (built-in mock BC receiver or custom REST endpoint)
  4. **History & Receipts** — Inspects `Integration_AuditLog` entries and HTTP status receipts

## Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- SQL Server / SQL Server Express with database `ERP_Integration_Bridge` (`Master_Accounts`, `Staging_Invoices`, `Staging_InvoiceLines`, `Integration_AuditLog`, `dbo.sp_ValidateStagingBatch`)

## Running the Web Portal

```powershell
dotnet run --project ErpIntegrationBridge.Web
```

Or double-click `Start-UI.bat`, then open **`http://localhost:5055`**.

## Running the Console App

```powershell
dotnet run --project ErpIntegrationBridge.vbproj
```

## Configuration

Default SQL connection string and runtime defaults are in `ErpIntegrationBridge.Web/appsettings.json` (`ConnectionStrings:DefaultConnection` and `BridgeDefaults`) and can be modified dynamically at runtime via the **Settings** modal in the Web UI.
