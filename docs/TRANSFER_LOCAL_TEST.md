# FinLab v0.1.6 — internal-transfer acceptance tests

> Source repository: first build the frontend using the [current README](../README.md). Historical test counts in this milestone guide refer to the version named in its heading.

## 1. Run automated tests first

Stop the running FinLab API. Back up your existing data directory. Extract the new release into a separate folder and open the extracted FinLab solution folder in VS Code.

```powershell
dotnet restore FinLab.sln --locked-mode
dotnet test FinLab.sln --no-restore
```

The previous release had 96 passing tests on Windows. Six new xUnit cases are included (102 total expected). The frontend build and production SQLite SQL smoke test passed here, but the new .NET tests could not be run in the current build environment.

## 2. Use a separate, fictional ledger

In the same PowerShell terminal:

```powershell
$previousDataDirectory = $env:FINLAB_DATA_DIRECTORY
$env:FINLAB_DATA_DIRECTORY = Join-Path $env:TEMP ("FinLabTransferDemo-" + [guid]::NewGuid())
dotnet run --project src/FinLab.Api --no-restore
```

Browse to http://localhost:5074; inspect `samples/novo-banco-transfers-demo.pdf` in Automatic mode. Click **Extract movements**, choose **Novo Banco — automatic header detection**, preview with blank optional values. Review each account, confirm each independent reconciliation and import with different aliases ("Fictional current" and "Fictional savings"). Expect three movements each, current opening 200.00/closing 178.00, savings opening 50.00/closing 68.00. Values are invented.

## 3. Acceptance checklist

1. **Suggestions:** Open Internal transfers. With 3 calendar days selected, expect exactly two pairs: 40.00 from current to savings and 25.00 from savings to current. Confirmed count and value are zero. With Same day only, expect no pairs. Return to 3 days.
2. **Confirm one:** confirm the fictional 40.00 pair. Expect one remaining suggestion, one confirmed pair and 40.00 confirmed value. Both account ledger views should show Internal transfer on the corresponding rows, with all original amounts and running balances unchanged. The second account has its own ledger, not a combined balance.
3. **Undo:** Undo the confirmed pair; expect both suggestions again and confirmed value zero. No movement disappeared; both accounts still have three movements.
4. **Persist:** confirm both pairs; expect zero suggestions and two confirmed pairs, value 65.00 (not 130.00). Changing the date window does not remove confirmed pairs. Stop and restart the API from the same terminal with the temporary data directory still set; verify both links persist.
5. **Remove one import:** in the local ledger, remove the fictional savings statement. Its movements and both links disappear. The three current-account movements remain with unaltered signed amounts, balances and no transfer label.

Do not use a real statement for step 5. All tests are in a distinct temporary data directory.

## 4. Return to your existing data

Stop the server (Ctrl+C). Restore the prior configuration in that terminal:

```powershell
if ($null -eq $previousDataDirectory) {
    Remove-Item Env:FINLAB_DATA_DIRECTORY -ErrorAction SilentlyContinue
} else {
    $env:FINLAB_DATA_DIRECTORY = $previousDataDirectory
}
```

If you wish to use your existing data with this new extracted version, first make a stopped-server backup of the old Data directory. Copy the old ledger.db and finlab.db (and any SQLite sidecars present) to the new project's Data directory, or set FINLAB_DATA_DIRECTORY to the existing backed-up directory. Never overwrite the old database while an API process is open. The new schema is additive. Start the new version and check the old imported account counts before confirming actual transfer matches. The old application does not understand new link metadata, so keep the pre-upgrade backup if reverting.

The database is local and unencrypted. Keep it private and don't share the actual statement text, JSON or database for debugging.
