# AI Assistant — Phase 5: Confirmed Indent Draft Entry

**Status:** Completed and verified (build 0 errors; E2E `e2e_ai_chat_entry.ps1` **77/77 PASS**; Phase 4 regression `e2e_ai_chat_tools.ps1` **67/67 PASS**; Phase 3 regression `e2e_ai_chat.ps1` **83/83 PASS**; Phase 2 regression `e2e_ai.ps1` **49/49 PASS**)
**Date:** 28 December 2026
**Depends on:** [Phase 4 — Read-Only Database Search Tools](Phase4-readonly-tools.md)

---

## 1. What this phase delivers

- **Create-only indent drafts from chat, saved only after the user explicitly confirms** on the existing `/AIChat` page. No schema change, no new NuGet package, no new Azure App Settings.
- **App-side deterministic trigger** (`AiIndentEntryService.IsEntryIntent`): the **application**, not the model, decides when a message is an indent-entry request. It runs only after the provider-configured and local-limit checks and **before** the Phase 4 read-only tools.
- **One provider call to extract fields only**: the model receives a dedicated extraction prompt and must reply with one JSON object (office, indent number, date, remarks, items). The model does not write to the database, does not see SQL and never decides validity.
- **Deterministic server-side validation** of every extracted field against the live database: office against the office list, indent number against the Indent register, date range, remarks length, item count, categories from `IndentDAL.GetCategories()`, denomination and **PiecesPerSheet from the Denomination table** (joined with `UnitConversionMaster`), Service Postage not mixed with other categories, whole-number quantity caps, no duplicate category/denomination lines.
- **Pending draft in the server-side session** (`sb_ai_pending_indent`, bound to the signed-in username, one draft per session, 30-minute expiry). Nothing is written to the database at this stage.
- **Server-rendered draft card** on `/AIChat` ("New indent draft — waiting for your confirmation", "Nothing has been saved yet.") showing office, indent no, date, remarks (HTML-encoded), item table with pieces per sheet and totals, and **Confirm and save** / **Cancel draft** POST forms with antiforgery token and a per-draft id (32 hex chars).
- **Confirm re-checks everything** before saving: `IndentEntryer` permission, draft id (stale drafts rejected), expiry, office still exists, indent number still free, catalog and Service Postage rules, quantities. It then calls the **existing `IndentDAL.SaveIndent(master, items)`** — the same method the Indent entry screen uses. Default status rows (`IndentStatus=0`, `StatusID=5`) are set by the table defaults exactly as on the entry screen; the assistant never approves, issues or changes any status.
- **Post/Redirect/Get**: after Confirm or Cancel the browser is redirected to `/AIChat` and the outcome is appended to the chat history as a server-written notice (with a source line `Indent entry (confirmed by you) — <office> · Indent No: <no> · <n> item(s)` on success).
- **Permission model reuses existing rules**: preparing a draft, seeing the draft card and confirming all need `PermissionService.Can("IndentEntryer")` (admin bypass). Non-admin users without it get a server-written refusal with **zero provider calls**. Revoking the module hides the card and blocks Confirm on the next request.
- **Audit log** for every draft / confirm / cancel attempt: user, action, outcome, office id, indent no, indent id, items, duration, UTC timestamp. Message text, remarks and SQL are never logged; chat log lines record the outcome only.
- **Honest scope messaging**: badge **"Confirmed indent draft entry"** added next to "Read-only indent lookup"; the notice now says the assistant "cannot edit, delete, approve or issue records" and "nothing is saved until you click **Confirm and save**"; empty state and help updated; new suggestion chip `New indent draft (confirm first)`; stock, supply, invoices, files and reports remain unconnected and other data entry is not available.

---

## 2. Architecture and flow

