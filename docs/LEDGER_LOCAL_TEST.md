# FinLab v0.1.5 — first local ledger validation (Windows)

> Source repository: first build the frontend using the [current README](../README.md). Historical test counts in this milestone guide refer to the version named in its heading.

This is the first persistence milestone for reviewed **Novo Banco EUR** statements. Other formats are still preview-only. There is no automatic transfer matching, spending categorisation, AI, invoice matching, or combined financial total. Users must select a stable account alias themselves; account position in an integrated statement is not a persistent account identity.

## Test in an isolated data directory first

Stop the previous server, open the new project in VS Code, and test:
```powershell
dotnet restore FinLab.sln --locked-mode
dotnet test FinLab.sln --no-restore
```

All tests should pass before using the ledger with real data. The previous v0.1.3 baseline passed 82 xUnit tests in the original environment; the four v0.1.4 regressions and ten new v0.1.5 tests are included, but the SDK is currently unavailable to the builder, so this release has not been C# compiled or end-to-end tested here. React/TypeScript build and real SQLite schema smoke test passed.

Start with a temporary demo data directory while continuing to use your configured Poppler/Tesseract executables:
```powershell
$env:FINLAB_DATA_DIRECTORY = Join-Path $env:TEMP ("FinLabDemo-" + [guid]::NewGuid())
dotnet run --project src/FinLab.Api --no-restore
```
Open http://localhost:5074. Select `samples/novo-banco-integrated-demo.pdf` in Native PDF only or Automatic mode. Click Inspect PDF, then Preview movements with **Novo Banco — automatic header detection**. The first account has two reviewed movement candidates and the second has three. Both printed totals and balance checks should match.

1. Select the first account and inspect its source rows. Tick the visual-review checkbox in step 3.
2. In step 4 select Create a new account alias and enter a fictional alias such as Demo current. Click Import reviewed account and confirm.
3. Open Local ledger. The account should contain one statement and two movements. Both movements' printed running balances and signs should match the fictional sample.
4. Return to the inspector, preview again if needed, review the first account and import it to the same existing alias. The result should say already imported, and the ledger should still contain two movements.
5. Review the second account separately and import it as Demo savings. The new account should have one statement and three movements. The first account remains unchanged.
6. Stop and restart the API using the same FINLAB_DATA_DIRECTORY. Confirm both accounts and their reviewed movements persist.
7. Test Remove import in the ledger using only the fictional import. Confirm it removes only movements from that imported statement, not the other account. The empty account alias remains available for reuse.

If a step does not behave as expected, report the error or counts/statuses only, and do not import real statements yet.

## Real statement use

Stop the demo server with Ctrl+C. To use the normal project Data folder:
```powershell
Remove-Item Env:FINLAB_DATA_DIRECTORY -ErrorAction SilentlyContinue
dotnet run --project src/FinLab.Api --no-restore
```
If you already use a custom private data directory, set FINLAB_DATA_DIRECTORY back to that path instead.

Re-inspect the real PDF on your own machine. Confirm both accounts, amounts, signs, all source lines (including ignored and recovered text), printed totals, the printed statement period and all running balances. Import one account at a time using a stable user-chosen local alias. **Use that exact same alias for the same real account in subsequent monthly statements.** Do not reuse the alias for a different real account, and do not enter an IBAN or real account number.

The review token is bound to the latest server-side inspection/preview and is valid for an hour. If it expires or the document/preview changes, re-preview, review and retry. The server independently rechecks source dates, values, arithmetic and completeness before writing; no caller-supplied movement list or downloaded reviewed JSON is accepted as trusted ledger input.

## Deduplication policy

- Retrying the identical PDF and detected account with the same alias and same reviewed content is idempotent.
- Reassigning an already imported table, or importing changed reviewed content for that table, is blocked until the previous import is explicitly removed.
- Distinct account tables from a single PDF must have distinct aliases.
- Non-adjacent non-overlapping periods may be imported (gaps are possible and no continuous consolidated balance is claimed).
- Two statements meeting on the same boundary date or consecutive calendar dates must have matching adjacent printed closing/opening balances. Potential duplicate movements on a shared day (same booking date, amount and running balance) block import.
- Other overlapping periods for the same alias are refused atomically. No automatic fuzzy deduplication or deletion of genuine repeated purchases. Use complete non-overlapping statements or remove and replace a previous import.
- A wrong new alias for the same real account in different PDFs cannot be detected automatically; the user's stable mapping is essential.

## Local storage and privacy

Data/ledger.db is a separate **unencrypted** SQLite file. Explicit imports save account aliases, source fingerprints, dates, descriptions, cents and balances, statement periods, and source page/line references. Raw PDF bytes, layout text/words, and full raw lines are not stored in ledger.db. The current report and preview reside in server memory, are replaced on the next inspection, and are cleared when the API stops. The older Data/finlab.db contains inspection metadata; it is separate.

Keep both database files private, use operating-system drive encryption/access permissions, and make secure copies while FinLab is stopped. Removing a statement deletes its movements and leaves its account alias available; database removal is not guaranteed physical erasure from backups or disk media. The ledger displays the latest 200 imported statements per account and paginates movements in batches of 100. No data are uploaded or sent to an AI model.
