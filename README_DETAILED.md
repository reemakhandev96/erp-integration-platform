# ERP Integration Bridge — Complete Technical & Functional Guide

This document explains **how every part of the ERP Integration Bridge works**, **what technologies and tools it uses**, **how data flows from source to ERP**, and **how to run, demo, and deploy it**.

---

## 1. What This Project Is & Real-World Purpose

In real business environments, Point-of-Sale (POS) systems, e-commerce checkouts, or external billing apps generate sales invoices that must be posted into an ERP system such as **Microsoft Dynamics 365 Business Central**. Sending raw external invoices directly to the ERP API often fails because of missing G/L accounts, tax/line rounding mismatches, or temporary API outages.

**ERP Integration Bridge** solves this by acting as a **staging, validation, repair, transformation, and audit middleware**:

```text
[POS / CSV / JSON / UI / Console]
               │
               ▼
   1. SQL Staging Tables
      (Staging_Invoices & Staging_InvoiceLines)
               │
               ▼
   2. SQL Batch Validation (dbo.sp_ValidateStagingBatch)
      ├── Invalid G/L (missing in Master_Accounts) ──► Status = 'Error' (Fix in UI)
      ├── Header <> Sum(LineAmount + TaxAmount)    ──► Status = 'Error' (Fix in UI)
      └── All checks passed                        ──► Status = 'Validated'
               │
               ▼
   3. Dynamic JSON Mapping & HTTP POST (HttpClient)
      ├── MockLocal: /api/mock-bc/salesInvoices (built-in simulator)
      └── CustomUrl: Live Dynamics 365 Business Central / Webhook + Bearer token
               │
               ▼
   4. Integration_AuditLog & Final Status
      ├── HTTP 2xx ──► Staging_Invoices.SyncStatus = 'Synced' + Audit Receipt saved
      └── Non-2xx  ──► Staging_Invoices.SyncStatus = 'Error'  + Audit Receipt saved
```

---

## 2. Technologies, Packages & Tools Used

| Layer | Technology / Package | Purpose |
| :--- | :--- | :--- |
| **Language & Runtime** | **.NET 8.0** (`net8.0`, **VB.NET**) | Powers both the Web Server/API and Console application |
| **Web Host & API** | **ASP.NET Core** (`Microsoft.NET.Sdk.Web`) | Kestrel web server, MVC `[ApiController]`, static file hosting, `IHttpClientFactory` |
| **Database** | **Microsoft SQL Server / SQL Express / Azure SQL** | Stores master accounts, staged headers/lines, audit logs, and runs validation proc |
| **SQL Driver** | **Microsoft.Data.SqlClient** (`5.2.2`) | Parameterized ADO.NET queries, SQL transactions, stored procedure execution |
| **CSV Parsing** | **Microsoft.VisualBasic.FileIO.TextFieldParser** | Parses quoted CSV fields, UTF-8 BOM, and auto-detected delimiters (`,`, `;`, Tab) |
| **JSON Engine** | **System.Text.Json** | Deserializes API/import payloads and serializes dynamic Business Central JSON |
| **Frontend UI** | **HTML5, CSS3, Vanilla JavaScript** (`wwwroot/`) | Zero-build-step 4-step guided browser interface calling `/api/...` endpoints |
| **Container & Cloud** | **Docker**, **render.yaml**, **sql/schema.sql** | Multi-stage `.NET 8` container build and idempotent SQL schema for cloud hosting |
| **Local Launcher** | **Start-UI.bat** | One-click Windows launcher that opens `http://localhost:5055` |

---

## 3. Repository File-by-File Breakdown

### Solution & Root Console Project
* **`ErpIntegrationBridge.sln`** — Solution file containing both the Console project and the Web project.
* **`ErpIntegrationBridge.vbproj`** — Console project file (`net8.0`, `win-x64`, `Microsoft.Data.SqlClient 5.2.2`, excludes `ErpIntegrationBridge.Web/**`).
* **`Program.vb` (Root)** — Interactive dynamic console menu (`0–6`) that reads connection strings and mappings dynamically from `ERP_BRIDGE_CONN`, `bridge-settings.json`, or `appsettings.json`.

