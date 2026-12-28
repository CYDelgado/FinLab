# Roadmap

The current release is v0.2.6; this is a repository-preparation milestone, not a feature release.

## Before public publication
- [x] Prepare source-only tree; remove generated artifacts; independently regenerate fictional fixtures.
- [x] Add architecture, retrospective ADRs, README, changelog, security and verification documentation.
- [x] Add CI and repository hygiene checks.
- [x] Windows .NET build and all 137 xUnit cases; Node restore, all component checks and production build.
- [x] npm and NuGet vulnerability audits reported no known vulnerabilities in the current dependency sources.
- [x] Complete core fictional end-to-end UI walkthrough and capture screenshots.
- [ ] Verify locked restore and CI checks on GitHub (Windows and Linux); optional OCR recovery, local AI and destructive/persistence acceptance remain separate checks.
- [x] Prepare MIT project licence.
- [ ] Approve public release after first remote CI verification.

## Next engineering improvements

- HTTP-level integration testing for review, import, state transitions and finance routes.
- Incrementally split the growing API route file into modules; formalise migration versioning and backup/restore.
- Document and validate additional bank layouts with independently generated fixtures, not real statements.
- Improve split payment and invoice matching, coverage reporting, and resilience of ambiguous parsing.
- Evaluate local data protection and stronger PDF processing isolation.

No schedule or compatibility guarantee is implied. Preserve existing source and ledger invariants.
