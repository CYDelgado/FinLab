# FinLab v0.2.0 — consolidated acceptance

Run this sequence after building the source as described in the [current README](../README.md). Historical version-specific test counts below are not current-suite results. All data below are independently fictional. Do not use actual bank PDFs to perform destructive tests.

## Windows / VS Code

1. Stop the previous FinLab process with Ctrl+C. Back up the entire existing Data directory (including any SQLite sidecars) with the server stopped. Extract the new release into a separate folder. Open the extracted FinLab solution folder in VS Code.
2. Run the tests and temporary demo server using PowerShell:

```powershell
dotnet restore FinLab.sln --locked-mode
dotnet test FinLab.sln --no-restore
$previousDataDirectory = $env:FINLAB_DATA_DIRECTORY
$env:FINLAB_DATA_DIRECTORY = Join-Path $env:TEMP ("FinLabIntegratedDemo-" + [guid]::NewGuid())
dotnet run --project src/FinLab.Api --no-restore
```

Open http://localhost:5074. The v0.1.5 baseline passed 96 tests on Windows; v0.1.6 added six and v0.2.0 adds six (108 expected). The frontend and production SQLite SQL smoke checks passed in the development environment; the updated .NET solution has not been built or executed there. Stop and report any compiler or test failure before importing real documents.

## A. Import four separate accounts

Use PDF Inspector. Select Automatic, inspect the PDF, then Extract movements. Verify original rows and both reconciliation checks. Save each account with its own stable alias; the sample amounts are fictional.

| Sample | Account alias | Opening | Closing | Debits | Credits | Movements |
|---|---|---:|---:|---:|---:|---:|
| novo-banco-transfers-demo.pdf | Demo current | 200.00 | 178.00 | 47.00 | 25.00 | 3 |
| same document | Demo savings | 50.00 | 68.00 | 25.00 | 43.00 | 3 |
| finlab-revolut-demo.pdf | Demo Revolut | 30.00 | 104.00 | 18.00 | 92.00 | 3 |
| finlab-activobank-demo.pdf | Demo ActivoBank | 100.00 | 85.00 | 21.00 | 6.00 | 3 |

All periods: 2025-04-01 through 2025-04-30.

For the integrated Novo Banco PDF, use the automatic parser and review/import both accounts. For the other two, choose Configurable — manual mapping and the matching starter mapping. On Revolut use dot separator and DD Mon YYYY booking dates; no value date column. For ActivoBank use comma separator, DD/MM/YYYY booking dates, DD/MM value dates and year 2025. Oldest first. Enter opening/closing and independently verified totals from the printed fictional PDF using the appropriate decimal separator, and both period dates in Reviewed import evidence. Leave continuation merging off. If a non-movement metadata line is flagged, inspect it against the original and explicitly exclude only that line before previewing again. Never exclude a genuine movement. All three running balances and both total checks must match for each import. Confirm visual review and import. Reimport one exact account and verify no duplicate.

## B. Internal transfers

Open Internal transfers. With date window 3 days expect **three** pairs: the two within the Novo Banco document (40.00 and 25.00), and ActivoBank to Revolut (12.00). All have a date gap of one day; same day only should show zero. Confirm the three genuine pairs. Confirmed total 77.00 (one side counted once). Check both sides in Local ledger. Undo one, check the suggestion returns, then confirm again.

## C. Monthly overview and categories

Open Overview; choose April 2025. Four account imports, 12 movement rows, 6 confirmed transfer movements:

| Measure | Expected |
|---|---:|
| Money out, excluding confirmed transfers | EUR 34.00 |
| Money in, excluding confirmed transfers | EUR 89.00 |
| Net external movement | EUR 55.00 |
| Transfer money out | EUR 77.00 |
| Transfer money in | EUR 77.00 |

Initially the 6 non-transfer movements are uncategorised. Open Categories. Mark the 18.00 fictional Revolut grocery debit as Groceries; its category total becomes 18.00, uncategorised outflows become 16.00. Mark the 80.00 credit as Salary. Confirm the monthly debit/credit totals remain unchanged. Clear and reassign a category. Verify transfer rows cannot be assigned a category.

## D. Invoice reconciliation

Inspect samples/finlab-invoice-demo.pdf and open Invoice review. Select Suggest invoice date and total. Expected date 2025-04-17 and total 9.00; verify both against the PDF. Enter supplier Fictional Shop and reference DEMO-009. Save EUR invoice metadata. Open Invoices and Find payment. Expect the ActivoBank 9.00 debit on the same day. Confirm; check the invoice and ledger link. Monthly outflows stay 34.00 and matched payment count becomes 1. Undo and confirm again. Re-inspecting and saving the exact identical invoice does not duplicate it.