### Web Application (`ErpIntegrationBridge.Web/`)
* **`ErpIntegrationBridge.Web.vbproj`** — ASP.NET Core Web SDK project (`net8.0`, `OptionStrict On`, `Microsoft.Data.SqlClient 5.2.2`).
* **`Program.vb`** — Configures JSON camelCase serialization, `AddHttpClient()`, singleton services (`BridgeSettingsService`, `BridgeRepository`), static files (`UseDefaultFiles`, `UseStaticFiles`), controllers, and binds automatically to `$PORT` in cloud containers or `http://localhost:5055` locally.
* **`appsettings.json`** — Holds default `ConnectionStrings:DefaultConnection` and `BridgeDefaults` (`DocNoPrefix`, `CustomerPrefix`, `DefaultLineType`, `DefaultTaxRatePercent`, `LineSequenceStep`, `PollIntervalMs`, `ValidationProcName`, `MockBcStatusCode`, `MockBcDocPrefix`).
* **`Models.vb`** — All Data Transfer Objects (DTOs) and request/response classes (`MasterAccountDto`, `StagingInvoiceDto`, `StagingLineDto`, `AuditLogDto`, `DashboardResponseDto`, `CreateInvoiceRequest`, `RepairInvoiceRequest`, `BulkImportRequest`, `UpdateSettingsRequest`, `MockBcInvoiceRecord`, etc.).
* **`BridgeSettingsService.vb`** — Thread-safe runtime configuration manager. Loads defaults from `appsettings.json` (or `ERP_BRIDGE_CONN`), persists runtime changes to `bridge-settings.json`, safely builds SQL connection strings via `SqlConnectionStringBuilder`, and masks secrets (`HasSqlPassword`, `HasBearerToken`) when returning settings to the UI.
* **`BridgeRepository.vb`** — Data access and integration engine:
  * Queries dashboard state and live SQL metadata (`INFORMATION_SCHEMA.TABLES`, `INFORMATION_SCHEMA.ROUTINES`, distinct customers, distinct account types, `sys.databases`).
  * Executes `dbo.sp_ValidateStagingBatch` (or any configured stored procedure verified against `INFORMATION_SCHEMA.ROUTINES`).
  * Inserts single invoices or bulk CSV/JSON batches inside SQL transactions.
  * Repairs invoice headers and adds/updates/deletes lines inside SQL transactions.
  * Builds dynamic Business Central JSON payloads using `PayloadFieldMap` and `CustomPayloadFields`.
  * Sends real `HttpClient` `POST` requests to the configured ERP target and logs results to `Integration_AuditLog`.
* **`BridgeController.vb`** — REST API controller exposing `/api/...` endpoints for the UI and external callers.
* **`MockBcController.vb`** — Built-in Business Central simulator at `/api/mock-bc/salesInvoices` that accepts outbound JSON `POST`s, generates sequential document numbers (`BC-SI-1001`, etc.), and returns the configured HTTP status (`201` by default, or `4xx`/`5xx` if testing failure handling).

### Browser Frontend (`ErpIntegrationBridge.Web/wwwroot/`)
* **`index.html`** — Light-mode 4-step guided workflow UI + Edit Invoice, G/L Accounts, and Settings modals.
* **`styles.css`** — Clean enterprise styling, responsive grids, status badges, and dark JSON code viewer.
* **`app.js`** — Frontend state manager: step navigation, live guide banner, dynamic CSV preview & column mapper (`parseCsvPreviewRows`, `refreshCsvMapper`), inline error-repair cards, auto-polling, and API integration.

