# FinLab

**Local-first financial document processing and analysis.**

FinLab converts heterogeneous PDF bank statements into a reviewed, reconciled transaction ledger, then helps classify spending and link internal transfers and invoices. Deterministic parsing and financial validation remain separate from optional local AI-assisted suggestions. This is a personal engineering project, currently at **v1.0.0-rc.1** on the release-candidate branch, not a hosted banking service.

## FinLab in action

![FinLab monthly overview with fictional April 2025 transactions, categorised income and spending, confirmed transfers and a linked invoice](docs/screenshots/overview.webp)

The fictional demonstration reconciles 12 transactions across four accounts, confirms three internal transfers and matches one invoice without double-counting expenditure. Explore [screenshots of PDF review, transfers, categorisation and invoice matching](docs/screenshots/README.md).

## What it does

- Inspect PDFs using positioned text; recover difficult text with optional local Poppler and Tesseract OCR.
- Preview Novo Banco multi-account and ActivoBank combined statements; configure single-account mappings for other formats, including fictional Revolut examples.
- Require explicit review and reconciliation before importing EUR movements into a local SQLite ledger.
- Suggest and confirm internal transfers without counting confirmed transfers as external spending.
- Classify movements using deterministic merchant rules, 59 starter categories and user-defined categories. Optionally request a validated suggestion from a local Ollama model.
- Review invoice metadata and allocate exact, partial or split EUR payments without double-counting spending.
- Explore monthly and annual cash flow, category totals, statement coverage, recurring-payment suggestions and monthly category budgets.
- Correct eligible unresolved movement drafts against the original PDF; recalculate and revalidate all balances and totals before import.
- Create verified, offline SQLite snapshots and restore into a new local data directory.

FinLab never relies on an AI model to calculate monetary amounts, enforce reconciliation or write an unapproved classification. No cloud account is required.

## Architecture

```mermaid
flowchart TD
    PDF[Local PDF] --> Inspect[Core: inspect positioned text]
    Inspect --> Parse[Core: statement parser]
    Recover[Optional local Poppler / Tesseract] --> Inspect
    Parse --> Review[API: preview and human review]
    UI[React: local dashboard] <--> Review
    Review --> Validate[API: independent validation and import]
    Validate --> Ledger[(SQLite ledger)]
    Ledger --> Finance[API: transfers, categories, invoice matching]
    Finance <--> UI
    Finance -. optional proposal .-> Ollama[Local Ollama]
    CLI[CLI inspector] --> Inspect
```

The solution is a modular monolith, not a distributed service: ASP.NET Core serves the React bundle on loopback and runs the domain workflows against local SQLite databases. Read the [architecture](docs/ARCHITECTURE.md) and [decision records](docs/adr/README.md) for boundaries, invariants and trade-offs.

## Release candidate

Follow the [1.0 acceptance checklist](docs/RELEASE_ACCEPTANCE.md) and [backup/restore guide](docs/BACKUP_RESTORE.md) before upgrading real data. Windows users can create a portable framework-dependent folder using `scripts/Publish-FinLab.ps1`; no Visual Studio or Node installation is needed to run the published application (the .NET 10 ASP.NET Core runtime is required). Stable 1.0 is gated on CI and local real-document acceptance; the candidate is not yet a stable release.

## Run locally

**Prerequisites:** .NET 10 SDK, Node.js 24 and npm. An internet connection is needed to restore dependencies, but document analysis runs locally. Poppler, Tesseract and Ollama are optional.

From the solution root in PowerShell, Bash or a VS Code terminal:

```sh
dotnet restore FinLab.sln --locked-mode
cd src/finlab-web
npm ci
npm run build
cd ../..
dotnet run --project src/FinLab.Api --no-restore
```

