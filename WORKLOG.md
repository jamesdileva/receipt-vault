# WORKLOG.md — Receipt Vault

Running log of sprints, decisions, and verification evidence. Newest first.
Every sprint entry must include: date · goal · scope · test/verify evidence · commit.

## 2026-12-15 — Sprint 8: Polish pass + audit (final) ✅

**Goal:** Harden/tidy V1 — no new features (dark mode added mid-sprint at user request, then folder rename queued after commit).
**Audit checklist (pass / fixed / noted):**
- **Security/privacy — PASS after fixes:** secrets grep clean in `src/` (only variable names); tracked binaries = synthetic OCR fixture only; `.gitignore` verified (`vault.db`, receipts, `/settings.json` added); DPAPI round-trip + IMAP EXAMINE/BODY.PEEK + tracker-block paths covered by tests/smokes. **Fixed:** email subjects removed from two Information logs (Message-ID/UID only).
- **Code — PASS after fixes:** `TreatWarningsAsErrors` via `Directory.Build.props` (build clean incl. WPF temp projects); dead `EmailMessageRecord` removed; no TODO/FIXME in `src/`; production packages all current (`dotnet list --outdated`), test packages bumped (Test.Sdk 18.13.0, coverlet 10.1.1, runner 4.0.2 — suite green); CI actions checkout/setup-dotnet **v4→v5** (Node 20 deprecation gone).
- **Data — PASS:** new committed full-chain test rebuilds an authentic v1 schema and migrates v1→v4 preserving the document + FTS search, with backup; Sprint 7 live v1-vault smoke already evidenced.
- **UX — FIXED/POLISHED:** empty states on all five lists; Ctrl+F focuses search, Esc clears; Help tab gained export/keyboard/wizard notes and IMAP wording now matches shipped behaviour; **dark mode** (header toggle, persisted; shared-brush `ThemeService` — regression smoke caught frozen-XAML-brush mutation crash, fixed by replacing resource brushes; dark-preference launch verified).
- **Docs — PASS after fixes:** README "Planned features/Requirements (planned)" → shipped wording; deployment section now states exe + native DLLs in the release ZIP and the first-run wizard/settings locations accurately.
- **Regression — PASS:** build 0 warnings (as errors), **73/73 tests**, clean-room published-exe smoke in one session: Inbox txt filed → Grabber CLI PNG filed by OCR → subscription txt enriched by real Ollama → recurring item auto-created → `.eml` attachment filed with provenance (4 docs, 1 recurring, 1 email row); dark-mode launch clean. (First regression attempt ran the stale Sprint 7 binary due to a Help-XAML typo — an unclosed TextBlock caught by the publish build — fixed and re-run.)
- **Follow-ups filed (out of scope):** #1 IMAP IDLE push instead of polling, #2 code-signing the exe, #3 OAuth2 IMAP for Workspace/Advanced Protection.

**Commit:** `4706761` `chore(polish): audit fixes, warnings-as-errors, CI actions v5, dark mode and empty states (Sprint 8)` — pushed to `main` (this hash-fill is the follow-up docs commit). Post-sprint at user request: local folder renamed `global-ocr-table-grabber-blueprint` → `receipt-vault` (local-only, no repo change).

---

## 2026-12-15 — Sprint 7: Single-file exe release (V1.0) ✅

**Goal:** One `ReceiptVault.exe` anyone can run; tag + GitHub release.
**Scope (in):** self-contained single-file publish; first-run wizard (vault picker, Ollama detect,
optional IMAP); clean-machine + Sprint-1-vault migration smokes; README/CHANGELOG `[1.0.0]`, tag, release.
**Out:** installer/MSIX (deliberately zip-and-run), code-signing (noted as post-V1 option).

