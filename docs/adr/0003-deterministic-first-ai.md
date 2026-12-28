# ADR 0003 — Deterministic-first classification

Status: Implemented in v0.2.6

**Context:** Merchant descriptions are ambiguous and may include identifiers; model output is untrusted and may hallucinate.

**Decision:** Rules and explicit remembered assignments come first. Optionally obtain a short category proposal from an installed local Ollama model, constrain it to allowed categories and require user approval. Models do not determine monetary amounts or write ledger records.

**Alternatives considered:** Fully manual classification (predictable but labour-intensive); autonomous LLM workflow (potential convenience but poorer auditability and reliability); remote model API (operational simplicity but unacceptable default data boundary).

**Consequences:** Most deterministic features work without AI. Model suggestions remain reviewable and optional; local privacy depends on correct Ollama server configuration. Identifier reduction is best-effort, not anonymisation.