Open [http://localhost:5074](http://localhost:5074). The frontend is served by ASP.NET Core. The source repository intentionally excludes generated assets; do not skip the frontend build. Stop the application with Ctrl+C.

By default, the service creates a local `Data/` directory. Before importing a real statement, run the fictional demo in a separate disposable directory (see below). Do not expose port 5074 on a network or deploy this API as a public service.

### Try it with fictional data

Set `FINLAB_DATA_DIRECTORY` to an isolated local directory **before** running the API:

```powershell
$env:FINLAB_DATA_DIRECTORY = Join-Path $env:TEMP ("FinLabDemo-" + [guid]::NewGuid())
dotnet run --project src/FinLab.Api --no-restore
```

On Linux/macOS, for example:

```sh
FINLAB_DATA_DIRECTORY="$(mktemp -d)" dotnet run --project src/FinLab.Api --no-restore
```

1. In PDF Inspector, select `samples/novo-banco-integrated-demo.pdf`.
2. Inspect it using Automatic extraction, then select the Novo Banco parser and extract movements.
3. Review both anonymous account tables, their totals and balances before importing each account under a distinct fictional alias.
4. Open Ledger, Overview and Categories. Use the independent [integrated acceptance walkthrough](docs/INTEGRATED_ACCEPTANCE.md) for cross-bank transfers, invoice matching and category review.
5. Try `samples/activobank-combined-demo.pdf` for repeated headers and carry-balance checks.

All 14 PDFs are generated from fictional values by scripts in this repository. They are structural test fixtures, not copies of official bank templates. See [samples](samples/README.md).

### Optional tools

- [Local extraction setup](docs/LOCAL_EXTRACTION.md) describes Poppler and Tesseract and their configuration. OCR is a fallback and must be visually checked.
- [Integrated walkthrough](docs/INTEGRATED_ACCEPTANCE.md) includes the optional Ollama configuration. AI is disabled by default; use an installed local model and disable cloud features in the Ollama server.
- Run the shared inspector without the UI:

```sh
dotnet run --project src/FinLab.Inspector -- samples/revolut-demo.pdf
```

The CLI outputs layout-only diagnostics by default; even these should be checked for sensitivity before sharing. Private reports must remain local.

## Test and build

```sh
dotnet test FinLab.sln --no-restore
cd src/finlab-web
npm run test:review-actions
npm run test:category-review
npm run test:category-catalog
npm run build
cd ../..
python scripts/check_repository_hygiene.py
```

The hygiene check inspects Git index contents and non-ignored untracked files. Before building a freshly extracted source package without Git, use `python scripts/check_repository_hygiene.py --all-files` instead.

The backend suite contains 137 expected xUnit cases (78 facts and 59 inline theory cases). Independent SQLite and synthetic PDF checks can be run with Python 3 and Poppler; see [verification](docs/VERIFICATION.md). GitHub Actions is configured to run these checks, locked restores and builds when a repository is created. Windows backend and frontend verification and the core fictional workflow passed; see the [verification report](docs/VERIFICATION.md) for what was executed and what remains pending.

## Repository layout

| Path | Responsibility |
| --- | --- |
| `src/FinLab.Core` | PDF inspection, extraction recovery, models, parsed previews and reconciliation |
| `src/FinLab.Api` | Local HTTP endpoints, review sessions, SQLite storage and finance workflows |
| `src/FinLab.Inspector` | Local CLI using the same inspection pipeline |
| `src/finlab-web` | React/TypeScript user interface |
| `tests/FinLab.Tests` | Regression, parser and persistence tests |
| `samples` | Approved fictional fixtures |
| `scripts` | Fixture generators, SQL/geometry checks and hygiene guard |
| `docs` | Architecture, decisions and acceptance procedures |

## Privacy, reliability and limitations

- The service binds to localhost only; it has no authentication for other processes on the same host. SQLite is **not encrypted by FinLab**. Use private folders, OS access control and device encryption.
- Source PDFs and extracted text are processed locally; the ledger stores approved movement data, while inspection history stores metadata including fingerprints. Treat databases, exports and real financial documents as private.
- Supported layouts are limited and may change. OCR, correct arithmetic and matching balances alone do not prove that the extraction is complete or accurate. Always compare with the original statement before import.
- Only reviewed EUR statements are accepted into the ledger. Generic mappings are single-account; multi-currency conversion, split invoices and pending transactions are out of scope.
- Automated categorisation is a suggestion unless a learned rule was explicitly authorised. Confirm genuine transfers and invoice links manually.
- PDF parsing is not sandboxed. Do not feed untrusted files to FinLab.

See [security policy](SECURITY.md), [known limitations and roadmap](docs/ROADMAP.md), [changelog](CHANGELOG.md) and [contributing](CONTRIBUTING.md).

## Licence

FinLab’s original project code and documentation are available under the [MIT Licence](LICENSE). Third-party libraries and tools retain their own licences. FinLab is an independent project and is not affiliated with any referenced financial institution.

See the [first-commit and publication checklist](docs/PUBLICATION_CHECKLIST.md).
