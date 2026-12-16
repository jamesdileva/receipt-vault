# Architecture Suite — Receipt Vault

| Doc | Contents |
|---|---|
| [01-overview.md](01-overview.md) | Product, goals, non-goals, success criteria |
| [02-architecture.md](02-architecture.md) | System context, solution layout, data flow, deployment |
| [03-data-model.md](03-data-model.md) | SQLite schema (documents, FTS5, recurring, email, queue) + migration policy |
| [04-modules.md](04-modules.md) | M1–M8 module breakdown |
| [05-tech-stack.md](05-tech-stack.md) | Stack choices + append-only decision log |
| [06-security-privacy.md](06-security-privacy.md) | Local-first hard rules, credential handling, threats |
| [07-sprint-roadmap.md](07-sprint-roadmap.md) | Sprint 0–7 plan; per-sprint Plan→Implement→Test→Commit gates |
| [08-testing-qa.md](08-testing-qa.md) | Test strategy, synthetic fixtures, smoke checklist, CI |
| [09-risks-pitfalls.md](09-risks-pitfalls.md) | Risks from the blueprints + mitigations, open questions |
| [10-email-setup.md](10-email-setup.md) | User guide: Gmail/Outlook/other providers — .eml drops today, IMAP prep (mirrors the in-app Help tab) |

Source blueprints (pre-suite idea docs, preserved verbatim):
[`../blueprints/`](../blueprints/)
