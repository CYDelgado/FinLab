# Changelog

## v1.0.0-rc.1 — release candidate

- Modular API endpoints and real loopback HTTP regression tests.
- Versioned database migrations and integrity-checked, non-overwriting offline SQLite snapshots.
- Annual reporting, per-account statement coverage, fixed-amount recurring payment suggestions, and monthly category budgets.
- Exact-cent partial and split invoice allocations; existing links are migrated; confirmed transfers remain excluded and payments may not be overallocated.
- Explicit eligible row corrections in Novo Banco and manually mapped drafts, preserving original line references and requiring full reconciliation before import.
- Stronger local-only access checks, portable Windows build/launch scripts and a consolidated acceptance checklist.
- EUR only; Revolut remains configurable and needs validation against real statements; ActivoBank checkpoint layouts do not support the manual correction workflow. Stable release awaits real-data acceptance.

## Repository preparation (unreleased)

- Prepared the v0.2.6 source baseline for a clean first commit.
- Technical overview, decision records, security policy, contribution guide, reproducible source-build instructions, fixture allowlist and CI checks.
- MIT project licence prepared; original source and dependency versions unchanged.
- No change to financial processing, persistence or application behaviour.
- Existing release entries below are historical. The source repository requires the frontend build; refer to the current README for setup.

## v0.2.6 — expanded and custom categories

The catalogue now includes **59 starter categories** (49 money-out, 10 money-in) in 11 groups. Travel & accommodation separates hotels, flights and other travel activities; Transport & vehicles separates public transport/pass costs, rail and coach, taxis, fuel, tolls/parking, car rental and maintenance. All prior category IDs and labels are preserved. In Categories, open **Manage categories** to create up to 50 custom categories, rename your own categories, or remove unused custom categories. Grouped selectors are available both in manual classification and bulk review. Custom categories work with remembered merchants and optional local AI. The additive SQLite migration retains existing movements, assignments, transfer links and remembered rules. No automatic reclassification of old movements is performed. See [category catalogue acceptance](docs/CATEGORY_CATALOG_LOCAL_TEST.md).

## v0.2.5 — Novo Banco booking-date dash recovery

Recover one complete booking date from its own column when preceded by exactly one hyphen, en dash, em dash or minus glyph (with or without whitespace). The original raw line is retained with a recovery note. Alphabetic-prefix recovery remains supported; multiple dates, numeric prefixes, repeated dashes and arbitrary punctuation remain unresolved. Value dates, printed period/order, debit/credit totals and opening/running/closing reconciliation are unchanged. Existing categories and ledger data are unaffected. See [Novo Banco local acceptance](docs/NOVO_BANCO_LOCAL_TEST.md).

## v0.2.4 — intelligent categorisation

Open **Categories** from the sidebar, the Overview, or the successful ledger import screen. Existing and newly imported uncategorised movements receive deterministic merchant suggestions as soon as the selected month is opened. Approve up to 50 at a time, change proposals before approval, and explicitly remember merchants to automatically categorise matching future imports. Previously approved categories are not changed by built-in rules. Optional local Llama suggests up to five unknown descriptions at a time, sequentially; no model is required for merchant rules. Transfer-like descriptions are left for manual review and confirmed internal transfers remain excluded from external income/outflow. Existing data is preserved by an additive SQLite upgrade. Full workflow and acceptance checks: [category review guide](docs/CATEGORISATION_LOCAL_TEST.md).

## v0.2.3 — ActivoBank review action fix

Eligible text-only review rows now expose a **Not a movement fragment** action even when the response lacks the eligibility flag but carries the parser’s exact fragment message. Checked dates, monetary values and accounting checkpoints are never bypassed. The API revalidates the original source on every action; if a request is rejected the previous review stays visible, with its prior exclusions intact. **Restore** reverses approval. Run `npm run test:review-actions` in `src/finlab-web` to check the rendered buttons and action callbacks. See [local acceptance](docs/ACTIVOBANK_LOCAL_TEST.md).

## v0.2.2 — ActivoBank text-fragment review

Misaligned or displaced description/reference text may be returned as a separate review line without booking date, amount or balance. The automatic parser recognises eligible text-only fragments and allows the user to mark them as non-movements after comparing with the original PDF. No row is automatically excluded or attached to an adjacent transaction. Actual or ambiguous date/amount evidence, populated monetary columns and balance checkpoints are not excludable. Restoring a fragment reinstates review; all original running and page reconciliation requirements remain. See [fragment review instructions](docs/ACTIVOBANK_LOCAL_TEST.md).