**Implemented:** Core `AppSettingsStore` (%LocalAppData%\ReceiptVault\settings.json — vault root +
mbox path, corrupt-file tolerant; VM migrates the Sprint-5 vault-local mbox setting on first load);
`FirstRunWindow` wizard (folder browse, live Ollama probe with model list via `OllamaProbe`, optional
IMAP test-then-save with fingerprint guard so untested edits can't be saved; shown once — no saved
root and no existing vault.db — Continue/Skip both dismiss permanently and persist the chosen root);
App startup resolves the configured vault before CLI `--add` handling and applies wizard IMAP setup
(insert source + Credential Manager save) after store init; wizard-close shutdown bug found in smoke
fixed via explicit shutdown mode until the main window shows. Assembly/product version 1.0.0.

**Test + Verify:**
- `dotnet build -c Release` — **0 warnings**; `dotnet test` — **72/72 passed** (settings round-trip/corrupt).
- Wizard smoke (published exe, no settings/no vault): "Welcome to Receipt Vault" appears; dismissing
  it lands on the main window, settings.json saved with the chosen root, vault.db created, clean exit.
  (First attempt exposed the wizard-close shutdown bug above; fixed and re-smoked clean.)
- Clean-machine + migration smoke: publish output copied to a fresh folder, launched with PATH
  stripped of any dotnet directory; Sprint-1-format vault (schema v1, 1 document) upgraded automatically
  to **v4** with `vault.db.bak-*` backup, original document preserved, newly dropped receipt filed
  (2 docs), clean exit 0. Settings/temp artifacts restored and removed afterwards.
- Release: `v1.0.0` tag + GitHub release asset `ReceiptVault-1.0.0-win-x64.zip` (exe + native DLLs, no PDBs).

**Commit:** `5007017` `chore(release): v1.0.0 first-run wizard, app settings and single-file release` — pushed to `main`, tagged `v1.0.0` via the GitHub release (this hash-fill is the follow-up docs commit). Sprint 8 (polish + audit) remains as the final planned sprint.

---

## 2026-12-15 — Sprint 6: Export, Grabber handoff & repo polish ✅

**Goal:** Tax-time export, Grabber integration, double-charge guard, OSS hygiene.
**Scope (in):** CSV/ZIP export by date+category; Inbox-handoff Grabber integration;
Vendor+Date+Total duplicate heuristics; issue/PR templates, labels, branch protection.
**Out:** named-pipe/socket IPC (folder+CLI chosen instead), new export formats beyond CSV/ZIP.

**Implemented:** Core `ExportBuilder` (RFC4180 CSV escaping; ZIP = vault-relative files +
`export-manifest.csv`, missing files counted), store `GetDocumentsForExport` +
`GetByVendorDateTotal`; `DuplicateHeuristic` (token Jaccard ≥0.85) wired into ingestion —
same Vendor+Date+Total+text ⇒ copy quarantined to `Inbox\_duplicates` as Duplicate, metadata-only
match ⇒ filed with `possible_duplicate` flag. UI: Export panel on Documents tab (from/to/category
filters, SaveFileDialog CSV/ZIP via code-behind). Grabber: `ReceiptVault.exe --add <file>… [--inbox <dir>]`
CLI (`InboxHandoff` copier, exit 0 — safe beside a running instance; `--help` usage) + Help-tab section.
Windows OCR now joins `result.Lines` (flattened `.Text` broke vendor detection — smoke-caught).
Hygiene: bug/feature issue templates + config, PR template with definition-of-done checklist,
`area:*` labels, `main` protection = required `build` CI check (strict), force-push/delete off,
admins not enforced (direct sprint pushes preserved).

**Test + Verify:**
- `dotnet build -c Release` — **0 warnings**; `dotnet test` — **70/70 passed**: CSV escaping,
  store filter + CSV/ZIP round-trip (manifest, missing-file count), heuristic units, processor
  guard (same-receipt-different-bytes → `_duplicates` + count stays 1; different items →
  filed + `possible_duplicate`), handoff copier (collision suffix, already-in-inbox, missing file)
  + `--add` arg parsing.
