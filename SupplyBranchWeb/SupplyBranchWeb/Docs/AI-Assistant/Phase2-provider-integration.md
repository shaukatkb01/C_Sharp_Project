# AI Assistant — Phase 2: Secure Zero-Cost Provider Integration

**Status:** Completed and verified (build 0 errors, E2E `e2e_ai.ps1` 49/49 PASS)
**Date:** 28 December 2026
**App:** Supply Branch Web (`SupplyBranchWeb`, ASP.NET Core MVC, .NET 10, hosted on Azure App Service `supplybranch`, plan `ASP-Supply-bc21`, SKU **Free F1**)

---

## 1. What this phase delivers

- Server-side AI provider layer with **two officially free providers**:
  - **Google Gemini** (Google AI Studio free tier) — primary / default
  - **Groq** (GroqCloud free plan, OpenAI-compatible API) — optional alternative
- **No paid provider** (no OpenAI, no billing, no prepaid credits) and **no paid fallback**. If the free quota is exhausted the request stops and the user is told clearly.
- **Admin-only settings page `/AI`** (menu: *Administration → AI Provider Settings*, visible only to username `admin`):
  - Provider cards showing display name, role (Primary/Alternative), configured model, free-tier note, server-side setting name, and key status (**"Key configured" / "Key not configured"** — never the key itself).
  - Radio selection of the active provider for the current browser (stored in an HTTP-only cookie containing only `Gemini` or `Groq`).
  - Per-provider **Test Connection** button (AJAX) with clear success/error feedback.
- API keys are read **only on the server** from configuration:
  - Azure App Service → Environment variables → App settings (`AI__Gemini__ApiKey`, `AI__Groq__ApiKey`), or
  - local development → `dotnet user-secrets`.
  - Keys are **never** in `appsettings.json`, HTML, JavaScript, JSON responses, URLs, or logs.
- Built with the existing stack only: `HttpClientFactory` + `System.Text.Json`. **No new NuGet packages**, **no database schema changes**, **no changes to existing controllers/models/views**.

---

## 2. Architecture

```
Browser (admin)
   │  GET /AI  |  POST /AI/SelectProvider  |  POST /AI/TestConnection (AJAX + antiforgery token)
   ▼
AIController  (BaseController → PermissionService.IsAdmin; non-admin → AccessDenied 403)
   │
   ├── AiProviderSelection  ──► HTTP-only cookie "sb_ai_provider" (validated against allowlist)
   ├── AiProviderRegistry   ──► resolves Gemini | Groq, server default from AI:DefaultProvider
   └── IAiProvider (GeminiAiProvider | GroqAiProvider)
            │  AiProviderBase
            │   • reads key from IOptionsMonitor<AiOptions> (config/env only)
            │   • validates model / base URL, builds request
            │   • sends HTTPS POST with key in HEADER (never URL)
            │   • maps errors to safe user messages + category, strips the key from any detail
            │   • timeout via linked CancellationTokenSource (clamped 5–120 s), no automatic retries
            ▼
   Google Gemini REST  (https://generativelanguage.googleapis.com/v1beta)
   Groq OpenAI-compatible REST  (https://api.groq.com/openai/v1)
```

### Files added / changed

| File | Purpose |
|---|---|
| `Services/AI/AiOptions.cs` | Config model for `AI` section + canonical provider allowlist (`Gemini`, `Groq`) |
| `Services/AI/AiModels.cs` | `AiChatMessage`, `AiChatRequest`, `AiChatResult`, `AiConnectionTestResult`, `AiErrorKind` |
| `Services/AI/IAiProvider.cs` | Provider contract (`Name`, `Model`, `IsConfigured`, `GenerateAsync`, `TestConnectionAsync`) |
| `Services/AI/AiResponseParsing.cs` | HTTP status → error category mapping, provider error extraction and sanitization, `Retry-After` / Gemini `retryDelay` parsing |
| `Services/AI/AiProviderBase.cs` | Shared request/timeout/error/test logic |
| `Services/AI/GeminiAiProvider.cs` | Gemini `:generateContent` request/response handling (`x-goog-api-key` header) |
| `Services/AI/GroqAiProvider.cs` | Groq `/chat/completions` request/response handling (`Authorization: Bearer` header) |
| `Services/AI/AiProviderRegistry.cs` | Resolves providers by name, server default |
| `Services/AI/AiProviderSelection.cs` | Per-browser selected provider cookie (HTTP-only, non-secret) |
| `Models/AiSettingsViewModel.cs` | View model for `/AI` |
| `Controllers/AIController.cs` | Admin-only `/AI`, `/AI/SelectProvider`, `/AI/TestConnection` |
| `Views/AI/Index.cshtml` | Provider cards, zero-cost notice, selection and test UI |
| `wwwroot/js/ai-settings.js` | AJAX connection test; renders all results with `textContent` (no `innerHTML`) |
| `wwwroot/css/site.css` | `.ai-*` styles for the settings page |
| `Services/NavCatalog.cs` | Admin-only nav item **AI Provider Settings** + `ai` icon |
| `Program.cs` | DI registration: `AiOptions`, `AddHttpClient()`, both providers, registry, selection |
| `appsettings.json` | Non-secret `AI` section (provider default, timeout, model names, official base URLs). **No keys.** |