## E. Optional local Llama category suggestion

No model is required for A–D. If Ollama is installed, disable its cloud features **in the Ollama server environment before restarting Ollama**. On Windows, quit the running Ollama tray/server first; in a dedicated VS Code PowerShell terminal:

```powershell
$env:OLLAMA_NO_CLOUD = "1"
ollama serve
```

Ollama should log that cloud features are disabled. Keep that terminal running. See https://docs.ollama.com/faq for the local-only server setting and https://docs.ollama.com/api/generate for the API. In a separate PowerShell terminal, run `ollama list` and locate the exact name of a downloaded local model (not a cloud model). If no suitable model is present, you can optionally download a small local Llama model before processing financial data, for example `ollama pull llama3.2:3b`. This download is optional and requires internet access; inference is intended to be offline. Model availability and performance depend on your PC.

Stop the FinLab API in its original terminal (keep its temporary data directory variable), then enable local suggestions and restart it:

```powershell
$env:FINLAB_ENABLE_OLLAMA = "1"
$env:FINLAB_OLLAMA_MODEL = "llama3.2:3b" # use exact name from ollama list
dotnet run --project src/FinLab.Api --no-restore
```

Open Categories and use Suggest on a fictional uncategorised non-transfer movement. The result appears as a selected draft; correct or deselect it as desired, then use Approve selected. Verify that only approval writes the classification. The Review categories workflow and remembering are covered in [the categorisation guide](CATEGORISATION_LOCAL_TEST.md). Incorrect guesses must never change amounts, dates or transfer links. If Ollama is unavailable or model output is invalid, manual categorisation should still work.

FinLab only contacts 127.0.0.1:11434, refuses redirects/proxies and requires a locally listed substantial model. However, FinLab cannot independently prove how a separate Ollama server is configured; you must disable cloud features and use a local-only model before using private descriptions. Only shortened, identifier-reduced descriptions and direction are passed to Ollama; this is not guaranteed anonymisation. No full PDF, bank amount, invoice, account alias or booking date is passed.

## F. Persistence and destructive demo checks

With the same temporary data directory, stop and restart FinLab. Verify imports, transfer links, categories, invoice metadata and invoice link persist. Remove the fictional ActivoBank statement; its own movements, assigned categories and transfer/invoice payment links disappear, while the other account movements and unmatched invoice metadata remain. This is intentionally destructive — use only the demo database here.

## G. Upgrade existing data

Only after acceptance succeeds, stop the test API. Restore the original environment value:

```powershell
if ($null -eq $previousDataDirectory) {
    Remove-Item Env:FINLAB_DATA_DIRECTORY -ErrorAction SilentlyContinue
} else {
    $env:FINLAB_DATA_DIRECTORY = $previousDataDirectory
}
# keep AI disabled until separately validated with a fictional document
Remove-Item Env:FINLAB_ENABLE_OLLAMA -ErrorAction SilentlyContinue
Remove-Item Env:FINLAB_OLLAMA_MODEL -ErrorAction SilentlyContinue
```

Copy your backed-up original Data contents into the new project's Data directory with both servers stopped, or point FINLAB_DATA_DIRECTORY at a **copy** of the old Data directory. The old ledger account constraint is migrated transactionally at startup. Existing import signatures, amounts, movement IDs, and transfer links are retained; invoice/category metadata uses separate tables. Keep the pre-upgrade backup if reverting; don't run old and new processes against one database. Confirm old account counts before adding anything.

## Limits to verify before production use

- Revolut/ActivoBank presets match the fictional sample layouts only. Real formats have not been independently validated. If the columns differ, adjust mapping using extracted word coordinates; save a local layout profile. If the document has no per-row printed balance or independent totals cannot be verified, keep it in review mode. Generic mappings are single-account PDFs; the Novo Banco integrated parser is multi-account.
- EUR only for persisted ledger and invoices; no foreign exchange matching, fees absorbed into transfers, split invoices, partial payments or line-item classification. Bank statement movements are the source of cash-flow totals. Document coverage may be incomplete.
- Invoice supplier/reference are manual; labelled date/total suggestions may be absent or wrong. Download email/Drive invoice PDFs to a local folder (e.g. from your own attachment organiser); automatic mailbox/Drive import is intentionally not configured.
- The SQLite databases are local but not encrypted. Never upload real statements, exports or database for debugging.
