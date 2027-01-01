# AI Assistant - Phase 7: Read-Only Lookups Across Supply Branch

**Status:** Completed and verified (build 0 errors; E2E `e2e_ai_chat_lookup.ps1` **128/128 PASS**; Phase 8 E2E after this phase `e2e_ai_chat_actions.ps1` **160/160 PASS**; regressions after the final code state: Phase 6 `e2e_ai_chat_supply.ps1` **113/113 PASS**, Phase 5 `e2e_ai_chat_entry.ps1` **77/77 PASS**, Phase 4 `e2e_ai_chat_tools.ps1` **67/67 PASS**, Phase 3 `e2e_ai_chat.ps1` **83/83 PASS**, Phase 2 `e2e_ai.ps1` **49/49 PASS**, floating widget smoke `smoke_fab.ps1` **15/15 PASS**)
**Date:** 28 December 2026
**Depends on:** [Phase 4 - Read-Only Indent Tools](Phase4-readonly-tools.md), [Phase 6 - Confirmed Supply Draft Entry](Phase6-supply-draft-entry.md)

---

## 1. What this phase delivers

- **Read-only lookups for the rest of the Supply Branch modules** on the existing `/AIChat` page (and inside the floating widget embed), without any new page, table, column, stored procedure or NuGet package.
- **New predefined lookup tools** (12 tool names in the audit log, 8 source labels) behind eight read-only areas:
  - Supply register: draft supplies, last supply (whole register or one office), supply list (all offices or one office), supply search by number + supply detail with items.
  - Stock balance (all rows or filtered by category / denomination).
  - Sale returns (last 1 month by default, or 3 years when a Return No is written).
  - Postal Stamp Branch (`POSTALSTAMP` permission): branch summary, File Index list / search / single-file detail, commemorative issues list / search, PS invoices (pending by default when asked, otherwise all) and philatelic balances per commemorative file.
