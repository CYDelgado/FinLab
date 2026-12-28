# Bank format checklist — complete locally

Run the inspector on one real PDF for each banking provider. Check every page, not just page one. Many statement types and revisions exist even within one provider.

| Check | Revolut | ActivoBank | Novo Banco |
|---|---|---|---|
| Number of pages | | | |
| All pages have extractable text? | | | |
| Expected bank hint? | | | |
| Movement-like rows found? | | | |
| Statement language | | | |
| Booking date / value date columns | | | |
| Debit/credit columns or signed amount? | | | |
| Running balance column? | | | |
| Opening and closing balance labels? | | | |
| Date format(s) | | | |
| Amount/decimal format(s) | | | |
| Multi-line / wrapped descriptions? | | | |
| Currency shown per row or per statement? | | | |
| Repeated page headers / footers? | | | |

## What to report back

Report only these facts and a few representative **invented** rows preserving the column order/spacing and format, with fictional merchants and numbers. Example:

```text
Bank: ActivoBank
Page 1: extractable text; two pages total; all pages have text.
Columns: Data | Data valor | Descricao | Debito | Credito | Saldo
01/11/2026   01/11   COMPRA LOJA EXEMPLO        12,34                 987,66
02/11/2026   02/11   CREDITO EXEMPLO                       50,00   1.037,66
```

This example is invented, not evidence of ActivoBank's actual layout.

If you need to supply coordinates, use **Layout JSON**, review it yourself first, and remove any geometry or counts you don't want to disclose. It contains no extracted words, file hash or filename, but is not a guarantee of anonymity. Avoid sharing the **Private JSON** report, financial statements or screenshots of extracted real account data. Never copy account details, addresses, balances, transaction IDs or actual descriptions into chat. Do not upload originals.

If a PDF is password-protected, use your bank's supported local viewing/conversion process to make a permitted unlocked local copy; if a page has no extractable text, note that result instead of trying to guess transaction rows.

The next version will use this checklist to implement parsers and create new fictional fixtures that actually reflect observed formats.
