# ERP Integration Bridge (.NET 8)

A dynamic **.NET 8 (VB.NET)** middleware portal and console application bridging POS / source invoice batches through SQL Server staging and validation (`sp_ValidateStagingBatch`) into **Dynamics 365 Business Central** JSON payloads and `Integration_AuditLog`.

> For a full explanation of every file, technology used, SQL schema, REST endpoints, and interview walkthrough, see **[README_DETAILED.md](README_DETAILED.md)**.

## Solution Structure

- `ErpIntegrationBridge.sln` — Visual Studio / .NET 8 solution
- `ErpIntegrationBridge.vbproj` / `Program.vb` — Dynamic VB.NET Console Middleware
- `ErpIntegrationBridge.Web/` — ASP.NET Core (.NET 8, VB.NET) Web API & 4-Step Guided Portal:
  1. **Add Invoices** — Manual entry or dynamic CSV/JSON bulk upload with interactive column mapping
  2. **Validate & Fix** — Executes `dbo.sp_ValidateStagingBatch` and surfaces inline error-repair cards
  3. **Send to ERP** — Live Business Central JSON preview and `HttpClient` outbound `POST` (built-in mock BC receiver or custom REST endpoint)
  4. **History & Receipts** — Inspects `Integration_AuditLog` entries and HTTP status receipts
- `sql/schema.sql` — Idempotent SQL Server / Azure SQL schema and `dbo.sp_ValidateStagingBatch`
- `Dockerfile` & `render.yaml` — Container deployment files for Render, Railway, or Azure

## Running Locally

### Prerequisites
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- SQL Server / SQL Server Express (`sql/schema.sql`)

### Web Portal
```powershell
dotnet run --project ErpIntegrationBridge.Web
```
Or double-click `Start-UI.bat`, then open **`http://localhost:5055`**.

### Console App
```powershell
dotnet run --project ErpIntegrationBridge.vbproj
```

## Deploying Publicly to the Cloud (Render / Railway / Azure)

Because GitHub Pages only hosts static HTML/JS and cannot run `.NET 8` or SQL Server, deploy this repository to a cloud host with a cloud SQL Server database:

1. **Create a Cloud SQL Server Database** (e.g., **Azure SQL Database** free tier or a hosted SQL Server instance) and run `sql/schema.sql` on it.
2. **Connect Your GitHub Repo** (`https://github.com/reemakhandev96/erp-integration-platform.git`) to **Render** (uses `render.yaml` + `Dockerfile`), **Railway**, or **Azure App Service (.NET 8)**.
3. **Set Environment Variable** in your cloud service:
   - `ConnectionStrings__DefaultConnection` = your cloud SQL Server connection string (e.g. `Server=tcp:<server>.database.windows.net,1433;Database=ERP_Integration_Bridge;User ID=<user>;Password=<password>;Encrypt=True;TrustServerCertificate=False;`)
4. Deploy — your cloud provider will build `Dockerfile` and give you a public `https://...` URL.