- Smoke (published exe): app running → second process `ReceiptVault.exe --add ocr-receipt.png`
  exited 0 → screenshot filed by OCR (`ACME PARTS STORE`, $42.50) after the Lines fix
  (first smoke run: filed but vendor=Unknown from flattened OCR text — fixed + re-smoked).
  Smoke vault deleted. No existing Gmail/IMAP state touched.
- Hygiene verified live: `gh label list` shows area labels; protection API returns contexts=[build].

**Commit:** `ff20185` `feat(export): CSV/ZIP tax export, double-charge guard, OCR Grabber --add handoff and repo hygiene (Sprint 6)` — pushed to `main` (this hash-fill is the follow-up docs commit).

---

## 2026-12-15 — Sprint 5: Read-only IMAP sync ✅

**Goal:** `Receipts` folder auto-files into the vault, server untouched, passwords only in Credential Manager.
**Scope (in):** MailKit TLS 993 EXAMINE-only + LIST folder picker; `email_sources` + UID high-water
polling (~5 min); subject preference filter (skip pure shipping notices); Credential Manager/DPAPI
passwords; setup wizard with 2FA/app-password guidance; optional Thunderbird mbox polling.
**Out:** multi-account sync beyond multiple saved sources (each source is one folder), IMAP IDLE push
(polling shipped; IDLE can replace the timer later without protocol changes elsewhere).

**Implemented:** Core `EmailSourceRecord`/`CredentialRecord`/`ImapConnectionSettings`/
`ImapFetchedMessage`, `ICredentialStore`, `IImapMailClient`; store `email_sources` CRUD + per-message
high-water advance (no migration — table existed since v1). Email project: `WindowsCredentialStore`
(zero-dependency CredWrite/CredRead P/Invoke, generic credential, local-machine persist),
`MailKitImapClient` (per-op connections, `FolderAccess.ReadOnly` = EXAMINE, `BODY.PEEK[]` fetches,
plaintext = `SecureSocketOptions.None`), `ImapSyncService` (credential resolution, subject filter,
temp `.eml` staging in `_imap_tmp`, pipeline callback, advance-after-every-message),
`MboxPollService` (offset-tracked appends). UI: **Email sync tab** wizard (host/port/username/
PasswordBox/folder combo, Test & list folders, Save w/ credential + identity-change UID reset,
Sync now, Delete w/ credential removal; mbox path persisted in vault `settings.json` — paths only);
60 s timer also syncs IMAP/mbox every ~5 ticks. Help tab wording updated from "next release" to live.

**Test + Verify:**
- `dotnet build -c Release` — **0 warnings**; `dotnet test` — **64/64 passed**: subject filter
  (shipping skipped, shipped+invoice kept — caught overly broad "your order" strong-term, narrowed),
  fake-IMAP sync (2 filed, shipped UID skipped, high-water=3, second sync empty, credential passed
  to client), missing-credential guidance, mbox poll (2 → 0 → append→1), credential stores
  (in-memory + live Windows Credential Manager round-trip/delete), source CRUD/high-water.
- Protocol smoke (throwaway harness + local fake IMAP server that **rejects SELECT**): folders
  `INBOX, Receipts` listed; sync 1 filed=2 lastUid=2; sync 2 filed=0. Server log proves
  `EXAMINE Receipts`, `UID SEARCH ALL`, `UID FETCH … (BODY.PEEK[])`, **no SELECT ever**.
  Harness also caught `subscribedOnly: true` returning no folders (now false) and StartTls-on-plaintext
  (now None). Published app launch smoke clean. *Live Gmail verification*: enter your own app
  password in the Email sync tab (Test → Save → Sync now) — never paste it anywhere else.
- Security re-check (06): no password column/log statements; PasswordBox cleared after save;
  EXAMINE-only verified on the wire; settings.json holds only the mbox path.

