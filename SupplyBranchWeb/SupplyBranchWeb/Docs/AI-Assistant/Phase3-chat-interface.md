# AI Assistant — Phase 3: Chat Interface

**Status:** Completed and verified (build 0 errors; E2E `e2e_ai_chat.ps1` **83/83 PASS**; Phase 2 regression `e2e_ai.ps1` **49/49 PASS**)
**Date:** 28 December 2026
**Depends on:** [Phase 2 — Secure Zero-Cost Provider Integration](Phase2-provider-integration.md)

---

## 1. What this phase delivers

- **AI Assistant chat page `/AIChat`** (navbar: **Main → AI Assistant**), available to **every signed-in Supply Branch user** — no new module code, no schema change, no new NuGet package.
- **Uses the Phase 2 free-tier provider layer** (`IAiProvider.GenerateAsync`):
  - Admin's browser uses the provider selected in `/AI` (Gemini or Groq cookie); every other user gets the server default (`AI:DefaultProvider`, Gemini).
  - Only allowlisted free providers can ever be used — unknown/tampered cookie values fall back to the server default.
  - No paid provider, no paid fallback, no automatic retries.
- **Chat UI** (server-rendered history + AJAX send/clear):
  - Message bubbles for user and assistant, empty-state welcome, starter suggestion chips, auto-growing textarea with character counter.
  - **Enter = send**, **Shift+Enter = new line**; Send disabled while a reply is pending ("Thinking…" bubble).
  - **Clear chat** button (confirmation prompt) clears the session history.
  - Inline error/warning bubbles with provider, model, latency, "Today remaining", retry delay, and clear quota/limit wording.
- **Conversation history** kept in the existing server-side in-memory session:
  - Bound to the signed-in **user name** — if a different user logs in on the same browser, the previous user's chat is not shown.
  - Last `MaxHistoryMessages` messages kept (default **12**, i.e. 6 turns); configurable and clamped 2–30.
  - Only **successful** turns are stored: a failed request (quota, timeout, network, invalid key, empty reply, local limit) does not add the user message to history, so the next attempt is not polluted.
  - Lost on session expiry / app restart (Free F1 has no Always On and a single instance — acceptable for this phase).
- **Local quota protection** (zero-cost safety):
  - Per-user in-memory limiter: **10 messages/minute** and **50 messages/day** by default (configurable, clamped 1–60/min and 1–500/day).
  - Prompt character budget (**6000** chars of history + current message by default) keeps requests inside free-tier token limits (e.g. Groq free 8K TPM). Older history is dropped first; an orphan assistant message is never left at the start of a request.
  - Input length limit **4000** characters (enforced server-side and `maxlength` in the page).
- **Honest scope messaging**: the page badge says **"No database access yet"**, the notice says the assistant cannot see Supply Branch data yet, and the system prompt instructs the model never to invent live figures and to point users to the relevant app screen instead.
- **Privacy notice** on the page: never type passwords, API keys or other secrets; free-tier prompts may be used by the provider to improve its products.
- **Admin convenience**: `/AI` settings page now has an **Open AI Assistant** button; the chat page shows a **Provider settings** link to admins and a **not configured** notice with the exact setting name when the selected provider's key is missing.

---

## 2. Architecture and files

```
Browser (any signed-in user)
  │  GET  /AIChat            → server-rendered page + session history
  │  POST /AIChat/Send       → AJAX (FormData + __RequestVerificationToken), JSON result
  │  POST /AIChat/Clear      → AJAX (FormData + token), JSON { success: true }
  ▼
AIChatController (cookie auth via fallback policy; [ValidateAntiForgeryToken] on POSTs)
  ▼
AiChatService (scoped)
  ├── validates signed-in user, trims message, checks length
  ├── AiProviderSelection + AiProviderRegistry → selected free provider (Gemini default)
  ├── not configured? → category not_configured (no limiter/quota consumed)
  ├── AiChatRateLimiter (singleton, per-user, per-minute + per-day, in-memory)
  ├── session "sb_ai_chat": { UserName, Messages[] } (System.Text.Json)
  ├── BuildPromptMessages: last history fitting MaxPromptCharacters + new user message
  ├── IAiProvider.GenerateAsync (system prompt + messages, MaxOutputTokens 1024)
  ├── failure → returns category/message, history unchanged
  └── success → saves history (trimmed to MaxHistoryMessages, reply capped 8000 chars stored)
```