```
POST /AIChat/Send
  ▼
AiChatService.SendAsync
  ├── auth / empty / length / not_configured checks (Phase 3)
  ├── AiChatRateLimiter.TryConsume (local per-minute / per-day limit, Phase 3)
  ├── AiIndentEntryService.IsEntryIntent(message)        ← Phase 5, runs before Phase 4 tools
  │     ├── no  → Phase 4 AiDataToolService.TryRun → plain chat (unchanged)
  │     └── yes → HandleEntryAsync → AiIndentEntryService.PrepareDraftAsync
  │             ├── permission gate (IndentEntryer, admin bypass) → deterministic refusal, 0 calls
  │             ├── provider.GenerateAsync(extraction prompt, 1 user message, 700 tokens, temp 0)
  │             │     └── provider failure → turn fails as in Phase 3 (not stored), audit provider_failed
  │             ├── ParseExtracted (JSON only; else extraction_failed guidance, nothing saved)
  │             ├── ResolveOfficeName (unique / ambiguous list / office_required)
  │             ├── ValidateAndBuildDraft (deterministic DB checks; else validation_failed + reason)
  │             └── session.SetString("sb_ai_pending_indent", draft) → pendingDraft = true
  │                   reply = deterministic "Draft indent ready — NOT saved yet." summary
  │                   (JS sees pendingDraft=true and reloads the page to show the draft card)
  ▼
GET /AIChat  → server renders draft card only if user has IndentEntryer and a non-expired draft exists
  ├── POST /AIChat/ConfirmIndent (antiforgery + draftId) → ConfirmPendingDraft
  │     ├── none / expired / stale / permission_denied / validation_failed (removes draft)
  │     ├── save_failed → draft kept pending, "Nothing was saved (the database transaction was rolled back)…"
  │     └── ok → IndentDAL.SaveIndent → read back IndentID → draft removed → notice + source appended → redirect
  └── POST /AIChat/CancelIndent (antiforgery + draftId) → CancelPendingDraft → draft removed → notice → redirect
```

| File | Purpose |
|---|---|
| `Services/AI/AiIndentEntryModels.cs` | `AiIndentDraftItem`, `AiIndentDraft`, `AiEntryOutcome`, `AiEntryConfirmResult` |
| `Services/AI/AiIndentEntryService.cs` | Trigger regex, extraction prompt, JSON parsing, deterministic validation, pending draft session handling, Confirm/Cancel, `SaveIndent` call, replies, audit logging |
| `Services/AI/AiToolModels.cs` | Added `AiOfficeMatchKind` / `AiOfficeMatch` |
| `Services/AI/AiDataToolService.cs` | Added public `ResolveOfficeName(text)` wrapping the existing office resolver; `HowToRegex` extended with `kya hai/hain/hoti/hota/hote` and `what is/are` so definition questions stay plain chat |
| `DataAccess/IndentDAL.cs` | Added **SELECT-only** `GetIndentIDByNo(indentNo)` and `GetDenominationEntryOptions(categoryID)` (joins `UnitConversionMaster` + `Denomination`); reused `Exists`, `GetCategories`, `SaveIndent` |
| `Services/AI/AiChatModels.cs` | `AiChatTurnResult.PendingDraft` |
| `Services/AI/AiChatService.cs` | Injects `AiIndentEntryService`; routes entry intent via `HandleEntryAsync`; `Clear()` also discards the pending draft; new `AppendAssistantNotice(content, source)`; system prompt updated |
| `Models/AiChatViewModel.cs` | `PendingDraft` property |
| `Controllers/AIChatController.cs` | Injects `AiIndentEntryService`; `Index` loads pending draft when permitted; `Send` JSON adds `pendingDraft`; new `[HttpPost][ValidateAntiForgeryToken] ConfirmIndent` / `CancelIndent` (PRG redirect to `Index`); logs outcomes |
| `Views/AIChat/Index.cshtml` | Draft card markup/forms, badge, notice, chip, empty state, help |
| `wwwroot/js/ai-chat.js` | Reloads the page when `data.pendingDraft === true`; Clear removes `#aiDraftCard`; never posts Confirm/Cancel itself |
| `wwwroot/css/site.css` | `.ai-draft-card`, `.ai-draft-head`, `.ai-draft-fields`, `.ai-draft-table-wrap`, `.ai-draft-table`, `.ai-draft-total`, `.ai-draft-actions`, `.ai-draft-form` |
| `Program.cs` | DI: `AddScoped<AiIndentEntryService>()` before `AddScoped<AiChatService>()` |
| `appsettings.json` | **Unchanged** — no new settings |

---

## 3. Trigger, priority and routing

Order inside `AiChatService.SendAsync`: `not_configured` check → local limiter → **indent entry trigger** → Phase 4 read-only tools → plain chat. A locally limited or unconfigured request therefore never reaches the entry trigger (no audit, no provider call).

`IsEntryIntent(message)` returns true when **all** of these hold:

