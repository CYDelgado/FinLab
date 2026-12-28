# Novo Banco — local integrated statement validation

Start with `samples/novo-banco-integrated-demo.pdf`. Select automatic Novo Banco mode, leave optional year and balances empty, and click Preview movements. Verify two account previews, two and three movements, separate opening/closing balances, printed debit/credit totals matching, and source lines on the shared page assigned to only one account.

Then inspect your real statement on your own computer. Report only:

- Number of detected account tables compared with the original statement.
- Whether movement pages were recognised and the account-information page skipped.
- Parsed and unresolved line counts per anonymous account.
- Whether printed debit/credit totals match independently.
- Whether opening, running and closing accounting balances match independently.
- Whether wrapped descriptions or repeated headers were attached correctly.
- Any unsupported format feature, described without financial data.

The **Layout diagnostics** JSON contains counts, check statuses, anonymous account labels and column ranges, but no dates, amounts, extracted words, account numbers or file hash. Review it before sharing; structure can still be sensitive. Do not share the original PDF, private JSON, reviewed movement export or screenshots containing real financial data. If a closing balance, period or header is missing, describe the format only.

A real invoice opened in the CLI still produces geometry-only output by default. Invoices require a separate later parser and should not be processed as bank movements.

## v0.2.5 — single dash before booking date

Restart the updated API, hard-refresh the browser, and inspect/preview the affected statement again using the automatic Novo Banco parser. A booking date preceded by exactly one hyphen/dash/minus glyph in its cell should now parse with an informational recovery note. Do not mark the actual transaction as a non-movement; restore it or start a fresh review if previously excluded. Check the original date, value date, description, amount, every running balance including the next row, and printed debit/credit and closing totals. No movement or balance can be inferred or changed merely to force a match. If unresolved lines remain, share only anonymised counts and structural diagnostics, not private transaction details.