### Deployment, Git & Database Files
* **`sql/schema.sql`** — Idempotent script to create all 4 tables and `dbo.sp_ValidateStagingBatch` on SQL Server or Azure SQL Database.
* **`Dockerfile` & `.dockerignore`** — Multi-stage `.NET 8` build (`sdk:8.0` → `aspnet:8.0`) exposing port `8080`.
* **`render.yaml`** — Render Blueprint configuration for deploying directly from GitHub.
* **`.gitignore`** — Excludes `bin/`, `obj/`, IDE files, and local `ErpIntegrationBridge.Web/bridge-settings.json`.
* **`Start-UI.bat`** — Starts `ErpIntegrationBridge.Web` on `http://localhost:5055` and opens the browser.

---

## 4. Database Architecture (`sql/schema.sql`)

### Tables
1. **`dbo.Master_Accounts`**
   * `AccountNo` (`VARCHAR(20)`, PK) — Valid G/L account code (e.g., `4010`).
   * `AccountName` (`VARCHAR(100)`) — Description (e.g., `Sales Revenue`).
   * `AccountType` (`VARCHAR(20)`) — Category (e.g., `Revenue`, `Asset`, `Tax`).
2. **`dbo.Staging_Invoices`**
   * `StagingID` (`INT IDENTITY`, PK)
   * `ExternalDocNo` (`VARCHAR(50)`) — Source invoice number (unique check enforced by repository on insert).
   * `CustomerNo` (`VARCHAR(20)`) — Customer identifier.
   * `PostingDate` (`DATE`) — Invoice posting date.
   * `TotalAmount` (`DECIMAL(18,2)`) — Header total including tax.
   * `SyncStatus` (`VARCHAR(20)`, default `'Pending'`) — Lifecycle state: `Pending`, `Error`, `Validated`, `Synced`.
   * `ErrorMessage` (`VARCHAR(255)`) — Failure reason set by `sp_ValidateStagingBatch` or HTTP sync.
3. **`dbo.Staging_InvoiceLines`**
   * `LineID` (`INT IDENTITY`, PK)
   * `ExternalDocNo` (`VARCHAR(50)`) — Links to `Staging_Invoices.ExternalDocNo`.
   * `LineNo` (`INT`) — Line sequence number (e.g., `10000`, `20000`).
   * `GLAccountNo` (`VARCHAR(20)`) — G/L account validated against `Master_Accounts`.
   * `LineAmount` (`DECIMAL(18,2)`) — Net amount excluding tax.
   * `TaxAmount` (`DECIMAL(18,2)`) — Tax amount.
4. **`dbo.Integration_AuditLog`**
   * `LogID` (`INT IDENTITY`, PK)
   * `ExternalDocNo` (`VARCHAR(50)`) — Invoice document number.
   * `LoggedAt` (`DATETIME`, default `GETDATE()`) — Timestamp of outbound HTTP call.
   * `Direction` (`VARCHAR(20)`) — `'Outbound'`.
   * `PayloadJSON` (`NVARCHAR(MAX)`) — Exact JSON payload sent to the ERP.
   * `HTTPStatus` (`INT`) — HTTP status code returned by the target ERP (`201`, `502`, etc.).

### Stored Procedure: `dbo.sp_ValidateStagingBatch`
When executed, it processes all `Pending` and `Error` invoices (`Validated` and `Synced` rows are left untouched):
1. Resets `SyncStatus = 'Pending'` and `ErrorMessage = NULL` for `Pending` and `Error` rows.
2. Marks any invoice whose line `GLAccountNo` has no match in `Master_Accounts` as `SyncStatus = 'Error'` with `'Invalid G/L Account: <GLAccountNo>'`.
3. Marks any remaining `Pending` invoice where `TotalAmount <> SUM(LineAmount + TaxAmount)` as `SyncStatus = 'Error'` with `'Header/Line balance mismatch'`.
4. Marks all remaining `Pending` invoices as `SyncStatus = 'Validated'`.

---

## 5. How the 4-Step Web Portal Works