- **Fully deterministic replies - no provider call, no provider tokens.** `AiLookupService.TryRun(message)` is selected from the user message by app-side regexes; every reply (data list, no-data, clarification, permission denial, lookup error) is written by the server from verified database rows. The model is **never** asked to phrase, summarise or choose a lookup.
- **Office lookup works with partial names and asks for clarification on conflict.** `Karachi ka last supply batao` returns a clarification listing the matching Karachi offices (no guess); `Karachi GPO ka last supply batao` resolves to Chief Postmaster KARACHI G.P.O (Supply ID #35070) and `Karachi City GPO ka last supply batao` resolves to Chief Postmaster KARACHI CITY G.P.O (Supply ID #42087). `Quetta` and `Lahore` also ask for the full office name; an unknown office returns the "write the office name" guidance.
- **Same permissions as the matching screens** via `PermissionService` / `CurrentUserService` (admin bypass only for username `admin`; no new permission codes).
- **Every lookup turn carries a non-secret `Source` line** (`Label` + `Detail`, `VerifiedSummary = true`) so the chat shows which read-only lookup answered, including for no-data, ambiguity, office-required, permission-denied and error replies (which previously carried no source).
- **Approve / issue requests are never lookups and never actions.** They fall through to plain chat; the assistant never approves, issues or changes the status of any supply, indent or invoice.
- **Audit + chat log:** one `AI tool audit: ...` line per lookup attempt in the existing Phase 4 format, plus the existing `AI chat by ... answered by read-only tool ...` line. Message text, SQL and keys are never logged.
- **UI update:** new badge **"Confirmed corrections & entries"** (Phase 8), new notice/empty-state/help sentences for the new lookups, and two new suggestion chips: **`Stock balance lookup`** (`Public Postage Rs 10 ka stock balance batao`) and **`Postal Stamp Branch summary`** (`PS branch summary dikhao`). All Phase 2-6 strings and chips are preserved.

---

## 2. Architecture and flow

```
POST /AIChat/Send
  ↓
AiChatService.SendAsync
  ├─ auth / empty / length / not_configured checks (Phase 3)
  ├─ AiChatRateLimiter.TryConsume (local per-minute / per-day limit)
  ├─ Phase 8 action drafts → Phase 6 supply draft → Phase 5 indent draft
  └─ RunToolSafely(message, userName)            ← Phase 7 + Phase 4 tools
        ├─ _lookups.TryRun(message)              ← Phase 7 FIRST (returns null when not a Phase 7 lookup)
        │     ├─ TryRunCore: HowTo → approve/issue guard → indent guard → PS summary → PS files
        │     │              → PS issues → PS invoices → PS philatelic → sale returns
        │     │              → stock balance → supply register → (null = not Phase 7)
        │     └─ EnsureSource(outcome): always adds the read-only Source line
        └─ _tools.TryRun(message)                ← Phase 4 indent tools (unchanged) when Phase 7 returns null
  ↓
if (tool != null && !tool.HasData)
  → server-written deterministic reply, 0 provider calls, turn stored with Source
  → log "AI chat by {User} via {Provider} answered by read-only tool {Tool}: outcome=..., latencyMs=..., historyMessages=..."
else
  → plain chat (1 provider call) or Phase 4 indent tool data grounded into the prompt (unchanged)
```

| File | Purpose |
|---|---|
| `Services/AI/AiLookupService.cs` | Phase 7 routing regexes, the 11 `Run*` lookup methods, office clarification reply, `WithSource` / `EnsureSource`, Phase 4-format audit logging |
| `Services/AI/AiChatService.cs` | `RunToolSafely` tries `_lookups.TryRun` first, then `_tools.TryRun` (unchanged Phase 3-6 logic otherwise) |
| `Services/AI/AiDataToolService.cs` | Office partial-name resolution shared by Phase 4/5/6/7/8 (`ResolveOfficeName`); exact-narrowing rule inside `ResolveOffice` |
| `Program.cs` | DI: `AddScoped<AiLookupService>()` before `AiChatService`; `AddScoped<AiActionService>()` (Phase 8) |
| `Views/AIChat/Index.cshtml` | Badge, notice, empty-state, help text, two new chips |
| `wwwroot/js/ai-chat.js` | No Phase 7 change (source line rendering is server-side) |
| `appsettings.json` | **Unchanged** - no new settings |

Existing DAL code is reused without modification (read-only SELECT methods only): `SupplyDAL.GetDraftSupply`, `GetSupplyHeader`, `GetSupplyDetails`; `StockDAL.GetStockBalance`; `SaleReturnDAL.GetSaleReturns`; `PSFileDAL.SearchFiles`, `GetFileById`, `GetFileTypes`; `PSCommDAL.GetPendingFiles`, `GetIssueList`, `SearchIssues`; `PSInvoiceDAL.GetInvoiceList`, `GetAcknowledgeGrid`; `PSPhilatelicDAL.GetCommFiles`, `GetPhilatelicBalance`; `OfficeDAL` via `AiDataToolService.LoadOffices`. No new SQL was written for Phase 7.

---

## 3. Routing order and guard rules

`AiLookupService.TryRunCore` returns `null` (not a Phase 7 lookup) or one lookup outcome, in this exact order:

| # | Rule (first match wins) | Result |
|---|---|---|
| 0 | Empty / whitespace message | `null` |
| 1 | **How-to / definition** word (`kaise`, `kesay`, `kese`, `how to/do/can/does`, `explain`, `explanation`, `difference(s)`, `define`, `definition`, `meaning`, `matlab`, `versus`, `vs`, `what is/are`) | `null` → plain chat |
| 2 | **Approve / issue request** (`approve`, `approves`, `approved`, `approving`, `approval`, `manzoor`, `manzoori`; or `issue kar/karo/kardo/kro/karein/karna/do/dein/de/dijiye/this/that/the/it/supply/supplies/indent/indents/invoice/invoices/draft/drafts/all/pending`, `jari kar/kij/do/dena/dein`) | `null` → plain chat / Phase 8 guard; never a lookup, never an action |
| 3 | Word `indent` / `indents` / `انڈینٹ` **unless** the message also matches PS summary or an invoice keyword | `null` → Phase 4 indent tools |
| 4 | PS summary: `ps` / `postal stamp(s)` / `stamp branch` + within 30 chars `summary` / `overview` / `report` / `status` / `dashboard` | `ps_summary` |
| 5 | PS files: explicit file wording (`ps file(s)`, `ps branch files`, `postal stamp branch files`, `stamp files`, `commemorative files`, `souvenir files`, `pending files`, `files list/pending/status/search/index/dikhao/batao/show`, `file index`, `list/show/dikhao/search/find/check files`, `file no/number/#/id`) **and not** an invoice keyword | `ps_files` |
| 6 | PS issues: word `issue(s)` + (commemorative subject word, or issue signal word, or `issue no ...`) + no supply keyword + no invoice keyword | `ps_issues` |
| 7 | PS invoices: invoice keyword (`invoice(s)`, `unpaid`, `acknowledg...`) + invoice signal word (`pending`, `unacknowledged`, `unpaid`, `list`, `show`, `dikhao`, `batao`, `kitne/kitni`, `kaunse/kaunsi`, `check`, `status`, `recent`, `last`, `latest`, `search`, `find`, `view`, `no/number`) + no supply keyword | `ps_invoices` |
| 8 | Philatelic: `philatelic` / `bureau` + signal word (`balance(s)`, `stock`, `supply`, `summary`, `list`, `show`, `dikhao`, `batao`, `kitna/kitne/kitni`, `available`, `check`, `report`) | `ps_philatelic_balance` |
| 9 | `sale return(s)` | `sale_returns` |
| 10 | `stock` / `اسٹاک` + signal word (`balance`, `position`, `kitna/kitne/kitni`, `batao`, `show`, `list`, `check`, `dikhao`, `available`, `report`, `summary`, `overall`, `total`, `details`, `mein kya`, `mojood`) and not a sale-return message | `stock_balance` |
| 11 | `supply` / `supplies` / `سپلائی` + (`supply no/number/#/id ...`, or `draft(s)`, or a lookup signal word `last`, `latest`, `recent`, `newest`, `list`, `show`, `dikhao`, `batao`, `search`, `find`, `check`, `details`, `history`, `kitne/kitni/kitna`, `kaunse/kaunsi`, `view`, `see`, `status`) | `RunSupply` → `supply_drafts` / `supply_search` / `supply_last` / `supply_list` / `supply_lookup` |
| 12 | Anything else | `null` → Phase 4 tools / plain chat |

Why this order matters (all verified in E2E):

| Message | Route |
|---|---|
| `PS branch summary dikhao`, `PS file summary` | Phase 7 `ps_summary` |
| `pending PS files dikhao`, `file id 1988 dikhao`, `file no Ps.3-5/2026 dikhao` | Phase 7 `ps_files` |
| `last commemorative issue batao` | Phase 7 `ps_issues` |
| `pending PS invoices dikhao` | Phase 7 `ps_invoices` |
| `PS philatelic balance dikhao` | Phase 7 `ps_philatelic_balance` |
| `sale returns dikhao` | Phase 7 `sale_returns` |
| `Public Postage Rs 10 ka stock balance batao`, `stock balance dikhao` | Phase 7 `stock_balance` |
| `Treasury Office Quetta ka last supply batao`, `draft supplies dikhao`, `supply list dikhao`, `supply no P-0225/MPK-0011/26-27`, `Karachi ka last supply batao` | Phase 7 `RunSupply` |
| `Treasury Office Quetta ka last indent`, `Karachi ka last indent`, `Indent ka last supply` | Phase 4 indent tools (indent guard / `IndentEntryer` / Phase 4 clarification), unchanged |
| `Indent kaise banayein?`, `Supply kya hai?`, `How to create a supply draft?` | Plain chat (how-to wins; 1 provider call) |
| `Supply entry approve karo`, `Indent approve karo`, `PS file issue karo`, `Commemorative issue approve karo` | Plain chat (approve/issue guard; 1 provider call; never a lookup or action) |

---

## 4. Lookups, replies and limits

All replies are server-written plain text (stored as the assistant message and HTML-encoded in the view). Dates are formatted `yyyy-MM-dd (dd MMM yyyy)`. List replies cap rows and state `showing N of M`.

| Tool name(s) | Source label | What is read (existing DAL) | Filter / limit | Reply shape (verified example) |
|---|---|---|---|---|
| `ps_summary` | `PS branch summary (read-only)` | `PSFileDAL.GetFileList().Rows.Count`, `PSCommDAL.GetPendingFiles().Rows.Count`, `PSCommDAL.GetIssueList().Rows.Count`, `PSInvoiceDAL.GetInvoiceList().Rows.Count`, `PSInvoiceDAL.GetAcknowledgeGrid(2).Rows.Count`, `PSPhilatelicDAL.GetCommFiles().Rows.Count` | none; `rows = 5` | `Postal Stamp Branch summary (read-only):` + `- Files in File Index: 962`, `- Pending commemorative files (ready for an issue): 25`, `- Commemorative issues (CommStamp): 920`, `- Invoices: N total, 19 pending acknowledgement`, `- Commemorative files with philatelic supply: N` |
| `ps_files` | `PS files (read-only)` | `PSFileDAL.GetFileById(fileId)` for a single file; `PSFileDAL.SearchFiles(query, status)` for lists | `file id N` → single-file detail; status `pending`→2, `issued`→1, `not relating`/`general`→3; query from `file no ...` or `search/find/show/dikhao files [for/with/matching/about] ...`; a query without a pending/issued/not-relating word clears the status filter; max **10** rows; `FileSubject` truncated to 90 chars in lists | Detail: `Postal Stamp Branch file (read-only):` + `File ID: #1988`, `File No: Ps.3-5/2026`, `File Type: Commemorative`, `File Subject: ...`, `Status: Issued`, `Date of Creation: ...`, `Remark: (none)`. List: `Postal Stamp Branch files (read-only) (Pending) - showing 10 of 25 file(s):` then `1. File No: ... | Type: ... | Subject: ... | Status: ... | Created: ...` |
| `ps_issues` | `PS commemorative issues (read-only)` | `PSCommDAL.SearchIssues(term, 1947-08-14, today)` | optional `issue no ...` term; newest first; max **10** rows | `Commemorative issues (read-only) - showing 10 of 920 issue(s):` then `1. Issue No: 3-2026 | Date of Issue: 2026-12-27 (27 Dec 2026) | File No: ... | Type: ... | Subject: ... | Stamp Price: Rs. ...` |
| `ps_invoices` | `PS invoices (read-only)` | `PSInvoiceDAL.GetAcknowledgeGrid(status)` | `pending` / `unacknowledged` / `unpaid` → status 2 (pending only), unless `all invoices` / `invoice list` / `list of invoices`; otherwise status 3 (all); optional `invoice no ...` substring / Id filter; max **10** rows | `Pending invoices (read-only) - showing 10 of 19 invoice(s):` then `1. Invoice No: Ps.019/2026 | Issue Date: ... | Bureau: ... | File No: ... | Amount: Rs. ... | Acknowledge: ...` |
| `ps_philatelic_balance` | `PS philatelic balances (read-only)` | `PSPhilatelicDAL.GetCommFiles()` then `GetPhilatelicBalance(fileId)` per file | optional File No token (e.g. `Ps.3-5/2026`, case/space-insensitive exact or partial match); otherwise first **10** files; max **10** rows | `Philatelic balances (read-only) - latest 10 of 920 commemorative file(s):` then `1. File No: Ps.3-5/2026 | Stamps: 5000 | FDC: 5000 | Leaflet: ... | FDCC: ... | Postmark: ...` |
| `sale_returns` | `Sale returns (read-only)` | `SaleReturnDAL.GetSaleReturns(returnNo ?? "", "All", fromDate, toDate)` | default from = today − 1 month to today; with `return no ...` from = today − 3 years; max **10** rows | No rows: `No sale returns were found between 2026-11-28 (28 Nov 2026) and 2026-12-28 (28 Dec 2026).` With rows: `Sale returns (read-only) - showing N of M return(s) between ...:` then `Return No | Return Date | Supply No | Invoice No | Office | Sheets | Pieces | Status` |
| `stock_balance` | `Stock balance (read-only)` | `StockDAL.GetStockBalance()` | category aliases (Public Postage 1, Service Postage 2, Acknowledgment Due Card 3, Inland Envelopes 4, Post Card 5); two categories in one message → `ambiguous`; numbers in the message filter by denomination value; a number that matches no denomination is ignored unless a category is named or the message says `Rs` / `rupees` / `denomination` (then `no_data`); max **25** rows | `Stock balance (read-only) - Public Postage, Rs. 10 - showing 1 of 24 row(s) in the stock register:` then `1. Public Postage | Rs. 10/- | Box: 0 | Packet: 0 | Sheet: 0 | Stamp: 0`; unfiltered: `showing 24 of 24 row(s)` |
| `supply_drafts` | `Supply register (read-only)` | `SupplyDAL.GetDraftSupply(officeId, 1, null, null, "")` | draft word + lookup/last signal or `draft supply/supplies`; optional office partial name; max **10** rows | `No draft supplies were found in the supply register.` or `Draft supplies (read-only) for <office> - showing N of M draft(s):` then `Supply No | Supply Date | Office | Status | Invoice No` |
| `supply_last` | `Supply register (read-only)` | `SupplyDAL.GetDraftSupply(officeId, 0, null, null, "")` + `GetSupplyHeader` + `GetSupplyDetails` | `last/latest/recent/newest/final/previous/pichla/pichhle/aakhri...` and not `all`/`list`/`every`; no office words → latest in whole register; office partial name otherwise | `Last supply of Treasury Officer, QUETTA (read-only):` + `Supply ID: #54104`, `Supply No: ...`, `Invoice No: ...`, `Status: ...`, `Office`, `Supply Date`, optional `Financial Year`, `Indent No`, `Indent Date`, `Dispatch Mode`, `Packing Type`, `Remarks`, `Items: N` + item lines `Category | Rs. x | Sheets | Loose pieces | Pieces per sheet | Total pieces` + `Total supply pieces (all items): ...`. Whole register: `Latest supply in the whole register (read-only):` (Supply ID #62108 in E2E). |
| `supply_list` | `Supply register (read-only)` | `SupplyDAL.GetDraftSupply(officeId, 0, null, null, "")` | office partial name optional; max **10** rows | `Supply register (read-only) - in all offices, showing 10 of 225 supply(s):` + rows |
| `supply_search` | `Supply register (read-only)` | `SupplyDAL.GetDraftSupply(0, 0, null, null, term)` (+ header/details when single match) | `supply no/number/#/id <term>`; single match → detail reply; several → list capped at **5**; none → `No supply was found matching "Ps.001". Check the supply number, or open the Supply screen to search.` | `Supply "P-0225/MPK-0011/26-27" (read-only):` + detail fields/items (Supply ID #62108, 3 items in E2E) |
| `supply_lookup` | `Supply register (read-only)` | none (permission denial only) | returned by `Denied(...)` when the user lacks supply lookup access | `Your account does not have permission to view the supply register in Supply Branch. This read-only lookup uses the same permission as the matching screen in the app. Please contact an administrator if you need this access.` |

`RunSupply` decision order inside the supply group: **draft request without a supply number** → `SupplyDraftList`; otherwise permission check → **supply number** → `SupplyByNumber`; **last** word (and not `all`/`list`/`every`) → `SupplyLast`; else `SupplyListByOffice`.

---

## 5. Office partial-name resolution and clarification

Office names come from `OfficeDAL` (loaded once per call in `AiDataToolService.LoadOffices`). Words that carry no office signal in a supply/stock question (e.g. `supply`, `draft`, `last`, `batao`, `dikhao`, `list`, `stock`, `balance`, `kitne`, `sheet`, `stamp`, `rs`, ...) are stripped by `OfficeQueryNoiseRegex` before resolution (`StripOfficeNoise`).

Scoring and narrowing (`AiDataToolService.ResolveOffice`):

1. The query is tokenised (lowercase words; dotted abbreviations such as `g.p.o` also produce `gpo` plus parts).
2. Each office scores one point per query token that matches one of its name tokens (exact or small-typo match via `TokensMatch`); offices with score 0 are dropped.
3. Only offices with the **best** score are kept.
4. **Exact-narrowing rule:** when at least two query tokens matched (`best >= 2`) and several offices tie, an office is dropped if another tied office has fewer name tokens that are all contained in it. This is how `Karachi GPO` (tokens `karachi`, `gpo`) narrows to `Chief Postmaster KARACHI G.P.O` instead of also matching `Chief Postmaster KARACHI CITY G.P.O` (which has the extra token `city`). A single-word query like `Karachi` (`best == 1`) is **never** narrowed by this rule, so it still asks the user to choose.
5. One office left → **Unique**; several → **Ambiguous** (top **5** candidates `MaxAmbiguousOffices = 5`, plus `TotalCandidates`); none → **None**.

Clarification reply (used by supply lookups and also by Phase 5/6/8 through the shared helper / matching wording):

```
More than one office matches that name. Please write the full office name:
1. <OfficeName>
2. <OfficeName>
...
…and N more offices.        ← only when more than 5 offices match
```

Verified examples (E2E `e2e_ai_chat_lookup.ps1`):

| Message | Resolution | Reply / outcome |
|---|---|---|
| `Karachi ka last supply batao` | **Ambiguous** — 3 offices match `Karachi` (audit `rows=3`); candidates begin `1. Chief Postmaster KARACHI CITY G.P.O`, `2. Chief Postmaster KARACHI G.P.O`, ... | `More than one office matches that name. Please write the full office name:` + numbered list, no data, `Source: Supply register (read-only) - More than one match - clarification needed (verified summary)` |
| `Karachi GPO ka last supply batao` | **Unique** — `Chief Postmaster KARACHI G.P.O` (OfficeID 1, audit `officeId=1`) | `Last supply of Chief Postmaster KARACHI G.P.O (read-only):` Supply ID **#35070**, Supply No `P-0152/KR-0001/26-27`; `Source: Supply register (read-only) - Chief Postmaster KARACHI G.P.O · latest supply · Supply No: P-0152/KR-0001/26-27 (verified summary)` |
| `Karachi City GPO ka last supply batao` | **Unique** — `Chief Postmaster KARACHI CITY G.P.O` | Supply ID **#42087**, Supply No `P-0174/KC-0002/26-27` |
| `Treasury Office Quetta ka last supply batao` | **Unique** — `Treasury Officer, QUETTA` (OfficeID 92, audit `officeId=92`) | Supply ID **#54104**, Supply No `P-0211/QTA-0007/26-27` |
| `Quetta ka last supply batao` | **Ambiguous** — `Asstt. Director, Zonal Stamp Stores, QUETTA` and `Treasury Officer, QUETTA` listed | clarification, `rows=0`, no data |
| `Lahore ka last supply batao` | **Ambiguous** — clarification lists the matching LAHORE offices (first candidate `Asstt. Director, Zonal Stamp Stores, LAHORE`) | clarification, `rows=0`, no data |
| `Atlantis Zorbistan ka last supply batao` | **None** | `office_required`: `Please write the office name for the supply lookup — for example: "Treasury Office Quetta ka last supply".`; `Source: Supply register (read-only) - Full office name needed (verified summary)` |
| `Treasury Office Quetta ka last indent` | Phase 4 `last_indent` (not Phase 7) | 1 provider call with indent TOOL DATA; grounded mock reply kept (`verifiedSummary=false`); ungrounded mock replies are replaced by the server's own verified summary (Phase 4 rule) |
| `Karachi ka last indent` | Phase 4 `last_indent` (not Phase 7) | ambiguous clarification from Phase 4, **0 provider calls**, no source line (Phase 4 behaviour unchanged) |

The same resolution is used by `indent_update` (Phase 8) — e.g. `Karachi GPO` resolves to OfficeID 15 in the indent correction E2E.

---

## 6. Source lines, verified summary and history rendering

- `TryRun` wraps `TryRunCore` with `EnsureSource(outcome)`, so **every** Phase 7 outcome has a `Source` (`AiChatSource { Tool, Label, Detail, Rows, VerifiedSummary = true }`).
- `WithSource(...)` is used for `ok` results with a data-specific `Detail` (see the verified examples in sections 4-5, e.g. `Showing 10 of 25 file(s) (Pending)`, `962 file(s) · 25 pending file(s) · 920 issue(s) · 19 pending invoice(s)`, `File ID #1988 · File No: Ps.3-5/2026`).
- `EnsureSource(...)` fills the label from the tool name and a default detail for outcomes without a custom source: `no_data` → `No matching records`, `ambiguous` → `More than one match - clarification needed`, `office_required` → `Full office name needed`, `permission_denied` → `Permission required`, `error` → `Lookup failed`; `Rows = 0`. Tool → label map: `supply_drafts`/`supply_last`/`supply_list`/`supply_search`/`supply_lookup` → `Supply register (read-only)`; `stock_balance` → `Stock balance (read-only)`; `sale_returns` → `Sale returns (read-only)`; `ps_files` → `PS files (read-only)`; `ps_issues` → `PS commemorative issues (read-only)`; `ps_invoices` → `PS invoices (read-only)`; `ps_philatelic_balance` → `PS philatelic balances (read-only)`; `ps_summary` → `PS branch summary (read-only)`; fallback `Supply Branch lookup (read-only)`.
- The chat view renders the stored source line as `Source: <Label> - <Detail> (verified summary)` (server-rendered, HTML-encoded). E2E verified the history HTML for stock balance, sale returns no-data, PS files, PS summary, PS issues, PS invoices, PS philatelic balances, supply register ok, office-required and clarification lines (H1-H13), and that no mock reply text leaks into any deterministic lookup reply (H13).
- Because the reply is `DeterministicReply` with `HasData = false`, the turn is stored with the server text and the source, and the provider is **not** called (`mockDelta=0` in every Phase 7 lookup assertion).

---

## 7. Permissions

All checks use `PermissionService` (`_permissions.IsAuthenticated && _permissions.Can(...)` / `CanAny(...)`), i.e. the same `POSTALSTAMP` / module access rows as the matching screens, with the existing admin bypass (username `admin` only). No new module code was introduced.

| Lookup | Required access | Denied reply / audit tool |
|---|---|---|
| Supply register: last / list / search / detail | `CanAny("SupplySearch", "DraftSearch", "IndentEntryer")` | `supply_lookup` / `permission_denied` — `Your account does not have permission to view the supply register in Supply Branch. ...` |
| Draft supplies list (`draft supplies dikhao`, no office or unrecognised office) | `DraftSearch` (same as Supply > Drafts) | `supply_drafts` / `permission_denied` — `... permission to view draft supplies in Supply Branch. ...` |
| Draft supplies list with a recognised office name | supply lookup access (`CanAny(...)` above) | `supply_lookup` / `permission_denied` |
| Stock balance | `StockBalance` | `stock_balance` / `permission_denied` — `... permission to view stock balance in Supply Branch. ...` |
| Sale returns | `SaleReturn` | `sale_returns` / `permission_denied` — `... permission to view sale returns in Supply Branch. ...` |
| PS summary / files / issues / invoices / philatelic balances | `POSTALSTAMP` | `ps_summary` / `ps_files` / `ps_issues` / `ps_invoices` / `ps_philatelic_balance` — `... permission to view <Postal Stamp Branch summary / ...> in Supply Branch. ...` |

Verified permission matrix (temp user `zz_ai_lookup_user`, E2E U0-U32):

| Modules granted | Result |
|---|---|
| none | every lookup denied with the matching tool name, `rows=0`, `verifiedSummary=true` source `Permission required`, 0 provider calls; no data leaked |
| `STOCKBALANCE` only | `stock balance` allowed (`showing 24 of 24 row(s)`); supply, PS and sale returns still denied |
| `SUPPLYSEARCH` only | `last supply` allowed (#54104); `Karachi` clarification allowed; draft supplies still denied (needs `DraftSearch`); stock balance allowed only once granted; sale returns still denied |
| `POSTALSTAMP` only | PS summary (962 files), pending PS files (10 of 25), PS issues (3-2026), PS invoices (`Ps.019/2026`), PS philatelic balances (latest 10 of 920) allowed; sale returns and draft supplies still denied |

The temp user's 8 lookup attempts made **0** provider calls (`mockCalls=8` total = the admin's 7 plain-chat calls + 1 Phase 4 indent-with-data call).

---

## 8. Zero-cost, read-only and security properties

- **No provider call, no tokens** for every Phase 7 lookup, including data replies, no-data, ambiguity, office-required, permission-denied and lookup-error replies (verified: `mockDelta=0` on every Phase 7 lookup test; total provider calls in the lookup E2E = 7 plain-chat turns + 1 Phase 4 `last_indent` with data = 8).
- **No SQL generated by AI:** only the existing parameterised DAL SELECT methods listed in section 4 run, with values derived deterministically from the message (digits, cleaned tokens, status codes, dates). No new SQL text was added for Phase 7. No `INSERT` / `UPDATE` / `DELETE` path exists in `AiLookupService`.
- **Read-only guarantee verified:** E2E R1/R2 compared all table counts and the `StockMaster` snapshot before and after all lookups — unchanged (only the temp user row was added and later removed).
- **No status change, no approve / issue:** approve and issue phrases are routed to plain chat by the guard; no approve/issue/status method is called anywhere in the lookup service.
- **No data leak on denial:** a denied lookup returns only the permission sentence and a source line with `Permission required`; no row counts or names are disclosed.
- **Secrets:** API keys never appear in lookup replies, HTML, JSON or logs (re-checked with sentinel dummy keys; C9/C10 and Z5).
- **Privacy:** lookups do not send the user's message to any provider (0 calls), so lookup questions never leave the server. Free-tier prompt/privacy wording on the chat page is unchanged. No paid fallback exists in the app.

---

## 9. Audit and chat logging

- **Tool audit** (Information, one line per lookup attempt, same format as Phase 4):

```
AI tool audit: user=Admin, tool=supply_last, outcome=ok, officeId=1, indentId=(null), rows=1, durationMs=..., timestampUtc=2026-12-28T...Z.
```

  - `tool`: `supply_drafts`, `supply_last`, `supply_list`, `supply_search`, `supply_lookup`, `stock_balance`, `sale_returns`, `ps_summary`, `ps_files`, `ps_issues`, `ps_invoices`, `ps_philatelic_balance`.
  - `outcome`: `ok`, `no_data`, `ambiguous`, `office_required`, `permission_denied`, `error`.
  - `officeId` is filled for office-scoped supply lookups (unique office only; null for ambiguous/all-offices), `indentId` is always `(null)` in Phase 7, `rows` is the number of displayed rows (or item count for supply detail), `0` for no-data/denied/ambiguous/clarification/office-required.
  - Phase 7 never emits `AI action audit:` lines (E2E A18), and the Phase 4 `last_indent` lookups keep their Phase 4 audit format (A17).
  - Audit lines never contain the user's message text (A16), remarks, SQL or API keys.
- **Unhandled lookup failures** are caught per tool: the exception is logged (`Read-only AI lookup <name> failed.`), audit `outcome=error`, and the user gets `The read-only <lookup> could not be completed right now. Please try again later, or open the <screen> in the app.` with source detail `Lookup failed`.
- **Chat log line** (existing Phase 3/4 branch): `AI chat by {User} via {Provider} answered by read-only tool {Tool}: outcome={Outcome}, latencyMs={LatencyMs}, historyMessages={HistoryCount}.`

---

## 10. Configuration

**No new settings.** `AI` and `AI:Chat` remain as in Phases 2-6; `appsettings.json` was not modified in Phase 7 (E2E Z5: SHA256 `600AA9803175FEFE47F419AD779B6E490AF58478CF5C6E7E746CD6AEE82343C5`). Constants in `AiLookupService` (`MaxListRows = 10`, `MaxStockRows = 25`) and `AiDataToolService` (`MaxAmbiguousOffices = 5`) are code constants. No new Azure App Settings and no schema changes are needed for Phase 7.

---

## 11. Verification results

- **Build:** `dotnet build --nologo -v q` → 0 errors (101 pre-existing warnings, none in the AI files).
- **Phase 7 E2E `e2e_ai_chat_lookup.ps1` - 128/128 PASS** (app on `http://127.0.0.1:5099`, local mock provider on port 5097 with sentinel dummy keys; LocalDB `SupplyDB`; temp user `zz_ai_lookup_user`; admin password hash restored; cleanup verified: UsersInfo 5 → 5, no `zz_` users, all table counts restored, `StockMaster` snapshot unchanged, `appsettings.json` hash unchanged):

| Area | Checks | Verified content |
|---|---|---|
| Page / assets | P1-P12 | Admin chat page 200; five badges (`Read-only indent lookup`, `Confirmed indent draft entry`, `Confirmed supply draft entry`, `Confirmed corrections & entries`); notice has read-only lookup wording and the never-approve/issue/status sentence; chips include stock balance and PS summary (+ stock in draft); no action card on a clean chat; embed layout; served JS has action-card reload/clear/scroll wiring; no API keys in page or JS |
| PS lookups | L01, L05-L10, L16-L17, L07 | `ps_summary` 5 counts (`962 file(s) · 25 pending file(s) · 920 issue(s) · 19 pending invoice(s)`, rows=5); pending PS files `10 of 25`; all PS files `10 of 962`; issues `10 of 920` (latest `3-2026`, `2026-12-27`); pending invoices `10 of 19` (`Ps.019/2026`, `2026-01-26`); philatelic balances `latest 10 of 920`; file id `1988` detail (`Ps.3-5/2026`); file no `Ps.3-5/2026` → `1 of 1`; all `mockDelta=0` |
| Stock / sale returns | L02-L04, L04b | `Public Postage Rs 10 ka stock balance batao` → 1 of 24 rows, source detail `Showing 1 of 24 row(s) - Public Postage, Rs. 10`; `stock balance dikhao` → 24 of 24; `sale returns dikhao` → `no_data` server-written 0-call reply `No sale returns were found between 2026-11-28 (28 Nov 2026) and 2026-12-28 (28 Dec 2026).` with `No matching records` verified source |
| Supply register | L11-L15b | drafts → `No draft supplies were found in the supply register.` (`no_data`, verified source); `last supply batao` → #62108 `P-0225/MPK-0011/26-27` (rows=3); Treasury Office Quetta → #54104 `P-0211/QTA-0007/26-27` (rows=2); `supply list dikhao` → `10 of 225`; unknown `Ps.001` → `no_data`; `P-0225/MPK-0011/26-27` → #62108, 3 items |
| Office partial names | L18-L24b | Karachi ambiguous (clarification, verified source), Karachi GPO → #35070, Karachi City GPO → #42087, Quetta ambiguous, Lahore ambiguous, `Atlantis Zorbistan` → `office_required` with verified source `Full office name needed` |
| Phase 4 boundary | L25-L27 | `Indent ka last supply` → Phase 4 clarification (0 calls); `Treasury Office Quetta ka last indent` → Phase 4 `last_indent` with data: 1 call, grounded reply kept (`verifiedSummary=false`), server fallback summary when the mock reply is ungrounded; `Karachi ka last indent` → Phase 4 ambiguous clarification (0 calls) |
| History rendering | H1-H13 | Server-written PS summary (not the mock reply), source lines for stock balance, sale returns no-data, PS files, PS summary, PS issues, PS invoices, PS philatelic balances, supply register ok (Quetta office), office-required (`Full office name needed`) and clarification (`More than one match - clarification needed`), all marked verified summary; no mock text leaked into any deterministic reply |
| Plain chat + guards | C1-C10 | `Indent kaise banayein?`, `Supply kya hai?`, `How to create a supply draft?` → plain chat (1 call each); `Supply entry approve karo`, `Indent approve karo`, `PS file issue karo`, `Commemorative issue approve karo` → plain chat, no action audit, no pending draft; provider calls = 7 plain chat + 1 Phase 4 = 8; no keys in log; Gemini key header sent only to the provider endpoint |
| Audit | A1-A18 | `ps_summary ok rows=5`; `stock_balance ok rows=1` and `rows=24`; `sale_returns no_data rows=0`; `ps_files ok (pending)`; `ps_issues ok rows=10`; `ps_invoices ok rows=10`; `ps_philatelic_balance ok rows=10`; `supply_drafts no_data rows=0`; `supply_last ok officeId=92`; `supply_list ok rows=10`; `supply_search no_data rows=0`; `supply_last ambiguous` (Karachi, rows=3); `supply_last office_required` (Atlantis); `supply_last ok officeId=1` (Karachi GPO); audit lines never contain message text; Phase 4 `last_indent` audited in Phase 4 format; no AI action audit lines from lookups/plain chat |
| Permissions | U0-U32 | See the permission matrix in section 7; temp user lookups made 0 provider calls; history shows the `Permission required` source line |
| Embed | E1-E2 | Embed session `stock_balance` lookup works with 0 provider calls; the embed page renders the reply with its source |
| Read-only / cleanup | R1-R2, Z1-Z5 | Table counts and `StockMaster` snapshot unchanged by lookups; UsersInfo 5 → 5; no `zz_` users; admin password hash restored; `appsettings.json` unchanged |

- **Baseline facts used by the E2E (test DB, restored after cleanup):** 962 PS files, 25 pending files, 920 issues, 19 pending invoices, 24 stock balance rows, 225 supplies; latest supply #62108 `P-0225/MPK-0011/26-27`; Treasury Officer QUETTA latest supply #54104; Karachi GPO #35070; Karachi City GPO #42087; PS file #1988 `Ps.3-5/2026`; latest issue `3-2026`.
- **Regressions after the final code state (Phase 8 included):** Phase 8 `e2e_ai_chat_actions.ps1` **160/160 PASS**; Phase 6 `e2e_ai_chat_supply.ps1` **113/113 PASS**; Phase 5 `e2e_ai_chat_entry.ps1` **77/77 PASS**; Phase 4 `e2e_ai_chat_tools.ps1` **67/67 PASS**; Phase 3 `e2e_ai_chat.ps1` **83/83 PASS**; Phase 2 `e2e_ai.ps1` **49/49 PASS**; floating widget smoke `smoke_fab.ps1` **15/15 PASS** (`RESULT pass=15 fail=0`). Phase 3 and Phase 4 E2E prompts were updated for the new base-prompt wording (`predefined read-only lookups`, `user must click Confirm to save it`); every other regression check passed unchanged.
- **Not verified:** (1) real-browser JavaScript behaviour (source line rendering was checked in server HTML only; no browser automation/Node available here). (2) The 30-minute expiry path is not relevant to Phase 7 (lookups are live queries with no stored draft). (3) Live provider extraction quality is not relevant to Phase 7 (0 provider calls); the single Phase 4 `last_indent` call was exercised with the mock provider (both grounded and ungrounded replies). (4) Large result pagination is not implemented - every list is capped and says `showing N of M`; only the specific filter patterns in section 4 are recognised, so unusual free-text filters fall through to plain chat or a broader list. (5) Concurrent lookups are read-only and were not load-tested.
- **LocalDB note:** the Azure SQL server `supplybranch-sql-pk01` was not reachable from this machine during testing; all E2E runs used the same app against LocalDB `SupplyDB` via the `ConnectionStrings__DefaultConnection` environment override (no `appsettings.json` change, no schema change).

---

## 12. Known limitations / next phases

- **Lists are capped** (10 rows for register/PS/sale-return lists, 25 for stock balance) and show `showing N of M`; there is no "next page" command yet - open the matching screen for the full list.
- **Filters are rule-based:** supply by number / office partial name / drafts / last / list; stock by category alias and denomination number; PS files by File ID, file no or status word; PS issues by issue no term; invoices by pending/all and invoice no; philatelic by optional File No token; sale returns by optional Return No. Everything else falls through to Phase 4 / plain chat.
- **Office partial names are matched, never guessed:** single-word city names remain ambiguous by design and ask for the full office name; the clarification shows at most 5 candidates plus `and N more offices`.
- **No approve / issue / status change / writes** exist in Phase 7; every lookup is a read-only SELECT through the existing DAL.
- **Free-tier privacy:** lookups make no provider call, so lookup messages stay on the server; plain chat and the Phase 4 `last_indent` phrasing still send the message to the free provider as described in Phases 2-4.
- **Deployment:** all AI phases are local until published to Azure (`supplybranch`). No new Azure App Settings are needed for Phase 7.
- **Next:** Phase 8 confirmed corrections and entries (see [Phase8-confirmed-actions.md](Phase8-confirmed-actions.md)).