| File | Purpose |
|---|---|
| `Services/AI/AiChatModels.cs` | `AiChatTurnResult`, `AiChatSessionState` |
| `Services/AI/AiChatRateLimiter.cs` | Per-user per-minute/per-day limiter + clamp helpers; `AiChatLimitResult` |
| `Services/AI/AiChatService.cs` | Chat orchestration, session history (user-bound), prompt budget, system prompt, provider call |
| `Services/AI/AiOptions.cs` | Added `AiChatOptions Chat` (`AI:Chat` section) |
| `Models/AiChatViewModel.cs` | Chat page view model |
| `Controllers/AIChatController.cs` | `Index`, `Send` (JSON), `Clear` (JSON) |
| `Views/AIChat/Index.cshtml` | Chat page (provider badges, notices, history, suggestions, composer, admin links) |
| `wwwroot/js/ai-chat.js` | AJAX send/clear, typing bubble, error rollback, char counter, chips, Enter/Shift+Enter; **textContent only** |
| `wwwroot/css/site.css` | `.ai-chat-*` styles (dark + light theme via existing CSS variables, responsive, `[hidden]` guards) |
| `Services/NavCatalog.cs` | **AI Assistant** item added to the **Main** section (visible to all signed-in users → Main is now a dropdown with Dashboard + AI Assistant) |
| `Program.cs` | DI: `AddSingleton<AiChatRateLimiter>()`, `AddScoped<AiChatService>()` |
| `Views/AI/Index.cshtml` | Added "Open AI Assistant" button |
| `appsettings.json` | Non-secret `AI:Chat` defaults (see below); **no keys** |

---

## 3. Configuration (`AI:Chat`, all non-secret, all optional)

```json
"Chat": {
  "MaxInputCharacters": 4000,
  "MaxHistoryMessages": 12,
  "MaxPromptCharacters": 6000,
  "MaxMessagesPerMinute": 10,
  "MaxMessagesPerDay": 50
}
```

| Setting | Azure App Setting name | Default | Clamp in code | Effect |
|---|---|---|---|---|
| `AI:Chat:MaxInputCharacters` | `AI__Chat__MaxInputCharacters` | 4000 | 100–8000 | Max characters per user message (longer → HTTP 400 `message_too_long`). |
| `AI:Chat:MaxHistoryMessages` | `AI__Chat__MaxHistoryMessages` | 12 | 2–30 | How many recent messages are kept in session and shown on reload. |
| `AI:Chat:MaxPromptCharacters` | `AI__Chat__MaxPromptCharacters` | 6000 | 1000–30000 | Total characters of history + new message sent to the provider (protects free-tier token limits). |
| `AI:Chat:MaxMessagesPerMinute` | `AI__Chat__MaxMessagesPerMinute` | 10 | 1–60 | Per-user local limit per rolling minute. |
| `AI:Chat:MaxMessagesPerDay` | `AI__Chat__MaxMessagesPerDay` | 50 | 1–500 | Per-user local limit per UTC day. |

- **No new Azure App Settings are required** for Phase 3 — the defaults in `appsettings.json` apply. Change a limit only if needed by adding the `AI__Chat__*` app setting in **Azure App Service → Environment variables → App settings** (older portal: *Configuration → Application settings*) and applying/saving (app restarts).
- Provider keys/settings remain as in Phase 2 (`AI__Gemini__ApiKey`, `AI__Groq__ApiKey`, optional `AI__DefaultProvider`, `AI__RequestTimeoutSeconds`, `AI__Gemini__Model`, `AI__Groq__Model`).

---

## 4. Chat behaviour, limits and error categories

`POST /AIChat/Send` always returns JSON:

```json
{
  "success": true,
  "reply": "…",
  "provider": "Gemini",
  "displayName": "Google Gemini",
  "model": "gemini-3.5-flash-lite",
  "category": "ok",
  "message": "",
  "statusCode": 200,
  "latencyMs": 412,
  "retryAfterSeconds": null,
  "remainingToday": 49
}
```