### Step 1: Add Invoices
* **Manual Entry (`#ingestForm`)**: Starts completely blank. Users enter `ExternalDocNo`, `CustomerNo`, `PostingDate`, `Header Total`, and one or more lines (`LineNo`, `GLAccountNo`, `LineAmount`, `TaxAmount`). A helper button sets `Header Total = Sum of Lines`.
* **Bulk Upload (`#bulkImportCard`)**:
  * Supports `.csv` and `.json` files (or pasted text) plus a **Download CSV Template** button and **Delete / Clear CSV** button.
  * When a CSV is loaded, the browser reads Row 1 & Row 2 dynamically, detects `,` / `;` / Tab delimiters, and displays **Detected CSV Columns — Map Fields Dynamically** so columns from any CSV layout can be mapped to bridge fields (`doc`, `cust`, `gl`, `lineamt`, optional `tax`, `total`, `date`, `lineno`).
  * Backend `ParseCsvImport` uses `TextFieldParser` to handle UTF-8 BOMs, quoted commas, currency symbols, mapped columns, and headerless 4/5/6/7/8-column CSVs.
* **Queue Management**: Live database rows appear on the right with individual **Edit** and **Delete** buttons plus **Delete All**.

### Step 2: Validate & Fix
* Clicking **Run Validation Check Now** calls `POST /api/validate`, which executes `dbo.sp_ValidateStagingBatch` (or the configured stored procedure in **Settings**).
* Failed invoices (`SyncStatus = 'Error'`) automatically render as highlighted **Fix Cards** showing:
  * Exact validation error (`Invalid G/L Account` or `Header/Line balance mismatch`)
  * Header Total vs. Lines + Tax Sum comparison
  * Available valid accounts from `Master_Accounts`
  * Inline inputs and **Match Header** / **Fix & Re-Validate** buttons.
* Clicking **Edit** on any row opens the full **Edit Invoice Modal** where `CustomerNo`, `PostingDate`, `Header Total`, and individual lines (including adding/removing lines) can be updated or deleted.

### Step 3: Send to ERP
* Displays only invoices in `Validated` status.
* Clicking an invoice fetches `GET /api/invoices/{docNo}/preview` to display the dynamically mapped JSON payload:
  ```json
  {
    "externalDocumentNumber": "POS-1001",
    "customerNumber": "CUST-01",
    "postingDate": "2026-12-08",
    "totalAmountIncludingTax": 105.00,
    "salesInvoiceLines": [
      {
        "sequence": 10000,
        "lineType": "Account",
        "accountNumber": "4010",
        "amountExcludingTax": 100.00,
        "totalTaxAmount": 5.00
      }
    ]
  }
  ```
* Clicking **Send Now** or **Send All Ready Invoices** triggers `POST /api/sync`. The .NET `HttpClient` sends a real HTTP `POST` to either the built-in simulator (`/api/mock-bc/salesInvoices`) or a custom REST URL with optional Bearer authentication.

### Step 4: History & Receipts
* Displays all entries from `Integration_AuditLog` (`LogID`, `ExternalDocNo`, `LoggedAt`, `HTTPStatus`).
* Clicking any row displays the exact saved `PayloadJSON` sent during that transaction.

### Global Modals (Top-Right)
* **G/L Accounts**: View `Master_Accounts`, add new accounts (`POST /api/accounts`), or delete individual accounts (`DELETE /api/accounts/{accountNo}`).
* **Settings**: Dynamically configure SQL Server instance, database (with **Scan** querying `sys.databases`), Windows vs. SQL auth, **Test SQL Connection**, validation stored procedure (auto-completed from `INFORMATION_SCHEMA.ROUTINES`), Target ERP Mode (`MockLocal` vs. `CustomUrl`), simulated HTTP status code, polling interval, `DefaultLineType`, `CurrencyCode`, `IncludeDocumentDate`, and full **JSON Field Name Mapping** (`PayloadFieldMap`).

---

## 6. REST API Endpoints Reference

