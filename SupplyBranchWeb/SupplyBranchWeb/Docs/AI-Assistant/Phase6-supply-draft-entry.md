# AI Assistant — Phase 6: Confirmed Supply Draft Entry (from Indent Remaining Balance)

**Status:** Completed and verified (build 0 errors; E2E `e2e_ai_chat_supply.ps1` **113/113 PASS**; Phase 5 regression `e2e_ai_chat_entry.ps1` **77/77 PASS**; Phase 4 regression `e2e_ai_chat_tools.ps1` **67/67 PASS**; Phase 3 regression `e2e_ai_chat.ps1` **83/83 PASS**; Phase 2 regression `e2e_ai.ps1` **49/49 PASS**; widget smoke `smoke_fab.ps1` **15/15 PASS**)
**Date:** 28 December 2026
**Depends on:** [Phase 5 — Confirmed Indent Draft Entry](Phase5-confirmed-data-entry.md), [Phase 3B — Floating Assistant Widget](Phase3b-floating-assistant-widget.md)

---

## 1. What this phase delivers

- **Create-only supply DRAFT from an indent's full current remaining balance, saved only after the user explicitly confirms** on the existing `/AIChat` page (and inside the floating widget embed). No schema change, no new NuGet package, no new Azure App Settings.
- **Screenshot scenario works end to end:** after an indent lookup (e.g. *"Treasury Office Quetta ka last indent ki denomination aur quantity batao"*), the user writes *"Is indent ka draft supply bana do"* / *"en denomination main jo bi balance h un ki ek draft supply bana do"*. The app remembers the indent of the last lookup in the session and prepares a draft supply for **every denomination with a remaining balance** (full balance, not partial).
- **App-side deterministic trigger** (`AiSupplyEntryService.IsSupplyDraftIntent`): the application, not the model, decides when a message is a supply-draft request. It runs after the provider-configured and local-limit checks and **before** the Phase 5 indent-entry trigger and the Phase 4 read-only tools.
- **One provider call to extract optional header fields only**: `indentNo`, `office`, `supplyDate`, `supplyType`, `dispatchMode`, `packingType`, `otherPackingType`, `remarks`. **Items are never extracted** — they always come from the indent's live remaining balance in `vwIndentBalance`.
- **Deterministic indent resolution** (priority): explicit indent number (exact `GetIndentIDByNo`, otherwise `SearchIndent`: single match / ambiguous list / not found) → explicit office name (`ResolveOfficeName` + `GetLastIndentByOffice`) → remembered indent context from the last successful `last_indent` lookup or single-match `indent_search` (session key `sb_ai_indent_context`, username-bound, 120-minute expiry) → deterministic `indent_required` question.
- **Deterministic refusals before any draft:** closed indent (`IndentStatus = 7`), indent that already has a draft supply (`SupplyDAL.GetExistingDraft`, reply gives `/Supply/Edit/{SupplyId}`), indent with no remaining balance (`GetIndentItems` returns no rows), missing `StockMaster` row (clear message naming category, denomination, category id and denomination id).
- **Same rules as the Supply entry screen:** full remaining balance split into `Sheets = RemainingTotalPieces / PiecesPerSheet` and `Loose = RemainingTotalPieces % PiecesPerSheet`; supply type defaults to **Service (2)** when any item is Service Postage (category 2) else **Public Postage Stamps & Stationery (1003)**; dispatch mode defaults to **By Post**; packing type defaults to **Sheets** when there is at least one full sheet, else **Labels**; `Other` packing requires `OtherPackingType` (max 100 chars); `Case` packing requires whole cases (`SupplySheets / SheetsPerCase`, fractional → error); `Packet` packing is refused because automatic stock entry cannot fill Packet Qty; `Labels` requires loose pieces; `Sheets` requires full sheets; supply date default today, range 2000-01-01 … today + 1 year; remarks max 250 chars.
- **Pending draft in the server-side session** (`sb_ai_pending_supply`, `AiSupplyDraft`), bound to the signed-in username, one per session, 30-minute expiry, replaced by the next valid request (`This replaces your previous unsaved supply draft (the old draft was not saved).`). Nothing is written to the database at this stage.
- **Server-rendered supply draft card** on `/AIChat`: heading *"New supply draft (indent remaining balance) - waiting for your confirmation"*, *"Nothing has been saved yet."*, header fields with `(default)` markers, `Other Packing Type` only when set, item table (#, Category, Denomination, Balance pieces, Pieces per sheet, Supply sheets, Loose pieces, Total pieces), total, and **Confirm and save supply draft** / **Cancel draft** POST forms with antiforgery token and a 32-hex `draftId`. Both forms keep `?embed=1` when used from the floating widget.
- **Confirm re-checks everything** before saving: `SupplySearch` permission (`Supply Search (Generate Draft)` module, admin bypass), username, draft id (stale drafts rejected), expiry, fresh indent state (closed / existing draft / remaining balance unchanged via `SameBalanceItems` / supply type / dispatch / packing / case quantity / stock packing rules / StockMaster row). It then computes `IndentStatusID` (7 when the whole remaining balance is supplied, else 6), calls the **existing** `SupplyNumberGenerator.GenerateSupplyNumber(indentId)`, `SupplyDAL.CreateSupplyDraft(...)` (which inserts `SupplyMaster` with **`StatusID = 1` Draft**, updates `IndentMaster.IndentStatus`, inserts `SupplyDetail` rows and `StockTransaction` OUT rows via `WriteDetailsAndStock`), `EnsureValidInvoice(newId, true)` and reads the header back via `GetDraftHeader`.
- **Draft only — never approved or issued:** `StockMaster` quantities are **not** deducted by the AI (or by `CreateSupplyDraft`); they are deducted only when the supply is approved and issued on the Supply screen. No approve/issue/status-update method exists anywhere in the AI code.
- **Post/Redirect/Get:** after Confirm or Cancel the browser is redirected to `/AIChat` (keeping `?embed=1` when embed mode was used) and the outcome is appended to the chat history as a server-written notice. On success the notice is stored with a source line `Supply draft (confirmed by you) — <office> — Indent No: <no> · Supply No: <no> · <n> item(s)`.
- **Audit log** for every draft / confirm / cancel attempt: user, action, outcome, indent id, indent no, supply id, items, duration, UTC timestamp. Message text, remarks, row values, SQL and keys are never logged.
- **UI update:** new badge **"Confirmed supply draft entry"**, notice/empty-state/help sentences for supply drafts (all Phase 2–5 strings preserved), and new suggestion chip **`Draft supply from last indent (confirm first)`** (`data-prompt="Is indent ka draft supply bana do"`). Read-only live lookups for stock/supply, invoices, files and reports remain unconnected.

---

## 2. Architecture and flow

```
POST /AIChat/Send
  ▼
AiChatService.SendAsync
  ├── auth / empty / length / not_configured checks (Phase 3)
  ├── AiChatRateLimiter.TryConsume (local per-minute / per-day limit)
  ├── AiSupplyEntryService.IsSupplyDraftIntent(message)     ← Phase 6, runs BEFORE Phase 5 / Phase 4
  │     ├── no  → Phase 5 indent entry trigger → Phase 4 tools → plain chat (unchanged)
  │     └── yes → HandleSupplyAsync → AiSupplyEntryService.PrepareDraftAsync
  │             ├── permission gate (SupplySearch, admin bypass) → deterministic refusal, 0 calls
  │             ├── provider.GenerateAsync(extraction prompt, 1 user message, 700 tokens, temp 0)
  │             │     └── provider failure → turn fails as in Phase 3 (not stored), audit provider_failed
  │             ├── ParseExtracted headers (JSON only; else extraction_failed guidance, nothing saved)
  │             ├── ResolveIndent (explicit indentNo > office > remembered indent > indent_required)
  │             ├── closed / existing draft / no balance / missing StockMaster refusals
  │             ├── ValidateAndBuildDraft (deterministic DB checks; else validation_failed + reason)
  │             └── session.SetString("sb_ai_pending_supply", draft) → pendingSupplyDraft = true
  │                   reply = deterministic "Draft supply ready - NOT saved yet." summary
  │                   (JS sees pendingSupplyDraft=true and reloads the page to show the draft card)
  ▼
GET /AIChat → server renders supply draft card only if user has SupplySearch and a non-expired draft exists
  ├── POST /AIChat/ConfirmSupply (antiforgery + draftId) → ConfirmPendingDraft
  │     ├── none / expired / stale / permission_denied / validation_failed (removes draft)
  │     ├── save_failed → nothing saved, "Supply draft NOT saved. ..."
  │     └── ok → GenerateSupplyNumber → CreateSupplyDraft (Draft) → EnsureValidInvoice → read-back
  │               → draft removed → notice + source appended → redirect (embed-aware)
  └── POST /AIChat/CancelSupply (antiforgery + draftId) → CancelPendingDraft → draft removed → notice → redirect
```

| File | Purpose |
|---|---|
| `Services/AI/AiSupplyEntryModels.cs` | `AiSupplyDraftItem`, `AiSupplyDraft`, `AiSupplyEntryOutcome`, `AiSupplyConfirmResult` |
| `Services/AI/AiSupplyEntryService.cs` | Trigger regexes, extraction prompt, JSON parsing, indent resolution, validation, pending draft session handling, Confirm/Cancel re-validation, `CreateSupplyDraft` call, replies, audit logging |
| `Services/AI/AiToolModels.cs` | Added `AiIndentContext` (remembered indent: user, indent id/no, office, timestamp) |
| `Services/AI/AiDataToolService.cs` | Remembers indent context on successful `last_indent` / single-match `indent_search`; `GetRememberedIndent` / `ClearRememberedIndent` |
| `Services/AI/AiChatModels.cs` | `AiChatTurnResult.PendingSupplyDraft` |
| `Services/AI/AiChatService.cs` | Injects `AiSupplyEntryService`; routes supply intent via `HandleSupplyAsync` before Phase 5; `Clear()` discards pending indent draft, pending supply draft and remembered indent; system prompt updated |
| `Models/AiChatViewModel.cs` | `PendingSupplyDraft` property |
| `Controllers/AIChatController.cs` | Injects `AiSupplyEntryService`; `Index` loads pending supply draft when `Can("SupplySearch")`; `Send` JSON adds `pendingSupplyDraft`; new `[HttpPost][ValidateAntiForgeryToken] ConfirmSupply` / `CancelSupply` (PRG redirect, embed-aware); logs outcomes |
| `Views/AIChat/Index.cshtml` | Supply draft card markup/forms, badge, notice, chip, empty state, help |
| `wwwroot/js/ai-chat.js` | Reloads the page when `data.pendingSupplyDraft === true`; Clear removes `#aiSupplyDraftCard`; scrolls to the supply card; never posts Confirm/Cancel itself |
| `Program.cs` | DI: `AddScoped<AiSupplyEntryService>()` before `AddScoped<AiChatService>()` |
| `appsettings.json` | **Unchanged** — no new settings |

Existing DAL code is reused without modification: `SupplyDAL.GetIndentItems`, `GetExistingDraft`, `GetDraftHeader`, `CreateSupplyDraft`, `EnsureValidInvoice`, `WriteDetailsAndStock`; `StockDAL.GetStockMasterRow`; `IndentDAL.GetIndentIDByNo`, `SearchIndent`, `GetLastIndentByOffice`; `SupplyNumberGenerator.GenerateSupplyNumber`. The only DAL-adjacent helpers are SELECT-only lookups already present from earlier phases (plus `OfficeDAL`/`PermissionService`).

---

## 3. Trigger, priority and routing

Order inside `AiChatService.SendAsync`: `not_configured` check → local limiter → **supply draft trigger (Phase 6)** → Phase 5 indent entry trigger → Phase 4 read-only tools → plain chat.

`IsSupplyDraftIntent(message)` returns true when **all** of these hold:

1. The message contains the word `supply` / `supplies` (case-insensitive) or `سپلائی`.
2. It is **not** a how-to / definition question: `kaise`, `kesay`, `kese`, `how to/do/can/does`, `explain`, `explanation`, `difference(s)`, `define`, `definition`, `meaning`, `matlab`, `versus`, `vs`, `tarika`, `tareeqa`, `method`, `steps`, `process`, `kya hai/hain/hoti/hota/hote`, `what is/are`, `banane ka`.
3. It contains a create/add/save verb: `create`, `add`, `enter`, `save`, `generate`, `prepare`, `make`, `banayein`, `banayen`, `banaye`, `banao`, `banaen`, `bana do`, `banade`, `daalo`, `daal do`, `darj`, `likh do` — or `new|naya|nayi|naye` directly before `(draft )?supply/supplies`, or `new supply entry` — or a draft request pattern `draft … chahiye/chahye/required/needed`.

| Message | Route |
|---|---|
| `Is indent ka draft supply bana do` | Supply draft entry (Phase 6) |
| `en denomination main jo bi balance h un ki ek draft supply bana do` | Supply draft entry (Phase 6) |
| `Indent ZZ/AI/SUPPLY/2026/001 ka draft supply bana do` | Supply draft entry (Phase 6) |
| `Indent ZZ/AI/SUPPLY/2026/002 ka By Hand Case packing ke sath draft supply bana do` | Supply draft entry (Phase 6) |
| `Supply draft kaise banayein?` / `Supply kya hai?` / `How to create a supply draft?` | Plain chat (1 provider call, no draft, no supply audit) |
| `Supply entry approve karo` | Plain chat (no create verb → never starts a draft; assistant never approves) |
| `Indent ZZ/AI/SUPPLY/2026/001 ka draft supply bana do` with an existing pending supply draft | New draft replaces the old unsaved supply draft (replaced notice) |

**Priority note:** a message that contains both `indent` and `supply` with a create verb goes to Phase 6 first (e.g. "Is indent ka draft supply bana do"), so it never becomes an indent draft by mistake.

**During E2E the keyword regex was corrected** from `\bsupplies?\b` (which matched only "supplie"/"supplies") to `\bsuppl(y|ies)\b`, so the ordinary word "supply" triggers Phase 6; this is covered by the E2E run (113/113 PASS).

---

## 4. Extraction prompt, JSON schema and deterministic validation

**Extraction call:** `SystemPrompt = ExtractionPrompt` (with `{TODAY}` replaced by the server's date, `yyyy-MM-dd`), **one** user message (the user's text only — earlier chat history is not sent), `MaxOutputTokens = 700`, `Temperature = 0`. Gemini and Groq use their existing payload shapes.

**Header schema requested from the model** (no Markdown, one JSON object only):

```json
{"indentNo":"<indent number exactly as written, or empty>","office":"<office name from the message, or empty>","supplyDate":"<YYYY-MM-DD or empty>","supplyType":"<supply type name or empty>","dispatchMode":"<dispatch mode or empty>","packingType":"<packing type or empty>","otherPackingType":"<description when packingType is Other, or empty>","remarks":"<remarks or empty>"}
```

The prompt tells the model to copy values exactly, never invent values, leave fields empty when not stated, treat "today/aaj" as today, and **never extract items, denominations or quantities**. Anything that is not a JSON object → deterministic guidance reply starting *"I could not prepare a supply draft from that message, and nothing was saved."* and audit `extraction_failed`.

**Indent resolution (deterministic):**

| Priority | Source | Failure / outcome |
|---|---|---|
| 1 | `indentNo` from extraction | exact `GetIndentIDByNo`; else `SearchIndent` → single match taken, multiple → `ambiguous` (lists up to 5 with office/date, then `and N more indents.`), none → `not_found` |
| 2 | `office` from extraction | `ResolveOfficeName` → unique office → `GetLastIndentByOffice`; ambiguous office → lists matches (e.g. "Quetta" lists both QUETTA offices); unknown → `office_required` |
| 3 | Remembered indent context | last successful `last_indent` lookup or single-match `indent_search` in the same session (username-bound, 120-minute expiry) |
| 4 | none | `indent_required` reply *"Which indent should I prepare the supply draft for? … Nothing was saved."* |

Then, before building the draft: closed indent (`IndentStatus == 7` → `closed`), existing draft supply (`GetExistingDraft` → `existing_draft`, reply includes Supply ID and `/Supply/Edit/{id}`), no remaining rows (`GetIndentItems` empty → `no_balance`), missing `StockMaster` row (`StockDAL.GetStockMasterRow` → validation error naming `Category Rs. x (category C / denomination D)`).

**Validation (all server-side, in order; first failure stops with `Draft supply not created and nothing was saved. <reason>`):**

| Check | Rule / example error |
|---|---|
| Supply date | Empty → today. Common formats parsed; unreadable → "The supply date could not be read…"; must be within **2000-01-01 … today + 1 year** |
| Remarks | Single line, max 250 chars |
| Supply type | Must be an existing `SupplyType` name (or resolvable alias); unknown → lists available supply types; empty → default **Service (2)** if any indent item is category 2, else **Public Postage Stamps & Stationery (1003)** |
| Dispatch mode | Allowed values `By Post`, `By Local Delivery`, `By RMS`, `By Courier`, `By Hand`, `Other` (alias `courier` normalized to `By Courier`); empty → default `By Post` |
| Packing type | Allowed values `Bags`, `Case`, `Sheets`, `Labels`, `Packet`, `Parcel`, `Envelope`, `Other`; empty → `Sheets` if any full sheets else `Labels` |
| Other packing | When packing is `Other`: `OtherPackingType` required, max 100 chars |
| Case packing | `Σ SupplySheets / SheetsPerCase` must be a whole number; fractional → "Case quantity x is not a whole number. Adjust the supply quantities so that complete cases are supplied." |
| Packet packing | Refused with a clear message: automatic stock entry cannot fill Packet Qty |
| Sheets / Labels | `Sheets` requires at least one full sheet; `Labels` requires at least one loose piece |
| Stock packing | Automatic stock lines: `SheetQty = SupplySheets`, `StampQty = LoosePieces`, `BoxQty = PacketQty = 0`; validated with the same rules as `SupplyController.ValidateStockPacking` |
| Stock master | Every supplied item needs a `StockMaster` row (checked by category / denomination and label) |
| Balance | Items are the indent's full current remaining balance; empty → `no_balance`; balance must fit and split cleanly (`Sheets`, `Loose`, `TotalPieces`); TotalPieces is the sum of rows |

Validated drafts get a random `DraftId` (`Guid.NewGuid().ToString("N")`), `UserName`, `CreatedUtc` (UTC) and are stored as JSON in session key `sb_ai_pending_supply`.

**Draft reply (deterministic, server-written, not model-phrased):**

```
Draft supply ready - NOT saved yet.
This replaces your previous unsaved supply draft (the old draft was not saved).   ← only when replacing
Check the supply draft card below and click "Confirm and save supply draft" to save it, or "Cancel draft" to discard it. Nothing is written to the Supply register until you confirm. The draft expires in 30 minutes or when you clear the chat.

Office: Treasury Officer, QUETTA
Indent No: ZZ/AI/SUPPLY/2026/001
Supply Date: 2026-12-28 (28 Dec 2026)
Supply Type: Service (default)
Dispatch Mode: By Post (default)
Packing Type: Sheets (default)
Packing Qty: 0
Remarks: (none)
Items (full remaining balance):
1. Service Postage - Rs. 3 - Balance pieces: 1800, Supply sheets: 10, Loose pieces: 120, Pieces per sheet: 168, Total pieces: 1800
2. Service Postage - Rs. 5 - Balance pieces: 672, Supply sheets: 4, Loose pieces: 0, Pieces per sheet: 168, Total pieces: 672
Total supply pieces (all items): 2472
Prepared from your message using Google Gemini and checked against the indent's current remaining balance, supply types, unit conversion and stock master tables. Saving this draft needs the Supply Search permission and uses the same rules as the Supply entry screen. The assistant does not approve or issue the supply and does not deduct stock.
```

(Provider display name is `Google Gemini` or `Groq`. `(default)` appears only on defaulted fields. Category names come from `StampCategory.Name` with trailing line breaks trimmed, e.g. `Service Postage`, `Public Postage`.)

---

## 5. Pending draft, draft card, Confirm and Cancel

**Session state:** `sb_ai_pending_supply` holds one draft per session, bound to the username that created it. It is discarded when: the draft is confirmed, cancelled, stale/expired/permission-denied/validation-failed on Confirm, the chat is cleared (`Clear()` → log line "AI chat history cleared by &lt;user&gt; (pending indent/supply drafts and remembered indent discarded)."), or the session ends (idle timeout or app restart). **30-minute expiry** is checked when the draft is read/confirmed.

**Draft card** (`Views/AIChat/Index.cshtml`, `#aiSupplyDraftCard`, class `card ai-draft-card ai-supply-draft-card`): rendered server-side only when the signed-in user passes `Can("SupplySearch")` and holds a non-expired draft. Contains:
- heading "New supply draft (indent remaining balance) - waiting for your confirmation" and "**Nothing has been saved yet.**";
- definition list Office / Indent No / Indent Date / Supply Date (`yyyy-MM-dd (dd MMM yyyy)`) / Supply Type / Dispatch Mode / Packing Type (with `(default)` markers) / Other Packing Type (when set) / Packing Qty / Remarks (`(none)` when blank) — all Razor-encoded;
- items table: #, Category, Denomination (`Rs. x`), Balance pieces, Pieces per sheet, Supply sheets, Loose pieces, Total pieces; footer "Total supply pieces (all items): N · Items: n (full current remaining balance of the indent)";
- form `POST /AIChat/ConfirmSupply` (with `?embed=1` in embed mode) with antiforgery token + hidden `draftId` and button `Confirm and save supply draft` (`#aiSupplyDraftConfirmButton`);
- form `POST /AIChat/CancelSupply` (with `?embed=1` in embed mode) with antiforgery token + hidden `draftId` and button `Cancel draft` (`#aiSupplyDraftCancelButton`);
- help text: saving needs the Supply Search (Generate Draft) permission; if the indent already has a draft supply when you confirm, nothing will be saved.

Both POST actions require a valid antiforgery token (missing token → HTTP 400) and redirect back to `/AIChat` (PRG).

**Confirm (`ConfirmPendingDraft(draftId)`, in order):**

| Step | Outcome | Result |
|---|---|---|
| No draft / draft belongs to another user | `none` | "There is no pending supply draft to confirm. Nothing was saved." |
| Older than 30 minutes | `expired` | draft removed, expiry message |
| `draftId` supplied and different from the current draft's id | `stale` | nothing changed, current draft stays pending ("That draft is no longer the current draft. Nothing was saved. Please review the latest supply draft card on this page.") |
| No `SupplySearch` permission (admin bypass) | `permission_denied` | draft removed, permission refusal mentioning `Supply Search (Generate Draft)` |
| Re-validation fails: indent closed, existing draft now exists, remaining balance changed (`SameBalanceItems`), supply type/dispatch/packing invalid, case quantity no longer whole, stock packing invalid, `StockMaster` row missing | `validation_failed` | draft removed, "Supply draft NOT saved. &lt;reason&gt;" |
| `CreateSupplyDraft` fails / throws | `save_failed` | "Supply draft NOT saved. …" (nothing persisted; transaction in DAL) |
| Saved | `ok` | draft removed; notice + source appended to chat history |

**On success** the server-written notice is:

```
Supply draft saved successfully (confirmed by you).
Supply ID: #<id>
Supply No: <P-xxxx/OFFCExxxx/yy-yy>
Invoice No: <e.g. P-SP-xxxx/yy-yy(CODE)>
Status: Draft (not approved, not issued)
Office: Treasury Officer, QUETTA
Indent No: ZZ/AI/SUPPLY/2026/001
Indent ID: #<indentId>
Supply Date: 2026-12-28 (28 Dec 2026)
Supply Type: Service
Dispatch Mode: By Post
Packing Type: Sheets
Packing Qty: 0
Remarks: (none)          ← or the remarks text; "Other Packing Type: …" line when set
Items: 2
Total pieces (all items): 2472
Saved with the same rules as the Supply entry screen (Supply Search permission, current remaining balance, unit conversion, case quantity and stock master checks; automatic stock entry: Sheet = supply sheets, Stamp = loose pieces). The saved supply is a DRAFT only - the assistant did not approve, issue or change any supply status, and stock is NOT deducted until the supply is approved and issued on the Supply screen.
Open Supply Draft: /Supply/Edit/<id>
```

and the source line stored with it is `Supply draft (confirmed by you) — <office> — Indent No: <no> · Supply No: <no> · <n> item(s)`. Confirm makes **zero provider calls**.

**What is saved:** `SupplyDAL.CreateSupplyDraft` inserts one `SupplyMaster` row with **`StatusID = 1` (Draft)**, `SupplyType`, `FinancialYear`, `SupplyDate`, `IndentID`, `IndentStatusID` (7 when the full remaining balance is supplied, else 6), `DispatchMode`, `PackingType`, `OtherPackingType`, `PackingQty` (case count, else 0), `Remarks`; updates `IndentMaster.IndentStatus` to the computed status (7 Closed for a full-balance supply, 6 Partial otherwise); inserts `SupplyDetail` rows (`SupplyID`, `IndentDetailID`, `CategoryID`, `DenominationID`, `SupplyQty` = sheets, `LoosePieces`, `TotalPieces`, `PiecesPerSheet`) and `StockTransaction` OUT rows (`StockID`, `BoxQty = 0`, `PacketQty = 0`, `SheetQty` = supply sheets, `StampQty` = loose pieces, `ReferenceType = "Supply"`, `ReferenceID`/`SupplyID` = new SupplyID, `CreatedBy`) via `WriteDetailsAndStock`. `EnsureValidInvoice(newId, true)` generates and stores the draft invoice number on the new `SupplyMaster` row only. **`StockMaster` quantities are not touched.** No approve, issue or status-update method exists anywhere in the AI code.

**Cancel (`CancelPendingDraft(draftId)`):** no draft/other user → `none` ("There is no pending supply draft to cancel. Nothing was saved."); `draftId` mismatch → `stale` (current draft kept, "That draft is no longer the current draft. Nothing was cancelled. Please use the latest supply draft card on this page."); otherwise the draft is removed and the notice "Draft supply cancelled. Nothing was saved." (`cancelled`). Zero provider calls, zero DB writes.

---

## 6. UI, JSON and audit logging

- **Send JSON** adds `pendingSupplyDraft` (boolean) to the Phase 3/4/5 shape. On a prepared draft: `success=true`, `category="ok"`, `pendingSupplyDraft=true`, `pendingDraft=false`, `source=null`, `remainingToday` decremented. All other outcomes have `pendingSupplyDraft=false`.
- **JS (`ai-chat.js`)** reloads the page when `data.pendingDraft === true || data.pendingSupplyDraft === true` so the server-rendered card appears; it never posts Confirm/Cancel itself; Clear removes both `#aiDraftCard` and `#aiSupplyDraftCard`; scrolling prefers `#aiDraftCard` or `#aiSupplyDraftCard`.
- **Page copy:** badge "Confirmed supply draft entry"; notice adds: *"After an indent lookup you can also ask for a draft supply from that indent's remaining balance ("is indent ka draft supply bana do") - it is shown on a supply draft card and nothing is saved until you confirm it (draft only, not approved or issued)."*; chip **"Draft supply from last indent (confirm first)"** (`data-prompt="Is indent ka draft supply bana do"`, placed after the indent chip); empty-state sentence preserved (`nothing is saved until you click Confirm on the draft card`) and extended with the supply hint; help line adds: *"Draft supplies are created from the indent's full current remaining balance and saved only after you click Confirm and save supply draft on the supply draft card, with your Supply Search permission - as a draft only (not approved or issued)."*
- **Audit log** (ASP.NET `ILogger`, Information, one line per attempt):

```
AI data entry audit: user=Admin, action=supply_create_draft, outcome=draft_ready, indentId=44082, indentNo=ZZ/AI/SUPPLY/2026/001, supplyId=(null), items=2, durationMs=..., timestampUtc=2026-12-28T...Z.
```

  - Actions: `supply_create_draft`, `supply_create_confirm`, `supply_create_cancel`.
  - Draft outcomes: `draft_ready`, `permission_denied`, `provider_error`, `provider_failed`, `extraction_failed`, `indent_required`, `ambiguous`, `office_required`, `not_found`, `closed`, `existing_draft`, `no_balance`, `validation_failed`, `error`.
  - Confirm outcomes: `ok`, `none`, `expired`, `stale`, `permission_denied`, `validation_failed`, `save_failed`.
  - Cancel outcomes: `cancelled`, `none`, `stale`.
  - Never logs message text, remarks, row values, SQL or keys.
- **Chat log lines:** `AI chat by {User} via {Provider} answered by supply draft entry: outcome={Outcome}, pendingSupplyDraft={PendingSupplyDraft}, latencyMs=…, historyMessages=…`; provider failure `AI chat by {User} via {Provider} failed during supply draft extraction: success=False, category={Category}, status={Status}, latencyMs={Latency}, tool=supply_create_draft.`; confirmation `AI supply draft confirmation by {User}: outcome={Outcome}, saved={Saved}, supplyId={SupplyId}.`; cancellation `AI supply draft cancellation by {User}: outcome={Outcome}.`
- **Failed turns:** provider failure during extraction is returned exactly like a Phase 3 failure (`provider_unavailable`/`rate_limited`/…, no paid fallback) and is **not** stored in history; the assistant message with "Draft supply ready - NOT saved yet." is stored with the turn, confirmation/cancel notices are appended by the controller.

---

## 7. Security, permissions and zero-cost properties

- **No arbitrary SQL / no AI SQL:** only the fixed parameterized queries in `SupplyDAL` / `IndentDAL` / `StockDAL` / `OfficeDAL` / `SupplyNumberGenerator` run. No new SQL was added for Phase 6; the only write is the existing `SupplyDAL.CreateSupplyDraft` + `EnsureValidInvoice(newId, true)` called after explicit Confirm with server-built parameters.
- **Explicit confirmation:** nothing reaches the database before the user submits the Confirm form with a valid antiforgery token matching the current draft id. A model reply (or injected text inside a reply) cannot trigger a save, and the draft card is server-rendered so the user reviews exactly what will be saved.
- **Permissions:** draft preparation, card visibility, Confirm and Cancel all use `PermissionService.Can("SupplySearch")` (admin bypass). Non-admin users without the module: refusal with 0 provider calls on send, card hidden, Confirm returns `permission_denied`, removes the draft and writes nothing. Grant/revoke takes effect on the next request.
- **Re-validation at Confirm:** indent existence and status (closed), existing draft, fresh remaining-balance equality, supply type/dispatch/packing options, case quantity, stock packing rules and `StockMaster` rows are re-checked immediately before saving, closing the gap between draft and save.
- **Prompt-injection resistance:** the extraction model only produces candidate header JSON that is parsed and validated deterministically; remarks and other packing text are stored as plain text (HTML-encoded in the card and in chat) and never logged.
- **Draft only:** `StatusID = 1`; stock not deducted; no approve/issue action exists in the AI code; confirmation notice states this and links to `/Supply/Edit/{id}` for the normal Supply screen workflow.
- **Secrets:** API keys never appear in pages, JSON, logs or prompts (re-verified with sentinel dummy keys).
- **Zero-cost:** one extraction call per draft request (700 output tokens max, temperature 0); permission-denied outcomes make 0 calls; Confirm and Cancel make 0 calls; deterministic refusals (indent required, closed, existing draft, no balance, ambiguous, not found) may still consume the extraction call because the header extraction happens first when configured/permitted; read-only tools, deterministic outcomes, limiter and free-tier-only providers are unchanged. No paid fallback on quota exhaustion.

---

## 8. Configuration

**No new settings.** `AI` and `AI:Chat` remain as in Phase 2/3/4/5 (`appsettings.json` unchanged in this phase; E2E verified the file hash). Caps are constants in `AiSupplyEntryService` (`MaxDraftAgeMinutes = 30`, `MaxRemarksLength = 250`, `MaxOtherPackingLength = 100`, `ExtractionMaxOutputTokens = 700`, `MinSupplyDate = 2000-01-01`, max date today + 1 year). No new Azure App Settings are needed for Phase 6.

---

## 9. Verification results

- **Build:** `dotnet build SupplyBranchWeb.csproj` → Build succeeded, **0 errors** (101 pre-existing warnings, none in the AI files).
- **Phase 6 E2E `e2e_ai_chat_supply.ps1` — 113/113 PASS** (LocalDB app instance on port 5099, local mock provider server on port 5097 with sentinel dummy keys for Gemini and Groq; temp user `zz_ai_supply` with POSTALSTAMP only, then SUPPLYSEARCH granted; admin password hash restored; cleanup verified no `zz_` users, UsersInfo 5 → 5, all `ZZ/AI/SUPPLY/%` indents/details/supplies/details/stock transactions removed, baseline counts 129/133/523/38/4/20/20/248/225/370/291, `StockMaster` snapshot unchanged, `appsettings.json` unchanged):
  - **APP 1 — no API keys:** chat page shows the supply-draft badge/notice with no card, no chips and no composer; a supply-draft message returns `not_configured`, no supply card, no data-entry audit line.
  - **APP 2 — confirmed supply draft entry with mock providers:**
    - **Page/assets:** Ready + four scope badges (`Read-only indent lookup`, `Confirmed indent draft entry`, `Confirmed supply draft entry`), supply notice/empty-state/help, chip `data-prompt="Is indent ka draft supply bana do"` / `Draft supply from last indent (confirm first)`, prior strings preserved, no card initially, no keys; served JS reloads on `pendingSupplyDraft`, removes `aiSupplyDraftCard` on clear, never posts Confirm/Cancel; stylesheet defines `.ai-draft-*`.
    - **A (permission denied):** non-admin without `SupplySearch` → deterministic refusal naming `Supply Search (Generate Draft)`, 0 provider calls, audit `supply_create_draft / permission_denied` for `zz_ai_supply`, no card, no keys; after granting `SUPPLYSEARCH` module the user has access.
    - **B (plain chat stays intact):** `Supply draft kaise banayein?`, `Supply kya hai?`, `How to create a supply draft?`, `Supply entry approve karo` → plain chat (base prompt, no extraction prompt, no TOOL DATA, reply verbatim, `pendingSupplyDraft=false`), no supply-draft audit, no card.
    - **C (invalid extraction output):** non-JSON reply → guidance reply ("could not prepare a supply draft… nothing was saved"), `pendingSupplyDraft=false`, 1 call; extraction request verified (supply extraction prompt with today's date, *"Do NOT extract items, denominations or quantities"*, *"Never invent values"*, one user message, `maxOutputTokens=700`, `temperature=0`); audit `extraction_failed`; no message text in logs.
    - **D (screenshot scenario):** `Treasury Office Quetta ka last indent ki denomination aur quantity batao` → Phase 4 `last_indent` with TOOL DATA for seeded indent `ZZ/AI/SUPPLY/2026/001` (Office 92, 2 items, total 2472), remembers the indent. Then *"Is indent ka draft supply bana do"* with empty extracted headers → `pendingSupplyDraft=true`, `pendingDraft=false`, `source=null`, `remainingToday` −1, reply "Draft supply ready - NOT saved yet." with Office `Treasury Officer, QUETTA`, Indent No, Supply Date today, `Service (default)`, `By Post (default)`, `Sheets (default)`, `Packing Qty: 0`, `Remarks: (none)`, lines `1. Service Postage - Rs. 3 - Balance pieces: 1800, Supply sheets: 10, Loose pieces: 120, Pieces per sheet: 168, Total pieces: 1800` and `2. Service Postage - Rs. 5 - Balance pieces: 672, Supply sheets: 4, Loose pieces: 0, Pieces per sheet: 168, Total pieces: 672`, total 2472, *"Prepared from your message using Google Gemini…"*; extraction request carries only the user's message; audit `draft_ready indentId=… items=2`; **no** supply/detail/stock-transaction rows written; card shows warning, fields, item rows, total 2472, `Items: 2`, Confirm/Cancel forms to `/AIChat/ConfirmSupply` and `/AIChat/CancelSupply` with token and the same 32-hex `draftId`, permission/help text; chat history shows the reply, no raw JSON/keys/HTML leak.
    - **E (replacement, stale, CSRF, cancel):** second valid request (indent B, explicit `By Hand` + `Case` packing) → replaced notice, normalized explicit fields, whole cases → `Packing Qty: 1` (1250 sheets = 1 case, 210000 pieces); only the new card remains, old draft id differs, nothing saved. Confirm with stale draft id → stale notice, current card stays pending, audit `stale`, 0 provider calls. ConfirmSupply POST without antiforgery token → HTTP 400, draft pending, nothing saved. Cancel current id → "Draft supply cancelled. Nothing was saved.", card gone, audit `cancelled`, 0 provider calls; Confirm after cancel → `none` "There is no pending supply draft to confirm. Nothing was saved."
    - **F (deterministic validation, 13 cases each 1 call, `pendingSupplyDraft=false`, no draft, audit `validation_failed`):** unreadable date `2026-13-45`, future date `2030-01-01`, old date `1999-12-31`, remarks 251 chars, unknown supply type `Gold`, invalid dispatch `Teleport`, invalid packing `Crate`, `Other` packing missing description, `Other` packing >100 chars, `Case` fractional (`Case quantity 0.01 is not a whole number…`), `Packet` automatic-stock refusal, `Labels` with no loose pieces, `Sheets` with no full sheets. No card, no supply rows, no stock transactions; 13 `validation_failed` audit lines for indents A/B/Labels; remarks/message text never logged.
    - **G (resolution and pre-save refusals):** fresh session generic supply request → `indent_required` ("Which indent should I prepare the supply draft for? … Nothing was saved."), audit; unknown indent number → `not_found`, audit with `indentNo`; ambiguous prefix `ZZ/AI/SUPPLY/2026/` → clarification listing 5 indents (newest first, `1. ZZ/AI/SUPPLY/2026/001 …`) and `and 4 more indents.`, `Nothing was saved.`, audit `ambiguous` with prefix; office `Quetta` → clarification listing both QUETTA offices (Asstt. Director Zonal Stamp Stores, Treasury Officer), no draft; unknown office `Atlantis Zorbistan` → `office_required`; explicit office `Asstt. Director, Zonal Stamp Stores, QUETTA` → latest indent of that office (Case indent B) with defaults and pending card, then Cancel → nothing saved; closed indent (007) → closed refusal, audit `closed` with indentId; indent with no details (008) → `no_balance`, audit; missing StockMaster row (006, cat 2 Rs. 2 denom 115) → "No StockMaster record was found for Service Postage Rs. 2 (category 2 / denomination 115)…", audit `validation_failed`; existing draft (009, seeded `StatusID=1`) → "This indent already has a draft supply (Supply ID #…). … Open the existing draft in the Supply screen: /Supply/Edit/… Nothing was saved.", audit `existing_draft`.
    - **H (valid options, defaults, escaping):** explicit all headers + aliases on labels-only indent (010): `supplyDate 2026-12-28`, `courier` → `By Courier`, `other` + `Cloth bag`, `Service`, remarks `SECRET SUPPLY 7788 <b>bold</b> & "quoted"` → valid draft (`Packing Qty: 0`, 50 loose, total 50), card shows `By Courier`, `Other`, `Other Packing Type: Cloth bag`, HTML-encoded remarks (`&lt;b&gt;…&quot;quoted&quot;`), no raw HTML/secret in logs, draft_ready audit items=1 without remarks; Cancel → nothing saved. Defaults: labels-only indent without headers → `Service (default)`, `Labels (default)`, packing qty 0, row `<td>Rs. 3</td><td>50</td><td>168</td><td>0</td><td>50</td><td>50</td>`. Public Postage indent (005, cat 1 Rs. 20 denom 20, 2 sheets + 25 loose = 225 at 100/sheet) → `Public Postage Stamps & Stationery (default)`, `Sheets (default)`, line `1. Public Postage - Rs. 20 - …`, card `<dd>Public Postage Stamps &amp; Stationery (default)</dd>`, rows/values verified.
    - **I (re-validation at Confirm):** pending draft for indent C (2 sheets = 336) then a draft supply row seeded directly → Confirm → "Supply draft NOT saved. This indent already has a draft supply (Supply ID #…). … /Supply/Edit/…", card gone, still only the seeded draft row (1 row for indent C), audit confirm `validation_failed`, no provider call. Pending draft for indent D (336) then an approved supply for 168 pieces seeded directly → Confirm → "Supply draft NOT saved. The indent's remaining balance has changed since this supply draft was prepared. Please ask again to prepare a new supply draft.", card gone, no draft row created, seeded approved row remains `StatusID=2`, audit `validation_failed`.
    - **J (permission revoked between prepare and Confirm):** `zz_ai_supply` with `SupplySearch` prepares draft for indent A (card visible, nothing saved) → revoke module → card hidden from page → Confirm with old id → permission refusal (`Supply Search (Generate Draft)`), nothing saved, card removed, 0 provider calls, audit `supply_create_confirm / permission_denied` for `zz_ai_supply`; module restored → user has both modules.
    - **K (Confirm saves a DRAFT only — indent A, full balance 2472):** fresh pending draft via remembered lookup indent → Confirm → success notice with `Supply ID: #<id>`, `Supply No: P-xxxx/QTA-xxxx/yy-yy`, `Invoice No: P-SP-xxxx/yy-yy(QTA)`, `Status: Draft (not approved, not issued)`, Office/Indent No/Indent ID/Supply Date today/Supply Type Service/Dispatch By Post/Packing Sheets/Packing Qty 0/Remarks (none)/Items 2/Total 2472, same-rules sentence, *"DRAFT only - the assistant did not approve, issue or change any supply status"*, *"stock is NOT deducted until the supply is approved and issued on the Supply screen"*, `Open Supply Draft: /Supply/Edit/<id>`, source line `Source: Supply draft (confirmed by you) — Treasury Officer, QUETTA — Indent No: … · Supply No: … · 2 item(s)`, card gone. DB: `SupplyMaster` row `StatusID=1`, `SupplyType=2`, date today, `IndentStatusID=7`, `By Post`/`Sheets`/qty 0, blank remarks/other; `SupplyDetail` rows `116:10:120:1800:168` and `118:4:0:672:168`; `StockTransaction` `116:OUT:0:0:10:120:Supply:<id>` and `118:OUT:0:0:4:0:Supply:<id>`; **`StockMaster` snapshot unchanged**; counts SupplyMaster +1, SupplyDetail +2, StockTransaction +2, indent A `IndentStatus=7` (StatusID stays 5), no approved/issued row for indent A; 0 provider calls on Confirm; audit confirm `ok` with `indentId/indentNo/supplyId/items=2/durationMs/timestampUtc` and log `AI supply draft confirmation by Admin: outcome=ok, saved=True, supplyId=…`; reloaded page keeps the persisted notice and source line; second Confirm with the same draft id → `none` notice, no duplicate rows, no provider call, audit `none`.
    - **L (embed / floating widget):** pending Case draft for indent B: card pending with `Packing Qty: 1`, 210000 pieces, nothing saved; `GET /AIChat?embed=1` renders `ai-embed-body`/`ai-chat-shell-embed` with the card forms posting to `/AIChat/ConfirmSupply?embed=1` and `/AIChat/CancelSupply?embed=1`; embed Confirm redirects to `/AIChat?embed=1`, keeps embed layout, shows success notice with `Packing Type: Case`, `Packing Qty: 1`, `Total pieces (all items): 210000`, card gone; DB `SupplyMaster` `1:2:<today>:Case:1:By Post:7`, detail `116:1250:0:210000:168`, stock OUT `116:OUT:0:0:1250:0`, indent B `IndentStatus=7`, no approved/issued; 0 provider calls, counts +1/+1/+1, audit confirm `ok` with `items=1`. Pending labels draft on `/AIChat?embed=1` shows embed form actions; embed Cancel redirects to `/AIChat?embed=1` with "Draft supply cancelled. Nothing was saved.", card gone, nothing saved, 0 provider calls, audit cancel `cancelled`.
    - **M (clear chat):** pending draft for indent J discarded by Clear → empty state, card gone, no row saved; Confirm with old draft id → `none`, nothing saved, 0 provider calls; log `AI chat history cleared by Admin (pending indent/supply drafts and remembered indent discarded).`; generic supply request afterwards → `indent_required` again (remembered indent cleared too), audit `indent_required` ≥ 2.
    - **N (provider failures):** 500 during supply extraction → `provider_unavailable`, `statusCode=500`, `pendingSupplyDraft=false`, `source=null`, 1 call, failed turn not stored (chat rows unchanged), no card, audit `provider_failed`; 429 → `rate_limited`, `statusCode=429`, `retryAfterSeconds=17`, message contains "NOT sent to any paid service", `pendingSupplyDraft=false`, 1 call, failed turn not stored, audit `provider_failed` ≥ 2.
    - **O (hygiene / end state):** logs never contain dummy keys, `Password=`, `SECRET SUPPLY 7788`, user message text, `INSERT INTO`, `DELETE FROM` or `SELECT `; 55 data-entry audit lines covering draft/confirm/cancel for Admin and `zz_ai_supply` with outcomes `draft_ready`, `validation_failed`, `extraction_failed`, `indent_required`, `not_found`, `ambiguous`, `office_required`, `closed`, `no_balance`, `existing_draft`, `provider_failed`, `stale`, `cancelled`, `ok`, `none`, `permission_denied`. End state: 10 seeded indents, 5 test supplies (4 drafts + 1 seeded approved, 0 issued), 4 detail rows, 3 stock OUT rows; totals = baseline + expected; `StockMaster` snapshot unchanged; final admin page has no keys; test user still has POSTALSTAMP + SUPPLYSEARCH.
  - **Cleanup & integrity:** UsersInfo 5 → 5, no `zz_%` users, all `ZZ/AI/SUPPLY/%` rows removed, baseline counts restored (IndentMaster 129, Office 133, IndentDetail 523, IssueMaleList 38, SinglMaleList 4, InvoiceRegister 20, PendingInvoice 20, PhilatelicSupply 248, SupplyMaster 225, SupplyDetail 370, StockTransaction 291), `StockMaster` snapshot unchanged, `appsettings.json` hash unchanged.
- **Regressions after final code state:** Phase 5 E2E `e2e_ai_chat_entry.ps1` → **77/77 PASS**; Phase 4 E2E `e2e_ai_chat_tools.ps1` → **67/67 PASS**; Phase 3 E2E `e2e_ai_chat.ps1` → **83/83 PASS**; Phase 2 E2E `e2e_ai.ps1` → **49/49 PASS**; floating widget smoke `smoke_fab.ps1` → **15/15 PASS** (`RESULT pass=15 fail=0`). Note: one Phase 5 E2E assertion (N2) was updated for the new Clear-chat log wording `(pending indent/supply drafts and remembered indent discarded)` introduced in this phase; every other Phase 5 check passed unchanged.
- **Not verified:** (1) real-browser JS behaviour (page reload after `pendingSupplyDraft=true`, chip click, Clear removing the card, scroll to card) — code-reviewed and served JS/CSS checked for the hooks, but no browser automation/Node available here. After deploying, send one supply request after an indent lookup and confirm the supply draft card appears without a manual refresh. (2) Draft **expiry** after 30 minutes and the expired-confirm path are implemented and code-reviewed but not exercised end-to-end (would need a 30-minute wait or clock manipulation). (3) `save_failed` (DAL failure) is implemented and code-reviewed but not forced in E2E. (4) Extraction quality of the real free-tier models is not tested with live API calls (E2E uses a mock provider); unexpected JSON returns the deterministic `extraction_failed` guidance. (5) Concurrent Confirm clicks from two tabs for the same draft are not load-tested; session draft is removed on first success and stale/second Confirm gets `none` or `validation_failed` (existing draft).
- **LocalDB note:** the real Azure SQL server was not reachable from this machine during testing; all E2E runs used the same app against LocalDB `SupplyDB`. No schema change was made.

---

## 10. Known limitations / next phases

- **Create-only, draft only.** No update, delete, approve, issue, stock deduction or status change from the assistant; other data entry (new indent is Phase 5) is not available. The assistant says so when asked.
- **Supply always from the indent's full current remaining balance.** Partial supply quantities are not supported from chat; the user can still edit a saved draft in the Supply screen. `Case` packing requires a whole number of cases.
- **One pending supply draft per session** — preparing a new draft replaces the old unsaved one (stated in the reply); the draft is per browser session and is lost on logout/restart/expiry. Two browser tabs share the same session draft, so the older tab's card is rejected as `stale`.
- **Remembered indent** lasts 120 minutes in the same session and is set by the last successful `last_indent` lookup or single-match `indent_search`; Clear chat removes it. If no indent is remembered, the user must include the indent number or office.
- **Trigger is keyword/rule based.** Unusual phrasing that omits `supply/supplies/سپلائی` or a create verb falls back to Phase 5/Phase 4/plain chat; how-to/definition questions stay plain chat. `Packet` packing and `Other` packing without a description are rejected with clear messages.
- **Extraction depends on the model copying optional header values exactly.** Validation catches bad dates, types, packing and lengths with a specific message, and the user resends the request (no partial correction loop yet). Items are never taken from the model.
- **Free-tier quota/privacy:** each draft request sends the user's message (which may contain remarks) to the selected free provider, and one provider call is consumed even when validation later fails; Confirm/Cancel make no calls. Free prompts may be used by providers to improve their products.
- **Provider note:** Gemini Free Tier remains the primary provider; Groq Free API remains the optional second provider (used only if the admin selects it). DeepSeek's official API was evaluated on 28 December 2026 and is **paid prepaid** (e.g. `deepseek-flash` $0.15–$0.30 input / $0.60–$1.20 output per 1M tokens, no published free tier), so it was not added under the zero-cost rule.
- **Deployment:** all AI phases (including Phase 6) are local until published to Azure (`supplybranch`). No new Azure App Settings are needed for Phase 6.
- **Next:** as agreed with the user.
