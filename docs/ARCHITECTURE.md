# Architecture

## Context

FinLab is a single-user local application that turns heterogeneous statements and invoices into auditable records. File contents and financial arithmetic must not depend on a remote service. A user reviews uncertain extraction and confirms accepted imports, transfer links and invoice matches.

## Components and trust boundaries

| Component | Responsibility and dependencies |
| --- | --- |
| FinLab.Core | Shared PDF inspection with PdfPig; word coordinates, format hints, local recovery, parser contracts, preview models and reconciliation. No database or HTTP dependencies. |
| FinLab.Api | ASP.NET Core minimal APIs; current inspection/review session, local SQLite stores, independent import validation, transfer matching, categories, invoice allocations, reporting and budgets; serves the built UI. References Core. |
| FinLab.Inspector | Command-line inspection/export using Core; does not import ledger data. |
| finlab-web | React components for inspection, source-line review, ledger, transfers, finance, reports & budgets and invoices; calls the same-origin API. |
| SQLite | Two local databases: inspection metadata/fingerprints and a ledger containing approved transactions, derived classifications and links. |
| Optional local executables | Poppler and Tesseract process document bytes through local process pipes; Ollama is an opt-in loopback classifier. |

```mermaid
flowchart LR
    subgraph LocalComputer[Single user computer]
        Browser[React browser] <-->|HTTP loopback| API[ASP.NET Core]
        API --> Core[Core]
        CLI[Inspector CLI] --> Core
        Core -. local processes .-> OCR[Poppler / Tesseract]
        API --> Metadata[(Inspection DB)]
        API --> Ledger[(Ledger DB)]
        API -. optional loopback .-> AI[Ollama]
    end
```

There is no remote application service, server-side user account, email/Drive integration, or external telemetry.

## Ingestion and review

```mermaid
sequenceDiagram
    actor User
    participant UI as React
    participant API as Local API
    participant Core as Parser and reconciliation
    participant DB as Ledger
    User->>UI: Choose local PDF
    UI->>API: Inspect bytes
    API->>Core: Extract positioned words
    Core-->>API: Inspection report
    API-->>UI: Report and layout hints
    User->>UI: Select parser and review source rows
    UI->>API: Preview current inspected source
    API->>Core: Parse and reconcile
    Core-->>API: Draft rows and validation statuses
    API-->>UI: Preview with current review token
    User->>UI: Confirm reviewed import
    UI->>API: Token and account selection
    API->>API: Revalidate token and financial invariants
    API->>DB: Atomically import or return duplicate
    DB-->>API: Import receipt
    API-->>UI: Ledger result or validation error
```

- Native extraction uses positioned words. Sparse or unusable text may trigger optional Poppler or OCR. Hints about bank identity are not assertions of authenticity.
- Configurable parsing uses explicit column ranges, date formats, currency and chronological order. Dedicated parsers handle recognised Novo Banco and ActivoBank layouts. Ambiguous source lines remain visible and block import unless specifically eligible for explicit exclusion.
- Novo Banco requires per-account opening/closing balances and printed debit/credit totals. ActivoBank combined statements use opening/final accounting balances, running balances and page carry checkpoints; debit/credit totals are calculated where not printed.
- A single in-memory review session holds the current source and preview. Server-generated review tokens expire and are invalidated on source changes. The importer independently revalidates the reviewed preview rather than trusting client-provided totals.

## Ledger model and invariants

- Inspection fingerprint is SHA-256 of exact file bytes, not a transaction deduplication guarantee.
- Bookings and value dates, signed cents, running balances and source coordinates remain immutable source records; category assignments and transfer/invoice links are separate metadata.
- C# uses decimal monetary arithmetic; SQLite stores exact integer cents for reviewed EUR transactions.
- An import is atomic. Exact retries are idempotent under the source/account signature. Overlapping statements are rejected conservatively; adjacent opening and closing balances must agree when applicable.
- Transfer candidates use opposite exact amounts, date proximity and distinct accounts. Ambiguity is surfaced, and a user explicitly confirms a pair. A confirmed transfer removes both sides from external cash-flow totals; undo removes only the link.
- Invoices store reviewed metadata separately; allocating one or more debit movements to invoices never creates expenditure again. Allocation amounts are constrained by both outstanding invoice and unallocated debit balances and cannot overlap confirmed transfer links.
- Categories are direction-specific. Built-in merchant rules propose labels; explicitly remembered merchant rules can classify matching future imports. Existing source rows are not changed. Bulk category approval is atomic.
- The catalogue contains 59 starters and supports up to 50 custom categories. Additive migration retains prior identifiers, assignments and remembered rules.

## AI boundary

Ollama is explicitly opt-in. The API uses a fixed loopback endpoint, checks for an installed local model, limits response size and request time, disables redirects/proxy, reduces obvious identifiers and submits only a short description, direction and allowed categories. Its JSON result is validated against the catalogue and never persists a suggested category automatically. The local Ollama server must have cloud features disabled; a loopback client alone is not proof of offline model execution.

## Trade-offs and limitations

The modular monolith keeps setup and operational overhead low and allows SQLite transactions to protect cross-feature invariants. Endpoint modules retain one shared mutation gate. SQLite user_version migrations preserve the old ledger and link data; offline snapshots copy both databases into a new directory and verify integrity. Annual reporting uses imported booking-date movements and per-account date-range coverage. Monthly budgets and conservative recurring suggestions are derived from the reviewed ledger; neither modifies financial records. Further isolation should follow demonstrated needs rather than introduce services for their own sake.

The application has no multi-user isolation, no database encryption, no malicious-PDF sandbox and no general bank format guarantee. File limits, arithmetic checks and human review reduce risk but are not proof of correctness. Avoid logging sensitive contents. See [security](../SECURITY.md) and [roadmap](ROADMAP.md).

Decision records: [ADR index](adr/README.md).
