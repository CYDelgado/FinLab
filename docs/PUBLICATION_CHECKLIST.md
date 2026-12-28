# First commit and publication checklist

This source-only candidate is for owner review. Keep it separate from the existing personal installation. Do not copy its Data directory, PDFs, private reports or build artifacts.

1. Extract into a fresh folder. For a fresh, clean source-only extraction (not a built checkout), run `python scripts/check_repository_hygiene.py --all-files`.
2. Local Windows build/test and the core fictional demonstration have passed. See the [verification record](VERIFICATION.md). Keep generated files ignored. Re-run checks if changing source; use a disposable demo directory for any additional screenshots.
3. The root MIT licence uses the public GitHub handle CYDelgado for attribution. Confirm the copyright line and review dependency licences/notices before publishing. Third-party dependencies retain their own licences.
4. Initialize a new Git repository in the clean source root. Never initialize or upload the private installation itself.

```sh
git init -b main
git add .
git status --short
git diff --cached --stat
python scripts/check_repository_hygiene.py
git diff --cached
```

Inspect the staged changes before committing; the hygiene guard helps but cannot detect every sensitive datum. Confirm that there is no personal database, PDF, report or secret in the index or history. After approving the staged contents and licence:

```sh
git commit -m "Initial FinLab portfolio source"
```

5. Create a new **private** GitHub repository named `finlab` with no generated initial files. Use the actual remote URL shown by GitHub. Push only the clean source tree; no private installation history is required.
6. Verify all CI checks in GitHub Actions. Resolve build, test and audit failures and complete the fictional workflow. The six supplied fictional screenshots are already explicitly allowlisted and hash-checked. Any new screenshot needs the same manual review and deliberate allowlist/manifest update.
7. Once approved, change repository visibility to Public and pin it to the profile. Public source visibility is not the same as hosting the local application. Do not deploy the financial API publicly.

Suggested first public repository description: "Local-first financial document processing and analysis with deterministic reconciliation and optional local AI."

No remote repository or publication is required for this preparation package.