1. The message contains the word `indent`/`indents` or `انڈینٹ`.
2. It is **not** a how-to / definition question: `kaise`, `kesay`, `kese`, `how to/do/can/does`, `explain`, `explanation`, `difference(s)`, `define`, `definition`, `meaning`, `matlab`, `versus`, `vs`, `kya hai/hain/hoti/hota/hote`, `what is/are`.
3. It contains a create/add/save verb: `create`, `add`, `enter`, `entry`, `save`, `banayein`, `banayen`, `banaye`, `banao`, `banaen`, `bana do`, `banade`, `daalo`, `daal do`, `darj`, `likh do` — or `new|naya|nayi|naye` **directly before** `indent(s)`.

Because `new`/`naya` only counts when placed right before `indent(s)`, an indent number such as `NEW-123` in "indent number NEW-123 dikhao" stays a Phase 4 read-only lookup.

| Message | Route |
|---|---|
| `Naya indent banayein: office Treasury Office Quetta, indent no ZZ/AI/ENTRY/2026/001, date 2026-12-28, Service Postage 2 Rs 10 sheets` | Indent draft entry |
| `New indent: office Treasury Office Quetta, …` | Indent draft entry |
| `indent banao Treasury Office Quetta …` | Indent draft entry |
| `Indent kaise banayein?` / `Indent kya hai?` / `How to create an indent?` | Plain chat (1 provider call, no draft, no entry audit) |
| `indent number NEW-123 dikhao` | Phase 4 `indent_search` (no provider call, no entry audit) |
| `Treasury Office Quetta ka last indent …` | Phase 4 `last_indent` |

If a draft is prepared while another pending draft exists in the same session, the new draft replaces it and the reply adds: "This replaces your previous unsaved draft (the old draft was not saved)."

---

## 4. Extraction prompt, JSON schema and deterministic validation

**Extraction call:** `SystemPrompt = ExtractionPrompt` (with `{TODAY}` replaced by the server's date, `yyyy-MM-dd`), **one** user message (the user's text only — earlier chat history is not sent), `MaxOutputTokens = 700`, `Temperature = 0`. Gemini and Groq both use their existing payload shapes (`generationConfig.maxOutputTokens` / `max_completion_tokens`).

**Schema requested from the model** (no Markdown, one JSON object only):

```json
{"office":"<office name from the message>","indentNo":"<indent number exactly as written>","indentDate":"<YYYY-MM-DD or empty>","remarks":"<remarks or empty>","items":[{"category":"<category name or empty>","denomination":2,"sheets":1,"loosePieces":0}]}
```

The prompt tells the model to copy values exactly, never invent them, treat sheets/reams as `sheets` and loose pieces as `loosePieces`, never multiply by pieces per sheet (the app does that), copy the category stated on that item or earlier in the message (or `""` if none), use today for "today/aaj" and `""` for a missing date.

**Parsing:** the reply must be a JSON object (code fences are tolerated by the parser). Anything else → deterministic guidance reply "I could not prepare an indent draft from that message, and nothing was saved. Please send all details in one message: …" and audit `extraction_failed`.

**Validation (all server-side, in order; first failure stops with `Draft not created and nothing was saved. <reason>`):**

| Check | Rule / example error |
|---|---|
| Indent number | Required, single line, max 100 chars; must not already exist (`IndentDAL.Exists`) — "Indent No '…' already exists in the Indent register. Please choose a different number." |
| Indent date | Empty → today. Otherwise parsed with common formats (`yyyy-MM-dd`, `d/M/yyyy`, `dd-MM-yyyy`, `d MMM yyyy`, …); unreadable → "The indent date could not be read…"; must be within **2000-01-01 … today + 1 year** |
| Remarks | Single line, max 500 chars (blank stored as NULL by `SaveIndent`, as on the entry screen) |
| Items | At least 1, at most 20 |
| Category | Must be one of the live categories from `GetCategories()` (currently Acknowledgment Due Card, Inland Envelopes, Post Card, Public Postage, Service Postage). **Empty category is never guessed** — "The category is missing for one item (Rs. x). … Available categories: …"; unknown → "Category '…' was not found. Available categories: …" |
| Denomination | Must be a positive number and exist for that category in `GetDenominationEntryOptions(categoryID)` — otherwise lists available denominations |
| Sheets / Loose pieces | Whole numbers only (fractions rejected), not negative, caps 1,000,000 sheets / 10,000,000 loose pieces per item |
| Quantity | `sheets × PiecesPerSheet + loose` must be > 0 and fit in Int32; PiecesPerSheet must be > 0 in the DB |
| Duplicate line | Same category + denomination twice → "Denomination Rs. x appears more than once for <category>. Please combine it into one line." |
| Service Postage | Cannot be mixed with any other category in one indent ("Keep Service Postage items alone, or remove them.") |
| Total | Grand total pieces must fit in Int32 |

