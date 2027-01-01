# AI Assistant - Phase 8: Explicitly Confirmed Corrections & Entries

**Status:** Completed and verified (build 0 errors; E2E `e2e_ai_chat_actions.ps1` **160/160 PASS**; regressions after the final code state: Phase 7 `e2e_ai_chat_lookup.ps1` **128/128 PASS**, Phase 6 `e2e_ai_chat_supply.ps1` **113/113 PASS**, Phase 5 `e2e_ai_chat_entry.ps1` **77/77 PASS**, Phase 4 `e2e_ai_chat_tools.ps1` **67/67 PASS**, Phase 3 `e2e_ai_chat.ps1` **83/83 PASS**, Phase 2 `e2e_ai.ps1` **49/49 PASS**, floating widget smoke `smoke_fab.ps1` **15/15 PASS**)
**Date:** 28 December 2026
**Depends on:** [Phase 5 - Confirmed Indent Draft Entry](Phase5-confirmed-data-entry.md), [Phase 6 - Confirmed Supply Draft Entry](Phase6-supply-draft-entry.md), [Phase 7 - Read-Only Lookups](Phase7-readonly-lookups.md)

---

## 1. What this phase delivers

- **A generic confirmation-gated action framework** (`AiActionService`, a `partial` class split by area) that lets the assistant prepare, show and - only after an explicit user Confirm click - save six kinds of Supply Branch changes that the rest of the app already supports on its normal screens:

| Action type | Action label | Confirm button | Permission (same as the screen) | Existing DAL call on Confirm |
|---|---|---|---|---|
| `indent_update` | Indent correction | `Confirm and save indent correction` | `IndentCorrection` | `IndentDAL.UpdateIndent(master, itemsTable)` |
| `stock_in` | Stock entry | `Confirm and add stock` | `StockIn` | `StockDAL.StockIn(categoryId, denomId, box, packet, sheet, stamp, remarks, userId)` |
| `stock_adjustment` | Stock adjustment | `Confirm and save stock adjustment` | `StockAdjustment` | `StockDAL.AdjustStock(categoryId, denomId, type, box, packet, sheet, stamp, reason)` |
| `ps_file_add` | PS file | `Confirm and add PS file` | `POSTALSTAMP` | `PSFileDAL.InsertFile(fileType, fileNo, subject, date, remark, status)` (auto-numbered types use `GenerateNewFileNumber()`) |
| `ps_file_update` | PS file update | `Confirm and update PS file` | `POSTALSTAMP` | `PSFileDAL.UpdateFile(fileId, fileType, fileNo, subject, remark)` |
| `ps_comm_add` | Commemorative issue | `Confirm and add commemorative issue` | `POSTALSTAMP` | `PSCommDAL.CreateIssue(PSCommAddInput)` (one transaction) |