| Method & Route | Controller | Description |
| :--- | :--- | :--- |
| `GET /api/health` | `BridgeController` | Tests SQL connection and returns active server, database, and target mode |
| `GET /api/dashboard` | `BridgeController` | Returns KPI summary, invoices + lines, `Master_Accounts`, `Integration_AuditLog`, and DB metadata |
| `POST /api/validate` | `BridgeController` | Runs configured validation stored procedure (`dbo.sp_ValidateStagingBatch`) |
| `POST /api/invoices` | `BridgeController` | Inserts a new invoice header and lines in a SQL transaction (`Pending`) |
| `POST /api/import` | `BridgeController` | Bulk imports CSV or JSON invoices using optional dynamic `columnMap` and `hasHeaderRow` |
| `PUT /api/invoices/{docNo}/repair` | `BridgeController` | Updates header fields, updates/inserts/deletes lines, resets to `Pending`, optionally re-validates |
| `GET /api/invoices/{docNo}/preview` | `BridgeController` | Returns dynamically mapped Business Central JSON preview for an invoice |
| `POST /api/sync` | `BridgeController` | HTTP POSTs all `Validated` invoices (or `?docNo=...`) to target ERP & logs to `Integration_AuditLog` |
| `DELETE /api/invoices/{docNo}` | `BridgeController` | Deletes a single invoice and its lines from staging |
| `DELETE /api/invoices` | `BridgeController` | Deletes all staging invoices and lines |
| `POST /api/accounts` | `BridgeController` | Adds a G/L account to `Master_Accounts` |
| `DELETE /api/accounts/{accountNo}` | `BridgeController` | Deletes a G/L account from `Master_Accounts` |
| `GET /api/settings` | `BridgeController` | Returns current runtime settings (passwords/tokens masked) |
| `POST /api/settings/test` | `BridgeController` | Tests a candidate SQL connection string without saving |
| `POST /api/settings/databases` | `BridgeController` | Queries `sys.databases` on the target SQL server |
| `PUT /api/settings` | `BridgeController` | Validates SQL connection, applies settings, and persists `bridge-settings.json` |
| `POST /api/demo/reset` | `BridgeController` | Truncates staging/audit tables and generates a parameterized demo batch |
| `GET /api/mock-bc/salesInvoices` | `MockBcController` | Lists invoices received by the local Business Central simulator |
| `POST /api/mock-bc/salesInvoices` | `MockBcController` | Simulates Business Central `salesInvoices` REST endpoint (`201 Created` or configured status) |
| `DELETE /api/mock-bc/salesInvoices` | `MockBcController` | Clears the local mock BC receiver queue |

---

## 7. Console Application (`Program.vb`)

The original console app (`dotnet run --project ErpIntegrationBridge.vbproj`) shares the same database and dynamic configuration (`ERP_BRIDGE_CONN` or `bridge-settings.json` / `appsettings.json`) and provides 6 interactive options:
1. Run SQL Validation (`ValidationProcName`)
2. View Staging Table Statuses
3. Repair Pending/Failed Invoice (lists repairable invoices, shows lines and `Master_Accounts`, updates lines and optionally syncs header total)
4. Sync Validated Invoices to BC JSON & Audit Log (uses dynamic `PayloadFieldMap` and `DefaultLineType`)
5. View Integration Audit Log
6. Ingest New POS Invoice

---

## 8. Suggested Live Interview Demo Flow

1. **Start clean**: Open **G/L Accounts** and add valid accounts (e.g., `4010` — *Sales Revenue* — `Revenue`).
2. **Stage invoices (Step 1)**: Enter one valid invoice and one broken invoice (either wrong G/L like `9999` or mismatched total) — or upload a `.csv` file using the dynamic column mapper.
3. **Validate & catch errors (Step 2)**: Click **Run Validation Check Now** to show SQL Server's `sp_ValidateStagingBatch` flagging the broken invoice with the exact error while marking the valid one `Validated`.
4. **Fix inline (Step 2)**: Correct the G/L or click **Match Header** on the error card and click **Fix & Re-Validate**.
5. **Inspect & send JSON (Step 3)**: Preview the Business Central JSON payload, optionally change a mapping field in **Settings** (e.g., add `Currency Code: USD` or `documentDate`), and click **Send All Ready Invoices** to execute the live HTTP `POST`.
6. **Verify audit trail (Step 4)**: Show the saved receipt (`HTTP 201`) and JSON payload in `Integration_AuditLog`.
