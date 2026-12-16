# 07 — Sprint Roadmap

**Working agreement (every sprint): Plan + Scope → Implement → Test + Verify → Commit + Push.**
No sprint starts without its scope stated here; no sprint closes without green
build/tests, a manual smoke check, a `WORKLOG.md` entry, and a pushed commit.
Rules: [`AGENTS.md`](../../AGENTS.md). V1 scope = **Core Vault + Ollama AI + Email/IMAP**,
phased so every sprint ships something testable.

---

## Sprint 0 — Repo + architecture suite ✅

**Goal:** Project skeleton docs; public repo exists; sprints planned.
**In scope:** architecture suite 01–09, README/AGENTS/WORKLOG/.gitignore/LICENSE/CHANGELOG,
blueprints preserved in `docs/blueprints/`, decisions: .NET 10 WPF single-file exe, MIT, `receipt-vault`.
**Out of scope:** any application code, solution scaffold.
**Acceptance:**
- [x] Suite + root docs written and internally consistent
- [x] Public GitHub repo `jamesdileva/receipt-vault` created, initial commit pushed
- [x] `WORKLOG.md` Sprint 0 entry with evidence

## Sprint 1 — Core Vault (no AI/email yet) ✅

**Goal:** Drop a PDF/PNG in `Inbox` → text extracted → filed, renamed, searchable in a WPF shell.
**In scope:**
- [x] Scaffold `ReceiptVault.sln` (`net10.0-windows`): WPF app + Core/Ingestion/Extraction/Store + xUnit tests; lock real build/test commands in `AGENTS.md`
- [x] SQLite store: `documents`, FTS5, `PRAGMA user_version` migration #1, backup-before-upgrade hook
- [x] Inbox watcher: ~500 ms debounce + exclusive-read retry (pitfall #3), SHA-256 dedupe
- [x] Extraction: PdfPig native text → `Windows.Media.Ocr` fallback; regex date/total/vendor candidates
- [x] Auto-rename/move to `Documents\ReceiptVault\YYYY\MM\YYYY-MM-DD_Vendor_Item_Amount.ext`
- [x] WPF shell: Inbox status, Documents list, FTS5 search box; redacted Serilog file logging
- [x] GitHub Actions CI: restore → build Release → test (08-testing-qa.md)
**Out of scope:** LLM enrichment, Review Card refinements, email, recurring.
**Acceptance:**
- [x] `dotnet build -c Release` + `dotnet test` green (synthetic fixtures) — 0 warnings, 19/19 tests
- [x] Manual smoke: browser-locked PDF, duplicate drop, PNG screenshot, line-item search (WORKLOG evidence)
- [x] Commit `feat(core): …` pushed; WORKLOG + this file ticked

## Sprint 2 — Local AI structuring + Review Card ✅

**Goal:** Ollama JSON extraction enriches every document; uncertain fields need human confirm.
**In scope:**
- [x] Ollama client (`localhost:11434/api/generate`, `format:"json"`, strict schema prompt: vendor/date/total/currency/category/doc_type/billing_cycle/warranty_months/items_summary)
- [x] Page1+last-page truncation (~3k chars); full text stays in FTS5 (pitfall #2)
- [x] Regex cross-check of LLM totals/dates; offline → `enrichment_queue`, drains when Ollama returns
- [x] Review/Confirm Card UI (amber = uncertain/mismatched)
- [x] Warranty (+12mo default) & return (+30d default) dates computed; Active Warranties tab
**Out of scope:** recurring matching, email.
**Acceptance:**
- [x] Tests: mocked Ollama JSON → field mapping + mismatch flagging; Ollama-down queue test — 35/35 green
- [x] Smoke: filed with Ollama down (mocked in tests) → queue drains on return; real-Ollama smoke: synthetic receipt enriched by llama3.1:8b, agreement → no flags (WORKLOG evidence)
- [x] Commit `feat(ai): …` pushed

## Sprint 3 — Recurring bills, subscriptions & chores ✅

**Goal:** Upcoming timeline with price-hike detection and repeat-chore reminders.
**In scope:**
- [x] `recurring_items` CRUD + manual entry (rent, internet, gym — no receipt needed)
- [x] Auto-match new invoice by vendor → cycle Paid; amount delta → price-hike flag
- [x] Chores on same engine (HVAC 90d, oil 6mo, PC clean 6mo, trial-cancel countdowns)
- [x] Upcoming & Recurring view (due soon / overdue)
**Out of scope:** email auto-match (comes free once Sprints 4–5 file mail into the same pipeline).
**Acceptance:**
- [x] Tests: cadence/next-due math, vendor match, price-hike flag — 49/49 green
- [x] Smoke: second Spotify invoice at $12.99 flags the hike (real Ollama, WORKLOG evidence)
- [x] Commit `feat(recurring): …` pushed

## Sprint 4 — Email ingestion (.eml zero-config) ✅

**Goal:** Dropped `.eml` files become vault documents — attachments filed, HTML bodies archived as PDFs.
**In scope:**
- [x] MimeKit parse in Inbox pipeline: dedupe by `email_message_id` first
- [x] Attachments ≥ threshold → standard pipeline (skip inline logos/`cid:` images, pitfall #5)
- [x] HTML-only → HtmlAgilityPack clean text (strip style/script/trackers, forwarded-chain cleaner) → LLM path
- [x] WebView2 `PrintToPdfAsync` visual archive; external-request block (tracking pixels, pitfall #9)
- [x] In-app **Help & email setup** tab + `10-email-setup.md` guide (Gmail filter/label/IMAP/app-password training, Outlook/others, troubleshooting) — requested mid-sprint
**Out of scope:** live IMAP sync (Sprint 5).
**Acceptance:**
- [x] Tests: synthetic `.eml` fixtures (PDF-attachment + HTML-only); logo-filter test — 57/57 green
- [x] Smoke: HTML receipt email archives as clean PDF, no external fetches in WebView2 events (real app smoke; tracker stripped pre-render + blocked at request layer, WORKLOG evidence)
- [x] Commit `feat(email): …` pushed

## Sprint 5 — Read-only IMAP sync ✅

**Goal:** `Receipts` mailbox folder auto-files into the vault, server untouched.
**In scope:**
- [x] MailKit IMAP over TLS 993, **EXAMINE-only**, `LIST` folder picker (Gmail quirks, pitfall #6)
- [x] `email_sources` + `last_synced_uid` polling/IDLE; subject preference filter (pitfall #8)
- [x] App password → Windows Credential Manager/DPAPI only; setup wizard (2FA/app-password guidance, pitfall #7)
- [x] (Optional) Thunderbird `mbox` watcher — zero-credential Tier 3
**Out of scope:** multi-account/multi-folder sync.
**Acceptance:**
- [x] Tests against fake IMAP/mailbox fixture; UID high-water + dedupe tests — 64/64 green
- [x] Smoke over real IMAP protocol (local fake server that rejects `SELECT`): server log shows `EXAMINE` + `UID FETCH … BODY.PEEK`, sync 1 filed 2, sync 2 fetched 0. *Live Gmail check happens when the user enters their own app password in the wizard — never share it.*
- [x] Commit `feat(email): …` pushed; security rules re-checked (`06-security-privacy.md`)

## Sprint 6 — Export, Grabber handoff & repo polish ✅

**Goal:** Tax-time export, OCR Grabber integration, OSS hygiene.
**In scope:**
- [x] CSV / ZIP-bundle export by date range + category
- [x] "Send to Receipt Vault" from Global OCR Grabber (Inbox handoff; revisit scope per `09-risks`)
- [x] Duplicate double-charge guard polish (Vendor+Date+Total heuristics)
- [x] GitHub hygiene: issue/PR templates, branch protection on `main`, labels
**Acceptance:**
- [x] Export round-trip test (synthetic vault → CSV rows match)
- [x] Smoke: grabber screenshot → filed document (`ReceiptVault.exe --add` while app running)
- [x] Commit `feat(export): …` pushed

## Sprint 7 — Single-file exe release (V1.0) ✅

**Goal:** One `ReceiptVault.exe` anyone can run.
**In scope:**
- [x] `dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true`; size/startup sanity
- [x] First-run wizard (vault folder picker, optional Ollama detect, optional IMAP)
- [x] Clean-machine smoke (no SDK installed), migration-upgrade smoke on a Sprint 1 vault
- [x] README build/run sections finalised; CHANGELOG `[1.0.0]`; tag `v1.0.0`, GitHub release with the exe
**Acceptance:**
- [x] All `08-testing-qa.md` smoke items pass on the published exe (each item exercised across Sprint 1–7 smokes; final clean-folder + migration run in WORKLOG)
- [x] Commit `chore(release): v1.0.0` pushed; WORKLOG closed out

## Sprint 8 — Polish pass + audit (final, requested 2026-12-15) ✅

**Goal:** Harden and tidy everything before calling V1 done — no new features.
**In scope:**
- [x] UX polish: empty states, error messages, keyboard flows, Help tab accuracy vs. shipped behaviour (+ **dark mode** toggle, added mid-sprint at user request)
- [x] Code audit: warnings-as-errors pass, dead code, logging redaction re-check, dependency versions pinned/current (incl. CI actions v4→v5)
- [x] Security/privacy audit (`06-security-privacy.md`): secrets scan of repo, `.gitignore` re-verification, DPAPI/IMAP/tracking-pixel paths re-tested
- [x] Data audit: migration chain v1→latest tested from a Sprint 1 vault; backup-before-upgrade verified
- [x] Docs audit: README/suite/AGENTS vs. actual commands, features, and screenshots/steps; remove stale "planned" wording
- [x] Full regression: build + tests + clean-room exe smoke (Inbox, OCR, AI queue, recurring, email, export) with evidence in WORKLOG
**Out of scope:** new features (file follow-ups as issues/new sprints instead).
**Acceptance:**
- [x] Audit checklist results recorded in WORKLOG (pass/fixed/noted) — follow-ups filed as issues #1–#3
- [x] `dotnet build` warning-clean (now warnings-as-errors), `dotnet test` green, CI green
- [x] Commit `chore(polish): …` pushed; working tree clean

---

## Sprint template (copy for future sprints)

### Sprint N — <name>
**Goal:** **In scope:** - [ ] … **Out of scope:** … **Acceptance:** - [ ] build+test green - [ ] smoke evidence in WORKLOG - [ ] pushed commit