**Commit:** `ae28fe6` `feat(email): read-only IMAP sync (EXAMINE), Credential Manager passwords, folder-picker wizard and Thunderbird mbox polling (Sprint 5)` — pushed to `main` (this hash-fill is the follow-up docs commit).

---

## 2026-12-15 — Sprint 4: Email ingestion (.eml) + in-app Gmail help ✅

**Goal:** Dropped `.eml` → filed documents (attachments as-is, HTML body as archived PDF). User also asked how Gmail works + tutorials in the app → help content shipped this sprint; relayed Sprint 8 Polish+Audit added to roadmap.
**Scope (in):** MimeKit parse + Message-ID dedupe first; attachment threshold pipeline (skip logos/`cid:`);
HtmlAgilityPack clean text (script/style strip, forwarded-chain cleaner) → LLM path; WebView2
`PrintToPdfAsync` archive with external-request block; Help & email setup tab + `10-email-setup.md`.
**Out:** live IMAP sync (Sprint 5 — Gmail filter/label/IMAP/app-password prep is documented in-app now).

**Implemented:** new `src/ReceiptVault.Email` (EmlParser with 26 MB capped reads, EmailAttachmentFilter
≥20 KB inline rule, HtmlEmailTextExtractor clean/sanitize, EmailIngestionService staging extracts in
`Inbox\_email_tmp\` and re-entering the pipeline inside the ingestion gate); Core
`IEmailIngestionService`/`IHtmlPdfRenderer`; store **v4** `email_messages` registry (+ provenance API);
InboxProcessor branches to email handling and consumes/quarantines the `.eml`; App-side
`WebView2HtmlPdfRenderer` (off-screen window, UI-thread marshal, `WebResourceRequested` blocks
http/https, sanitized HTML). Gmail route documented in-app: filter
`subject:(receipt OR invoice OR "order confirmation" OR "payment received")` → label `Receipts`
(+Skip Inbox/also-apply-backlog tips, verify via Search first); IMAP `imap.gmail.com:993`
(personal Gmail on by default, Workspace admin caveats); app password via 2-Step Verification at
*myaccount.google.com/apppasswords* (Advanced Protection → .eml fallback); Outlook/iCloud/Yahoo/
Fastmail/Proton Bridge equivalents; troubleshooting table.

**Test + Verify:**
- `dotnet build -c Release` — **0 warnings**; `dotnet test` — **57/57 passed**: MimeKit parse,
  filter matrix (PDF qualifies, tiny/cid inline logos + exe + oversize rejected), HTML cleaner
  (script/style/tracker stripped, forwarded-chain keeps merchant original), attachment `.eml`
  filed with provenance + Message-ID dedupe on re-drop, HTML-only `.eml` → rendered PDF filed
  (fake renderer saw sanitized HTML), store v4 record/dedupe/provenance.
- Real-app smoke (published exe): `attach.eml` → PDF filed `source_type=eml` + Message-ID/subject
  recorded, Inbox consumed; `html.eml` (tracker pixel) → WebView2 archive PDF filed. First smoke
  exposed collapsed-line extraction on Chromium PDFs (`…42.50Total: $42.50`, total missed) →
  fixed PdfPig word-box line reconstruction + total-label lookbehind (+regression test) →
  re-smoke: vendor `HTMLMART STORE`, total **42.50** from the rendered PDF. Smoke vault deleted.

**Commit:** `f5d3559` `feat(email): .eml ingestion with attachment filing, WebView2 HTML archive, Message-ID dedupe and in-app Gmail help (Sprint 4)` — pushed to `main` (this hash-fill is the follow-up docs commit).

---

## 2026-12-15 — Sprint 3: Recurring bills, subscriptions & chores ✅

**Goal:** Upcoming timeline, auto-matched cycles, price-hike flags, chores on one engine.
**Scope (in):** `recurring_items` CRUD + manual entry; invoice→Paid auto-match by vendor with
amount-delta flag; chores (HVAC 90d etc.) on same cadence engine; Upcoming & Recurring view.
**Out:** email auto-match (arrives with Sprints 4–5 through the same pipeline).

**Implemented:** Core `RecurringItem`/`RecurringPayment`, `RecurrenceMath` (cycle mapping +
advance: early payment settles the upcoming cycle, late payment skips missed cycles),
`RecurringMatcher` (normalized vendor match incl. suffix tolerance, closest due date within
one cycle early, chores excluded); store schema **v3** (`last_amount/last_paid_date/last_document_id`
+ `recurring_payments` history, ordered-step migrations) with recurring CRUD; `RecurringProcessor`
creates items from enriched subscription/bill docs, matches→Paid (payment row, amount/last-fields,
due advanced, `price_increase`/`price_decrease` flag + needs-review on delta), idempotent per
document, `CompleteRecurring` for chores/manual bills. Wired into enrichment drain and Review
Card save. UI: Recurring tab — overdue/due-soon summary, list, unified New/Edit form
(title/vendor/kind/amount/cadence/next-due/auto-renew/notes), Save, Mark paid/done today,
Open matched receipt, Delete (confirm).

**Test + Verify:**
- `dotnet build -c Release` — **0 warnings**; `dotnet test` — **49/49 passed**: cadence map +
  advance (on-time/early/very-late), matcher fuzzy vendor/closest-due/too-early/different-vendor,
  store v2→v3 upgrade + CRUD/payments/delete, processor Spotify $11.99→$12.99 (created → matched,
  `price_increase` flagged, next due 2026-03-16, idempotent re-apply), chore complete HVAC 90d,
  enrichment→auto-create integration.
- Real-Ollama smoke (published exe): invoice 1 (SPOTIFY $11.99, 2026-12-15) → item created,
  next due 2027-01-14, payment recorded; invoice 2 ($12.99, 2027-01-14) → matched Paid,
  amount $12.99, next due 2027-02-13, **`review_flags=price_increase`**, needs_review=1,
  queue done×2. Smoke vault deleted afterwards.

**Commit:** `8679396` `feat(recurring): auto-match subscription invoices, price-hike flags, chores and Upcoming timeline (Sprint 3)` — pushed to `main` (this hash-fill is the follow-up docs commit).

---

## 2026-12-15 — Sprint 2: Local AI structuring + Review Card ✅

**Goal:** Ollama JSON enrichment for every document; uncertain fields confirmed by a human.
**Scope (in):** Ollama client + strict JSON prompt; page1+last truncation (~3k); regex cross-check
merger; async `enrichment_queue` (retry, max 5) + 60 s drain; schema v2 (`billing_cycle`, `review_flags`);
Review Card UI (amber flags); warranty/return deadlines + Active Warranties tab. **Out:** recurring, email.

**Implemented:** new `src/ReceiptVault.Ai` (OllamaClient: `/api/generate`, `format:"json"`, temperature 0,
env-overridable `RECEIPTVAULT_OLLAMA_MODEL/URL`, default `llama3.1:8b`); `EnrichmentProcessor` (Ingestion)
drains the queue, `EnrichmentMerger` (Core, pure/tested) keeps regex totals/dates on conflict and flags
`total_mismatch`/`date_mismatch`, LLM-only values accepted as `*_unverified`; `TextTruncator` (PDF pages
now `\f`-separated); filing sets +30 d return deadline and queues enrichment without blocking;
UI gains Review tab (editable vendor/date/total/currency/category/type/cycle/summary, amber border via
`ReviewFlagBrushConverter`, Confirm & save clears review, Skip rotates) and Warranties tab (days remaining).

**Test + Verify:**
- `dotnet build -c Release` — **0 warnings, 0 errors**; `dotnet test` — **35/35 passed** (mocked Ollama
  JSON mapping + HTTP-fail/garbage → null; merger agreement/mismatch/unverified/subscription rules;
  truncator head+tail; store v1→v2 upgrade with backup, queue lifecycle, review queue, warranties;
  processor: Ollama-down stays queued attempts=1, then drains with regex total kept + `total_mismatch`).
- Real-Ollama smoke (published exe, synthetic receipt, llama3.1:8b): filed total=249.99 by regex →
  enriched ~14 s later, category=Hardware, warranty 2028-12-15 (stated 24 mo), return 2027-01-14,
  flags none (LLM agreed), queue `done`. First smoke run also caught a real watcher bug —
  `ObjectDisposedException` from disposed debounce CTSs — fixed with per-file timer debounce
  (+ watcher integration test); re-smoke clean. (That first run's `$249.99` was mangled to `.99` by
  PowerShell here-string interpolation in the *smoke script*; the LLM's 0.99 was correctly flagged
  `total_unverified` — merger behaved as designed.) Smoke vault deleted afterwards.
- "Kill Ollama mid-drop" covered by mocked-down queue tests (did not stop the user's live Ollama).

**Commit:** `288d488` `feat(ai): Ollama enrichment queue, regex cross-check merger, Review Card and warranties (Sprint 2)` — pushed to `main` (this hash-fill is the follow-up docs commit).

---

## 2026-12-15 — Sprint 1: Core Vault ✅

**Goal:** Drop a PDF/PNG in `Inbox` → text extracted → filed, renamed, searchable in a WPF shell.
**Scope (in):** solution scaffold; SQLite v1 + FTS5 + backup-before-upgrade; debounced watcher +
exclusive-read retry + SHA-256 dedupe; PdfPig → Windows OCR extraction; regex fields; auto-rename;
WPF shell w/ Serilog; GitHub Actions CI. **Out:** LLM, Review Card, email, recurring (later sprints).

**Implemented:** `ReceiptVault.sln` — `src/ReceiptVault` (WPF/MVVM shell), `.Core` (models, Renamer,
RegexFieldExtractor, FileHasher, VaultPaths), `.Store` (SqliteDocumentStore), `.Extraction`
(PdfPig/Windows OCR/txt), `.Ingestion` (InboxProcessor + InboxWatcherService), xUnit tests,
`.github/workflows/build.yml`.

**Decisions:** platform-versioned TFM `net10.0-windows10.0.26100.0` (enables WinRT projections in the
Extraction library — plain `net10.0-windows` fails CS0246 on `Windows.*`); Ingestion depends on Core
interfaces only, app composes implementations; PdfPig pinned `1.7.0-custom-5` (1.6.0 incompatible with net10).

**Test + Verify:**
- `dotnet build -c Release` — **0 warnings, 0 errors**.
- `dotnet test -c Release` — **19/19 passed**: renamer, regex (subtotal excluded, grand-total wins),
  store (schema v1, backup-before-migration, FTS5 line-item search, duplicate-hash throw),
  ingestion (txt filed+renamed+searchable; same file twice → Duplicate; **locked PDF** released after
  ~900 ms → filed; empty file → `_failed` quarantine), extraction (synthetic PDF native text,
  **PNG screenshot via Windows OCR**, txt).
- Pre-commit catch: `.gitignore` patterns `ReceiptVault/` + `models/` were swallowing
  `src/ReceiptVault/` and `Core/Models/` — root-anchored (`/ReceiptVault/`, `/models/`) and re-verified
  with `git check-ignore` (vault.db / real PDFs still ignored, source files staged).
- Manual smoke: published single-file exe (156.7 MB) launched — window "Receipt Vault" alive after 7 s,
  `Documents\ReceiptVault\vault.db` + `Inbox` created, clean exit code 0; smoke vault deleted afterwards.
  GUI interaction beyond startup is covered by the same pipeline tests the UI drives.

**Commit:** `7f07932` `feat(core): watched inbox, PDF/OCR extraction, SQLite FTS5 vault and WPF shell (Sprint 1)` — pushed to `main` (this hash-fill is the follow-up docs commit).

---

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
