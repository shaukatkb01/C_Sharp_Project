# AI Assistant — Phase 3B: Floating, Movable Assistant Widget (all pages)

**Status:** Completed and verified (build 0 errors; smoke test `smoke_fab.ps1` **15/15 PASS**; regressions after the change: Phase 5 `e2e_ai_chat_entry.ps1` **77/77 PASS**, Phase 4 `e2e_ai_chat_tools.ps1` **67/67 PASS**, Phase 3 `e2e_ai_chat.ps1` **83/83 PASS**, Phase 2 `e2e_ai.ps1` **49/49 PASS**)
**Date:** 28 December 2026
**Depends on:** [Phase 3 — Chat Interface](Phase3-chat-interface.md)

---

## 1. What this adds

- A **modern floating AI Assistant button** (gradient circular button with a sparkle icon) that appears on **every signed-in page** of the app (every page that uses the shared `_Layout`: Home, Supply, Indent, Issue, Stock, Reports, AI Settings, `/AIChat`, …).
  - Login / Change Password pages use `_AuthLayout` and intentionally do **not** show it (the assistant needs a signed-in session).
  - Print views (`Layout = null`) and print output do not show it (`.no-print`).
- **Click to open/close:** clicking the button opens a floating assistant panel (430 px wide, up to 640 px tall) in the corner of the current page, without leaving the page. The panel loads `/AIChat?embed=1` in an iframe on first open, so the full chat (read-only indent lookups, confirmed indent draft card, provider errors, free-tier notices) works exactly as on the chat page and shares the same server session/history.
- **Movable (drag & drop):**
  - Drag the **button** to move it anywhere on screen; the panel opens next to it.
  - Drag the **panel header** to move the panel anywhere on screen.
  - Positions are remembered per browser in `localStorage` (`sb-ai-fab-pos`, `sb-ai-panel-pos`) and are always clamped inside the visible viewport (works on window resize).
  - Mouse, touch and pen are supported (Pointer Events + pointer capture). Dragging a few pixels is treated as a click.
  - Keyboard: focus the button and use the **arrow keys** to move it (Shift = 48 px steps, otherwise 16 px).
  - On small screens (≤ 640 px) the panel fills the screen (no free dragging of the panel) and the button can still be dragged/clicked.
- **Panel header buttons:** open the **full `/AIChat` page** in the current tab, or **close** the panel. `Esc` closes the panel when focus is on the button/panel.
- **Zero-cost / security unchanged:** no new provider, no new key, no new package, no schema change, no new Azure setting. The iframe is same-origin only (`/AIChat?embed=1`); the widget stores only its screen positions in the browser — no chat data, no keys. Free-tier privacy notice remains visible inside the embedded chat.

## 2. Files

| File | Change |
| --- | --- |
| `Views/Shared/_Layout.cshtml` | Renders `_AiAssistantWidget` partial + loads `ai-assistant-widget.js` on every signed-in page. |
| `Views/Shared/_AiAssistantWidget.cshtml` | New: button, panel, header, iframe placeholder (`/AIChat?embed=1` / `/AIChat`). |
| `Views/Shared/_LayoutEmbed.cshtml` | New: minimal layout for `/AIChat?embed=1` (no top bar/sidebar/widget; loads `site.css`, `site.js`, theme script, `toastStack`). |
| `wwwroot/js/ai-assistant-widget.js` | New: open/close, lazy iframe load, drag for button and panel (mouse/touch/pen), keyboard move, viewport clamping, localStorage positions. |
| `wwwroot/css/site.css` | New `.ai-fab-*` styles and `body.ai-embed-body` compact chat layout; hidden in print. |
| `Controllers/AIChatController.cs` | `Index(string? embed)` shows the embed layout when `embed=1`; `ConfirmIndent`/`CancelIndent` accept optional `embed` and redirect back to `/AIChat?embed=1` so the panel stays in embed mode. |
| `Models/AiChatViewModel.cs` | New `Embed` flag. |
| `Views/AIChat/Index.cshtml` | Chooses `_LayoutEmbed` when embedded; marks the shell `ai-chat-shell-embed`; links open in `_top`; draft Confirm/Cancel forms carry `embed=1` when embedded. |
| `wwwroot/js/ai-chat.js` | After reload with a pending draft card, scrolls the card into view (useful inside the panel's scrollable column). |

## 3. Verification (`smoke_fab.ps1`, 15/15 PASS)

- Login page (auth layout) has no floating widget.
- Admin login → Home page has `aiFabRoot`, `aiFabLauncher`, `aiFabPanel`, `data-embed-url="/AIChat?embed=1"` and loads `ai-assistant-widget.js`.
- `/Supply`, `/Indent`, `/AIChat` pages all include the widget.
- `/AIChat?embed=1` returns 200 with `class="ai-embed-body"`, `ai-chat-shell-embed`, `data-embed="1"`, no `app-shell`, no widget inside (no recursion).
- `/AIChat` (full page) keeps main layout and has the widget.
- Static assets served: widget JS (drag/localStorage code), chat JS, CSS (`.ai-fab-launcher`, `.ai-fab-panel`, `body.ai-embed-body`).
- `POST /AIChat/CancelIndent?embed=1` redirects to `/AIChat?embed=1`; without embed it redirects to `/AIChat`.
- All four earlier AI E2E suites re-run green (77/77, 67/67, 83/83, 49/49).

**Limits:** browser drag/click behaviour was verified by code review, static asset checks and HTML/HTTP checks only — no browser automation (`node` not available locally), so a quick manual click/drag check in the browser is recommended after publishing. No database schema, `appsettings.json`, permission or provider behaviour was changed.

**Publish reminder:** publish the project to Azure App Service `supplybranch` for the widget to go live. No new App Settings are needed.
