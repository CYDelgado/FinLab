> Historical development verification records. For the current preparation milestone, see [verification](VERIFICATION.md). These are not new test results.

# Verification — v0.1.3

- .NET 10 solution build (Linux), 82/82 xUnit tests (prior 73 plus 9 new text-quality, geometry, native fixture and extraction conversion tests).
- React TypeScript checks and production build succeeded.
- Real local Poppler and Tesseract CLI smoke tests: native inspection of synthetic corrupt fixture returned unusable-text with no exposed words; Auto recovered readable OCR with two candidate rows. Forced alternative extraction produced valid text/geometry in synthetic integrated statement.
- Live API smoke test confirmed both alternative extraction and forced OCR parsed the synthetic Novo Banco integrated fixture into two accounts with 2 and 3 movements, matching both printed totals and closing balance reconciliation. OCR misread the savings account's label, illustrating that good arithmetic does not guarantee perfect OCR.
- The environment has only English Tesseract language data; OCR smoke tests used FINLAB_OCR_LANG=eng, while the shipped configuration defaults to por+eng. Windows binary installation and real user PDF extraction remain unverified.
- All fixtures are fictional. No actual PDF or screenshot from the user was included.

- Headless browser smoke test passed: rejected corrupted native result, hid movement preview, enabled OCR recovery on retry and displayed readable text, with no JS errors.

## v0.1.4 patch validation

- Added four C# regression cases using the existing purely fictional statement: an alphabetic prefix before the final movement's date is recoverable and leaves the raw source line and an informational note intact; date-shaped, alphanumeric and monetary prefixes remain unresolved.
- The previous v0.1.3 baseline passed all 82 tests. The v0.1.4 frontend TypeScript and production build passed. The .NET SDK was unavailable after the execution environment restarted, so the four new cases and the patched C# solution have **not** been run in this environment.
- On Windows, run `dotnet test FinLab.sln` from the extracted project, then inspect the original statement locally. Verify that the recovered movement is genuine and correctly dated and that both accounts' totals and balances reconcile. If the date is still unresolved, share only the generic issue and column position information, not actual financial data.

## v0.1.5 ledger preview verification

- React/TypeScript production build passed.
- The exact production ledger schema was executed with SQLite in the portable Python smoke test (scripts/check_ledger_schema.py): repeated schema creation, uniqueness constraints, integer storage, foreign-key cascading and rollback passed.
- Ten new xUnit regression tests cover integer-cents storage, reopening, exact duplicate import, alias reassignment, separate accounts, overlap refusal, mismatch rejection, recomputation independent of status, adjacent statement balances, cascading removal and review token invalidation.
- .NET SDK and browser binary are unavailable following environment restart. The patched C# code and these tests have **not** been run here; there is no verified live end-to-end ledger result yet. Run the tests and isolated fictional workflow on Windows before importing real private data. No actual user PDF, financial data, screenshot or database is included.

## v0.1.6 — internal transfer matching

- User verified the previous Windows baseline: 96/96 xUnit tests and five ledger acceptance tests passed.
- New React/TypeScript production build passed. Exact production SQLite schema and both transfer queries executed in Python smoke tests: migration, date windows, exact cents, ambiguity before pagination, confirmation invariants, one-to-one pairing, undo and cascading deletion. Prior ledger smoke test remains passing.
- Six new xUnit cases cover the fictional PDF imports, suggestions, date windows, explicit confirmation, persistence, counted-once totals, original movement preservation, duplicate import signature, undo, removal and competing matches. The expected total is 102 tests. The .NET SDK is unavailable in this execution environment; C# build/tests and live browser workflow have not been verified here. Run the local acceptance checklist before migrating private data.
- The new sample PDF is synthetic and its text/layout extraction was inspected using Poppler; no actual user statement, image or private data is included.

## v0.2.0 — integrated finance milestones

