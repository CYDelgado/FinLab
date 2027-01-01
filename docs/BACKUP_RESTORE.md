# Local backups and recovery

FinLab keeps private data locally in two SQLite databases: `ledger.db` and `finlab.db`. Never commit these, snapshots, sidecars, or exported reports to GitHub. Backups are **not encrypted by FinLab**; keep them on an access-controlled or encrypted drive.

1. Stop FinLab (Ctrl+C) and close any other SQLite tools that might write to the files. Make a backup before upgrading. Choose an absolute private folder outside the repo.
2. In PowerShell from the repository root, run:

```powershell
dotnet run --project src/FinLab.Api -- --snapshot "C:\Private\FinLabData" "C:\Private\FinLabBackup-2027-01-01"
```

Replace the source with your actual `FINLAB_DATA_DIRECTORY` or the repository's `Data` directory. The destination must not exist. The offline command uses SQLite's backup API (including committed WAL data), validates integrity and foreign keys, and publishes both files together in a new directory. It does not copy PDFs, in-memory review state, or unrelated files. The cooperative lock prevents a current FinLab instance using the same directory from running at the same time; it cannot protect against older instances or unrelated tools, so stopping them is mandatory.

3. To restore, run the same command with the backup as source and a **new** restore directory as destination:

```powershell
dotnet run --project src/FinLab.Api -- --snapshot "C:\Private\FinLabBackup-2027-01-01" "C:\Private\FinLabRestored"
$env:FINLAB_DATA_DIRECTORY = "C:\Private\FinLabRestored"
dotnet run --project src/FinLab.Api
```

Verify accounts, statement balances, totals, categories, links and invoice records before adopting the restored copy. Your original database and backup remain untouched. Remove `FINLAB_DATA_DIRECTORY` from the shell to return to the default location, or set it to the original path. Never point an older version at a migrated database; restore a compatible snapshot instead.

Schema version 1 adopts the pre-versioned v0.2.6 layout transactionally, including the previous Novo Banco-only account migration. Unknown newer versions are refused. User data is not reclassified or re-imported during migration.
Ledger schema version 2 adds monthly category budgets; history remains at version 1.
Ledger schema version 3 migrates existing exact invoice links to allocation rows without changing payment amounts.