Pieces per sheet is always taken from the database, never from the model. Validated drafts get a random `DraftId` (`Guid.NewGuid().ToString("N")`), `UserName`, `CreatedUtc` (UTC) and are stored as JSON in session key `sb_ai_pending_indent`.

**Draft reply (deterministic, server-written, not model-phrased):**

```
Draft indent ready — NOT saved yet.
Check the draft card below and click "Confirm and save" to save it, or "Cancel draft" to discard it. Nothing is written to the Indent register until you confirm. The draft expires in 30 minutes or when you clear the chat.

Office: Treasury Officer, QUETTA
Indent No: ZZ/AI/ENTRY/2026/001
Indent Date: 2026-12-28 (28 Dec 2026)
Remarks: …
Items: 2
1. Public Postage — Rs. 2 — Sheets: 3, Loose pieces: 5, Pieces per sheet: 90, Total pieces: 275
2. Public Postage — Rs. 10 — Sheets: 2, Loose pieces: 0, Pieces per sheet: 100, Total pieces: 200
Total pieces (all items): 475
Prepared from your message using Google Gemini and checked against the office list and denomination tables in Supply Branch. Saving this draft needs the Indent Entryer permission.
```

(Provider display name is `Google Gemini` or `Groq`.)

---

## 5. Pending draft, draft card, Confirm and Cancel

**Session state:** `sb_ai_pending_indent` holds one draft per session, bound to the username that created it. It is discarded when: the draft is confirmed, cancelled, stale/expired/permission-denied/validation-failed on Confirm, the chat is cleared (`Clear()` → "AI chat history cleared by <user> (pending indent draft discarded)."), or the session ends (8-hour idle timeout or app restart). **30-minute expiry** is checked when the draft is read/confirmed; an expired draft is removed and Confirm returns "The pending indent draft expired (drafts are valid for 30 minutes). Nothing was saved. …".

**Draft card** (`Views/AIChat/Index.cshtml`): rendered server-side only when the signed-in user passes `Can("IndentEntryer")` and holds a non-expired draft. Contains:
- heading "New indent draft — waiting for your confirmation" and "**Nothing has been saved yet.**";
- definition list Office / Indent No / Indent Date (`yyyy-MM-dd (dd MMM yyyy)`) / Remarks (`(none)` when blank) — all Razor-encoded;
- items table: #, Category, Denomination (`Rs. x`), Sheets, Loose pieces, Pieces per sheet, Total pieces; footer "Total pieces (all items): N";
- form `POST /AIChat/ConfirmIndent` with antiforgery token + hidden `draftId` and button `Confirm and save` (`#aiDraftConfirmButton`);
- form `POST /AIChat/CancelIndent` with antiforgery token + hidden `draftId` and button `Cancel draft` (`#aiDraftCancelButton`);
- help line: saving needs the Indent Entryer permission and uses the same rules as the Indent entry screen; blank remarks are saved as no remarks.

Both POST actions require a valid antiforgery token (missing token → HTTP 400) and redirect back to `/AIChat` (PRG).

**Confirm (`ConfirmPendingDraft(draftId)`, in order):**

| Step | Outcome | Result |
|---|---|---|
| No draft / draft belongs to another user | `none` | "There is no pending indent draft to confirm. Nothing was saved." |
| Older than 30 minutes | `expired` | draft removed, expiry message |
| `draftId` supplied and different from the current draft's id | `stale` | nothing changed, current draft stays pending ("That draft is no longer the current draft. Nothing was saved. Please review the latest draft card on this page.") |
| No `IndentEntryer` permission (admin bypass) | `permission_denied` | draft removed, permission refusal |
| Re-validation fails: office no longer exists, indent number now taken, category/denomination missing, Service Postage mix, quantities invalid, pieces-per-sheet not configured, indent no invalid | `validation_failed` | draft removed, "Indent NOT saved. <reason>" (e.g. "Indent No '…' already exists in the Indent register. Nothing was saved. Please create a new draft with a different number.") |
| `IndentDAL.SaveIndent(master, items)` returns false or throws | `save_failed` | **draft kept pending**, "The indent could not be saved right now. Nothing was saved (the database transaction was rolled back). Your draft is still pending — you can click Confirm and save again, or Cancel draft." |
| Saved | `ok` | draft removed; IndentID read back via SELECT; notice + source appended to chat history |

