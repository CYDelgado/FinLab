# Contributing and developing locally

FinLab is an owner-reviewed personal project licensed under the [MIT Licence](LICENSE). Contributions are expected to be compatible with that licence.

1. Restore and build the .NET solution and React app as in the README. Use the pinned dependency lockfiles.
2. Run the backend suite, frontend regressions and independent SQL/PDF checks using only synthetic fixtures.
3. Add a regression test for new parser, reconciliation, migration or categorisation behaviour. For new fixture PDFs, generate independent fictional data, document the generator and expected checks, and update the explicit allowlist and manifest only after reviewing the PDF.
4. Document changes to financial invariants or privacy boundaries in the architecture/ADRs.
5. Run `python scripts/check_repository_hygiene.py` and inspect the complete staged diff before committing. Never force-add ignored private files. The six approved demo screenshots are also hash-checked; do not add further screenshots without reviewing fictional data, extending the explicit allowlist and updating the screenshot manifest. A clean check is not a substitute for review.

Do not change source transactions in place to fix category or transfer metadata. Do not share real statements, data directories, private reports or screenshots.

See [verification](docs/VERIFICATION.md) and [security](SECURITY.md).
