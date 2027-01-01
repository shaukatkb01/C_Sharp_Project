# UI Motion Layer

Progressive-enhancement motion effects for the Supply Branch web app. The layer is additive: it does not change any controller, DAL, AI service, or existing JavaScript behaviour, and the app works normally if the new files are removed or JavaScript is disabled.

## Files

| File | Purpose |
| --- | --- |
| `wwwroot/css/motion.css` | Keyframes, transitions and reduced-motion / print fallbacks. Loaded after `site.css`. |
| `wwwroot/js/motion.js` | Wires the effects, exposes `window.SupplyMotion`, and cleans up after itself (no server calls, no storage). |
| `Views/Shared/_Layout.cshtml` | Includes `motion.css` and `motion.js` for signed-in pages. |
| `Views/Shared/_LayoutEmbed.cshtml` | Same includes for the embedded AI chat inside the floating widget. |
| `Views/Shared/_AuthLayout.cshtml` | Same includes for the sign-in page. |

No changes were made to `site.js`, `ai-chat.js` or `ai-assistant-widget.js`.

## Effect map

| Effect | Where it is applied | Behaviour |
| --- | --- | --- |
| 1. Search Expand | Top-nav menu search (`#navSearch`) and page search / filter inputs (for example `#indentNo`, `#postalStampSearch`, Denomination / Office `q`, `#zoneFilter`) | Top-nav search expands with a pill animation on open and widens from 460px to 620px on focus. Toolbar search fields grow on focus and shrink on blur; standalone card search inputs widen to 320px. |
| 2. Skeleton Handoff | AI chat "Thinking..." bubble, newly arrived assistant replies, and slow page navigations | The typing bubble is replaced by three shimmering skeleton lines (original text kept for screen readers). The real reply rises in with a handoff animation. After a link click or form submit a page skeleton appears only if navigation takes longer than about 140ms (6s safety fallback). |
| 3. Tab Pill Glide | Dashboard chart metric toggle `Sheets / Value` (`.dashboard-metric-toggle`), plus any future `.nav-pills` / `.nav-tabs` / `[role="tablist"]` group | A pill follows the active button with a spring glide. The chart toggle keeps its existing `active`, `aria-pressed` and chart update logic. |
| 4. Toggle Squash | `.btn` (except link-style and hold-to-confirm buttons), `.icon-btn`, `.top-nav-trigger`, metric toggle buttons, AI suggestion chips, AI widget header buttons, switches and checkboxes | Pointer-down / keyboard press squashes the control briefly and springs back on release. |
| 5. Origin-Aware Menu | Top navigation dropdowns (`.top-nav-dropdown`), plus generic `.dropdown` / `.dropdown-menu` if added later | When a menu opens, `transform-origin` is calculated from the trigger position so the menu scales out from the button that opened it. Small screens use the accordion animation instead. |
| 6. Magnetic Button | `.btn` action buttons (dashboard quick actions, form actions) and `.ai-fab-head-btn` | On fine-pointer desktops the button leans a few pixels toward the cursor and resets on leave / blur. Disabled and hold-to-confirm buttons are excluded. |
| 7. Button to Progress | Submit buttons inside non-AJAX forms, and the AI chat Send button while it is disabled during a request | The button text is replaced by an in-place spinner. The submit listener runs in the bubble phase and exits immediately when `defaultPrevented` is true, so `data-confirm` cancellations and AJAX forms (AI chat, AI settings, Demand report) are never touched. An 8s watchdog releases the button if no navigation happens. |
| 8. Velocity Tilt | `.stat-card` and content `.card` elements without forms, tables or inputs (for example the dashboard chart card and About / Guide cards) | Cards tilt subtly based on pointer speed, not position, then settle back. Cards with forms, tables or chat controls are skipped (`data-sb-tilt="skip"`). |
| 9. Hold to Confirm | `#aiChatClearButton` ("Clear chat") is wired automatically with a 650ms hold | Press and hold fills the button from left to right, then runs the existing Clear chat flow once. The hold replaces the native confirm for that one activation (the original `window.confirm` is restored synchronously). A quick click is blocked with a short nudge and a "Press and hold to confirm." toast. Keyboard Space / Enter works with the same hold; assistive-technology synthetic clicks are still allowed. |
| 10. Liquid Heart | Assistant message bubbles on `/AIChat` (full page and embed), excluding typing, warning and error bubbles | A small heart is appended to assistant replies only. Clicking fills the heart with a rising liquid layer, wave and droplet pop. State is visual only and local to the page; nothing is stored or sent to the server. |

## Safety and opt-out

- `prefers-reduced-motion: reduce`: CSS animations/transitions for the motion layer are disabled and `motion.js` skips pointer motion, skeletons, page overlays and reply handoff (`SupplyMotion.reducedMotion()` returns `true`). Search focus classes still apply without transitions.
- `data-motion="off"` on an element or any ancestor disables the layer for that subtree.
- Print styles hide skeletons, hearts and hold-fill overlays.
- The drag-to-move behaviour of the floating AI launcher / panel is untouched; the launcher itself is not given a press transform, and only the header buttons get squash / magnetic effects.
- All injected markup is static (no user or server text is written with `innerHTML`).

## Verification

Browser run (real Chromium headless through the DevTools protocol, admin login, 1440x1000):

- `motion_browser_test.ps1` (in `C:\Users\Shauk\AppData\Local\Temp\opencode\ps_merge`): **37/37 PASS**.
  Covers layout includes on auth / main / embed pages, all 10 effects, `prefers-reduced-motion`, cancelled-submit isolation, one-time confirm bypass and confirm restoration, zero uncaught JS exceptions and zero console errors.
- `dotnet build --nologo -v q`: **0 errors** (warnings unchanged from the existing codebase).

Regression suites rerun after the layout includes were added:

| Suite | Result |
| --- | --- |
| `smoke_fab.ps1` | 15/15 PASS |
| `e2e_ai_chat.ps1` | 83/83 PASS |
| `e2e_ai_chat_phase9.ps1` | 110/110 PASS |
| `e2e_ai_chat_supply.ps1` | 113/113 PASS |
| `e2e_ai.ps1` | 49/49 PASS |
| `e2e_ai_chat_entry.ps1` | 77/77 PASS |

Post-test baseline: `appsettings.json` hash unchanged, DB row counts and admin password hash prefix unchanged, no `zz_` users, default AI memory test file removed.

## Notes / limitations

- Verification was automated in headless Chromium; the animations were not reviewed frame-by-frame in a visible browser by a person.
- Changes are local only and have not been published to Azure (`supplybranch`).
- No new app settings or NuGet packages are required.