---

## 3. Configuration reference (non-secret defaults in `appsettings.json`)

```json
"AI": {
  "DefaultProvider": "Gemini",
  "RequestTimeoutSeconds": 60,
  "Gemini": {
    "Model": "gemini-3.5-flash-lite",
    "BaseUrl": "https://generativelanguage.googleapis.com/v1beta"
  },
  "Groq": {
    "Model": "openai/gpt-oss-120b",
    "BaseUrl": "https://api.groq.com/openai/v1"
  }
}
```

| Setting | Where to set in Azure App Service | Notes |
|---|---|---|
| `AI__Gemini__ApiKey` | Application setting (**secret**) | Google AI Studio API key. Required for Gemini. |
| `AI__Groq__ApiKey` | Application setting (**secret**) | GroqCloud API key. Required for Groq. |
| `AI__DefaultProvider` | Optional | `Gemini` (default) or `Groq`; any other value falls back to Gemini. |
| `AI__RequestTimeoutSeconds` | Optional | 60 by default; clamped to 5–120 in code. |
| `AI__Gemini__Model` | Optional | Default `gemini-3.5-flash-lite`. Only change if Google renames/retires a model on the free tier. |
| `AI__Gemini__BaseUrl` | Optional | Official default; only accepts absolute HTTPS URLs (or loopback HTTP for local mock testing), otherwise falls back to official endpoint. |
| `AI__Groq__Model` | Optional | Default `openai/gpt-oss-120b` (free-plan model). |
| `AI__Groq__BaseUrl` | Optional | Official default; same URL validation as Gemini. |

> **Why `AI__Gemini__ApiKey` and not `AI:Gemini:ApiKey`?**
> On Azure App Service (Linux and Windows) app settings become environment variables. .NET maps `__` (double underscore) to `:` in configuration. The names on the `/AI` page show exactly what to type in the portal.

---

## 4. Models and free-tier limits (as checked against official docs in December 2026)

| Provider | Default model | Endpoint | Free-tier notes (subject to change by the provider) |
|---|---|---|---|
| Google Gemini | `gemini-3.5-flash-lite` | `POST {BaseUrl}/models/{model}:generateContent` with header `x-goog-api-key` | Google AI Studio free tier; free quotas are rate-limited (RPM/RPD/TPM) and vary by model/region. Gemini 2.5 Flash is deprecated/rerouted to newer models, so this app defaults to `gemini-3.5-flash-lite`. |
| Groq | `openai/gpt-oss-120b` | `POST {BaseUrl}/chat/completions` with header `Authorization: Bearer <key>` | GroqCloud free plan: documented limits (Dec 2026) for free models such as `openai/gpt-oss-120b` are **10 requests/min, 100 requests/day, 8K tokens/min, 200K tokens/day** per model. Older Llama 3.x models moved off the free plan, so do not set them. |

Official docs to re-check if a model stops working:
- Gemini models: https://ai.google.dev/gemini-api/docs/models
- Gemini rate limits: https://ai.google.dev/gemini-api/docs/rate-limits
- Groq models: https://console.groq.com/docs/models
- Groq rate limits: https://console.groq.com/docs/rate-limits

**Zero-cost rules enforced by the design:**
- Only Gemini and Groq exist in the allowlist; no OpenAI/paid provider is registered anywhere.
- No automatic retries on 429/quota errors (verified by E2E: exactly one provider call per test).
- On quota exhaustion the app returns category `rate_limited` with a message that the request was stopped and **NOT sent to any paid service**, plus the suggested retry delay when the provider supplies one.
- Free-tier privacy caveat shown on the settings page: free-tier prompts may be used by the provider to improve its products — never send passwords, API keys or other secrets. This will remain a rule for the future chat features (Phase 3+).