| Category | HTTP | When | Stored in history? | UI tone |
|---|---|---|---|---|
| `ok` | 200 | Provider answered with text. | Yes (user + assistant, trimmed to `MaxHistoryMessages`). | Normal bubble |
| `empty_message` | 400 | Message is blank/whitespace. | No | Error |
| `message_too_long` | 400 | Over `MaxInputCharacters`. | No | Error |
| `not_configured` | 200 | Selected provider's key is missing (checked before limiter — no quota consumed). | No | Warning |
| `local_limit` | 200 | Per-user app limit reached (minute or day). No provider call is made. | No | Warning |
| `rate_limited` | 200 | Provider HTTP 429 (free quota / rate limit exhausted). Request stopped, **not** sent to any paid service; `retryAfterSeconds` from `Retry-After` or Gemini `retryDelay`; exactly one provider call (no auto-retry). | No | Warning |
| `invalid_api_key` | 200 | Provider 400/401/403 auth failure. | No | Error |
| `model_not_found` | 200 | Provider 404 (model name wrong/retired). | No | Error |
| `provider_unavailable` | 200 | Provider 5xx. | No | Error |
| `invalid_response` | 200 | Malformed JSON, missing candidates/choices, or empty reply text. | No | Error |
| `timeout` | 200 | No response within `RequestTimeoutSeconds` (5–120 s; default 60, E2E used 5). | No | Error |
| `network` | 200 | Server could not reach the provider. | No | Error |
| `bad_request` / `request_failed` | 200 / 500 | Other provider 400 / unexpected server error (details only in server logs). | No | Error |

- **Browser-side error handling** (`ai-chat.js`): when a send fails, the optimistic user bubble is removed and the text is put back into the input (so nothing is lost and the screen matches server history); the error/warning bubble explains what happened. A non-JSON response (e.g. expired session redirect to login) shows "Your session may have expired…". A network failure shows "Could not reach the server…".
- **Anti-forgery**: both POSTs require `__RequestVerificationToken` (missing → HTTP 400). Unauthenticated GET/POST redirect to `/Account/Login` (fallback auth policy).
- **System prompt** (`AiChatService.SystemPrompt`): Supply Branch postal office assistant; replies in the user's language/style (English, Urdu, Roman Urdu); **no live database/files/reports access in this version** — must not invent live office data and should point to the relevant app screen; never asks for or reveals passwords/API keys; drafts letters/notes for user review; says when unsure.

---

## 5. Security & zero-cost properties

- **XSS:** all dynamic text in `ai-chat.js` is inserted with `textContent`; server-side history is rendered through Razor encoding. Assistant replies and user messages containing `<script>…</script>` / `<img onerror=…>` appear as literal text in the page (`&lt;script&gt;…`), verified by E2E.
- **Secrets:** the page, AJAX JSON and app logs never contain API keys (verified with sentinel dummy keys). Logs record user, provider, category/status/latency and history count — **not** the message text or reply.
- **Access:** any authenticated Supply Branch user can chat; no admin rights are needed. Provider selection remains admin-only (`/AI`); non-admin requests use the server default or a valid allowlisted cookie value. No new permissions or DB objects were introduced.
- **History isolation:** history is stored per browser session and tagged with the user name; switching users on the same browser yields an empty chat. Clear only affects the current session.
- **No arbitrary data access:** this phase sends only the user's typed text + short chat history to the chosen provider; it cannot run SQL, call app actions, or modify data.
- **Zero-cost:** only Gemini/Groq free tiers exist in the code; local per-minute/per-day limits, input and prompt-character caps protect the shared free quota; provider quota errors stop the request and never trigger a paid fallback.
- **Privacy:** the page warns users not to type secrets and that free-tier prompts may be used by the provider to improve its products.

---

## 6. Verification results

