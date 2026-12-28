# Verification — repository preparation

Baseline: v0.2.6, prepared 28 December 2026. All application code and tests were preserved byte-for-byte, apart from npm project licence metadata (updated to MIT; dependency versions and application code unchanged). Generated frontend bundles are excluded. The 14 PDF fixtures were independently regenerated with the included generators, rather than copied from a working directory containing private files.

## Local Windows verification and core demonstration — 28 December 2026

The project owner ran the v0.2.6 candidate on Windows and supplied the terminal results and screenshots.

| Check | Observed result |
| --- | --- |
| .NET solution build | Succeeded, all four projects (.NET 10) |
| xUnit suite | 137 passed, 0 failed, 0 skipped |
| NuGet vulnerability audit (including transitive packages) | No vulnerable packages reported by the configured source |
| npm dependency installation/audit | 0 known vulnerabilities reported |
| Three React regression scripts | All passed |
| TypeScript and Vite production build | Passed |
| Four fictional account imports | 12 movements, closing balances total EUR 435, all reconciled |
| Confirmed internal transfers | 3 pairs, EUR 77 counted once |
| Category review | All 6 eligible movements classified, 0 uncategorised |
| Invoice matching | One EUR 9 invoice linked; expenses remain EUR 34 |
| Monthly overview | External income EUR 89; expenses EUR 34; net EUR 55 |

[Demo screenshots](screenshots/README.md) show actual application output on fictional inputs. The later screenshot/documentation-only overlay changes no application source. The remote CI workflow, cross-platform locked restore, local AI, optional OCR runtime and persistence/destructive acceptance were not established by this walkthrough.

## Executed on the clean source
| Check | Result |
| --- | --- |
| All six fixture generators | Passed; 14 fictional PDFs |
| `check_ledger_schema.py` | Passed |
| `check_transfer_schema.py` | Passed |
| `check_finance_schema.py` | Passed |
| `check_merchant_rules.py` | Passed |
| `check_category_catalog.py` | Passed |
| `check_activobank_geometry.py` | Passed |
| Repository hygiene (clean source and approved SHA-256 manifest) | Passed |
| Hygiene regression tests, including forced staging, staged-vs-working-copy and screenshot checks | 10 passed (documentation overlay) |
| CI workflow YAML parsing and job inventory | Passed; remote workflow not executed |

The SQL checks execute the production schema/queries in an isolated Python SQLite database, not the C# application. The geometry check uses Poppler on a generated fixture. The hygiene guard detects common risky file types and known patterns, and checks PDF content hashes. It is not a full secret scanner or proof of anonymity.

## Limitations of the original preparation environment (before the owner's Windows run)
- .NET 10 SDK unavailable; locked NuGet restore, build and the 137 expected xUnit cases have not been executed for this candidate.
- Node 24 was present but the npm registry packages were not cached; offline `npm ci` could not restore. TypeScript, React regressions, production build and live API/UI have not been rerun.
- Dependency advisories, optional actual OCR/AI runtime and Windows-specific acceptance remain pending.
- No GitHub repository was created; CI jobs have not run remotely. The owner later supplied actual application screenshots from the fictional demo.

Historical earlier test results remain in [TEST_RESULTS.md](TEST_RESULTS.md); they are not evidence of a current passing build.

## Reproduce

From the repository root, with Python 3 and Poppler's `pdftotext` installed:

```sh
python scripts/check_ledger_schema.py
python scripts/check_transfer_schema.py
python scripts/check_finance_schema.py
python scripts/check_merchant_rules.py
python scripts/check_category_catalog.py
python scripts/check_activobank_geometry.py
python scripts/test_repository_hygiene.py
```

To run the application checks, use the commands in the [README](../README.md) with the .NET 10 SDK and Node 24 installed. Audit both dependency sets:

```sh
dotnet list FinLab.sln package --vulnerable --include-transitive
cd src/finlab-web
npm audit --audit-level=high
cd ../..
```

Investigate advisories and build/test failures before making a public release. The CI definition runs the backend on Linux and Windows and the frontend on Linux. Only a successful remote run can substantiate a CI status badge.

## Updating fictional fixtures deliberately

The repository includes 14 approved fixture names in `.gitignore` and the guard, and the committed byte-level checksums in `samples/SHA256SUMS`. To regenerate, use a temporary environment with ReportLab and Pillow, and run all six `scripts/generate_*.py` scripts. Review generated content and its expectations, then refresh **only** the approved manifest entries. PDF bytes may vary with generator/library versions and timestamps. Do not copy real PDF content, identifiers or structure screenshots into the generators or fixture directory.