- **Everything the user allowed, except approve / issue.** All six are allowed because the user explicitly permitted every AI action except approval / issuance: `DetectActionType` returns `null` for any message containing an approve word (`approve`, `approval`, `manzoor`, ...) or an issue verb aimed at supply / indent / invoice / draft, and those messages fall through to plain chat. The assistant has no approve, issue, delete or status-change method for supply, indent or invoice. The one status change that does happen is the existing **Add Comm Details** screen behaviour: saving a commemorative issue marks that pending PS file as Issued (`Status = 1`) inside the same `CreateIssue` transaction; this is disclosed on the confirm card and in the reply ("The assistant never approves, issues or changes any supply, indent or invoice status").
- **One provider extraction call per request, fields only.** `PrepareAsync` makes exactly one call (the user's message only, no chat history, `MaxOutputTokens = 700`, `Temperature = 0`) with a per-action extraction prompt that returns one JSON object. The model never picks the DAL method, never writes SQL, never computes totals, prices, pieces-per-sheet, issue numbers or file numbers - the app resolves and validates all of that deterministically from the database.
- **Deterministic validation with the same rules and messages as the matching screen:** unknown categories / denominations / file types / offices / indents, unreadable dates, non-integer or negative or zero quantities, length limits, missing mandatory fields, duplicate keys, already-processed indents, non-pending PS files, restricted PS file types, mixed Service Postage items, no-change updates - each stops with a specific server-written reply ending "nothing was saved" and an audit line.
- **One pending action per session, bound to the signed-in username**, kept server-side under `sb_ai_pending_action` for 30 minutes. A new valid draft replaces the old one; Clear chat, Cancel or expiry discards it. **Nothing is written to the database while a draft is pending** (verified: StockMaster, StockTransaction, StockAdjustment, FileIndex, IndentMaster/IndentDetail counts unchanged before Confirm in every action E2E).
- **Server-rendered action draft card** (`#aiActionDraftCard`, `data-action-type="<type>"`) with title, "**Nothing has been saved yet.**" line, every field and row (before → after emphasis for changed fields), the action-specific rule/permission note, and **Confirm / Cancel draft** POST forms (`/AIChat/ConfirmAction`, `/AIChat/CancelAction`, antiforgery token + hidden 32-hex `draftId`, both keep `?embed=1` in embed mode).
- **Fresh re-validation at Confirm** (user, expiry, draft id, permission, then every rule again against live data) before the existing DAL method runs. Success, stale, expired, cancelled, permission-denied and validation-failed outcomes remove the pending draft; `save_failed` keeps it pending so the user can retry or cancel.
- **Post/Redirect/Get** back to `/AIChat` (embed-aware) with the outcome appended as a server-written chat notice; saved changes carry a `Source` line such as `Source: Stock entry (confirmed by you) - Public Postage - Rs. 10/- - added Sheet 5 (verified summary)`.
- **Audit + chat/controller logs:** `AI action audit: user=..., action={type}_draft|_confirm|_cancel, outcome=..., ref=..., rows=..., durationMs=..., timestampUtc=...` and separate chat / confirmation / cancellation log lines. Message text, remarks, reasons, SQL and API keys are never logged.
- **UI update:** new badge **"Confirmed corrections & entries"**, new notice / empty-state / help sentences, new chip **`Stock in draft (confirm first)`** (`data-prompt="Stock in karo: Service Postage Rs 10, sheet 5, remarks stock received"`), action-draft reload/clear/scroll wiring in `ai-chat.js`, and amber emphasis for changed values on the card (`.ai-draft-fields .ai-draft-field-emphasis dd { color: #b45309; }`). All Phase 2-7 strings and chips are preserved.

---

## 2. Architecture and flow

```
POST /AIChat/Send
  ↓
AiChatService.SendAsync
  ├─ auth / empty / length / not_configured checks (Phase 3)
  ├─ AiChatRateLimiter.TryConsume (local per-minute / per-day limit)
  ├─ AiActionService.DetectActionType(message)            ← Phase 8 FIRST
  │     ├─ null → Phase 6 supply draft → Phase 5 indent draft → Phase 7/4 lookups → plain chat
  │     └─ actionType → HandleActionAsync → AiActionService.PrepareAsync
  │            ├─ unknown action → error reply, no call
  │            ├─ permission missing → deterministic refusal, 0 calls, audit {type}_draft / permission_denied
  │            ├─ provider.GenerateAsync(extraction prompt, 1 user message, 700 tokens, temp 0)
  │            │     ├─ exception → audit provider_error, "could not be prepared right now. Nothing was saved."
  │            │     └─ provider failure (500/429/timeout/...) → standard Phase 3 failure turn (not stored), audit provider_failed
  │            ├─ reply is not a JSON object → audit extraction_failed, per-action guidance reply
  │            ├─ PrepareFromExtracted → PrepareIndentUpdate / PrepareStockIn / PrepareStockAdjustment /
  │            │     PreparePsFileAdd / PreparePsFileUpdate / PreparePsCommAdd (deterministic, live DB lookups)
  │            │     └─ validation failure → audit {outcome}, deterministic reply, no draft
  │            ├─ session.SetString("sb_ai_pending_action", draft JSON); pendingActionDraft = true
  │            │     reply = "<Action label> draft is ready for your review (<Provider>). Nothing has been saved yet." ...
  │            │     audit {type}_draft / draft_ready, rows = table rows (3 for stock, 1 when no table, item count for indent)
  │            └─ action-specific error → audit error, "<...> draft could not be prepared right now. Nothing was saved. ..."
  ↓
GET /AIChat → server renders #aiActionDraftCard only for the signed-in user's non-expired pending action
  ├─ POST /AIChat/ConfirmAction  (antiforgery + draftId) → ConfirmPendingAction
  │     none / expired / stale / permission_denied / validation_failed (removes draft)
  │     save_failed (keeps draft) / ok (removes draft, notice + source, audit ok with ref/rows)
  └─ POST /AIChat/CancelAction   (antiforgery + draftId) → CancelPendingAction
        none / stale (draft kept) / cancelled (draft removed, notice)
```

| File | Purpose |
|---|---|
| `Services/AI/AiActionModels.cs` | `AiActionField`, `AiActionTable`, `AiPendingAction`, `AiActionOutcome`, `AiActionConfirmResult` |
| `Services/AI/AiActionService.cs` | Trigger/detection regexes (`DetectActionType`), permissions, `PrepareAsync`, pending-action session read/expiry/clear, `ConfirmPendingAction`, `CancelPendingAction`, draft reply, audit, shared parsing/formatting helpers, private result types |
| `Services/AI/AiActionService.Prompts.cs` | Six extraction prompts, prompt selector, permission-denied replies, extraction guidance replies, draft-failed replies, save-failed reply |
| `Services/AI/AiActionService.IndentStock.cs` | `PrepareIndentUpdate` / `ConfirmIndentUpdate`, `PrepareStockIn` / `ConfirmStockIn`, `PrepareStockAdjustment` / `ConfirmStockAdjustment`, stock resolve helpers, payload classes, constants |
| `Services/AI/AiActionService.PsFile.cs` | `PreparePsFileAdd` / `ConfirmPsFileAdd`, `PreparePsFileUpdate` / `ConfirmPsFileUpdate`, PS file type resolution / aliases / name helpers |
| `Services/AI/AiActionService.PsComm.cs` | `PreparePsCommAdd` / `ConfirmPsCommAdd`, `ValidatePsCommValues` (legacy messages), loose numeric readers, `PsFileTypeLabel` |
| `Services/AI/AiChatService.cs` | Phase 8 routing first in `SendAsync`, `HandleActionAsync`, JSON flag plumbing, `Clear()` removes the pending action, system prompt updated |
| `Services/AI/AiChatModels.cs` | `AiChatTurnResult.PendingActionDraft` |
| `Models/AiChatViewModel.cs` | `PendingAction` |
| `Controllers/AIChatController.cs` | `Index` loads `PendingAction = _actions.GetPendingAction()`; `Send` JSON adds `pendingActionDraft`; new `[HttpPost][ValidateAntiForgeryToken] ConfirmAction` / `CancelAction` (PRG redirect, embed-aware) with controller log lines; Clear log wording |
| `Views/AIChat/Index.cshtml` | `#aiActionDraftCard` markup/forms, badge, notice, empty state, help, chip |
| `wwwroot/js/ai-chat.js` | Reloads when `data.pendingActionDraft === true`; Clear removes `#aiActionDraftCard`; scrolls to the pending card; never posts Confirm/Cancel itself |
| `wwwroot/css/site.css` | Amber emphasis for changed draft values (existing `.ai-draft-*` card styles reused) |
| `Program.cs` | DI: `AddScoped<AiActionService>()` after `AddScoped<AiLookupService>()`, before `AddScoped<AiChatService>()` |
| `appsettings.json` | **Unchanged** - no new settings |

Existing DAL code is reused without modification: `IndentDAL.GetCategories`, `GetIndentHeader`, `GetIndentDetails`, `HasSupplyRecords`, `Exists`, `GetIndentIDByNo`, `SearchIndent`, `UpdateIndent`; `StockDAL.GetCategories`, `GetDenominationsByCategory`, `GetStockMasterRow`, `StockIn`, `AdjustStock`; `PSFileDAL.GetFileTypes`, `FileTypeExists`, `GenerateNewFileNumber`, `InsertFile`, `GetFileList`, `SearchFiles`, `GetFileById`, `UpdateFile`; `PSCommDAL.GetPendingFile`, `GetPendingFiles`, `GetNextIssueNumber`, `CreateIssue`; `OfficeDAL` / `PermissionService` / `CurrentUserService` as before. No new SQL text and no schema change were added for Phase 8.

---

## 3. Trigger, priority and routing

Order inside `AiChatService.SendAsync`: `not_configured` → local limiter → **Phase 8 `DetectActionType`** → Phase 6 supply draft → Phase 5 indent draft → Phase 7 then Phase 4 lookups → plain chat. Phase 8 runs first because its messages contain update/add/entry words that could otherwise look like a Phase 5/6 draft or a Phase 7 lookup.

`AiActionService.DetectActionType(message)` returns `null` immediately when the message matches **any** of:

- **Approve:** `\b(approve|approves|approved|approving|approval|manzoor|manzoori)\b`
- **Issue verb:** `issue kar/karo/kardo/kro/karein/karna/do/dein/de/dijiye/this/that/the/it/supply/supplies/indent/indents/invoice/invoices/draft/drafts/all/pending`, or `(supply|supplies|indent|indents|invoice|invoices|draft|drafts)` within 25 characters before `issue`, or `issue supply/supplies/indent/indents/invoice/invoices/draft/drafts`
- **How-to / definition:** `kaise`, `kesay`, `kese`, `how to/do/can/does`, `explain`, `explanation`, `difference(s)`, `define`, `definition`, `meaning`, `matlab`, `versus`, `vs`, `what is/are`, `kya hai/hain`, `tarika`, `tareeqa`, `method`, `steps`, `process`

Otherwise, in this order (first match wins):

| # | Action | Detection rule |
|---|---|---|
| 1 | `ps_comm_add` | word `issue` **and** a commemorative context word (`comm issue`, `comm stamp`, `commemorative`, `souvenir`, `ps issue`, `postal stamp`, `stamp issue`, `issue no`, `date of issue`, `stamp price`, `fdc`, `leaflet`, `postmark`) **and** an add verb (`add`, `create`, `save`, `enter`, `new`, `naya/nayi/naye`, `banayein/banayen/banao/bana do`, `entry`, `darj`, `likh do`, `record`) **and not** a strong PS-file phrase (`ps file(s)`, `file index`, `file type`, `file subject`, `postal stamp branch files`) |
| 2 | `ps_file_update` | PS-file context (`ps file(s)`, `ps branch`, `postal stamp`, `stamp branch`, `commemorative files`, `souvenir files`, `file index`, `file type`, `file subject`, or `ps` within 25 chars before `file(s)`) **and** word `file(s)` **and** an update verb (`update`, `edit`, `correct`, `correction`, `modify`, `change`, `tabdeel`, `badlo`, `badal`, `badal do`, `sudhaar`, `theek kar`, `theek karo`) |
| 3 | `ps_file_add` | same PS-file context **and** word `file(s)` **and** an add verb (as in rule 1) |
| 4 | `stock_adjustment` | `stock` / `اسٹاک` **and** (`adjust`/`adjustment` within 30 chars of `stock`, or `stock` within 30 chars before `adjust`, `adjustment`, `kam`, `less`, `minus`, `deduct`, `deduction`, `reduce`, `decrease`, `ghata`, `ghatana`, `nikal`, `nikalo`, `remove`, `wapas`) |
| 5 | `stock_in` | `stock` / `اسٹاک` **and** (`stock in/add/entry/enter/receive/received/jama/plus`, or `stock` within 30 chars before `add`, `enter`, `jama`, `daal`, `daal do`, `barhao`, `barha do`, `increase`, `plus`, or one of those verbs within 25 chars before `stock`) |
| 6 | `indent_update` | word `indent(s)` / `انڈینٹ` **and** (a strong update word `update`, `edit`, `correct`, `correction`, `modify`, `change`, `tabdeel`, `badlo`, `badal`, `badal do`, `sudhaar`, `theek kar`, `theek karo`, `replace`, `remove`; **or** an indent reference `indent no/number/#/id`, `is/this/that/us/existing/purana/pichla/previous indent`, `indent ko/mein/me/ki/ka`, **and** an item-change / add phrase (`item(s) add/remove/change/badal/update/replace`, `add an item`, `remove an item`, `denomination add/change/remove`, `add`, `daal`, `daal do`, `barha`, `include`) **and not** a create word (`naya/nayi/naye`, `new`, `create`, `banayein/banayen/banao/bana do`) - new indents stay in Phase 5) |

Verified routing examples:

| Message | Route |
|---|---|
| `Stock in karo: Service Postage Rs 10, sheet 5` | `stock_in` (1 extraction call, draft) |
| `Stock adjust karo: Public Postage Rs 10 LESS 2 sheets, reason damage` | `stock_adjustment` |
| `PS file add karo: type Commemorative, subject act auto file, remark act auto remark` | `ps_file_add` |
| `PS file update karo: file no Ps.3-95/2097, subject Act update new subject, remark updated remark` | `ps_file_update` |
| `Commemorative issue add karo: file no Ps.3-99/2099` | `ps_comm_add` |
| `Indent correction karo: indent no ZZ/AI/ACT/CORR/001` | `indent_update` |
| `Supply entry approve karo`, `Indent approve karo`, `Supply issue karo`, `PS file issue karo`, `Commemorative issue approve karo`, `Stock entry approve karo`, `Indent update approve karo` | Plain chat (1 provider call each, no draft, no action audit) - E2E AP1-AP7 |
| Phase 5 new-indent, Phase 6 supply-draft, Phase 7 lookup, Phase 4 indent-lookup and plain-chat messages | Unchanged routes - E2E LR1-LR3 |

---

## 4. Extraction prompts and JSON schemas

Every prompt is a `public const string` in `AiActionService.Prompts.cs`; `{TODAY}` is replaced with the server date `yyyy-MM-dd` before the call. All prompts begin by stating that the user writes in English, Urdu or Roman Urdu, that nothing is saved, and that the model must reply with **one JSON object only, no Markdown, no code fences, no explanation**; they instruct the model to copy values exactly, never invent values, use `""` or `0` when not stated, and use `{TODAY}` for "today / aaj".

| Action | Schema requested from the model |
|---|---|
| `indent_update` | `{"indentId":"<numeric indent id only if written, else empty>","indentNo":"<existing indent number written, else empty>","office":"<NEW office name only if changing, else empty>","indentDate":"<NEW indent date YYYY-MM-DD only if changing, else empty>","remarks":"<new remarks text or empty>","remarksSpecified":false,"items":[{"category":"<category name>","denomination":"<rupee amount>","sheets":0,"pieces":0}],"itemsSpecified":false}` - `items` is the **complete** corrected list; `piecesPerSheet` is never extracted (read from DB); if items are not stated the existing items are kept |
| `stock_in` | `{"category":"<stock category name>","denomination":"<rupee amount>","boxQty":0,"packetQty":0,"sheetQty":0,"stampQty":0,"remarks":"<remarks or empty>"}` - map sheet(s)→`sheetQty`, packet(s)→`packetQty`, box(es)→`boxQty`, stamp(s)/loose/piece(s)→`stampQty`; never put one number in two fields |
| `stock_adjustment` | `{"category":"...","denomination":"...","adjustType":"<ADD or LESS>","boxQty":0,"packetQty":0,"sheetQty":0,"stampQty":0,"reason":"<reason or empty>"}` - `LESS` when the user wants to remove/decrease/deduct/reduce (`less`, `minus`, `kam`, `ghata`, `nikal`, `deduct`, `reduce`), `ADD` to increase, empty when unclear |
| `ps_file_add` | `{"fileType":"<file type name or number>","fileNo":"<file number only for General or Other, else empty>","fileSubject":"<subject or empty>","dateOfCreation":"<YYYY-MM-DD or empty>","remark":"<remark or empty>"}` - types 1-4 get an auto number so `fileNo` must be empty for them |
| `ps_file_update` | `{"lookupFileId":"<numeric file id only if written>","lookupFileNo":"<existing file number written to identify the file>","newFileType":"<new type only if changing>","newFileNo":"<new file number only if changing>","fileSubject":"<complete new subject if given>","subjectSpecified":false,"remark":"<new remark>","remarkSpecified":false}` - `remarkSpecified` true with `remark:""` clears the remark |
| `ps_comm_add` | `{"fileId":"<numeric file id only if written>","fileNo":"<pending file number written>","dateOfIssue":"<YYYY-MM-DD or empty>","stampPrice":0,"souvenirPrice":0,"fdcPrice":0,"leafletPrice":0,"postmarkPrice":0,"stampDesignNo":0,"souvenirDesignNo":0,"stampQty":0,"souvenirQty":0,"fdcQty":0,"stampFCQty":0,"leafletQty":0,"postmarkQty":0,"remarks":""}` |

`TryParseJsonObject` tolerates a surrounding Markdown fence and leading/trailing prose by extracting the first `{` to the last `}`; if no JSON object can be parsed the request ends with the per-action guidance reply (never a draft), e.g. for `stock_in`: `I could not prepare a stock entry from that message, and nothing was saved. Please send your request in one message - for example: "Stock in karo: Service Postage Rs 10, sheet 5, remarks stock received".` (E2E PF2). The extraction prompts never carry the chat history; only the current message is sent.

---

## 5. Per-action preparation, validation and save semantics

All outcomes below were exercised in E2E `e2e_ai_chat_actions.ps1`; the reply texts quoted are the server-written replies observed in the E2E log.

### 5.1 Indent correction (`indent_update`)

**Preparation**

- **Find the indent:** `indentId` from the message (digits only) → `GetIndentHeader`; else `indentNo` → exact `GetIndentIDByNo`, else `SearchIndent` (single match taken; several → list of up to 5 with `Indent No`, `Indent ID`, `Office`, `Date` + `…and N more indents.` + `Nothing was saved.`; none → not found); else the remembered indent from the last indent lookup in the session (`GetRememberedIndent`, Phase 4/5 context); else `indent_required`: `Which existing indent should I correct? Write the Indent No (or Indent ID), or first look up the indent in this chat ... Nothing was saved.`
- **Refusals:** indent not found (`not_found`); `HasSupplyRecords` → `has_supply`: `Supply has already been processed for this indent, so it cannot be modified. Nothing was saved. Use the Indent correction screen only for indents with no supply.` (E2E IU5).
- **Header fields:** unchanged fields keep the existing values; `office` is resolved with `ResolveOfficeName` (ambiguous → clarification list + `Nothing was saved.`; unknown → `No office was found matching that name. ... or leave the office unchanged. Nothing was saved.`; unique → OfficeID; E2E IU7-IU8); `indentDate` accepts the shared date formats, year 2000-2100 (`Indent Date must be a valid date (year 2000 to 2100).`); `Indent No` required, max 500 chars, must be unique (`Indent No 'X' already exists.`); remarks max 500 chars (default: existing remarks).
- **Items:**
  - `itemsSpecified = false` → the existing `GetIndentDetails` rows are kept unchanged and shown on the card ("N existing item(s) kept unchanged").
  - `itemsSpecified = true` → `items` is validated as the **complete replacement list**: whole-number non-negative sheets/pieces ≤ 1,000,000; category resolved by DB name or alias (Public Postage, Service Postage, Acknowledgment Due Card, Inland Envelopes, Post Card; unknown → `Item N: category "X" is not recognised. ...`); denomination resolved from that category's options; `PiecesPerSheet` read from the DB and `TotalPieces = sheets × pps + pieces` computed by the app; total must be > 0; duplicate category+denomination rejected; max 20 items; empty list → `Add at least one item to the indent.`; Service Postage mixed with any other category → `Service Postage cannot be mixed with other categories in one indent. Keep Service Postage items alone, or remove them.` (E2E IU9-IU9d).
- **Draft card:** Indent ID, Indent No / Office / Indent Date / Remarks (`old -> new` when changed, emphasized), Items line (`N item(s) - the full list from your message replaces the current items` or `N existing item(s) kept unchanged`), and the item table (Category, Denomination, Sheets, Loose pieces, Pieces per sheet, Total pieces). Warning: normal Indent correction rules, `Indent Correction` permission, header updated and item list replaced with the rows shown, **indent status is not changed**, total pieces stated, assistant never approves/issues/changes status. `rows` in the draft audit = item count.

**Confirm (`ConfirmIndentUpdate`)**

- Re-checks the payload, date (2000-2100), header existence, `HasSupplyRecords`, Indent No/office, uniqueness (`Exists`), office existence via `OfficeDAL`, remarks length, and every item (category exists, denomination exists and **pieces per sheet unchanged**, total valid, 1..20 items, no Service Postage mix). Any failure → validation-failed reply `Indent correction NOT saved. <reason>` and the draft is removed.
- Calls the existing `IndentDAL.UpdateIndent(IndentMasterModel, itemsTable)`; `false` or exception → `save_failed` (`The indent correction could not be saved right now. Nothing was saved. Your draft is still pending ...`).
- **What is saved:** `IndentMaster` header fields (IndentNo, IndentDate, OfficeID, Remarks) and the `IndentDetail` rows are updated by `UpdateIndent`; **IndentStatus is not touched**. E2E IU13: header-only correction (date `2026-12-21`, remarks `act corrected remarks`) saved, `IndentStatus` stayed 5, details unchanged (`... | 5 | 5` snapshot). E2E IU17: items replaced by one row `2 | 132 | 3 | 0 | 168 | 504` (Service Postage Rs 20, 3 sheets, 168 pieces/sheet, total 504), old 2 rows removed, status stayed 5. E2E IU19: office `Karachi GPO` resolved to OfficeID 15, remarks updated, status stayed 5.
- Success reply: `Indent corrected successfully (confirmed by you).` + Indent ID / Indent No / Office / Indent Date / Remarks / Items list with Sheets, Loose pieces, Pieces per sheet, Total pieces + `Total pieces (all items): N` + same-rules sentence ("The indent status was not changed, and the assistant did not approve, issue or change any status.") + `Open Indent: /Indent/Details/<id>`. Source label `Indent correction (confirmed by you)`.

### 5.2 Stock In (`stock_in`)

**Preparation**

- `TryResolveStock` resolves the category by DB name or alias (Public Postage, Service Postage, Acknowledgment Due Card, Inland Envelopes, Post Card) and the denomination from `StockDAL.GetDenominationsByCategory(categoryId)` (matched by numeric value, decimal comma/dot tolerated). Unknown category → `Stock entry not prepared and nothing was saved. Category "X" is not in the stock register. Available stock categories: ...`; unknown denomination → `... Denomination Rs. 999 is not in the stock register for Public Postage. Available denominations: ...` (E2E V1-V2, V9).
- Quantities must be whole numbers, non-negative (`Quantities cannot be negative.`), at least one > 0 (`Enter at least one quantity to add to stock.`), each ≤ 1,000,000; remarks max 500 chars (`Remarks cannot exceed 500 characters.`) (E2E V3-V5). Remarks/reason are normalised (CRLF → LF, control characters except newline removed, trimmed).
- Looks up the current `StockMaster` row by category + denomination (`GetStockMasterRow`; no row yet is treated as 0/0/0/0 for the preview).
- **Draft card:** Category, Denomination, `Add to stock: Box b, Packet p, Sheet s, Stamp st` (emphasized), Remarks (`(none)` when empty); table `Box | Packet | Sheet | Stamp` with rows `Current stock`, `Add (stock in)`, `After save`. Warning: normal Stock In rules, needs `Stock In` permission, stock added exactly as shown, the existing Stock In routine records the StockTransaction history, the assistant does not approve or issue any supply or indent. `rows` = 3 (table rows).

**Confirm (`ConfirmStockIn`)**

- Re-validates quantities, remarks, category and denomination from fresh `GetCategories` / `GetDenominationsByCategory`; reads `before` stock; calls `StockDAL.StockIn(categoryId, denominationId, box, packet, sheet, stamp, remarks, _currentUser.UserId)`; reads the row back for `New stock`. Failure/exception → `save_failed`, draft stays pending.
- **What is saved:** the existing `StockDAL.StockIn` updates `StockMaster` and inserts the `StockTransaction` history row(s) exactly as the Stock In screen does.
- E2E SI6-SI9: Public Postage Rs 10, sheet 5 on StockID 5005 `0/1/11/0` → `0/1/16/0` and **1** new `StockTransaction` row; notice `Stock added successfully (confirmed by you).` with Category, Denomination, `Added: Box 0, Packet 0, Sheet 5, Stamp 0`, `Previous stock`, `New stock`, Remarks, same-rules sentence, `Open Stock Balance: /Stock/Balance`; history source `Stock entry (confirmed by you)`. Re-confirming the consumed draft → `There is no pending action draft to confirm. Nothing was saved.` and DB unchanged.

### 5.3 Stock Adjustment (`stock_adjustment`)

**Preparation**

- Same category/denomination resolution (E2E V9), `adjustType` must be `ADD` or `LESS` (`Select whether to add or remove stock (ADD or LESS).`; E2E V6), quantities whole numbers, non-negative, at least one > 0 (`Enter at least one quantity to adjust.`; V7), each ≤ 1,000,000, reason max 250 chars (`Reason cannot exceed 250 characters.`; V8). A `StockMaster` row must already exist (`No stock record exists for this category and denomination.`).
- Preview computes `After save` with `ADD = current + qty` and `LESS = max(0, current − qty)` - so the card clamps at 0 (E2E AJ6-AJ7: LESS 20 boxes on a row with 16 boxes previews `After save` Box 0).
- **Draft card:** Category, Denomination, `Adjustment: ADD (increase stock)` or `LESS (decrease stock, never below 0)` (emphasized), `Add`/`Remove` qty line (emphasized), Reason (`(none)` when empty); table `Box | Packet | Sheet | Stamp` with `Current stock`, `Adjust (ADD/LESS)`, `After save`. Warning: normal Stock adjustment rules, needs `Stock Adjustment` permission, quantities added/removed exactly as shown, LESS never goes below zero. `rows` = 3.

**Confirm (`ConfirmStockAdjustment`)**

- Re-validates type, quantities, reason, category, denomination and existing stock row; calls `StockDAL.AdjustStock(categoryId, denominationId, type, box, packet, sheet, stamp, reason)`; reads the row back. `AdjustStock` itself clamps at 0 on `LESS`. Failure/exception → `save_failed`, draft stays pending.
- E2E AJ4-AJ10: Public Postage Rs 10 StockID 5005 `0/1/16/0` LESS 3 sheets (`act damage`) → `0/1/13/0` and 1 `StockAdjustment` row recorded (`1:10:LESS:3:act damage` snapshot); Service Postage Rs 10 StockID 3015 `16/0/0/0` LESS 20 boxes → `0/0/0/0` (never below 0); then ADD 2 boxes → `2/0/0/0`. Notice `Stock adjusted successfully (confirmed by you).` with Category, Denomination, `Adjustment: LESS (decrease)` / `ADD (increase)`, `Removed:`/`Added:`, `Previous stock`, `New stock`, Reason, same-rules sentence, `Open Stock Balance: /Stock/Balance`; source label `Stock adjustment (confirmed by you)`.

### 5.4 PS file add (`ps_file_add`)

**Preparation**

- File Type resolved from the `FileType` table by id or name/alias (Commemorative, Commemorative with Souvenir, Special, Souvenir, General, Other). Invalid/empty → `PS file draft not prepared and nothing was saved. Please select a valid File Type: ...` (E2E FA1).
- **Auto-numbered types 1-4** (`PostalStampLegacy.IsAutoNumberedType`): File No is generated with `PSFileDAL.GenerateNewFileNumber()` for the preview and the card says `<no> (generated; the next number is taken again when you confirm)`; any `fileNo` from the model is ignored (E2E FA5-FA8). **General / Other (5, 6):** the user's File No is required (`Please give the File Number for General or Other file types.`; FA2), max 150 chars.
- File Subject required, max 255 chars (FA3); Date of Creation default today, else valid date year 1900-2100 (`Date of Creation must be a valid date (year 1900 to 2100).`; FA4); Remark max 255 chars. Status is derived by `PostalStampLegacy.StatusForType(fileType)` - Pending (2) for types 1-4, Not relating to CommFile (3) for General/Other.
- **Draft card:** File Type `Name (#id)`, File No (generated note or user value, emphasized), File Subject (emphasized), Date of Creation, Status, Remark (`(none)` when empty). Warning: normal File Index Add rules, needs `POSTALSTAMP`, types 1-4 get the next auto-generated `Ps.3-n/yyyy` and status Pending, General/Other keep the given File Number and status Not relating to CommFile, the assistant never approves/issues/changes any supply, indent or invoice status. No table; `rows` = 1.

**Confirm (`ConfirmPsFileAdd`)**

- Re-validates File Type existence, subject, remark, date; recomputes a **fresh** auto number at save time for types 1-4 (or re-checks the General/Other file no); derives status again; calls `PSFileDAL.InsertFile(fileType, fileNo, subject, dateOfCreation, remark, status)`; reads the new file id back from `GetFileList()` by File No for the reply and audit ref. Failure/exception → `save_failed`, draft stays pending.
- E2E FA8: Commemorative with extraction `IGNORED-NO` → saved row `2013 | Ps.3-01/2026 | type 1 | status 2 | Act auto file | act auto remark`; notice `PS file added successfully (confirmed by you).` with File ID / File No / File Type / File Subject / Date of Creation / Status / Remark, same-rules sentence, `Open File Index: /PSFile/Correction`; source `PS file added (confirmed by you)`. E2E FA11: General with user file no `ZZ/AI/ACT/F1` → `FileType 5, Status 3`, subject saved.

### 5.5 PS file update (`ps_file_update`)

**Preparation**

- **Find the file:** `lookupFileId` → `GetFileById` (unknown → `No PS file was found with File ID #N. Nothing was saved. ...`; IU-style `not_found`, E2E FU4) or `lookupFileNo` → `SearchFiles(lookupFileNo, null)`: exact case-insensitive File No match preferred, otherwise partial matches; none → `No PS file was found matching "X". Nothing was saved. Write the full file number (for example "Ps.3-5/2026") or the File ID.` (FU2); several → list of up to 6 (`File ID`, `File No`, `Type`, `Status`, `Subject`) + `…and N more files.` + `Nothing was saved.` (FU3); neither id nor no → `file_required`: `Which PS file should I update? Write the file number (for example "Ps.3-5/2026") or the File ID. Nothing was saved.` (FU1).
- **FileType normalisation fix:** `SearchFiles` returns the FileType **name** while `GetFileById` returns the numeric `FileIndex.FileType`; after choosing the single match by file number the service re-reads the row with `lookupId = ToInt(chosen[0]["Id"]); existing = _fileDal.GetFileById(lookupId) ?? chosen[0];` so the restricted-type check always uses the numeric type. (This fixed the restricted auto-numbered check during E2E; FU6-FU9 pass with it.)
- **Restricted types 1-4** (Commemorative, Commemorative with Souvenir, Special, Souvenir): File No and File Type **stay unchanged** - attempted changes are ignored exactly like the File correction screen; the card adds a `Note` line explaining this. **General / Other (5, 6)** may change File Type (validated against the FileType table) and File No (non-empty, max 150 chars).
- File Subject (new value when `subjectSpecified`, else existing) required, max 255 chars; Remark (new value when `remarkSpecified`, else existing) max 255 chars; at least one of File Type / File No / File Subject / Remark must actually change (`No change was found in your message. Tell me what to change (subject, remark or File Number).`; FU5).
- **Draft card:** File ID, File No (`old -> new` when changed), File Type (`old -> new` when changed), File Subject (`old -> new`), Remark (`old -> new` / `(none)`), `Date of Creation: <date> (kept unchanged)` (or `(not set; kept unchanged)`), optional `Note` for restricted types. Warning: normal File correction rules, needs `POSTALSTAMP`, only the fields shown are updated, Date of Creation, Status and the File Index Id stay unchanged, assistant never approves/issues/changes status. No table; `rows` = 1.

**Confirm (`ConfirmPsFileUpdate`)**

- Fresh `GetFileById` (missing → `PS file update NOT saved. This file no longer exists. Please ask again.`), recomputes `restricted` from the live numeric type, re-validates type / file no / subject / remark, calls `PSFileDAL.UpdateFile(fileId, fileTypeToSave, fileNoToSave, subject, remark)`. Failure/exception → `save_failed`, draft stays pending.
- E2E FU9: restricted Commemorative `F1` `Ps.3-95/2097` (type 1, status 2) with attempted `new type General`, `new file no ZZ/HACK/1`, new subject + remark → saved `Ps.3-95/2097 | 1 | Act update new subject | updated remark | 2` - FileNo, FileType, Status unchanged. E2E FU12: non-restricted General `F2` → Other + new file no `ZZ/AI/ACT/GEN/002` + new subject, remark kept → `ZZ/AI/ACT/GEN/002 | 6 | Act general updated | gen remark`. Notice `PS file updated successfully (confirmed by you).` with File ID / File No / File Type / File Subject / Remark / `Status: <name> (unchanged)` / same-rules sentence / `Open File Index: /PSFile/Correction`; source `PS file updated (confirmed by you)`.

### 5.6 Commemorative issue add (`ps_comm_add`)

**Preparation**

- **Find the pending PS file:** `fileId` → `PSCommDAL.GetPendingFile(id)`; `fileNo` → `PSCommDAL.GetPendingFiles()` filtered by exact (preferred) then partial case-insensitive File No. Neither → `file_required`: `Which pending PS file is this commemorative issue for? Write the File No (for example "Ps.3-6/2026") or the File ID. Ask me for "pending PS files" if you want the list. Nothing was saved.` (CM1). No pending file with that id/no (already issued, wrong type or unknown) → `not_found`: `No pending PS file was found matching "X". Only files with File Type Commemorative, Commemorative with Souvenir, Special or Souvenir and status Pending can get a new issue. ... Nothing was saved.` (CM2, CM13). Several partial matches → list up to 6 (`File ID`, `File No`, `Type`, `Subject`) + `Nothing was saved.` (CM3). Only `GetPendingFiles` rows (eligible types 1-4, status Pending) are used.
- **Fields:** `dateOfIssue` required and valid, year 1900-2100 (`Please select a valid Date of Issue (YYYY-MM-DD).`; CM4). Numeric fields accept JSON numbers or numeric strings; prices may be decimals, design numbers and quantities must be whole numbers (else `Prices, design numbers and quantities must be numbers.`). Souvenir price / design no / qty are **zeroed for file types other than 2 and 4** and the card shows `Not applicable (zeroed for this File Type)` (E2E CM8-CM9: type 1 draft with souvenir values 99 / 3 / 5 shows them zeroed).
- **Legacy mandatory rules** (`ValidatePsCommValues`, exact Add Comm Details messages, in this order): `Stamp Price and Design Number are mandatory.` (stamp price ≤ 0 or stamp design no ≤ 0); `Free of Cast Stamp and Stamp Printing Qty are mandatory!` (free-of-cost qty ≤ 0 or printing qty ≤ 0); `FDC and Leaflet details are mandatory!` (FDC or leaflet price ≤ 0 or qty ≤ 0); `Souvenir Price and Design NO are mandatory for this File Type!` (file type 2 with souvenir price ≤ 0 or souvenir design no ≤ 0). Ranges: prices 0..10000, design numbers 0..255, quantities 0..1,000,000, remarks max 1000 chars (E2E CM4-CM7).
- **Issue No preview:** `PSCommDAL.GetNextIssueNumber(dateOfIssue.Year)` (`"{count+1}-{year}"`); the card shows `Issue No (preview): 1-2099 (next number for 2099; computed again when you confirm)` (CM9).
- **Draft card:** Pending File `#id - FileNo - Type`, Issue No (preview), Date of Issue (emphasized), Stamp Price / Stamp Design No / Stamp Printing Qty / Free of Cost Stamp Qty (emphasized), FDC Price + Qty, Leaflet Price + Qty, Postmark Price + Qty, Souvenir Price / Design No / Qty (value or `Not applicable (zeroed for this File Type)`), Remarks (`(none)` when empty). Warning: normal Comm Details Add screen rules, needs `POSTALSTAMP`; **it inserts the issue into CommStamp, Design, StockPrice, StockPhilQuantity and StampImage and marks this pending PS file as Issued (Status = 1) in one transaction - exactly like the Add Comm Details screen**; the Issue No is computed again at save time; the assistant never approves, issues or changes any supply, indent or invoice status. No table; `rows` = 1.

**Confirm (`ConfirmPsCommAdd`)**

- Re-validates the date, freshly loads the pending file with `GetPendingFile` (no longer pending → `Commemorative issue NOT saved. This file is no longer pending (it may already have an issue or its status changed). Please ask again or use the Add Comm Details screen.`), recomputes file type / souvenir zeroing / legacy validations, builds `PSCommAddInput` and calls `PSCommDAL.CreateIssue(input)`.
- `CreateIssue` runs in **one transaction** and computes the issue number itself; `SqlException` 2601/2627 (duplicate key) → `validation_failed` with `Save Error (Data Rollbacked): this file already has an issue or a duplicate key was found. Nothing was saved. Please ask me for the pending PS files list again.`; other `SqlException` / exceptions → `save_failed` (`Save Error (Data Rollbacked): the issue could not be saved. ... Your draft is still pending ...`).
- E2E CM11 (seeded pending Commemorative file `C1` `Ps.3-99/2099`, date `2099-01-05`, stamp 50 / design 2 / qty 1000 / free-of-cost 100, FDC 20 / 200, leaflet 10 / 200, postmark 5 / 50, remarks `act issue remark`): `CommStamp` snapshot `cm=5095|1-2099|2009|2099-01-05` (IssueId **5095**, IssueNo `1-2099`, FileIndex Id 2009, Date of Issue `2099-01-05`); `Design` `2|0|act issue remark`; `StockPrice` `50|0|20|10|5|act issue remark` (CAST to int); `StockPhilQuantity` `1000|0|200|100|200|50`; `StampImage` `1-2099` 1 row; `FileIndex.Status = 1` (Issued). Notice `Commemorative issue added successfully (confirmed by you).` with Issue ID `#5095`, Issue No, File, Date of Issue, Stamp / Stamp Printing Qty / Free of Cost Stamp Qty, FDC, Leaflet, Postmark, Souvenir, Remarks, transaction sentence (`... this PS file is now marked Issued because it has its commemorative issue. The assistant did not approve, issue or change any supply, indent or invoice status.`), `Open Comm Details: /PSComm/Correction?issueId=5095`; source `Commemorative issue added (confirmed by you)`; audit ref `fileId=2009,issueId=5095`. Confirming again on the now-issued file → `not_found` (not pending, CM13).

---

## 6. Pending action, draft card, Confirm and Cancel

**Session state:** `sb_ai_pending_action` holds **one** JSON `AiPendingAction` per session (`DraftId` 32-hex, `UserName`, `CreatedUtc` UTC, `ActionType`, `ActionLabel`, `Title`, `ConfirmLabel`, `Warning`, `Fields`, `Table`, `PayloadJson` with the validated values, `Reference` for audit) bound to the signed-in username. `GetPendingAction()` (used by `Index` to render the card) returns `null` and removes the session value when the draft is missing, belongs to another user, or is older than 30 minutes. `ClearPendingAction()` is called by `AiChatService.Clear()` together with the Phase 5 and Phase 6 drafts. Preparing a new valid draft replaces the previous one (`replaced = ReadPendingAction(context) != null`) and the reply adds `This replaces the previous pending draft.` (E2E R3-R5).

**Draft reply** (server-written; provider display name `Google Gemini` or `Groq`):

```
<Action label> draft is ready for your review (<Provider display name>). Nothing has been saved yet.
Check every field and row on the action draft card below.
Click "<Confirm button label>" to save the change, or "Cancel draft" to discard it. The draft expires after 30 minutes, and clearing the chat discards it.
This replaces the previous pending draft.        ← only when replacing
```

**Draft card** (`Views/AIChat/Index.cshtml`, `#aiActionDraftCard`, class `card ai-draft-card ai-action-draft-card`, `data-action-type`): rendered server-side only when the signed-in user's pending action is non-expired (permission is re-checked at Confirm regardless of what was rendered). It contains the title, `Nothing has been saved yet. Check every field below. The change is saved only after you click <Confirm button label>. The draft expires after 30 minutes, and clearing the chat discards it.`, the `<dl class="ai-draft-fields">` lines (emphasized lines get `ai-draft-field-emphasis`), the optional table, the two POST forms to `/AIChat/ConfirmAction` and `/AIChat/CancelAction` (each with `@Html.AntiForgeryToken()`, hidden `draftId`, and `?embed=1` in embed mode), buttons `#aiActionConfirmButton` and `#aiActionCancelButton`, and the action-specific warning. All values are Razor-encoded.

**Confirm (`ConfirmPendingAction(draftId)`, in order):**

| Step | Outcome | Result |
|---|---|---|
| No HTTP context / not signed in | `none` (no audit) | `Please sign in again to confirm an action draft. Nothing was saved.` |
| No draft, or draft belongs to another user | `none` | audit `action_confirm`, `none`; `There is no pending action draft to confirm. Nothing was saved.` |
| Older than 30 minutes | `expired` | draft removed; audit `{type}_confirm`, `expired`; `The pending action draft expired (drafts are valid for 30 minutes). Nothing was saved. Please ask again to prepare a new draft.` |
| `draftId` supplied and different from the current draft | `stale` | nothing changed, current draft stays pending; audit `{type}_confirm`, `stale`; `That draft is no longer the current draft. Nothing was saved. Please review the latest action draft card on this page.` |
| No permission for the draft's action type (revoked after preparation) | `permission_denied` | draft removed; audit `{type}_confirm`, `permission_denied`; the action's permission refusal text |
| Re-validation / save fails with `validation_failed` | `validation_failed` | draft removed; audit `{type}_confirm`, `validation_failed`; `"<...> NOT saved. <reason>"` |
| DAL returns `false` or throws | `save_failed` | **draft stays pending**; audit `{type}_confirm`, `save_failed`; `The change could not be saved right now. Nothing was saved. Your draft is still pending - you can click "<Confirm button>" again, or Cancel draft.` (or the action-specific wording) |
| Saved | `ok` | draft removed; audit `{type}_confirm`, `ok` with reference and rows; success notice + source appended to chat history |

**Cancel (`CancelPendingAction(draftId)`):**

| Step | Outcome | Result |
|---|---|---|
| No draft / another user | `none` | audit `action_cancel`, `none`; `There is no pending action draft to cancel. Nothing was saved.` |
| `draftId` mismatch | `stale` | current draft stays; audit `{type}_cancel`, `stale`; `That draft is no longer the current draft. Nothing was cancelled. Please use the latest action draft card on this page.` |
| Otherwise | `cancelled` | draft removed; audit `{type}_cancel`, `cancelled`; `Action draft cancelled (<Action label>). Nothing was saved.` (e.g. `Action draft cancelled (Stock adjustment). Nothing was saved.`) |

Cancel does **not** check expiry (an expired-but-present draft is simply removed). Confirm and Cancel make **zero provider calls** and zero DB writes (Cancel, stale, none, expired, permission-denied). Both POST actions require a valid antiforgery token and always redirect back to `/AIChat` (PRG, `?embed=1` preserved) where the controller appends the outcome message (and source on `ok`) to the chat history via `AiChatService.AppendAssistantNotice`, so it persists across reloads.

**Send JSON:** adds `pendingActionDraft` (boolean) to the existing shape (`pendingDraft`, `pendingSupplyDraft` are `false` on a Phase 8 turn). Draft-ready → `success=true`, `category="ok"`, `pendingActionDraft=true`, `remainingToday` decremented; validation / guidance / permission outcomes → `pendingActionDraft=false`. Provider failure → the standard Phase 3 failed turn (e.g. `provider_unavailable`, `statusCode=500`, `pendingActionDraft=false`), **not stored in history**.

**JS (`ai-chat.js`):** reloads the page when `data.pendingDraft === true || data.pendingSupplyDraft === true || data.pendingActionDraft === true` so the server-rendered card appears; Clear removes `#aiDraftCard`, `#aiSupplyDraftCard` and `#aiActionDraftCard`; scrolling prefers `#aiDraftCard`, then `#aiSupplyDraftCard`, then `#aiActionDraftCard`; the script never posts Confirm/Cancel itself.

---

## 7. Reply texts for failures and guidance (verified)

- **Extraction call failed at the provider** (HTTP 500 in E2E PF1): `Google Gemini is temporarily unavailable (HTTP 500). Please try again later.` with `success=false`, `category=provider_unavailable`, no card, 1 call, failed turn not stored, audit `stock_in_draft` / `provider_failed`. HTTP 429 maps to the existing `rate_limited` reply ("NOT sent to any paid service") with `retryAfterSeconds`.
- **Model output unparseable** (E2E PF2): per-action guidance, e.g. `I could not prepare a stock entry from that message, and nothing was saved. Please send your request in one message - for example: "Stock in karo: Service Postage Rs 10, sheet 5, remarks stock received".` Audit `extraction_failed`; one call consumed.
- **Draft preparation error / provider exception**: per-action `The <...> draft could not be prepared right now. Nothing was saved. Please try again, or use the <...> screen in the app.`; audit `error` / `provider_error`.
- **Permission denied at preparation** (0 provider calls, audit `{type}_draft` / `permission_denied`):
  - `indent_update`: `Your account does not have permission to correct indents in Supply Branch. Indent correction needs the Indent Correction module, the same permission as the Indent correction screen. Please contact an administrator if you need this access.`
  - `stock_in`: `Your account does not have permission to add stock in Supply Branch. Adding stock needs the Stock In module, the same permission as the Stock In screen. Please contact an administrator if you need this access.`
  - `stock_adjustment`: `Your account does not have permission to adjust stock in Supply Branch. Stock adjustment needs the Stock Adjustment module, the same permission as the Stock Adjustment screen. Please contact an administrator if you need this access.`
  - `ps_file_add` / `ps_file_update` / `ps_comm_add`: `Your account does not have permission to use the Postal Stamp Branch in Supply Branch. This action needs the POSTALSTAMP module, the same permission as the Postal Stamp Branch screens. Please contact an administrator if you need this access.`
- **Preparation failure families** (all end in `nothing was saved` / `Nothing was saved.` and produce no draft):
  - stock: `Stock entry not prepared and nothing was saved. ...` / `Stock adjustment not prepared and nothing was saved. ...` (E2E V1-V9).
  - PS file add: `PS file draft not prepared and nothing was saved. ...` (FA1-FA4).
  - PS file update: `file_required`, `not_found`, `ambiguous` (E2E FU1-FU4) and `PS file update not prepared and nothing was saved. ...` (FU5).
  - commemorative issue: `file_required`, `not_found`, `ambiguous` (CM1-CM3, CM13) and `Commemorative issue draft not prepared and nothing was saved. ...` with the legacy mandatory messages (CM4-CM7).
  - indent correction: `indent_required`, `not_found`, `ambiguous`, `has_supply`, `office_required`, `ambiguous` office (IU1-IU8) and `Indent correction not prepared and nothing was saved. ...` (IU6, IU9-IU9d).
- **Audit `rows` on `draft_ready`:** `prep.Draft.Table?.Rows.Count ?? 1`, i.e. stock in / stock adjustment = **3** (the three preview table rows); `ps_file_add`, `ps_file_update`, `ps_comm_add` = **1** (no table); `indent_update` = number of items on the card (E2E AU1, AU5, AU7, AU9-AU11; e.g. `rows=1` for a one-item indent). On confirm `ok`: stock in / adjustment / PS file add / PS file update / comm issue = **1**; indent correction = `finalItems.Count` (the number of items saved). E2E AU11 verified `draft_ready rows=1 + confirm ok (2 saves)` (header-only and item-replacement indents).
- **Duplicate/consumed draft:** re-confirming a saved or cancelled draft returns the no-pending message (E2E SI9, R11).

---

## 8. Audit, chat and controller logging

- **Action audit** (Information, one line per draft / confirm / cancel attempt):

```
AI action audit: user=Admin, action=stock_in_draft, outcome=draft_ready, ref=categoryId=1,denominationId=10, rows=3, durationMs=..., timestampUtc=2026-12-28T...Z.
```

  - `action`: `{type}_draft`, `{type}_confirm`, `{type}_cancel` for the six types, plus `action_confirm` / `action_cancel` when there is no pending draft (unknown/other user). `ref` is sanitised to `[A-Za-z0-9_=,/\-.]` and truncated to 80 chars; examples: `categoryId=1,denominationId=10`, `fileType=1`, `fileId=2007`, `indentId=45055`, `fileId=2009,issueId=5095`.
  - Draft outcomes: `draft_ready`, `permission_denied`, `provider_error`, `provider_failed`, `extraction_failed`, `indent_required`, `not_found`, `has_supply`, `file_required`, `ambiguous`, `office_required`, `validation_failed`, `error`. Confirm outcomes: `ok`, `none`, `expired`, `stale`, `permission_denied`, `validation_failed`, `save_failed`. Cancel outcomes: `cancelled`, `none`, `stale`.
  - `rows`: see section 7. Never logs message text, remarks / reasons, row values, SQL or API keys (E2E AU19-AU20).
- **Chat log lines** (`AIChatController` / `AiChatService`):
  - `AI chat by {User} via {Provider} answered by action draft: action={Action}, outcome={Outcome}, pendingActionDraft={PendingActionDraft}, latencyMs={LatencyMs}, historyMessages={HistoryCount}.`
  - provider failure: `AI chat by {User} via {Provider} failed during action draft extraction: success=False, category={Category}, status={Status}, latencyMs={Latency}, tool={ActionType}.`
  - Confirm: `AI action confirmation by {User}: action={Action}, outcome={Outcome}, saved={Saved}.`
  - Cancel: `AI action draft cancellation by {User}: action={Action}, outcome={Outcome}.`
  - Clear chat: `AI chat history cleared by {User} (pending indent/supply/action drafts and remembered indent discarded).`
- **History:** draft-ready replies and deterministic validation / guidance replies are stored as normal turns (user message + server reply); failed provider turns are not stored; Confirm / Cancel notices are appended by the controller (saved ones with their `Source` line, e.g. `Source: Stock entry (confirmed by you) - Public Postage - Rs. 10/- - added Sheet 5 (verified summary)`). E2E SI8, CM12 verified the confirmed notice + source in history.

---

## 9. Security, permissions and zero-cost properties

- **No arbitrary SQL / no AI SQL:** only the fixed parameterised DAL methods listed in section 1 run; the model's JSON only supplies candidate field values that the server resolves against live DB lists (categories, denominations, offices, file types, pending files, indents) and validates. No new SQL text was added for Phase 8.
- **Explicit confirmation:** nothing reaches the database before the user submits the Confirm form with a valid antiforgery token and the hidden `draftId` matching the current session draft. Model output (or prompt-injected text) cannot trigger a save; the card is server-rendered from the validated draft so the user reviews exactly what will be saved. Confirming with a wrong/replaced draft id is rejected as `stale`; another logged-in user cannot see or confirm the draft (E2E SI5).
- **Permissions:** preparation, card contents, Confirm and Cancel use `PermissionService.Can(...)` with the exact screen modules (`IndentCorrection`, `StockIn`, `StockAdjustment`, `POSTALSTAMP`; admin bypass only for username `admin`). Missing permission at preparation → refusal with **0 provider calls** and `permission_denied` audit (E2E UP1-UP3); revoking a module between preparation and Confirm → draft removed, permission refusal, nothing saved, 0 calls (UP6). The temp user with only `StockIn` prepared a stock-in draft, could not get denied actions, and cancelled cleanly; with `POSTALSTAMP` / `IndentCorrection` it could prepare and cancel those drafts (UP4-UP10, AU15-AU17).
- **Re-validation at Confirm:** every rule is checked again with fresh data (stock category/denomination, existing stock row, indent existence / no supply / unique indent no / items / pieces per sheet, PS file type / file exists / restricted rule / pending file status / legacy mandatory values), closing the gap between draft and save.
- **Fresh server-computed identifiers:** auto file numbers for PS types 1-4 and the commemorative Issue No are recomputed at save time (never taken from the model or shown preview); preview values are labelled as previews.
- **Approve / issue excluded:** `DetectActionType` rejects approve / issue / how-to messages before any action logic; no approve, issue, delete or status-update method exists for supply, indent or invoice anywhere in the AI code. PS file add/update never changes an existing file's status; only `CreateIssue` (existing Add Comm Details behaviour) sets the pending commemorative file to Issued inside its transaction, disclosed on the card.
- **HTML / prompt-injection resistance:** all field and table values are Razor-encoded on the card and in chat; remarks/reasons are stored as plain text, never logged, and never re-sent to the model on Confirm. Extraction prompts carry only the current user message.
- **Secrets:** API keys never appear in pages, JSON, logs or prompts (E2E P4, AU19, AU21 with sentinel dummy keys; Gemini key header sent only to the provider endpoint, never in the URL).
- **Zero-cost:** one extraction call per action request (700 output tokens max, temperature 0); permission-denied outcomes make 0 calls; Confirm and Cancel make 0 calls; deterministic validation failures after extraction still consume the one extraction call; provider failure maps to the existing free-tier failure turn with **no paid fallback**; local limiter (per-minute / per-day) still runs before Phase 8.
- **Failure atomicity:** `StockIn`, `AdjustStock`, `InsertFile`, `UpdateFile`, `UpdateIndent` are single DAL calls; `CreateIssue` is transactional in `PSCommDAL`; `save_failed` replies state nothing was saved and keep the draft pending for retry or Cancel.

---

## 10. Configuration

**No new settings.** `AI` and `AI:Chat` remain as in Phases 2-7; `appsettings.json` was not modified (E2E Z5: SHA256 `600AA9803175FEFE47F419AD779B6E490AF58478CF5C6E7E746CD6AEE82343C5`). Caps are constants in the partial files: `MaxDraftAgeMinutes = 30`, `ExtractionMaxOutputTokens = 700`; `MaxIndentNoLength = 500`, `MaxIndentRemarksLength = 500`, `MaxIndentItems = 20`; `MaxStockRemarksLength = 500`, `MaxStockReasonLength = 250`, `MaxStockQuantity = 1,000,000`; `PsFileNoMaxLength = 150`, `PsSubjectMaxLength = 255`, `PsRemarkMaxLength = 255`; `PsMaxPrice = 10000`, `PsMaxQty = 1,000,000`, `PsMaxDesignNo = 255`, `PsMaxCommRemarksLength = 1000`. No new Azure App Settings and no schema changes are needed for Phase 8.

---

## 11. Verification results

- **Build:** `dotnet build --nologo -v q` → 0 errors (101 pre-existing warnings, none in the AI files).
- **Phase 8 E2E `e2e_ai_chat_actions.ps1` - 160/160 PASS** (app on `http://127.0.0.1:5099`, local mock provider on port 5097 with sentinel dummy keys; LocalDB `SupplyDB`; seeded test indents `A=45055`, `B=45056`, test PS files `F1=2007`, `F2=2008`, `C1=2009`, `C2=2010`, `C3=2011`, `C4=2012`; temp user `zz_ai_act_user`; admin password hash restored; cleanup verified: UsersInfo 5 → 5, no `zz_%` users, all seeded rows removed, all baseline counts restored, StockID 5005 `0/1/11/0`, StockID 3015 `16/0/0/0`, `appsettings.json` hash unchanged):

| Area | Checks | Verified content |
|---|---|---|
| Test DB facts / page | S1-S2, P1-P4 | StockID 5005 `0/1/11/0`, 3015 `16/0/0/0`; supplied indent available for the has-supply test; notice describes correction/entry drafts with explicit Confirm and "never approves/issues"; chip `Stock in draft (confirm first)`; clean chat has no action card; no API keys in page |
| No pending draft | N1-N2 | Confirm without a draft → `There is no pending action draft to confirm. Nothing was saved.`; Cancel without a draft → `There is no pending action draft to cancel. Nothing was saved.` |
| Approve / issue guard | AP1-AP7 | `Supply entry approve karo`, `Indent approve karo`, `Supply issue karo`, `PS file issue karo`, `Commemorative issue approve karo`, `Stock entry approve karo`, `Indent update approve karo` → plain chat reply from mock, 1 provider call each, no draft card, no action audit |
| Preparation validation (no draft) | V1-V9, FA1-FA4, FU1-FU5, CM1-CM7, IU1-IU9d | One extraction call each, `card=False`, reply texts as quoted in sections 5 and 7, audit `validation_failed` / `not_found` / `ambiguous` / `has_supply` / `indent_required` / `file_required` / `office_required` (23 `validation_failed` draft outcomes in AU12) |
| Provider failure / bad output | PF1-PF2 | HTTP 500 → `provider_unavailable` failure reply, no card, no pending flag; non-JSON output → guidance reply, no card |
| Stock in | SI1-SI9 | Draft prepared with provider display name `(Google Gemini)`, card fields/rows/Confirm label `Confirm and add stock`/warning verified, nothing saved before Confirm; stale draftId rejected (draft stays pending); **another user cannot see or confirm the admin draft**; Confirm → `Stock added successfully (confirmed by you).` and DB StockID 5005 `0/1/16/0` + 1 new StockTransaction; history source `Stock entry (confirmed by you)`; re-confirm → no pending message, DB unchanged |
| Stock adjustment | AJ1-AJ10 | LESS 3 sheets draft/card (`Adjustment`, `Remove` line, reason `act damage`, Confirm label `Confirm and save stock adjustment`); nothing saved before Confirm; Confirm → `Stock adjusted successfully (confirmed by you).`, StockID 5005 `0/1/13/0`, StockAdjustment row `1:10:LESS:3:act damage`; LESS 20 boxes on 3015: card `After save` clamped to 0, Confirm → `0/0/0/0` (never below 0); ADD 2 boxes → `2/0/0/0` |
| Cancel / replace / stale / clear | R1-R11 | Cancel stock adjustment and stock in drafts → `Action draft cancelled (Stock adjustment). Nothing was saved.` / `(Stock entry)`, DB unchanged, card gone; second draft replaces the first (`This replaces the previous pending draft.`, card shows new draft); stale Confirm of replaced draft → nothing saved, new draft still pending; stale Cancel → nothing cancelled, new draft still pending; Cancel current → cancelled, card gone; Clear chat removes the pending action draft card and Confirm afterwards → no pending draft, nothing saved |
| PS file add | FA5-FA13 | Commemorative draft: card shows auto-generated File No note, subject, date, Confirm label `Confirm and add PS file`, warning; nothing saved before Confirm; Confirm → File ID `#2013`, `Ps.3-01/2026`, type 1, status 2, DB row matches; General with user file no `ZZ/AI/ACT/F1` → type 5, status 3, subject saved; cancel PS file draft → `Action draft cancelled (PS file). Nothing was saved.` |
| PS file update | FU6-FU12 | Restricted type-1 `Ps.3-95/2097` draft (attempted `General` + `ZZ/HACK/1` ignored): card shows new subject/remark, ignored restricted changes, `Note`, date kept unchanged, warning; nothing saved before Confirm; Confirm → `Ps.3-95/2097 | 1 | Act update new subject | updated remark | 2` (FileNo/FileType/Status kept); General `F2` → Other + new file no + new subject draft (card shows File Type/File No/Subject change); Confirm → `ZZ/AI/ACT/GEN/002 | 6 | Act general updated | gen remark` (remark kept) |
| PS commemorative issue | CM8-CM13 | Draft on pending type-1 file `C1` (`Ps.3-99/2099`) with souvenir values zeroed: card shows pending file, Issue No preview `1-2099 (next number for 2099; computed again when you confirm)`, date, prices, qtys, zeroed souvenir, Confirm label `Confirm and add commemorative issue`, transaction warning; nothing saved before Confirm; Confirm → notice `Commemorative issue added successfully (confirmed by you).` with Issue ID `#5095`, Issue No `1-2099`, File `#2009 - Ps.3-99/2099`, and DB: CommStamp `5095|1-2099|2009|2099-01-05`, Design `2|0|act issue remark`, StockPrice `50|0|20|10|5|act issue remark`, StockPhilQuantity `1000|0|200|100|200|50`, StampImage `1-2099` 1 row, file marked Issued; draft consumed + history source; second attempt on the issued file → `not_found` (not pending) |
| Indent correction | IU10-IU21 | Header-only draft (remarks + date): card shows remarks/date change, items kept unchanged, Confirm label `Confirm and save indent correction`, warning; nothing saved before Confirm; Confirm → header saved (`2026-12-21`, `act corrected remarks`), status stayed 5, details unchanged, notice `Indent corrected successfully (confirmed by you).` + link; items replacement draft (Service Postage Rs 20, 3 sheets): card shows `Service Postage`, replaces items, table row 168 pieces/sheet and total 504; nothing saved before; Confirm → old details replaced by 1 row `2 | 132 | 3 | 0 | 168 | 504`, status unchanged; office partial name `Karachi GPO` draft on indent B → Confirm resolves office to **15**, remarks updated, status stayed 5; cancel indent correction draft → `Action draft cancelled (Indent correction). Nothing was saved.` |
| Route isolation | LR1-LR3 | Lookup (`stock balance`, `ps_summary`) stays deterministic (0 provider calls, no action audit, no action draft); plain chat stays plain (1 provider call, no action audit, no action draft) |
| Temp user permissions | U0, UP1-UP10 | Page loads with 0 modules and no card; without `StockIn` → stock_in denied before the provider call (0 calls, audit `permission_denied`, reply names the Stock In module); without `IndentCorrection` → indent_update denied before the call; without `POSTALSTAMP` → PS action denied before the call; with `StockIn` → stock_in draft prepared, nothing saved, permission revoked before Confirm → denied, nothing saved, draft discarded; with `POSTALSTAMP` → ps_file_add draft prepared and cancelled; with `IndentCorrection` → indent_update draft prepared and cancelled |
| Audit | AU1-AU21 | `stock_in draft_ready rows=3`, `stock_in confirm ok rows=1`, `stock_in confirm stale`, `stock_in cancel cancelled`; `stock_adjustment confirm ok` (3 saves: LESS, clamp, ADD) and cancel; `ps_file_add draft_ready rows=1 + confirm ok` and cancel; `ps_file_update draft_ready + confirm ok`; `ps_comm_add draft_ready rows=1 + confirm ok`; `indent_update draft_ready rows=1 + confirm ok` (2 saves) + cancel; 23 `validation_failed` draft outcomes; `extraction_failed` + `provider_failed` for `stock_in_draft`; no-pending confirm/cancel as `action_confirm`/`action_cancel` outcome `none`; temp-user `permission_denied` drafts (stock_in, indent_update, ps_file_add) and `stock_in_confirm permission_denied`; temp-user allowed drafts + cancels; controller logs confirmation/cancellation lines with user + outcome + saved; no API key values in the app log; audit lines do not contain user message text or remarks; mock provider received the Gemini key header on all 70 provider calls and it never appeared in a URL |
| Cleanup | Z1-Z5 | UsersInfo 5 → 5; no `zz_` users; final table counts and `StockMaster` snapshot match baseline; admin password hash restored; `appsettings.json` unchanged (hash `600AA9803175...`) |

- **Regressions after the final code state:** Phase 7 `e2e_ai_chat_lookup.ps1` **128/128 PASS**; Phase 6 `e2e_ai_chat_supply.ps1` **113/113 PASS**; Phase 5 `e2e_ai_chat_entry.ps1` **77/77 PASS**; Phase 4 `e2e_ai_chat_tools.ps1` **67/67 PASS**; Phase 3 `e2e_ai_chat.ps1` **83/83 PASS**; Phase 2 `e2e_ai.ps1` **49/49 PASS**; floating widget smoke `smoke_fab.ps1` **15/15 PASS** (`RESULT pass=15 fail=0`).
- **Final DB sanity check after all tests:** UsersInfo 5, IndentMaster 129, IndentDetail 523, SupplyMaster 225, SupplyDetail 370, StockTransaction 291, StockMaster 24, StockAdjustment 10, FileIndex 962, CommStamp 920, Design 876, StockPrice 919, StockPhilQuantity 919, StampImage 1, SaleReturnMaster 0, InvoiceRegister 20; 0 `zz_%` users; StockID 5005 `0/1/11/0`, 3015 `16/0/0/0`.
- **Not verified:** (1) real-browser JavaScript behaviour (page reload after `pendingActionDraft=true`, Clear removing `#aiActionDraftCard`, chip click, scroll to the action card) - code-reviewed and served JS/CSS hooks checked, but no browser automation/Node available here. After deploying, send one stock-in request and confirm the action draft card appears without a manual refresh and that Clear removes it. (2) The **30-minute expiry** path (`expired` outcome) is implemented and code-reviewed but not exercised end-to-end (would need a 30-minute wait or clock manipulation). (3) Extraction quality of the real free-tier models is not tested with live API calls (E2E uses a mock provider); unexpected JSON returns the deterministic guidance reply, and extraction mistakes are caught by validation with a specific reply. (4) Concurrent Confirm clicks from two tabs for the same draft are not load-tested; the draft is removed on first success and the second click gets the no-pending message (or a validation failure if a race occurs). (5) `save_failed` (DAL returns `false` / throws) is implemented and code-reviewed per action but not forced in E2E; the draft stays pending with retry wording. (6) Embed-mode Confirm/Cancel redirect for action drafts is wired like Phase 5/6 (`?embed=1` kept on the form action and redirect) but was not separately exercised in the Phase 8 E2E. (7) A `SqlException` duplicate-key branch in `ps_comm_add` is implemented but not forced in E2E (the pending-file recheck and `CM13` cover the already-issued case).
- **LocalDB note:** the Azure SQL server `supplybranch-sql-pk01` was not reachable from this machine during testing; all E2E runs used the same app against LocalDB `SupplyDB` via the `ConnectionStrings__DefaultConnection` environment override (no `appsettings.json` change, no schema change).

---

## 12. Known limitations / next phases

- **Six action types only.** Indent correction (existing indent, header and/or full item replacement), stock in, stock adjustment, PS file add, PS file update and commemorative issue add. New indent drafts remain Phase 5 (create-only, draft) and new supply drafts remain Phase 6 (draft only from the indent's full remaining balance). There is **no** sale-return creation, PS invoice acknowledgement, PS philatelic supply, indent/supply deletion, approve or issue action in the assistant.
- **Item replacement is all-or-nothing** for indent correction: if the user lists items, the extracted list replaces the whole item list (no partial per-row edit); header-only corrections keep the existing items. Pieces per sheet always comes from the database.
- **Commemorative issue add marks the pending PS file as Issued** (existing Add Comm Details transaction); this is the only status change in Phase 8, is disclosed on the card and in the reply, and is limited to PS files - supply, indent and invoice statuses are never changed by the assistant.
- **Trigger is keyword/rule based.** Unusual phrasing that lacks the action keywords falls back to Phase 5/6/7/plain chat; messages that mention approve or an issue verb are always plain chat. Phone-style or multi-sentence requests may still need a resend when extraction returns non-JSON (guidance reply names an example format).
- **One pending action per session** - preparing a new draft replaces the old unsaved one (stated in the reply); drafts are per browser session and are lost on logout/restart/expiry. Two tabs share the same session draft, so the older tab's card is rejected as `stale`.
- **Free-tier privacy:** each action request sends the user's message (which may contain remarks/reasons/names) to the selected free provider, and one provider call is consumed even when validation later fails; Confirm and Cancel make no calls. Free prompts may be used by providers to improve their products. The chat page keeps the free-tier privacy caveat.
- **Provider note:** Gemini Free Tier remains the primary provider; Groq Free API remains the optional second provider (used only if the admin selects it). DeepSeek's official API is **paid prepaid** and was not added under the zero-cost rule.
- **Deployment:** all AI phases (Phases 2-8, including Phase 7 lookups and Phase 8 actions) are local until published to Azure (`supplybranch`). No new Azure App Settings are needed for Phase 8.
