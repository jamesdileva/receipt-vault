# WORKLOG.md — Receipt Vault

Running log of sprints, decisions, and verification evidence. Newest first.
Every sprint entry must include: date · goal · scope · test/verify evidence · commit.

## 2026-12-15 — Sprint 0: Repo setup + architecture suite

**Goal:** Turn the two blueprint docs into a build-ready project: architecture suite,
`AGENTS.md`, README, `.gitignore`, licence, public GitHub repo — sprints planned,
no application code yet.

**Decisions made (with user):**

| Decision | Choice | Why |
|---|---|---|
| Stack / exe | C# .NET 10 (`net10.0-windows`) WPF, single-file self-contained publish | Native `Windows.Media.Ocr`; SDK 10.0.301 is what's installed (no 8/9); one `.exe`, no installer |
| Repo name | `receipt-vault` (public, `jamesdileva/receipt-vault`) | Matches the blueprint product; folder name was a working title |
| V1 scope | Core Vault + Ollama AI + Email/IMAP, phased over Sprints 1–6 | Full vision, but sequenced so each sprint ships something testable |
| Licence | MIT | Simple/permissive for a personal OSS tool |

**Plan + Scope:** Architecture suite (`docs/architecture-suite/01–09`), sprint roadmap
with per-sprint Plan→Implement→Test→Commit gates, root README/AGENTS/WORKLOG/.gitignore/LICENSE/CHANGELOG.
Original blueprints preserved under `docs/blueprints/`.

**Test + Verify:**
- OpenCode upgraded 1.19.0 → **1.19.6** (`opencode upgrade v1.19.6`).
- Env confirmed: `gh` 2.98.0 logged in as `jamesdileva`; Git 2.53; .NET SDK 10.0.301; Python 3.14.3; Node 24.
- `gh repo view jamesdileva/receipt-vault` → not found before creation (no name clash).
- No code to build yet — docs-only sprint; verified file list + `git status` clean after push.

**Not yet (best practices queued into the roadmap, not forgotten):**
GitHub Actions CI (Sprint 1, once the solution exists) · issue/PR templates +
branch protection (Sprint 6/7, at first release) · versioned DB migrations +
`vault.db` backup-before-upgrade (Sprint 1) · structured logging with redaction (Sprint 1) ·
synthetic-only test fixtures + secrets scan habit (Sprint 1 test project).

**Commit:** `acccb0f` — pushed to `main` on https://github.com/jamesdileva/receipt-vault (this hash-fill is the follow-up docs commit).

---

## Template (copy per sprint)

### YYYY-MM-DD — Sprint N: <name>

**Goal:**
**Scope (in / out):**
**Implemented:**
**Test + Verify:** commands run + results, manual smoke notes
**Commit:** `<hash>` — pushed to `main`
**Follow-ups:**
