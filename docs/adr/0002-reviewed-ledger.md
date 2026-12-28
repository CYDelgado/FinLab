# ADR 0002 — Reviewed, exact financial ledger

Status: Implemented in v0.2.6

**Context:** PDF layouts and OCR can misinterpret data. Accepted financial records must be traceable and not silently duplicated.

**Decision:** Separate inspection, preview and explicit approval from import. Revalidate the server-held review token, source rows, decimal values, balances and relevant statement totals. Store exact EUR cents transactionally, with source coordinates and an import signature; reject unsafe coverage overlaps. Derived metadata and links remain separate.

**Alternatives considered:** Import all parsed rows immediately (low friction but unreliable); use floating-point amounts (rounding hazards); silently merge overlapping statements (risk of losing genuine repeated transactions).

**Consequences:** Review and reconciliation increase friction, but reduce silent errors. Conservative rejection requires manual resolution. Good arithmetic does not establish completeness. Support for other currencies and complex statement overlaps requires further design.
