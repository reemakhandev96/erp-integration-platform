# ERP Integration Bridge: Step-by-Step Interview Walkthrough

This guide explains the project as a story you can present in an interview. It follows one invoice from the source system through staging, validation, repair, ERP delivery, and the audit record.

## 1. The project in one minute

The ERP Integration Bridge is a .NET 8 middleware application written in VB.NET. It accepts invoice data from a browser form, CSV/JSON upload, or console app; stores it in SQL Server staging tables; checks it against business rules; transforms valid invoices into a configurable JSON shape; sends them over HTTP to Dynamics 365 Business Central (or a local simulator); and records the outcome.

The purpose of the staging layer is to catch and repair data problems before they reach the ERP. It also gives the business an audit trail of what was sent and what response came back.

```text
Source/UI/CSV/JSON
    → ASP.NET Core API
    → SQL staging header + lines
    → SQL validation procedure
    → mapped ERP JSON
    → HTTP POST to ERP/mock receiver
    → invoice status + Integration_AuditLog
```

## 2. Follow one invoice through the system

Use this sample in an explanation:

```text
Document: POS-1001
Customer: CUST-01
Posting date: 2026-12-08
Line: G/L 4010, net 100.00, tax 5.00
Header total: 105.00
```

### Step 1 — Receive invoice data

The user enters the header and one or more lines in the UI, or uploads a CSV/JSON file. For a browser-created invoice, the UI sends the request to `POST /api/invoices`. Bulk uploads go to `POST /api/import`.

The controller receives a typed request model (DTO) and delegates to `BridgeRepository`. For imports, the repository parses the source format, applies any column mapping, and groups line rows into invoice requests. This lets a source file use its own column names/order while the bridge works with a consistent internal model.

### Step 2 — Stage header and lines in SQL

The repository inserts the invoice header into `Staging_Invoices` and each detail row into `Staging_InvoiceLines`. The initial lifecycle status is `Pending`. Inserts are parameterized and performed in a SQL transaction, so an invoice is not left with only part of its header/lines if an insert fails.

The two tables are related by `ExternalDocNo` in this implementation. `Master_Accounts` is the reference list used to check that each line's G/L account is valid. The staging tables are an integration boundary: source data is held separately from the ERP until it passes checks.

### Step 3 — Validate the staged batch

The user clicks **Run Validation Check Now**, which calls `POST /api/validate`. The repository resolves the configured procedure name against SQL metadata and executes the configured validation procedure (normally `dbo.sp_ValidateStagingBatch`).

The procedure processes invoices in `Pending` or `Error` status. It clears old errors and resets them to `Pending`, then checks:

1. Every line's `GLAccountNo` exists in `Master_Accounts`.
2. The header total equals the sum of each line's net amount plus tax.
3. Remaining invoices that passed the checks become `Validated`.

For example, if account `9999` is missing, the invoice becomes `Error` with an invalid-account message. If the header is 105.00 but the lines add to 104.00, it becomes `Error` with a balance-mismatch message. An invoice that passes is eligible for sync.

### Step 4 — Repair rejected data and validate again

The UI reads invoice statuses and displays the error next to the affected invoice. The user can correct the account, change header values, or update/add/remove lines. The repair request goes to `PUT /api/invoices/{docNo}/repair`.

The repository applies the header and line changes in a transaction, clears the old error, and resets the invoice to `Pending`. The user runs validation again; the procedure either returns it to `Error` with a new reason or marks it `Validated`. This retry loop prevents invalid data from being sent onward.

### Step 5 — Preview the ERP payload

For a validated invoice, the UI requests `GET /api/invoices/{docNo}/preview`. The repository reads the staged header and lines and builds the outbound JSON using the configured `PayloadFieldMap` and related settings. That mapping allows the field names and optional fields to match the receiving API's contract.

An example shape is:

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

The preview is useful because it shows the actual integration contract before sending. It is generated from the staged data, so the user can verify the mapped document and line values.