- React/TypeScript production build passed. Previous ledger/transfer SQL smoke tests and new production Finance SQL smoke passed (old account migration with existing transfer, new bank identities, cross-bank links, category joins, exact invoice candidate query, transfer/invoice exclusion, cascade and foreign-key validation).
- Six additional xUnit cases cover multi-bank reviewed imports, independent totals, dashboard arithmetic, category direction, invoice review/matching/non-duplication, transfer exclusion, deletion and old ledger migration. Expected suite: 108 tests. Neither .NET SDK nor Ollama server is available in the build environment; new C# compilation/tests, live browser workflow and actual model integration must be validated on Windows. The earlier confirmed baseline is 96 tests.
- All acceptance PDFs are independently generated synthetic data; no real user PDFs, images, databases or identifiers are included. Poppler text extraction was checked on the new synthetic fixtures.

## v0.2.1 — ActivoBank combined monthly statement

Six new xUnit tests (114 total expected) cover the dedicated parser and ledger checks. The production React build, existing SQLite smoke tests and fictional Poppler header geometry/cents check passed. The .NET SDK is unavailable here; compile/test and real document acceptance remain for Windows. No actual banking data or screenshots are included.


## v0.2.2 — text fragment review

Three new xUnit cases (117 expected total) for two independently invented text-only fragment lines, restoration, preservation of balances and movement counts, and rejection of actual dates, amounts and checkpoints. React/TypeScript build and existing SQLite/Poppler checks passed. .NET SDK unavailable here: C# tests and live PDF workflow require Windows validation. No real statement text, screenshots, amounts or identifiers are embedded.

## v0.2.3 — review action fix

- `npm run test:review-actions` passed: actual React button markup and callback for eligible, missing-flag and false-flag fragment responses; Restore; busy state; protected movement/checkpoint/date/amount/balance rows; previous Novo Banco and generic controls; table and handler wiring.
- `npm run build` passed and the production API-hosted assets were rebuilt. A JSON flag assertion was added to an existing C# test (117 tests expected, unchanged). No live browser or .NET SDK was available, so neither the live flow nor C# tests could be executed here.
- No database schema change or banking data included.

## v0.2.4 — intelligent categorisation

- `npm run test:review-actions` and `npm run test:category-review` passed: actual React draft markup, direction-specific options, correction and Remember callbacks, selected batch payload, transfer/saved exclusions, and toolbar wiring. Production React/TypeScript build passed.
- `python scripts/check_merchant_rules.py` passed using the actual SQL: additive old-schema migration, existing categories preserved, direction triggers, no overwrite, remembered rule update/removal. Prior ledger, transfer, finance SQL and ActivoBank Poppler checks passed.
- Five new xUnit regression tests (122 expected solution total) cover known merchants/token boundaries and suggestions versus saved categories, learned cross-bank imports and exact re-import, atomic bulk rollback/direction/duplicate/stale checks, exact unknown keys and conflicting learned rules, and linked transfers after automatic classification. .NET SDK, live browser and Ollama server were unavailable here. C# compilation/tests, real PDF workflow and model response validation remain for local acceptance.
- No user statement, screenshot, ledger, private identifiers or raw sample data included.

## v0.2.5 — single-dash booking-date recovery

- Ten additional xUnit cases (132 expected total) mutate only the existing fictional Novo Banco fixture: five positive standalone/attached dash glyph variants with full movement/raw-line preservation and subsequent balance matches; period rejection; four additional ambiguous prefix rejection cases. The .NET SDK is not present in the authoring environment, so actual C# compilation, tests and live PDF workflow require Windows validation.
- Existing React review/category regression tests, production build, merchant/ledger/transfer/finance SQLite checks and fictional ActivoBank Poppler geometry check passed. No database or category schema change. No user statement lines or images stored in release.

## v0.2.6 — expanded and custom category catalogue

- Catalogue UI render regression, previous review/category UI tests and production React/TypeScript build passed. Grouped selectors expose correct direction, new/custom options and custom-only controls.
- Category catalogue SQL migration test passed: 59 starters, pre-upgrade assignments/remembered rules preserved, custom group and direction triggers, rename, delete protection and cascade. Previous merchant/ledger/transfer/finance SQLite and ActivoBank geometry checks passed.
- Five added xUnit cases (137 expected solution total) cover new travel/public transport suggestions, create/rename/overview/delete, validation and protection of built-ins, learned custom assignments, and preservation of old broad transport rules. The .NET SDK, live browser and Ollama server were unavailable; C# suite and live workflow need Windows validation.
- No real statements, screenshots, private extracted transaction data or local database are included.