**On success** the server-written notice is:

```
Indent saved successfully (confirmed by you).
Indent ID: #<id>
Office: Treasury Officer, QUETTA
Indent No: ZZ/AI/ENTRY/2026/001
Indent Date: 2026-12-28 (28 Dec 2026)
Remarks: …
Items: 2
Total pieces (all items): 475
Saved with the same rules as the Indent entry screen (Indent Entryer permission, Service Postage kept separate, pieces per sheet from the denomination table). The saved indent has the app's default status; the assistant did not approve, issue or change any status.
Open Indent Details: /Indent/Details/<id>
```

and the source line stored with it is `Indent entry (confirmed by you) — Treasury Officer, QUETTA · Indent No: ZZ/AI/ENTRY/2026/001 · 2 item(s)`. Confirm makes **zero provider calls** — the draft already holds validated IDs and quantities.

**What is saved:** `IndentDAL.SaveIndent` inserts `IndentMaster` (`IndentNo`, `IndentDate`, `OfficeID`, `Remarks` — blank becomes NULL) and `IndentDetail` rows (`IndentID`, `CategoryID`, `DenominationID`, `SheetQty`, `PieceQty`, `PiecesPerSheet`, `TotalPieces`) inside its existing transaction. `IndentStatus` and `StatusID` take the table defaults (0 and 5), identical to a manual save on the Indent entry screen. No approve, issue or status-update method exists anywhere in the AI code.

**Cancel (`CancelPendingDraft(draftId)`):** no draft/other user → `none`; `draftId` mismatch → `stale` (current draft kept); otherwise the draft is removed and the notice "Draft indent cancelled. Nothing was saved." (`cancelled`). Zero provider calls, zero DB writes.

---

## 6. UI, JSON and audit logging

- **Send JSON** adds `pendingDraft` (boolean) to the Phase 3/4 shape. On a prepared draft: `success=true`, `category="ok"`, `pendingDraft=true`, `source=null`, `remainingToday` decremented. All other outcomes (plain chat, read-only tools, deterministic refusals) have `pendingDraft=false`.
- **JS (`ai-chat.js`)** reloads the page when `data.pendingDraft === true` so the server-rendered card appears; it never posts Confirm/Cancel itself (both are plain HTML forms). Clear chat removes `#aiDraftCard`.
- **Page copy:** badge "Confirmed indent draft entry"; notice "… It can prepare a new indent draft from your message for the Indent register, and nothing is saved until you click **Confirm and save** on the draft card; it cannot edit, delete, approve or issue records. Stock, supply, invoices, files and reports are not connected yet."; chip "New indent draft (confirm first)" with prompt `Naya indent banayein: office Treasury Office Quetta, indent no ZZ/AI/ENTRY/2026/001, date 2026-12-28, Service Postage 2 Rs 10 sheets`; help line mentions drafts are saved only after Confirm and save.
- **Audit log** (ASP.NET `ILogger`, Information, one line per attempt):

```
AI data entry audit: user=Admin, action=indent_create_draft, outcome=draft_ready, officeId=92, indentNo=ZZ/AI/ENTRY/2026/001, indentId=(null), items=2, durationMs=1234, timestampUtc=2026-12-28T…Z.
```

  - Actions: `indent_create_draft`, `indent_create_confirm`, `indent_create_cancel`.
  - Draft outcomes: `draft_ready`, `permission_denied`, `ambiguous`, `office_required`, `validation_failed`, `extraction_failed`, `provider_failed`, `provider_error`, `error`.
  - Confirm outcomes: `ok`, `none`, `expired`, `stale`, `permission_denied`, `validation_failed`, `save_failed`.
  - Cancel outcomes: `cancelled`, `none`, `stale`.
  - Never logs message text, remarks, row values, SQL or keys.
