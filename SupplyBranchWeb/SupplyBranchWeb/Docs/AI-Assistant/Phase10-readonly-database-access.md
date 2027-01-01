# AI Assistant - Phase 10: Admin-Only Read-Only Database Explorer

**Status:** Completed and verified, together with Phase 11 (build 0 errors; combined Phase 10 + 11 E2E `e2e_ai_chat_phase11.ps1` **159/159 PASS**; regressions after the final code state: Phase 2 `e2e_ai.ps1` **49/49 PASS**, Phase 3 `e2e_ai_chat.ps1` **83/83 PASS**, Phase 4 `e2e_ai_chat_tools.ps1` **67/67 PASS**, Phase 5 `e2e_ai_chat_entry.ps1` **77/77 PASS**, Phase 6 `e2e_ai_chat_supply.ps1` **113/113 PASS**, Phase 7 `e2e_ai_chat_lookup.ps1` **128/128 PASS** after making the script's sale-return date window date-relative, Phase 8 `e2e_ai_chat_actions.ps1` **160/160 PASS**, Phase 9 `e2e_ai_chat_phase9.ps1` **110/110 PASS**, floating widget smoke `smoke_fab.ps1` **15/15 PASS**, browser motion test `motion_browser_test.ps1` **37/37 PASS**)
**Date:** 31 December 2026
**Depends on:** [Phase 4 - Read-Only Tools](Phase4-readonly-tools.md), [Phase 7 - Read-Only Lookups](Phase7-readonly-lookups.md), [Phase 9 - Persistent Memory & Indent Balance](Phase9-memory-and-indent-balance.md)

---

## 1. Why this phase exists

The assistant could answer predefined lookups (indents, supply, stock, sale returns, Postal Stamp Branch records) but could not answer general questions about the database (for example "How many rows are in IndentMaster?", "List tables in database", "UsersInfo ke columns dikhao", "OfficeZone mein TREASURY wale zones dikhao"). The request was to let the administrator ask such questions **safely**, under the existing rules: zero cost, predefined backend code only, **no arbitrary AI SQL**, no schema change, audit logging, and never exposing secrets.

Phase 10 adds a **read-only database explorer** that:

- is available to administrators only (`PermissionService.IsAdmin`);
- runs only **after** every existing Phase 4-9 route, so no existing lookup, draft or action message changes behaviour;
- never lets the model write SQL: the model returns a small structured JSON plan, the server validates it against a live schema catalogue and **builds a parameterized SELECT itself**;
- hides restricted columns (`UsersInfo.Password` and any password/secret/token/hash-like column) from the schema prompt, from `*` expansion and rejects them if requested;
- answers deterministic schema questions (table list, columns of a table, schema summary) with **zero provider calls**.

---

## 2. What this phase delivers

### 2.1 Live schema catalogue (`AiDatabaseCatalog`)

One singleton-style static catalogue, cached in memory for **5 minutes**, loaded from the live database with read-only metadata queries only (no schema object is created or changed):

| Query | Source | Purpose |
|---|---|---|
| `RelationsSql` | `INFORMATION_SCHEMA.TABLES` + `INFORMATION_SCHEMA.COLUMNS` (`dbo`, `BASE TABLE` and `VIEW`) | relation kind, column name, data type, nullability, max length, numeric precision/scale |
| `ColumnMetadataSql` | `sys.objects` + `sys.columns` | `is_identity`, `is_computed`, `HasDefault`, `IsRowVersion` |
| `PrimaryKeySql` | `sys.tables` / `sys.indexes` / `sys.index_columns` | primary key columns per table |
| `ForeignKeysSql` | `sys.foreign_keys` / `sys.foreign_key_columns` | parent -> referenced edges (used for joins in Phase 10 and FK checks in Phase 11) |

Restricted columns are detected by column name (`password|passwd|pwd|secret|token|salt|hash|api key|private key|connection string`, case-insensitive). A restricted column is flagged `IsSensitive` and is never listed in the explorer prompt, never expanded by `*`, never used in filters/joins/ordering, and rejected if the model names it. On the LocalDB test database the catalogue reports **48 tables, 7 views, 464 readable columns and 1 restricted column hidden** (`UsersInfo.Password`; `UsersInfo` exposes 6 readable columns).

A short description dictionary (`Descriptions`) gives the model hints for well-known tables/views (for example `vwIndentBalance`, `vwIndentTotalSupplyAndBalance`, `vwReportIndentBalance`); unknown relations get a generic "database table" / "database view" description.

The catalogue produces two system prompts:

- `PlannerPrompt` - marker line `SUPPLY BRANCH READ-ONLY DATABASE PLANNER`, JSON plan rules and the schema text (used by Phase 10);
- `WritePlannerPrompt` - marker line `SUPPLY BRANCH CONTROLLED WRITE AGENT PLANNER`, writable-table list with `[identity]`, `[computed]`, `[required]`, `[pk]` markers (used by Phase 11, see the Phase 11 document).

**Fix found by the Phase 11 E2E run:** `ColumnMetadataSql` originally selected `c.is_rowversion` (SQL Server has no such column; rowversion is `system_type_id = 189`) and returned a raw `CASE` expression as an `int`, which made `SqlDataReader.GetBoolean` fail. It now selects `CAST(CASE WHEN c.system_type_id = 189 THEN 1 ELSE 0 END AS bit) AS is_rowversion` and `CAST(CASE WHEN c.default_object_id <> 0 THEN 1 ELSE 0 END AS bit) AS HasDefault`. Without this fix the catalogue could not load on SQL Server / LocalDB.

### 2.2 Conservative explorer trigger (`AiDatabaseService.IsExplorerIntent`)

The explorer handles a message only when:

- it does **not** ask to approve or issue (`approve`, `approval`, `manzoor`, `issue karo`, `jari karo`, ...);
- it is not a how-to / definition question unless it also names the schema explicitly;
- it contains a **strong schema signal** (`database`, `db`, `schema`, `table(s)`, `column(s)`, `field(s)`, `record(s)`, `row(s)`, a real relation name such as `IndentMaster`, `OfficeZone`, `UsersInfo`, `vwIndentBalance`, or raw SQL text), **or** a strong data word (`kitne`, `count`, `total`, `list`, `show`, `dikhao`, `batao`, `top`, `highest`, `average`, `sum`, ...) combined with an entity noun (`users`, `offices`, `indents`, `supply`, `stock`, `zones`, `roles`, `modules`, `files`, ...).

Plain chat, how-to questions, drafts and all Phase 4-9 lookups keep their existing behaviour because the explorer route runs only after those routes.

### 2.3 Deterministic schema answers (0 provider calls)

`TryAnswerSchemaQuestion` handles schema catalogue questions before any provider call:

| Question | Example | Reply | Source detail | Audit |
|---|---|---|---|---|
| List tables/views | `List tables in database`, `database ki tables dikhao` | `Read-only database schema: 48 tables, 7 views and 464 readable columns. 1 restricted column(s) are hidden and never available.` + numbered table list (with view marker) | `Schema - 48 tables, 7 views` (rows 55) | `ok`, relation `-`, rows 55 |
| Columns of a named relation | `UsersInfo ke columns dikhao`, `OfficeZone columns` | `Read-only columns of UsersInfo (6 readable; 1 restricted column hidden):` + `UsersInfo.UserID int ...` lines | `Schema columns - UsersInfo` (rows = readable columns) | `ok`, relation `UsersInfo`, rows 6 |
| Generic schema count | `database schema batao`, `database mein kitne columns hain` | schema summary with table/view/readable/hidden counts and hint | `Schema - 464 readable columns` | `ok`, relation `-` |

Restricted columns are never listed. A request that mentions a restricted-column token (`password`, `passwd`, `pwd`, `secret`, `token`, `salt`, `hash`, `api key`, `private key`) is refused **before any provider call** with `blocked_column` (audit relation `-`).

### 2.4 Model plan path (`PrepareAsync`)

For non-schema data questions the service calls the current free-tier provider with `PlannerPrompt` (temperature 0, max 900 output tokens). The model must return **one JSON object**; the server accepts no free text and no SQL. Supported plan keys:

| Key | Limits / rules |
|---|---|
| `relation` | required; exact table or view name from the catalogue; sensitive relation names blocked |
| `columns` | up to 12; bare unique name or `Table.Column`; empty or `["*"]` = all readable columns of the base relation (capped at 12 with a user-safe note) |
| `joins` | up to 4; each `{table, from_column, to_column}`; the joined table must connect through a **real foreign-key edge** to the base relation or to a table joined earlier; no duplicate table, no aliases |
| `where` | up to 8 conditions `{column, op, value}`; operators `eq, ne, gt, gte, lt, lte, contains, startswith, endswith, in, between, isnull, notnull`; `in` 1-25 values, `between` exactly 2, value length max 400 |
| `aggregates` | up to 5 `{fn, column, alias}`; `fn` in `count, sum, avg, min, max`; `count` allows `*`; `sum/avg` need a numeric column; alias `[A-Za-z_][A-Za-z0-9_]{0,29}` |
| `group_by` | up to 6; every non-aggregate selected column must be in `group_by` when aggregates are used |
| `order_by` | up to 4 `{column, dir}`; aggregate alias or selected column/table.column; `asc|desc` |
| `distinct` | optional boolean |
| `limit` | default 10, clamped 1..25 |
| `unsupported` | `{"unsupported":true}` = question cannot be answered by one read-only query |

Validation outcomes (all deterministic, all audited):

| Situation | Outcome | Provider calls | Reply |
|---|---|---|---|
| Sensitive token in the message | `blocked_column` (relation `-`) | 0 | `Restricted columns such as passwords, tokens, secrets and hashes are never available through the assistant or the database explorer. Please ask about non-restricted columns instead.` |
| Raw SQL in the message (`select ... from`, `insert into`, `update ... set`, `delete from`, `drop table`, `alter table`, `truncate table`, `create ...`, `exec`, `xp_`, `sp_`, `information_schema`, `sysobjects`, `union select`, `; drop/delete/update/insert`) | `blocked_sql` (relation `-`) | 0 | `Raw SQL and data-changing statements are not allowed. The database explorer only runs safe read-only queries built by the app from approved tables, columns and filters.` |
| Model reply is not JSON, or contains a SQL-looking reply | `invalid_plan` / `blocked_sql` | 1 | `InvalidPlanReply` / `RawSqlReply` |
| Model reply has a key named `sql`, `rawSql`, `raw_sql`, `statement`, `query`, `script` or `command` | `blocked_sql` | 1 | `RawSqlReply` |
| Model returns `{"unsupported":true}` | `unsupported` | 1 | `That question cannot be answered by the read-only database explorer. It only reads data with safe, server-built queries; it never changes data, approves, issues or deletes anything. Try asking for a specific table, count, list or columns instead.` |
| Model names a restricted column (select, filter, group, order, join) | `blocked_column` (audit relation = validated base relation, e.g. `UsersInfo`) | 1 | `BlockedColumnReply` |
| Unknown relation/column, bad operator, bad aggregate, join without FK edge, too many items | `invalid_plan` | 1 | `I could not turn that question into a safe read-only database query. Please ask more specifically, for example: "How many indents are in IndentMaster?" or "List tables in database".` |
| Provider HTTP 500/failure | `provider_failed` -> normal provider error turn (`success=false`, no source) | 1 | existing provider error handling |
| Provider throws | `error` (`provider_error` audit) | 1 | `The read-only database query could not be planned right now. Nothing was changed. ...` |
| Catalogue load fails | `error` | 0 | `The read-only database explorer could not read the database schema right now. ...` |
| Non-admin user | `permission_denied` | 0 | `The read-only database explorer is available to administrators only. Your account can still use the predefined read-only lookups, drafts and other assistant features allowed by your permissions.` |

**Fix found by the E2E run:** a plan that named a restricted column (e.g. `UsersInfo.Password`) used to audit `relation=-`; `AiDatabaseQueryBuilder.Blocked(code, relationName)` now carries the validated base relation so the audit line records `relation=UsersInfo`. Deterministic pre-provider `blocked_column` / `blocked_sql` lines still use `relation=-` (no relation was validated).

Encoded rules the model cannot bypass:

- every identifier in the generated SQL comes from the catalogue (never from the model text), and is bracket-quoted; every value becomes a `SqlParameter` with a typed conversion;
- changing statements (`insert`, `update`, `delete`, ...) are not representable in the plan format at all;
- the generated SQL is a single `SELECT` (with optional `JOIN`s across real FK edges, `WHERE`, `GROUP BY`, `HAVING`-free aggregates, `ORDER BY` and `TOP (limit)`);
- the planner runs with `Temperature = 0`.

### 2.5 Execution, formatting and grounding (`RunPlanAsync`)

- The server-built parameterized SELECT runs with an **8 second** command timeout in a read-only connection usage (no transaction, no writes); rows stop at the plan limit (max 25).
- Cell formatting: `NULL`, dates as `yyyy-MM-dd`, datetimes as `yyyy-MM-dd HH:mm`, booleans as `Yes/No`, decimals invariant, binary as `[binary omitted]`, control characters replaced by spaces, each cell capped at **160 characters**.
- **TOOL DATA** (capped at ~14,000 characters) lists the scope description, column labels and rows; the phrasing call uses the normal chat system prompt plus TOOL DATA and may rephrase the result. A grounded reply is kept (`VerifiedSummary=false`, source detail `"<Description> - N row(s)"`).
- If the phrased reply contains numbers not present in TOOL DATA, the existing numeric-grounding fallback replaces it with the server-written **deterministic summary** (`Read-only database result (<Description>, N rows):` + `Label: value` lines, capped at 6,000 characters, `VerifiedSummary=true`).
- **No rows:** deterministic `no_data` (only the planner call, 1 provider call): `No matching records were found in the Supply Branch database for that read-only query (<Description>).` Source detail `"<Description> - No matching records"`.
- **Query failure at runtime:** `error` audit, `The read-only database query could not be completed right now. Please try again later, or use the normal screens in the app.`

### 2.6 Audit and logging

- Tool audit (same format as Phase 4/7/9):
  `AI tool audit: user=Admin, tool=database_explorer, outcome=ok, relation=OfficeZone, rows=5, durationMs=12, timestampUtc=2026-12-31T08:10:00.0000000+00:00.`
- Outcomes seen in E2E: `ok`, `no_data`, `blocked_column`, `blocked_sql`, `unsupported`, `invalid_plan`, `permission_denied`, `provider_failed`, `provider_error`, `error`.
- Never logged: the user message, filter values, returned cell values, API keys or prompt text. Only the outcome, the validated relation name, the row count, duration and UTC timestamp.

### 2.7 UI (`Views\AIChat\Index.cshtml`, `wwwroot\js\ai-chat.js`)

- Admin only: two extra badges (`Admin database explorer (read-only)`, `Admin AI agent (confirm required)`), an admin paragraph in the notice explaining the explorer (structured plan, server-built parameterized SELECT, raw SQL refused, restricted columns hidden) and the agent (draft card + Confirm, delete/approve/issue never available), and three admin suggestion chips (`List tables in database`, `UsersInfo ke columns dikhao`, `Count rows in IndentMaster`). Non-admin pages show none of these.
- Admin help line explains the explorer and agent rules.
- `ai-chat.js` gained the Phase 11 agent draft hooks only (`pendingAgentDraft` reload, `aiAgentDraftCard` removal on Clear, scroll target). It still never posts any Confirm/Cancel endpoint.
- All four draft cards (indent, supply, action, agent) now show only their Confirm button; the Cancel draft buttons were removed on request (see the Phase 11 document, section 2.12). The controller Cancel endpoints remain for compatibility.
- All Phase 2-9 markup, badges, selectors, chips and JS hooks are preserved.

---

## 3. Request routing order (`AiChatService.SendAsync`)

```
auth / empty / length / not_configured
  -> AiChatRateLimiter.TryConsume (per-minute max 60, per-day max 500 per user)
  -> Phase 8 AiActionService.DetectActionType            (confirmed actions)
  -> Phase 6 AiSupplyEntryService.IsSupplyDraftIntent    (supply draft)
  -> Phase 5 AiIndentEntryService.IsEntryIntent          (indent draft)
  -> Phase 9 memory commands (deterministic, 0 provider calls, committed to history)
  -> Phase 9 silent auto-capture (never changes the reply)
  -> RunToolSafely:
       1. Phase 9 AiDataToolService.TryRunFollowUp      (indent_balance)
       2. Phase 7 AiLookupService.TryRun                (supply / stock / sale returns / PS lookups)
       3. Phase 4 AiDataToolService.TryRun              (last_indent / indent_search / list_indents)
  -> if RunToolSafely returned null:
       Phase 11 delete intent  -> deterministic blocked_delete (0 provider calls)
       Phase 11 write intent   -> AiAgentService.PrepareAsync (agent draft)
       Phase 10 explorer intent-> AiDatabaseService.PrepareAsync (explorer)
       else                    -> plain chat
  -> deterministic reply when tool has no data (0 provider calls)
  -> provider call with BuildSystemPrompt(tool, userName) (base prompt + memory block + TOOL DATA)
  -> numeric grounding fallback to the server-written DeterministicReply
```

---

## 4. Files changed

| File | Change |
|---|---|
| `Services\AI\AiDatabaseCatalog.cs` | **New.** Live schema catalogue (5-minute cache): relations/columns/identity/computed/default/rowversion/PK/FK queries, restricted-column detection, relation descriptions, schema text, explorer planner prompt (`SUPPLY BRANCH READ-ONLY DATABASE PLANNER`), write-agent planner prompt (`SUPPLY BRANCH CONTROLLED WRITE AGENT PLANNER`). |
| `Services\AI\AiDatabasePlan.cs` | **New.** `AiDatabaseQueryBuilder.Build`: validates the model's JSON plan against the catalogue and builds the parameterized `SELECT` (joins across real FK edges, filters, aggregates, grouping, ordering, distinct, row limit); `Blocked(code, relationName)` carries the validated relation for audits. |
| `Services\AI\AiDatabaseService.cs` | **New.** Explorer trigger, admin gate, deterministic schema answers, planner call, plan validation, execution, formatting, grounding, audit, source lines. |
| `Services\AI\AiChatService.cs` | Injects `AiDatabaseService` and `AiAgentService`; after `RunToolSafely` returns null routes delete -> write agent -> explorer -> plain chat; `Clear()` also discards the pending agent draft; `HandleAgentAsync` (Phase 11). |
| `Services\AI\AiChatModels.cs` | `AiChatTurnResult.PendingAgentDraft` (Phase 11). |
| `Services\AI\AiToolModels.cs` | `AiToolOutcome.DeterministicWithSource(...)` so deterministic tool replies can carry a `Source` line. |
| `Program.cs` | `AddScoped<AiDatabaseService>()`, `AddScoped<AiAgentService>()`. |
| `Models\AiChatViewModel.cs` | `PendingAgentDraft` (Phase 11). |
| `Controllers\AIChatController.cs` | `pendingAgentDraft` in the Send JSON; `ConfirmAgent` / `CancelAgent` POST actions (Phase 11). |
| `Views\AIChat\Index.cshtml` | Admin badges, notice paragraph, admin chips, help line; agent draft card (Phase 11); indent, supply and action draft cards now Confirm-only (no Cancel draft button). |
| `wwwroot\js\ai-chat.js` | `pendingAgentDraft` reload, `aiAgentDraftCard` clear/scroll hooks (Phase 11). |
| `Docs\AI-Assistant\Phase10-readonly-database-access.md` | This document. |
| `Docs\AI-Assistant\Phase11-controlled-admin-agent.md` | Phase 11 document. |
| `C:\Users\Shauk\AppData\Local\Temp\opencode\ps_merge\e2e_ai_chat_phase11.ps1` | **New** combined Phase 10 + 11 E2E script (not in the repo): 159 checks. |

No new NuGet packages, no `appsettings.json` change (SHA256 still `600AA9803175FEFE47F419AD779B6E490AF58478CF5C6E7E746CD6AEE82343C5`), no production DB schema change, no new Azure resources and no plan change.

---

## 5. Verification

### 5.1 Combined Phase 10 + 11 E2E (`e2e_ai_chat_phase11.ps1`) - 159/159 PASS

The script mirrors the existing harness: mock provider on `127.0.0.1:5097` routing replies by request-body marker (agent planner / explorer planner / default plain chat), app on `127.0.0.1:5099`, LocalDB `SupplyDB` override via `ConnectionStrings__DefaultConnection` (only in the test process environment; `appsettings.json` untouched), dummy keys, temp user `zz_` with limited role, admin password hash temporarily swapped and restored in `finally`, database rows created by the tests removed and baseline counts verified in `Z` checks.

Phase 10 coverage:

- **B1-B6 deterministic explorer (0 provider calls):** `List tables in database` -> 48 tables, 7 views, 55 rows, detail `Schema - 48 tables, 7 views`; `UsersInfo ke columns dikhao` -> 6 readable columns + `1 restricted column hidden`, no `Password` line, detail `Schema columns - UsersInfo`; generic schema question -> 48 tables, 7 views, 464 readable columns, 1 restricted hidden; sensitive-column token -> `blocked_column`; raw SQL -> `blocked_sql`; audit lines for `ok`, `blocked_column`, `blocked_sql`.
- **C1-C14 LLM plan path:** OfficeZone `contains TREASURY` -> 5 real rows, **2 provider calls** (planner marker then phrasing with TOOL DATA, verified in the mock log), grounded phrasing kept, `verifiedSummary=false`; count aggregate on `IndentMaster` -> real count 129; ungrounded phrasing containing `999` -> replaced by the deterministic summary (`verifiedSummary=true`, 3 rows); no rows -> deterministic `no_data`, 1 call, detail `OfficeZone - No matching records`; plan with `Password` column -> `blocked_column` with audit `relation=UsersInfo`, no rows; plan with `sql` key -> `blocked_sql`; model returning raw SQL text -> `blocked_sql`; `{"unsupported":true}` -> `unsupported`; non-JSON reply -> `invalid_plan`; unknown relation -> `invalid_plan`; audit lines `ok` / `blocked_column` / `blocked_sql` / `unsupported` / `invalid_plan`; planner provider 500 -> `success=false`, `provider_unavailable`, no source, audit `provider_failed`.
- **D18-D20 non-admin:** temp user explorer request -> `permission_denied`, 0 provider calls, admin-only reply, audit line, nothing shown in the page; admin badges/chips absent for non-admin (`A9`, `A10`).

### 5.2 Regression results after the final code state

| Suite | Result |
|---|---|
| `e2e_ai_chat_phase11.ps1` (Phase 10 + 11) | **159 / 159 PASS** |
| `e2e_ai_chat_phase9.ps1` (Phase 9) | **110 / 110 PASS** |
| `e2e_ai.ps1` (Phase 2) | **49 / 49 PASS** |
| `e2e_ai_chat.ps1` (Phase 3) | **83 / 83 PASS** |
| `e2e_ai_chat_tools.ps1` (Phase 4) | **67 / 67 PASS** |
| `e2e_ai_chat_entry.ps1` (Phase 5) | **77 / 77 PASS** (script updated: indent draft card has only the `ConfirmIndent` form, no Cancel button) |
| `e2e_ai_chat_supply.ps1` (Phase 6) | **113 / 113 PASS** (script updated: supply draft card has only the `ConfirmSupply` form, no Cancel button) |
| `e2e_ai_chat_lookup.ps1` (Phase 7) | **128 / 128 PASS** (script now computes the sale-return date window relative to today instead of hard-coding Nov/Dec 2026 dates) |
| `e2e_ai_chat_actions.ps1` (Phase 8) | **160 / 160 PASS** |
| `smoke_fab.ps1` (floating widget) | **15 / 15 PASS** |
| `motion_browser_test.ps1` (UI motion layer) | **37 / 37 PASS** |

Default AI memory file `SupplyBranchWeb\App_Data\ai-memory\memory.json` stays absent before and after the runs. DB baseline re-verified after all runs: UsersInfo 5 (no `zz_%`), IndentMaster 129, IndentDetail 523, SupplyMaster 225, SupplyDetail 370, FileIndex 962, CommStamp 920, OfficeZone 8, UserRoles 0; `appsettings.json` hash unchanged.

### 5.3 Not verified (be honest before publishing)

- Live Gemini / Groq behaviour for the explorer planner (tests use the mock provider; the plan format, validation and fallbacks are verified with scripted model replies in the captured request bodies). Free-tier models may not always return valid JSON; every invalid plan is rejected safely with `invalid_plan` and nothing is changed.
- Complex SQL semantics that the plan format does not express (subqueries, `OR` groups, `HAVING`, computed expressions, self-joins, non-FK joins, `CASE`) are intentionally unsupported; the explorer replies `unsupported` or `invalid_plan` and the user is directed to the normal screens.
- Real Azure App Service run and Azure SQL (`supplybranch-sql-pk01` blocks this machine's IP; no Azure login here): the metadata queries were verified against LocalDB `SupplyDB` only. The `sys.*` / `INFORMATION_SCHEMA` queries are standard SQL Server read-only queries and require no schema change.
- Real browser-side JS flow of the explorer (the JSON API and rendered HTML were verified; the browser motion test covers the chat page script load and draft-card reload behaviour).

---

## 6. Publishing reminder

Nothing is published yet. When ready, publish `SupplyBranchWeb` to Azure App Service **`supplybranch`** (RG `Supply`, plan `ASP-Supply-bc21`, Free F1, Windows, .NET 10) from Visual Studio as usual. No new App Service settings are required for Phase 10. Keep `ConnectionStrings__DefaultConnection` and the existing `AI__Gemini__ApiKey` / `AI__Groq__ApiKey` settings untouched. After publishing, test as an administrator with real questions: `List tables in database`, `UsersInfo ke columns dikhao`, `Count rows in IndentMaster`, `OfficeZone mein TREASURY wale zones dikhao`, and confirm that `SELECT * FROM UsersInfo` and `UsersInfo ka password dikhao` are refused.