---

## 5. Step-by-step: what is an API key and how to get free keys

### What is an API key?
An API key is a long random secret (like a password) that identifies your Google AI Studio or Groq account when the Supply Branch server calls the AI service. Anyone who has the key can use your free quota, so:
- Never share it in chat, email, screenshots, GitHub or a ticket.
- Never paste it into the website UI — this app has no field for it; it is read only from server configuration.
- If a key ever leaks, delete/regenerate it in the provider console and update the Azure App Setting.

### A. Free Google Gemini API key (primary)
1. Open **https://aistudio.google.com/app/apikey** and sign in with a Google account.
2. Accept the terms if prompted. **Do not** click any "Upgrade", "Enable billing" or "Start free trial with credits" option — the app only needs the free tier of the Gemini Developer API.
3. Click **Create API key** (choose a project or let it create one automatically).
4. Copy the key (starts with `AIza...`) directly into the Azure App Setting from section 6 (or into user-secrets for local testing). Do not save it in a file inside the project folder.
5. (Recommended) In Google AI Studio / Google Cloud, give the key a recognizable name such as `SupplyBranch-AI` so you can rotate or delete it later.

### B. Free Groq API key (optional alternative)
1. Open **https://console.groq.com/** and sign up / sign in.
2. Open **API Keys** (https://console.groq.com/keys) and click **Create API Key**, name it e.g. `SupplyBranch-AI`, and copy the key (starts with `gsk_...`). It is shown only once.
3. Stay on the **free plan** — do not add a payment method or upgrade to a paid developer tier.
4. Paste the key into the Azure App Setting `AI__Groq__ApiKey` (or user-secrets locally).

---

## 6. Step-by-step: configure API keys in Azure App Service

Portal path for this app: **Azure Portal → App Services → `supplybranch`** (Resource Group `Supply`, Central India, Windows, .NET 10, plan `ASP-Supply-bc21` **Free F1**).

> **New Azure portal (2025+ / current):** App Settings live under **Settings → Environment variables**, not under *Configuration* (the *Configuration* page now only holds General settings / Stack settings / Health check / Path mappings / Error pages).
>
> **Older portal layout:** **Settings → Configuration → Application settings**.

1. In the left menu of the App Service, open **Settings → Environment variables** (it sits just above *Configuration*).
2. On the **App settings** tab, click **+ Add** (older portal: *Configuration → Application settings → + New application setting*).
3. Add Gemini (primary):
   - **Name:** `AI__Gemini__ApiKey`
   - **Value:** paste your Google AI Studio key
   - Leave any "Deployment slot setting" checkbox unchecked (the Free F1 plan has no slots anyway).
4. Optionally add Groq (alternative) the same way:
   - **Name:** `AI__Groq__ApiKey`
   - **Value:** paste your GroqCloud key
5. Optional non-secret settings (only if you need to change defaults):
   - `AI__DefaultProvider` = `Gemini` (or `Groq`)
   - `AI__Gemini__Model` = `gemini-3.5-flash-lite`
   - `AI__Groq__Model` = `openai/gpt-oss-120b`
   - `AI__Chat__MaxMessagesPerMinute` / `AI__Chat__MaxMessagesPerDay` etc. (see Phase 3 doc)
6. Click **Apply** (bottom of the Environment variables blade) or **Save** (top of the older Configuration blade). If the portal asks to confirm the app restart, confirm **Continue**. Saving application settings automatically restarts the app and loads the new values. Do **not** edit/delete the existing `ConnectionStrings__DefaultConnection` entry.
7. Wait ~1–2 minutes for the restart (Free F1 has no Always On, so the first request after a restart may be slow — cold start).
8. Log in to Supply Branch as **admin**, open **Administration → AI Provider Settings** (`/AI`), and confirm:
   - The Gemini card shows **Key configured** (and Groq too if you added it).
   - Click **Test Connection** on the Gemini card → expect a green "Connection successful — Google Gemini (gemini-3.5-flash-lite) responded in … ms." message.
   - Optionally click **Test Connection** on Groq as well.
9. Choose the provider with the radio button and click **Save provider**. The choice is stored per browser (HTTP-only cookie `sb_ai_provider`); other admins/browsers use the server default until they choose.

> **Note on Free F1:** the app service plan stays on **Free F1** — no upgrade, no paid resource, no VNet/private endpoint needed. Outbound HTTPS from the app to Google/Groq is allowed on Free F1. Free-tier limits (~60 CPU minutes/day, ~165 MB/day outbound, cold starts) are shared with the rest of the app and are adequate for occasional connection tests and light assistant usage.

### Rotating or removing a key
- **Rotate:** create a new key in the provider console, update the App Setting value, Save (app restarts), test with **Test Connection**, then delete the old key in the provider console.
- **Remove:** delete the App Setting and Save. The card returns to **Key not configured** and connection tests return a clear `not_configured` message.

---

## 7. Local development configuration (no keys in files)

From the project folder (`SupplyBranchWeb.csproj` is here; `UserSecretsId` = `SupplyBranchWeb-5A96C371-6B53-4F39-9C9C-8E42D5AB49F2`):

```powershell
cd D:\C_Sharp_Project\SupplyBranchWeb\SupplyBranchWeb
dotnet user-secrets set "AI:Gemini:ApiKey" "YOUR_GEMINI_KEY_HERE"
dotnet user-secrets set "AI:Groq:ApiKey" "YOUR_GROQ_KEY_HERE"     # optional
dotnet user-secrets list
```

- User secrets are stored outside the project tree (under `%APPDATA%\Microsoft\UserSecrets\...`) and are not committed.
- To test with a local mock server without real keys, set environment variables for the child process only, e.g. `AI__Gemini__BaseUrl=http://127.0.0.1:PORT/gemini/v1beta` (loopback HTTP is accepted for this purpose; non-HTTPS non-loopback URLs are rejected).
- Temporary environment variables in a shell session work the same way: `$env:AI__Gemini__ApiKey = '...'`.

---

## 8. Behaviour of the `/AI` page and connection tests

- **Access:** only username `admin` (`Permissions.IsAdmin`). Any other logged-in user gets `403 /Home/AccessDenied`; the nav link is hidden for them. Unauthenticated users are redirected to login.
- **Anti-forgery:** both POST actions require a valid `__RequestVerificationToken`; missing token → HTTP 400.
- **Test Connection** calls the configured provider with a tiny prompt ("Reply with the single word OK.") and `maxOutputTokens`/`max_completion_tokens` 128. Results are shown inline (and via toast) and are returned as JSON with: `success`, `provider`, `displayName`, `model`, `category`, `message`, `statusCode`, `latencyMs`, `retryAfterSeconds`, `checkedAt`, `replyPreview`.

Error categories returned by `TestConnection`:

| Category | Meaning / what the admin should do |
|---|---|
| `ok` | Provider answered successfully. |
| `not_configured` | That provider's key App Setting is empty. Add `AI__Gemini__ApiKey` / `AI__Groq__ApiKey` and restart. |
| `invalid_api_key` | HTTP 400/401/403 auth failure. Key is wrong, revoked or from another product. |
| `rate_limited` | HTTP 429: free-tier quota or per-minute rate limit exhausted. Request stopped; **not** forwarded to any paid service; retry delay suggested when provided. |
| `bad_request` | HTTP 400 not related to the API key: usually a wrong model name or rejected request. Check `AI__<Provider>__Model` and the API key. |
| `model_not_found` | HTTP 404: the model name is wrong or retired on free tier; update `AI__<Provider>__Model`. |
| `timeout` | Provider did not answer within `RequestTimeoutSeconds` (5–120 s). Free-tier models can be slow at peak times; retry later. |
| `provider_unavailable` | HTTP 5xx: provider outage; try again later. |
| `invalid_response` | HTTP 200 but unexpected body (e.g. malformed JSON, missing candidates/choices, prompt blocked). |
| `network` | Server could not reach the provider (DNS/TLS/outbound blocked). |
| `invalid_provider` | Posted provider name is not Gemini or Groq (HTTP 400). |
| `forbidden` / `request_failed` | Non-admin call (HTTP 403) / unexpected server error (HTTP 500, details only in server logs). |

Provider error detail shown in the message is sanitized: the API key is replaced with `***`, control characters/whitespace are collapsed, and the text is length-limited.

### Security properties (verified by E2E)
- API key is sent only in headers (`x-goog-api-key` for Gemini, `Authorization: Bearer` for Groq) — never in the request URL/query string.
- Keys never appear in rendered HTML, AJAX JSON responses, or application stdout/stderr logs (checked with unique dummy sentinel keys across real-endpoint and mock runs).
- No `innerHTML` is used to render any server/provider text in `ai-settings.js`; all dynamic text goes through `textContent`.
- Selection cookie `sb_ai_provider` is HTTP-only, `SameSite=Lax`, contains only the canonical provider name, and is validated on every read against the allowlist; unknown cookie/form values fall back to the server default.
- Base URL and model values from configuration are validated (HTTPS-only or loopback HTTP; model regex per provider) with fallback to official defaults.
- Outbound requests are only made from the server; the browser talks only to `/AI/TestConnection` on our own origin.
- Logging records user, provider, success flag, category, HTTP status and latency — never the key or prompt content.

---

## 9. Verification results

- **Build:** `dotnet build SupplyBranchWeb.csproj` → Build succeeded, 0 errors. No warnings in any new AI file.
- **E2E `e2e_ai.ps1` (LocalDB app instance on port 5099, temp test user `zz_ai_user` created/deleted, admin hash restored): 49/49 PASS**
  - **APP 1 — no keys configured:** login redirect; both cards show "Key not configured"; models and setting names shown; zero-cost notice; default Gemini; nav link visible only to admin; non-admin GET `/AI` → 403, POST `TestConnection` → 403 JSON `forbidden`, POST `SelectProvider` → 403 AccessDenied; missing antiforgery → 400; Gemini/Groq tests → `not_configured` mentioning the right setting; unknown provider (e.g. `OpenAI`) → 400 `invalid_provider`; selection save → Groq cookie HttpOnly; invalid provider rejected with warning and selection unchanged; case-insensitive `gemini` → canonical `Gemini`; regression pages `/`, `/Help/About`, `/SystemStatus` → 200.
  - **APP 2 — dummy sentinel keys against the real official endpoints:** both cards show "Key configured"; sentinel keys absent from HTML; real Gemini → `invalid_api_key` HTTP 400; real Groq → `invalid_api_key` HTTP 401; sentinel keys absent from responses and logs. (No real key was used.)
  - **APP 3 — local mock provider server:** success for both providers (category `ok`, HTTP 200, model + `OK` preview); Gemini request path `/gemini/v1beta/models/gemini-3.5-flash-lite:generateContent` with `x-goog-api-key` header and key not in URL/body requirements; Groq request `/groq/openai/v1/chat/completions` with `Bearer` header, `model`, `messages`, `max_completion_tokens`; 429 for Gemini (Retry-After 17s + `retryDelay`) and Groq (Retry-After 30s) → `rate_limited`, no paid-fallback wording correct, exactly **1** provider call each (no retries); 400 "API key not valid" and 401 "Invalid API Key" → `invalid_api_key`; 404 → `model_not_found` with model-setting hint; 500 → `provider_unavailable`; 200 invalid JSON → `invalid_response`; slow response with 5 s timeout → `timeout` after ~5.0 s; mock responses/logs contain no keys.
  - **Cleanup:** UsersInfo restored 5 → 5, no `zz_%` users left; baseline table counts unchanged (IssueMaleList 38 / SinglMaleList 4 / InvoiceRegister 20 / PendingInvoice 20 / PhilatelicSupply 248); `appsettings.json` SHA-256 unchanged during the run.
- Test script location: `C:\Users\Shauk\AppData\Local\Temp\opencode\ps_merge\e2e_ai.ps1`, run log `e2e_ai_run.log`.
- Not verified against a live paid/free account with a real working key from this machine (no real key was configured locally; Azure SQL firewall also blocks this machine's IP). The first real-key check is the **Test Connection** button on Azure after adding the App Setting.
- The AJAX endpoints and JSON shapes used by `ai-settings.js` are covered by the E2E script; the browser-side JS (spinner, inline result box, toast) was code-reviewed but not exercised in an automated browser. A quick manual click of **Test Connection** as admin is recommended after deploying.

---

## 10. Known limitations / notes for next phases

- This phase is provider plumbing + admin settings only; there is **no user chat UI yet** (Phase 3).
- No conversation memory yet: `IAiProvider.GenerateAsync` accepts a message list with optional system prompt, ready for Phase 3 chat history.
- Connection test makes one real provider call (consumes a tiny amount of the daily free quota). Avoid repeated clicking.
- Free-tier quota/limits/models can change at any time; use the category messages (`rate_limited`, `model_not_found`) and the official docs links above to adjust App Settings — no code change needed for a model rename.
- Free F1: no Always On, so the app may cold-start after idle; in-memory session and no deployment slots. No paid upgrade was made or is required.
- Future phases: Phase 3 chat interface; Phase 4 read-only DB search/reporting tools; Phase 5 confirmed data entry; Phase 6 report generation/export; Phase 7 security testing/deployment.