- **Build:** `dotnet build SupplyBranchWeb.csproj` → Build succeeded, **0 errors**; no warnings in the new AI files.
- **E2E `e2e_ai_chat.ps1` — 83/83 PASS** (LocalDB app instance on port 5099, local mock provider server on port 5098 with dummy sentinel keys, temp user `zz_ai_chat`, admin hash restored, `appsettings.json` hash unchanged, UsersInfo 5 → 5, baseline counts 38/4/20/20/248):
  - **APP 1 — no keys configured (29 checks):** unauthenticated GET `/AIChat` and POST `/AIChat/Send` redirect to login; admin and non-admin GET → 200; heading/provider/model/free-tier/privacy/no-database notices; no-key state shows setting name + hides composer; admin-only settings link hidden for non-admin; navbar has AI Assistant for both, AI Provider Settings still admin-only; `/AI` links to assistant; sends → JSON `not_configured` (200, `application/json`, not stored); blank → 400 `empty_message`; 4001 chars → 400 `message_too_long`; exactly 4000 chars passes length check; missing antiforgery token on Send/Clear → 400; Clear → JSON success; regression pages `/`, `/Help/About`, `/SystemStatus`, `/AI` → 200.
  - **APP 2 — chat with mock providers (42 checks):** configured page (Ready, composer, empty state, `maxlength=4000`, data URLs, no keys); Gemini turn 1 exact reply + `remainingToday` 199 + request has `x-goog-api-key` header (no key in URL/body), system prompt, user message, `maxOutputTokens` 1024; reload shows HTML-encoded `<script>` reply and hidden empty-state/enabled clear; turn 2 sends Gemini history as `user, model, user`; history capped at `MaxHistoryMessages=4` both on page and in provider request; admin selects Groq → chat page shows Groq/`openai/gpt-oss-120b`; Groq turn sends `Bearer` key, model, system + 4 history + user (`6` messages), `max_completion_tokens` 1024, reply HTML-encoded `<img onerror>`; non-admin uses default Gemini with no admin history leak; per-user history isolation; invalid provider cookie falls back to Gemini, valid `Groq` cookie selects Groq; Groq 429 → `rate_limited` retry 30 s + "NOT sent to any paid service" + **1** provider call + not stored; next message succeeds and does not include the failed one as history; 500 → `provider_unavailable`; malformed JSON → `invalid_response`; empty reply → `invalid_response` "empty reply"; failed turns not stored; slow → `timeout` ~5 s; Gemini 429 → retry 17 s, one call; Clear → JSON success, empty state, clear button disabled, old messages gone, repeated clear harmless; after clear the next request sends no old history (2 messages: system + user); admin clear does not affect the other user's history; keys absent from logs/pages; logs contain user/provider/category but not message text.
  - **APP 3 — local per-minute limiter (5 checks):** limit 2/min → first two succeed (`remainingToday` 99, 98); third → `local_limit` with retry 1–60 s message, **0** provider calls, not stored; other user still has own quota.
  - **APP 4 — local per-day limiter (2 checks):** limit 1/day → first succeeds (`remainingToday` 0); second → `local_limit` daily message with retry up to 86400 s, 0 provider calls.
  - **APP 5 — prompt character budget (3 checks, `MaxPromptCharacters=1000`):** 300-char then 650-char message → history dropped, prompt has only the new message (no orphan assistant start); 100-char third message → keeps recent turns that fit (3 contents, 808 chars, starts with user, excludes the 300-char first message).
- **Regression:** Phase 2 E2E `e2e_ai.ps1` re-run after Phase 3 changes → **49/49 PASS**. Existing pages checked in both runs.
- **Not verified:** the browser-side JavaScript (typing indicator, auto-scroll, chip click, confirm dialog) was code-reviewed but **not exercised in an automated real browser** in this environment (no browser automation/Node available). The AJAX endpoints and JSON shapes it calls are covered by E2E. After deploying, do a quick manual check as admin and as a normal user: type a message, press Enter, reload the page, Clear chat.

---

## 7. Known limitations / next phases

- **No database, file, report or action tools yet** — the assistant is general-purpose chat only (clearly stated on the page). Phase 4 adds read-only database search/query tools, Phase 5 confirmed data entry, Phase 6 report generation/export.
- **History lives in server memory session** (existing `AddSession`/`AddDistributedMemoryCache`): lost on app restart/cold start and after 8 h idle; one browser session per device/browser. Fine for Free F1 single instance.
- **Local limits are per app instance and reset on restart**; per-day window uses UTC date. They are a safety net in addition to the provider's own free-tier quotas, not a billing control.
- **Non-admin users cannot choose the provider** (use the server default and/or a valid existing cookie); admin selects via `/AI`. If Gemini free quota is exhausted for everyone, the admin can switch the default with `AI__DefaultProvider=Groq` (plus `AI__Groq__ApiKey`) in Azure App Settings and restart.
- **Connection test** in `/AI` and chat messages both consume the tiny free-tier quota; limits above reduce accidental over-use.
- **Free-tier limits/models may change** at any time; see the Phase 2 doc links and the error categories shown in chat.
- **Free F1 hosting:** cold starts after idle, ~60 CPU min/day, ~165 MB/day outbound, no deployment slots — adequate for light assistant use; no plan upgrade was made.
- **Deployment:** code is local until published to Azure (`supplybranch`). No new Azure App Settings are mandatory for Phase 3.