### Step 6 — Send the invoice over HTTP

The user clicks **Send Now** or **Send All Ready Invoices**, causing `POST /api/sync` (with an optional document number for a single invoice). The repository selects only rows with `SyncStatus = 'Validated'`, builds the JSON, and sends an HTTP `POST` through .NET `HttpClient`.

The target can be the built-in `MockLocal` receiver or a configured external URL. In custom URL mode the bridge can use the configured bearer token. The mock endpoint accepts the JSON and returns a configured status code, which makes success and failure handling demonstrable without a real ERP connection.

### Step 7 — Record result and audit receipt

The bridge examines the HTTP response. On a 2xx result, it marks the invoice `Synced`; on a non-2xx response or send failure, the implementation records an error outcome/message. The outbound attempt is written to `Integration_AuditLog` with the document number, direction, payload JSON, and HTTP status. The UI's history view can show the saved payload and receipt.

This gives support teams both the business status and the precise payload/response evidence needed to investigate an integration issue.

## 3. Status lifecycle

```text
New invoice → Pending
Pending + validation problem → Error
Pending + all validation checks pass → Validated
Validated + successful HTTP 2xx → Synced
Validated + unsuccessful HTTP result → Error
Error + user repair → Pending → validate again
```

`Synced` invoices are not selected by the normal validation procedure or sync query, helping avoid accidental repeat processing through the standard workflow.

## 4. How to explain the design choices

- **Why staging?** It isolates incoming data from the ERP and gives us a safe place to validate, correct, and retry it.
- **Why validate in SQL?** The rules are close to the stored data and can be run consistently for UI, bulk, and console ingestion paths.
- **Why a repository layer?** Controllers focus on HTTP/request handling while SQL and integration behavior stays in a central data/service layer.
- **Why transactions?** Header and line changes should succeed or fail together.
- **Why configurable payload mappings?** External ERP APIs can have different field names and optional fields; mapping avoids hard-coding every field name in the UI.
- **Why an audit table?** It preserves what was sent and the HTTP result for traceability and troubleshooting.
- **Why a mock ERP?** It makes the complete outbound flow demonstrable without credentials or network access to a real Business Central environment.

## 5. Interview demo sequence

1. Show the architecture flow and explain the staging boundary.
2. Add a valid invoice (105.00 total, 100.00 net + 5.00 tax) and a deliberately invalid invoice (unknown G/L or mismatched total).
3. Run validation and point out the different statuses and error messages.
4. Repair the invalid invoice and validate again until it is `Validated`.
5. Open the JSON preview and explain how source fields become ERP fields.
6. Send to the mock receiver, then show the HTTP receipt, `Synced` status, and audit payload.

## 6. A 60-second answer to practice

> “I built an ERP integration bridge in VB.NET on .NET 8. It takes invoice data through a web UI or bulk CSV/JSON import, stages headers and lines in SQL Server, and validates account references and header-to-line totals with a stored procedure. Invalid records can be repaired and revalidated before they are eligible for integration. For valid invoices, the repository maps the staged data into a configurable Business Central JSON payload and sends it through `HttpClient`. The result updates the invoice status, and the request payload and HTTP status are stored in an audit table. A local mock Business Central endpoint lets me demonstrate the full flow without a live ERP tenant.”

## 7. Be precise about the current implementation

- The repository includes a mock Business Central receiver. A live Business Central deployment requires configuring a reachable API URL, credentials, and compatible payload mapping.
- Validation currently covers G/L account existence and header-versus-line total equality. It is not a complete ERP accounting or tax compliance engine.
- The project records an outbound HTTP status and payload in its audit table; do not describe it as a durable message queue or as providing guaranteed exactly-once delivery.
- When presenting, distinguish the features implemented in this repository from additional production features you might propose (for example, retries, idempotency keys, queue-based delivery, monitoring, and automated tests).

