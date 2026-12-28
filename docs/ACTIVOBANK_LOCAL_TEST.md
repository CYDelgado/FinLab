# FinLab v0.2.1 — ActivoBank combined monthly statement

> Source repository: first build the frontend using the [current README](../README.md). Historical test counts in this milestone guide refer to the version named in its heading.

The automatic parser is designed from generic structural characteristics of the observed layout, not a stored copy of any real statement. No actual screenshots, amounts, account identifiers, descriptions or bank branding are bundled.

## Supported layout

- Single EUR account, with a printed `EXTRATO DE YYYY/MM/DD A YYYY/MM/DD` period and `MOEDA: EUR` label.
- Two-line column header with DATA LANC., DATA VALOR, DESCRITIVO, DEBITO, CREDITO, SALDO. Every continuation page must repeat the header; the X boundaries are detected per page.
- Booking and value dates are month.day (`MM.dd`), not day.month. Booking date must resolve uniquely within the printed period; value date can fall outside the period, so its year is resolved nearest the booking date and must be visually checked.
- Decimal point, optional space grouping in amounts. Separate positive debit/credit cells are converted to signed amounts.
- SALDO INICIAL is the opening accounting balance. A TRANSPORTAR and TRANSPORTE are paired page checkpoints. SALDO FINAL is the closing accounting balance. SALDO DISPONIVEL is informational, not the accounting balance.
- The observed layout has no printed separate debit/credit grand totals. These are reported as calculated totals, not fabricated printed fields. All rows, running balances, page checkpoints and overall accounting balance must reconcile. Balance overrides remain disabled. Since v0.2.2, only confirmed text-only non-movement fragments with completely blank monetary columns and no date, monetary or checkpoint evidence can be excluded. No automatic exclusion is performed.

A missing period, currency, header, checkpoint, ambiguous date, unparseable movement or accounting mismatch prevents import. Matching balances do not prove completeness; review all lines against the PDF. Multiple account tables in the same file are not supported by this parser. Other formats require separate review/manual mapping.

## Combined acceptance

Stop the previous API and back up the existing Data directory. Extract the new version into a separate folder. Open the FinLab solution folder in VS Code.

```powershell
dotnet restore FinLab.sln --locked-mode
dotnet test FinLab.sln --no-restore
$previousDataDirectory = $env:FINLAB_DATA_DIRECTORY
$env:FINLAB_DATA_DIRECTORY = Join-Path $env:TEMP ("FinLabActivoDemo-" + [guid]::NewGuid())
dotnet run --project src/FinLab.Api --no-restore
```

Open http://localhost:5074, PDF Inspector, and select `samples/activobank-combined-demo.pdf`. Inspect with Automatic extraction; choose **ActivoBank — combined monthly statement** (automatic default if bank recognized), and Preview movements. Verify:

- One account, six movements, no unresolved lines, six matching running-balance checks.
- Opening 1420.37, calculated debits 161.80, calculated credits 1447.45, accounting closing 2706.02. These are invented fixture figures, not real bank data.
- Both page carry rows are visible as Checkpoint, not movements. The available balance intentionally differs from the closing balance.
- The statement totals are marked Not printed. Printed debits/credits are blank; calculated values are shown separately.
- Confirm visual review and import using a fictional alias. Verify six ledger movements, exact re-import idempotency, and overview calculations.

Continue the v0.2.0 integrated acceptance guide as appropriate. For its old `finlab-activobank-demo.pdf` fixture explicitly choose Configurable — manual mapping, since that file tests a different fictional layout with independent totals.

Then inspect the actual ActivoBank monthly PDF **locally**, choosing the dedicated parser. Review dates, debit/credit signs, source lines, page checkpoints and closing accounting balance. If native text is not usable, re-inspect with Poppler or local OCR. Do not send actual PDFs, extracted text, identifiers, amounts, or private JSON for debugging. Use Layout diagnostics, which excludes raw text, amounts and dates. If layout differs, share only anonymised structural differences.

## Verification notes

- The six new xUnit regression tests cover two-page parsing, exact import/re-import without fabricated printed totals, independent checkpoint validation, truncated page, altered carry and year-boundary dates. Suite expected total: 114.
- The React build passed, production SQLite smoke tests passed, and Poppler extraction/geometry of the fictional PDF was checked against six movements and exact balance arithmetic. The .NET SDK is not present in the development environment, so C# compilation/tests and actual PDF parsing are not verified here. Run the entire suite once on Windows.
- No database schema change or new dependency is introduced by this patch. Keep the pre-upgrade backup and restore the previous FINLAB_DATA_DIRECTORY environment setting after the demo.


## v0.2.2 — review stray text fragments

If a line is shown as Review without any dates or monetary values, and the parser displays **Not a movement fragment**, compare the entire row and adjacent transactions with the original PDF. Click the button only if it is not an independent movement or accounting checkpoint. Confirm the dialog. After approving the eligible fragments, the review count should reach zero provided no other problems remain. The exact printed balance checks must still all match. Original fragment text is retained in the preview, not appended to a neighbouring description automatically. To reverse an exclusion, choose Ignored or All lines and click Restore. If no button is offered, the line has evidence that requires extraction correction; try Poppler or local OCR.

Three additional xUnit tests cover manual fragment approval and restoration, exact import without changed totals, refusal of actual movements and checkpoints, and refusal of possible dates or amounts. Expected solution total is 117 (earlier 114 plus 3); run the consolidated suite on Windows. The updated C# code has not been executed in this environment.

## v0.2.3 — resolve the blocked review screen

Restart the updated API and hard-refresh the browser (Ctrl+F5). Confirm version 0.2.3. Reinspect the statement and select the dedicated ActivoBank parser, then choose Needs review. Each parser-identified text-only fragment should have **Not a movement fragment** in Action. Compare it and nearby transactions with the original, then approve only if it is not a movement or checkpoint. Repeat until all eligible fragments are resolved. If the API refuses a line, the prior preview stays visible; do not override the refusal. Choose Ignored or All lines to restore approvals. Confirm parsed movement count and debit/credit totals are unchanged, review count is zero, all page checkpoints and running/closing balances match, and only then mark reviewed. Rows with financial/date evidence still require extraction correction.