- **Chat log lines:** `AI chat by {User} via {Provider} answered by indent data entry: outcome={Outcome}, pendingDraft={PendingDraft}, latencyMs=…, historyMessages=…`; provider failure `AI chat by {User} via {Provider} failed during indent draft extraction: success=False, category={Category}, status={Status}, latencyMs={Latency}, tool=indent_create_draft.`; confirmation `AI indent draft confirmation by {User}: outcome={Outcome}, saved={Saved}.`; cancellation `AI indent draft cancellation by {User}: outcome={Outcome}.`
- **Failed turns:** provider failure during extraction is returned exactly like a Phase 3 failure (`provider_unavailable`/`rate_limited`/…, no paid fallback) and is **not** stored in history; the assistant message with "Draft indent ready…" is stored with the turn, the confirmation/cancel notices are appended by the controller.

---

## 7. Security, permissions and zero-cost properties

- **No arbitrary SQL / no AI SQL:** only the fixed parameterized queries in `IndentDAL`/`OfficeDAL` run. The two new DAL helpers are SELECT-only (`GetIndentIDByNo`, `GetDenominationEntryOptions`). The only write is the existing `IndentDAL.SaveIndent` called with server-built `IndentMasterModel` + `DataTable` after explicit Confirm.
- **Explicit confirmation:** nothing reaches the database before the user submits the Confirm and save form with a valid antiforgery token matching the current draft id. A model reply (or injected text inside a reply) cannot trigger a save, and the draft card is server-rendered so the user reviews exactly what will be saved.
- **Permissions:** draft preparation, card visibility, Confirm and Cancel all use `PermissionService.Can("IndentEntryer")` (admin bypass). Non-admin users without the module: refusal with 0 provider calls on send; card hidden; Confirm returns `permission_denied`, removes the draft and writes nothing. Grant/revoke takes effect on the next request.
- **Re-validation at Confirm:** office existence, duplicate indent number, denomination catalog, Service Postage rule and quantities are re-checked against the DB immediately before saving, closing the gap between draft and save.
- **Prompt-injection resistance:** the extraction model only produces candidate JSON that is parsed and validated deterministically; remarks are stored as plain text (HTML-encoded in the card and in chat) and never logged.
- **Secrets:** API keys never appear in pages, JSON, logs or prompts (re-verified with sentinel dummy keys).
- **Zero-cost:** one extraction call per draft request (700 output tokens max, temperature 0); permission-denied outcomes make 0 calls; Confirm and Cancel make 0 calls; read-only tools, deterministic outcomes, limiter and free-tier-only providers are unchanged. No paid fallback on quota exhaustion.

---

## 8. Configuration

**No new settings.** `AI` and `AI:Chat` remain as in Phase 2/3/4 (`appsettings.json` unchanged in this phase; E2E verified the file hash). Caps are constants in `AiIndentEntryService` (`MaxDraftAgeMinutes=30`, `MaxItems=20`, `MaxSheetsPerItem=1000000`, `MaxLoosePiecesPerItem=10000000`, `MaxIndentNoLength=100`, `MaxRemarksLength=500`, `ExtractionMaxOutputTokens=700`, `MinIndentDate=2000-01-01`). No new Azure App Settings are needed for Phase 5.

---

## 9. Verification results

