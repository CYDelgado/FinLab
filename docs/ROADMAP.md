# Roadmap to 1.0

The release-candidate branch combines the milestones into one candidate for final user acceptance. The stable main branch remains unchanged until review.

| Milestone | Candidate scope |
|---|---|
| 0.2.7 | HTTP integration tests and endpoint modules |
| 0.2.8 | Schema versioning, offline snapshot/restore |
| 0.3.0 | Safe corrections of eligible Novo Banco and configurable statement drafts; bank format verification |
| 0.3.1 | Partial/split invoice payment allocations |
| 0.4.0 | Annual reporting, spending trends, statement coverage |
| 0.5.0 | Monthly category budgets and conservative recurring-payment suggestions |
| 1.0.0-rc.1 | Package/launch scripts, local-only access hardening and integrated release acceptance |

Stable v1.0.0 is gated on the [release checklist](RELEASE_ACCEPTANCE.md). Native Revolut parsing is not included; a real EUR configurable statement must be verified locally. Further layouts, currencies, refunds, stronger OS-level isolation and richer invoice line-item extraction are future work.