## v0.2.1 — ActivoBank combined monthly statements

The new **ActivoBank — combined monthly statement** parser detects repeated column headers per page, the printed full-date period, month.day booking/value dates, decimal-point amounts and opening, page carry and final accounting balances. Separate printed debit/credit totals are absent in this layout: calculated totals are clearly labelled and import uses exact running-balance and page-checkpoint reconciliation, without fabricating totals. Visual review is mandatory. The patch supports a single account and real-PDF validation is still required.

See [ActivoBank local acceptance](docs/ACTIVOBANK_LOCAL_TEST.md). The fixture uses independently invented values. The previous configurable ActivoBank demo is still available under manual mapping.

## v0.2.0 — integrated milestone release

The application now includes:

- Novo Banco automatic table extraction, plus reviewed **EUR** configurable mappings for ActivoBank, Revolut and other single-account statements. The two starter mappings are designed for fictional PDFs and must be validated against real layouts. Real layouts need review; independently verified opening/closing balances, period, debit/credit totals and checked running balances are required.
- Local account ledger and confirmed one-to-one internal transfers across distinct accounts/banks.
- **Overview**: monthly imported money in/out and category breakdowns, excluding both sides of confirmed internal transfers. Unmatched transfers may still appear as outflows/inflows; incomplete statement coverage is not inferred.
- **Categories**: manual debit/credit classification and optional per-movement local Ollama suggestions; model recommendations are never saved automatically.
- **Invoices**: inspect invoice PDFs, suggest explicit labelled date/total where unambiguous, verify supplier/reference/date/EUR total, save metadata, then confirm a matching outgoing payment within 30 days. Invoices do not create extra spending. One invoice per debit; no split-payment or multi-currency reconciliation.
- Invoice sources: local PDFs, including downloaded email/Drive attachments. No direct email or Drive login, background mail sync or permanent PDF storage is included.

Start with [the consolidated acceptance plan](docs/INTEGRATED_ACCEPTANCE.md). The release includes the full .NET solution and prebuilt React frontend. The automated .NET suite and live Ollama workflow need to be verified on your PC.

## v0.1.6 — user-confirmed internal transfers

Open **Internal transfers** from the sidebar after importing reconciled statements for two or more of your own accounts. FinLab suggests equal opposite amounts in the same currency on distinct accounts, within a configurable 0–7 calendar-day booking-date window (default 3). Multiple alternatives are flagged. Nothing is automatically classified as a transfer: review the descriptions, account aliases and dates, then confirm each genuine pair. Each movement can belong to at most one pair. Confirmed pairs persist and both movements are marked in the ledger; undo removes only the link. Amounts and balances are unchanged. The confirmed value counts one side of each pair. At v0.1.6 the ledger accepted reviewed EUR Novo Banco accounts only. v0.2.0 expands reviewed imports to mapped layouts.

See [transfer acceptance testing](docs/TRANSFER_LOCAL_TEST.md) for a separate fictional database and migration instructions. At that stage no AI or spending totals were available. FX/fee matching is still unsupported.

## v0.1.5 — reviewed local Novo Banco ledger

v0.1.5 added account aliases, server-validated imports, exact-cent storage, duplicate and overlap safeguards, account/statement/movement browsing, and removal of a complete import. Data remain on the workstation. At that stage the configurable parser and other banks were preview/export only. At that stage, transfers, categories, invoice matching and Llama classification were not implemented. See [ledger testing and use](docs/LEDGER_LOCAL_TEST.md).

**Before importing real data:** run the solution tests on your machine, then test the included fictional integrated statement in an isolated data directory. This release's C# tests could not run in the current build environment because the .NET SDK was unavailable.

## v0.1.4 patch

This patch addresses an alphabetic fragment sharing a booking date's visual baseline in a detected Novo Banco date column. If the cell ends in exactly one valid date and its preceding tokens contain letters only, the parser can recover that date. It retains the full raw source line and flags the recovery for visual review. Ambiguous or numeric prefixes remain unresolved. The value date, account period, date order, debit/credit totals and opening/running/closing balance checks remain unchanged. No date is inferred from the value date, no amount is invented, and no movement is silently excluded. No user financial data are used in the regression fixtures.