- **Build:** `dotnet build SupplyBranchWeb.csproj` → Build succeeded, **0 errors** (101 pre-existing warnings, none in the new AI code).
- **Phase 5 E2E `e2e_ai_chat_entry.ps1` — 77/77 PASS** (LocalDB app instance on port 5099, local mock provider server on port 5097 with sentinel dummy keys for Gemini and Groq; temp user `zz_ai_entry` with only POSTALSTAMP; admin password hash restored; cleanup verified no `zz_` users, UsersInfo 5 → 5, all `ZZ/AI/ENTRY/%` indents/details removed, baseline counts 129/133/523/38/4/20/20/248, `appsettings.json` unchanged):
  - **APP 1 — no API keys:** chat page shows the draft-entry badge/notice with no card and no composer; an indent-entry message returns `not_configured` with no draft, no entry audit line.
  - **APP 2 — confirmed indent entry with mock providers:**
    - **Page/assets:** Ready + both scope badges, draft-entry notice, draft chip/empty-state/help, no card initially, no keys; served JS reloads on `pendingDraft === true`, removes `#aiDraftCard` on clear and never posts Confirm/Cancel; stylesheet defines `.ai-draft-*`.
    - **A (permission denied):** non-admin without `IndentEntryer` → deterministic refusal, 0 provider calls, audit `indent_create_draft / permission_denied` for `zz_ai_entry`, no card, no DB row.
    - **B (plain chat / read-only stay intact):** `Indent kaise banayein?`, `Indent kya hai?`, `How to create an indent?` → plain chat (base prompt, no TOOL DATA, no extraction prompt, no entry audit); `indent number NEW-123 dikhao` → Phase 4 `no_data` reply with 0 provider calls and no entry audit.
    - **C (invalid extraction output):** non-JSON reply → guidance reply ("could not prepare an indent draft…"), `pendingDraft=false`, 1 call; extraction request verified (extraction system prompt with today's date, one user message, `maxOutputTokens=700`, `temperature=0`); audit `extraction_failed`; message text not logged.
    - **D/E (office):** `Quetta` → clarification listing both QUETTA offices, audit `ambiguous` with indent no; `Atlantis Zorbistan` → `office_required` reply, audit `office_required`.
    - **F (validation, 13 cases, each 1 call, `pendingDraft=false`, audit `validation_failed` office 92):** duplicate indent no (existing register number), denomination Rs. 9 not in Public Postage, Service Postage mixed with Public Postage, unknown category 'Gold Stamps' (lists all 5), empty category (not guessed, lists categories), empty items, unreadable date `2026-13-45`, out-of-range date `2030-01-01`, negative sheets, fractional sheets, duplicate denomination line, zero-quantity item, missing indent number. No draft card and no DB rows after all 13; remarks/message text never logged.
    - **G (valid Gemini draft):** reply "Draft indent ready — NOT saved yet." with office 92, indent no, date `2026-12-28 (28 Dec 2026)`, item lines (Public Postage Rs. 2: 3 sheets + 5 loose = 275 with 90/sheet; Rs. 10: 2 sheets = 200 with 100/sheet), total 475, "Prepared from your message using Google Gemini"; `pendingDraft=true`, `source=null`, `remainingToday` −1; extraction request carries only the user's message; audit `draft_ready officeId=92 items=2`; DB counts unchanged; card shows HTML-encoded remarks (`&lt;b&gt;bold&lt;/b&gt; &amp; &quot;quoted&quot;`, no raw HTML), totals, Confirm/Cancel forms with token, 32-hex `draftId`, help line; chat log `outcome=draft_ready, pendingDraft=True` without message/remarks.
    - **H (replacement):** second valid draft (Service Postage only: Rs. 2 1 sheet + 10 loose = 178, Rs. 5 1 sheet = 168, total 346, date 2026-12-29, remarks none) → reply mentions "This replaces your previous unsaved draft (the old draft was not saved)."; new card with new draft id; still no DB rows.
    - **I/J (stale, CSRF, cancel):** Confirm with the old draft id → stale notice, current draft still pending, audit `stale`; POST Confirm without antiforgery token → HTTP 400, draft stays; Cancel with current id → "Draft indent cancelled. Nothing was saved.", card gone, audit `cancelled`, 0 provider calls; Confirm after cancel → `none` notice, audit `none`.
    - **K (Confirm saves):** fresh draft → Confirm (token + current id) → success notice with `Indent ID: #<id>`, office/no/date/remarks/items 2/total 475, "the assistant did not approve, issue or change any status", `Open Indent Details: /Indent/Details/<id>`, card gone; **1 master row** (OfficeID 92, date 2026-12-28, remarks exact, `IndentStatus=0`, `StatusID=5`) and **2 detail rows** verified by joining Denomination (`1:2.00:3:5:90:275`, `1:10.00:2:0:100:200`); 0 provider calls on Confirm; audit `indent_create_confirm / ok / indentId=<id> / items=2` and log `AI indent draft confirmation by Admin: outcome=ok, saved=True.`; reloaded page shows the persisted notice and source line `Source: Indent entry (confirmed by you) — …`; second Confirm with the same id → `none` notice, still 1 master / 2 details.
    - **L (non-admin permission flow):** grant `INDENTENTRYER` to `zz_ai_entry` → draft ready with empty date defaulting to today, card visible, nothing saved; revoke → card hidden; Confirm with the old draft id → permission refusal, draft removed, nothing saved, audit `indent_create_confirm / permission_denied` for `zz_ai_entry`; user modules back to POSTALSTAMP only.
    - **M (indent number taken before Confirm):** insert a competing master row directly → Confirm returns "Indent NOT saved. Indent No '…' already exists in the Indent register. Nothing was saved. Please create a new draft with a different number.", card gone, seeded row untouched with 0 details, audit `validation_failed`.
    - **N (clear chat with pending draft):** Clear discards the draft, history empty, no card/row; Confirm with old id → `none`; log `AI chat history cleared by Admin (pending indent draft discarded).`
    - **O (provider failures):** 500 → `provider_unavailable`, `statusCode=500`, `pendingDraft=false`, failed turn not stored, audit `provider_failed`; 429 → `rate_limited`, `retryAfterSeconds=17`, "NOT sent to any paid service", audit `provider_failed`.
    - **P (Groq):** admin selects Groq; `New indent: …` → `/groq/openai/v1/chat/completions` with `Authorization: Bearer <dummy>`, `messages[0]` = extraction prompt (not the base prompt), `messages[1]` = user message, `max_completion_tokens=700`, `temperature=0`; draft reply names Groq, `pendingDraft=true`, Rs. 20 → 100 pieces; card shown; Cancel discards it with no DB row.
    - **Q (hygiene/end state):** logs never contain dummy keys, connection-string secrets, `SECRET REMARK 7788`, or user message text; logs contain data-entry audit lines for both users and actions and no SQL statements; end state exactly 1 saved indent (+2 details) and 1 seeded "taken" indent; only the single read-only lookup (B3) produced a tool audit line, separate from data-entry audit.
  - **APP 3 — local limiter + draft entry (2 messages/minute):** first two draft requests succeed (`remainingToday` 99, 98; second replaces first); third within the minute → `local_limit`, 0 provider calls, 0 new entry audit lines, `pendingDraft=false`, second draft card still pending, exactly 2 user + 2 assistant bubbles, no DB row.
  - **Cleanup & integrity:** UsersInfo 5 → 5, no `zz_` users, all `ZZ/AI/ENTRY/%` rows removed, baseline counts 129/133/523/38/4/20/20/248, `appsettings.json` hash unchanged.
- **Regressions after final code state:** Phase 4 E2E `e2e_ai_chat_tools.ps1` → **67/67 PASS**; Phase 3 E2E `e2e_ai_chat.ps1` → **83/83 PASS**; Phase 2 E2E `e2e_ai.ps1` → **49/49 PASS**.
- **Not verified:** (1) real-browser JS behaviour (page reload after `pendingDraft=true`, chip click, Clear removing the card) — code-reviewed and served JS/CSS checked for the hooks, but no browser automation/Node available here. After deploying, send one draft request and confirm the draft card appears without a manual refresh. (2) Draft **expiry** after 30 minutes is implemented and code-reviewed but not exercised end-to-end (it would need a 30-minute wait or clock manipulation); the same code path removes expired drafts on read and on Confirm. (3) `save_failed` (transaction rollback, draft kept) is implemented and code-reviewed but not forced in E2E. (4) Extraction quality of the real free-tier models is not tested with live API calls (E2E uses a mock provider); if a model returns unexpected JSON, the deterministic `extraction_failed` guidance asks the user to resend all details in one message.
- **LocalDB note:** the real Azure SQL server was not reachable from this machine during testing; all E2E runs used the same app against LocalDB `SupplyDB`. No schema change was made.

---

## 10. Known limitations / next phases

- **Create-only, Indent register only.** No update, delete, cancel, approve, issue or status change; stock, supply, invoices, postal stamp files, reports and other data entry are not connected. The assistant says so when asked.
- **One pending draft per session** — preparing a new draft replaces the old unsaved one (stated in the reply); the draft is per browser session and is lost on logout/restart/expiry. Two browser tabs share the same session draft, so the older tab's card is rejected as `stale`.
- **Trigger is keyword/rule based.** Unusual phrasing that omits both `indent(s)`/`انڈینٹ` and a create verb falls back to plain chat or Phase 4 read-only tools; questions with how-to/definition words stay plain chat even if they contain "create".
- **Extraction depends on the model copying the message exactly.** Validation catches missing/unknown categories, unknown denominations, out-of-range dates and invalid numbers with a specific message, but the user must resend the complete request after a validation failure (no partial correction loop yet).
- **Free-tier quota/privacy:** each draft request sends the user's message (which may contain remarks) to the selected free provider, and one provider call is consumed even when validation later fails; Confirm/Cancel make no calls. Free prompts may be used by providers to improve their products.
- **Deployment:** code is local until published to Azure (`supplybranch`). No new Azure App Settings are needed for Phase 5.
- **Next:** Phase 6 (reports/export) as agreed.
