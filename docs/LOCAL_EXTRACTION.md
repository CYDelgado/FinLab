# FinLab v0.1.3 — local PDF recovery on Windows

If a normal-looking PDF produces gibberish, start by selecting a small line in your PDF viewer and pasting it into Notepad. Do not share the text. If it is readable, try Poppler first. If it is not readable or cannot be selected, OCR may be needed. Either way, use the same local PDF in FinLab.

## 1. Alternative PDF extraction: Poppler

Download a Windows build from the community packaging repository:
https://github.com/oschwartz10612/poppler-windows/releases

Extract the entire archive into a local folder (keep its DLLs alongside the executables). Locate `pdftotext.exe` and `pdftoppm.exe` in the extracted folders. In VS Code PowerShell, stop FinLab with Ctrl+C, and set these two variables using the actual executable paths on your machine, for example:

```powershell
$env:FINLAB_PDFTOTEXT = "C:\Tools\poppler\Library\bin\pdftotext.exe"
$env:FINLAB_PDFTOPPM = "C:\Tools\poppler\Library\bin\pdftoppm.exe"
& $env:FINLAB_PDFTOTEXT -v
& $env:FINLAB_PDFTOPPM -v
```

If both commands are already accessible on PATH, setting these variables is unnecessary. The example paths are not assumed to exist. Keep using the same terminal when starting FinLab. Poppler binaries are optional and not bundled.

## 2. OCR if Poppler still fails

Tesseract's Windows installation documentation links to the UB Mannheim builds:
https://tesseract-ocr.github.io/tessdoc/Installation.html

Install Tesseract 5 and choose Portuguese (`por`) and English (`eng`) language data. Language installation guidance: https://tesseract-ocr.github.io/tessdoc/Data-Files.html

In the same PowerShell terminal, configure and verify the actual executable path:
```powershell
$env:FINLAB_TESSERACT = "C:\Program Files\Tesseract-OCR\tesseract.exe"
& $env:FINLAB_TESSERACT --list-langs
$env:FINLAB_OCR_LANG = "por+eng"
```
The list must include por and eng. This is the default OCR language configuration. If only English is installed, `$env:FINLAB_OCR_LANG = "eng"` enables English-only testing, but Portuguese statements should use the Portuguese model as well. If the programs are not configured, FinLab reports local setup instructions instead of silently treating gibberish as data. These variables last only for the current terminal; set them again before each new session or configure trusted executable paths in your own Windows environment variables.

## 3. Start and test

```powershell
dotnet restore FinLab.sln --locked-mode
dotnet run --project src/FinLab.Api --no-restore
```

Open http://localhost:5074 and choose the synthetic `samples/ocr-recovery-demo.pdf`. Native PDF only should show unusable/no text: the fixture has visible raster content and deliberately unusable invisible text. With both recovery tools configured, select Automatic or Force local OCR, then Inspect PDF. Expect Local OCR, readable words and two date-led candidate rows. The exact words, count and confidence can vary by Tesseract version and language data. Next, inspect the real bank statement locally. If native text appears plausible to the quality check but is garbled, use Alternative PDF extraction or Force local OCR explicitly.

If some pages are empty or unreadable, movement preview is blocked in the browser. Review the original PDF to confirm which pages are blank; split a local copy if necessary while preserving each complete account table. Use Native PDF only to diagnose whether the original text layer is the problem. A readable status does not guarantee correctness: OCR may miss signs, swap digits, lose decimal separators, or misread a heading. Never use an unreviewed OCR result as financial truth.

The maximum PDF input is 25 MiB, 100 pages. Up to 20 pages per inspection can be rasterised for OCR, with a bounded 3500-pixel largest dimension and 90-second deadline per external command. Split a longer scanned document locally. Normal native extraction does not require either program. The PDF still needs to open in the native library to identify pages; damaged or encrypted PDFs may need local repair or unlocking. PDF typesetting, rotation, mixed image/text pages and font mappings can defeat the heuristic. Force OCR in those cases. A page with a sparse text overlay can still be incomplete even when it has extractable words.

The CLI supports the same modes, defaults to Automatic, and emits layout-only diagnostics by default:
```powershell
dotnet run --project src/FinLab.Inspector -- "C:\Private\statement.pdf" --mode ocr
```

Keep full private JSON on your machine. The layout-only JSON omits text, financial amounts, original file name and hash, but still exposes structure. No raw PDF, raster images or recovered text are written as files by FinLab's recovery pipeline (external programs run locally on piped bytes). Document fingerprint and inspection metadata are retained in the existing local SQLite history. Reviewed Novo Banco ledger import is now optional under step 4; no Llama classifier is enabled.
