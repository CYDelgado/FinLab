# Security and privacy

FinLab is an experimental, single-user local application. It must not be deployed as a public HTTP service.

## Data handling

- Keep statements, invoices, databases (including sidecars), private exports, backups and logs outside the source repository and its Git history.
- Localhost binding, Host/Origin checks and response headers reduce browser-origin risks. They do not authenticate other local processes or isolate hostile code.
- SQLite data are not encrypted by the application; use private directories and OS access control and encryption.
- Never inspect untrusted PDFs. The parser and optional native tools are not sandboxed.
- Never enable remote/cloud AI features; Ollama is optional and its suggestions are not financial calculations.
- Layout-only diagnostics contain less information than full extraction, but may still disclose sensitive document structure.

## Reporting problems

Do not include real financial data, credentials, private paths, identifiers, screenshots or documents in a public issue or pull request. Build an independently fictional fixture instead. For a suspected security issue, contact the repository owner privately using a channel provided by the owner after publication. Do not post exploit details publicly before coordination.

If private material is accidentally committed, stop before pushing or sharing; remove it from the index **and history** as appropriate. If it has already been pushed, assume it may have been copied, revoke exposed credentials, and coordinate remediation. Ignoring a file does not remove a tracked file.

The hygiene script guards approved fixtures and detects several risky patterns; it is not a comprehensive data-loss prevention or secret-scanning system. Manually review every staged change.
