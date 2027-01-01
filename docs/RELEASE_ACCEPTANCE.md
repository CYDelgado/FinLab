# FinLab 1.0 release candidate acceptance

The release candidate is for local verification. Do **not** tag or announce stable 1.0.0 until the checks below pass. Use only synthetic fixtures in the public repository. Keep your real PDFs, data directories, backups and private diagnostics outside GitHub.

## Automated gates

- Locked dependency restores, .NET build and xUnit tests on Windows and Linux; real loopback HTTP workflow tests; SQL and repository hygiene checks; frontend typecheck, component checks, production build and dependency audits.
- Build the distributable folder, run it against a disposable local data directory, and verify frontend and health endpoint.

## Before migrating real data

1. Stop the old server. Make a private snapshot using [backup and recovery](BACKUP_RESTORE.md). Use a new copied data directory for candidate validation; never point the old application at migrated data.
2. From the repository root in PowerShell, publish the candidate to a new folder outside the repo: `pwsh -File scripts/Publish-FinLab.ps1 -Destination C:\Private\FinLabCandidate`. Windows PowerShell (`powershell`) is also supported. The build requires .NET 10 SDK and Node 24; running the resulting folder requires .NET 10 ASP.NET Core runtime, and no Node or Visual Studio.
3. Run `pwsh -File C:\Private\FinLabCandidate\Start-FinLab.ps1 -DataDirectory C:\Private\FinLabTestData` and open http://localhost:5074. Select a fresh data directory for the fictional demo. Reuse an explicit *copy* of your existing data directory for migration testing, not the original.
4. Confirm restored accounts, categories, invoice links, transfer links, balances and counts are unchanged after reopening. Check that the old backup remains intact and that a restore to a fresh directory works.

## One end-to-end real-data walkthrough (Windows)

- Novo Banco: two account tables, multiple pages, booking/value dates, wrapped descriptions, printed totals and accounting balances. Verify a correction on a genuine ambiguous candidate, if present; never use correction to bypass totals. Re-inspection/re-preview resets corrections.
- ActivoBank: combined monthly format with page checkpoints and fragments; exclude only verified non-movement fragments. Automatic parser correction is intentionally not enabled for checkpoint layouts; re-extract or use a fully verified manual mapping if required.
- Revolut: validate one locally supplied EUR statement using configurable mapping and independently checked debit/credit totals. There is no dedicated native Revolut parser yet; layouts and real PDF behaviour are not guaranteed. Verify date format, both movement signs and all running balances.
- Import each reconciled account, retry an identical statement (no duplicate), reject overlap, verify exact cents and source rows. Do not review/import if any movement remains unresolved.
- Confirm real internal transfer pairs, undo one, confirm it again; ensure external totals exclude both sides. Review categories, including accommodation and transit passes, and check remembered rules with explicit approval.
- Review and save invoice metadata; try exact payment, one invoice paid by several debits, and one debit allocated to several invoices. Do not allow over-allocation or transfers as invoice payments. Undo allocations and ensure invoice and all bank movements remain. Check no expense is counted twice.
- Open Reports & budgets. Compare annual/month totals with the monthly overview, verify account coverage, budget actuals and remaining values, and review recurring suggestions as hypotheses only. Missing statements and uncategorised outflows must remain visible.
- Confirm that optional OCR and Ollama work locally if enabled. Verify no remote binding or storage of PDFs/extracted text. Close the app and restore a private snapshot in a new directory.

## Deliberate limitations

EUR only; cash withdrawals not allocated to subsequent purchases; no live bank connections; local user and local processes are trusted, no application encryption; no foreign exchange or refund allocation; recurring detection conservative (known merchants, fixed amounts); no universal automatic parser. These are scope boundaries, not promises of complete financial coverage. Real-data acceptance must confirm the formats you actually use.
