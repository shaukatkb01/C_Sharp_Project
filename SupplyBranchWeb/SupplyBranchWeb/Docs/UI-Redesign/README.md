# UI Modernization (Admin UI Layer)

Additive front-end modernization for the Supply Branch web app: Bootstrap Icons, a clean Bootstrap-5-inspired admin layer, HTMX + Alpine.js for no-reload interactions, DataTables 2 for record tables, Chart.js for the dashboard, and a shared print stylesheet.

Everything is progressive enhancement. The existing custom admin theme (`site.css`, dark/ light tokens), the motion layer (`motion.css` / `motion.js`) and all controller / DAL / AI behaviour stay intact. If JavaScript or the new assets are removed, pages still render and existing forms work exactly as before.

No new NuGet packages, no `appsettings.json` changes, no CDN dependency at runtime: every library is vendored under `wwwroot/lib/`.

## Vendored libraries (`wwwroot/lib/`)

| Library | Version | Files | Used for |
| --- | --- | --- | --- |
| Bootstrap Icons | 1.11.3 | `bootstrap-icons/bootstrap-icons.min.css`, `bootstrap-icons/fonts/bootstrap-icons.woff2`, `.woff` | Navigation, dashboard quick actions, task card, report toolbar, lightbox close button |
| HTMX | 2.0.4 | `htmx/htmx.min.js` | Report live filters and dashboard task quick updates |
| Alpine.js | 3.14.8 | `alpinejs/cdn.min.js` | Stamp image lightbox modal, collapsible report filter panel |
| DataTables | 2.1.8 | `datatables/js/dataTables.min.js`, `datatables/css/dataTables.dataTables.min.css` | Search, sort and paging on record tables |
| Chart.js | 4.4.7 | `chartjs/chart.umd.min.js` | Dashboard category indent vs supply grouped bar chart |
| jQuery | 3.7.1 (already vendored) | `jquery/dist/jquery.min.js` | Required by DataTables; loaded once by the main layout |

## New / changed files

| File | Change |
| --- | --- |
| `wwwroot/css/admin-ui.css` | New. Bootstrap-Icons sizing, clean admin polish on the existing tokens, HTMX indicator/spinner states, Alpine lightbox modal, DataTables 2 dark/light theming, Chart.js canvas wrapper, light-theme tweaks. Loaded after `site.css` and before `motion.css`. |
| `wwwroot/css/print.css` | New. Shared `@media print` rules: hides screen-only chrome, flattens cards, forces B/W tables with repeating table headers, removes report `zoom`, handles clean page breaks. Print rules only; safe to load on any page. |
| `wwwroot/js/ui.js` | New. Initialises DataTables on `table[data-datatable]`, HTMX lifecycle glue (busy state, error toast, DataTables re-init after swaps), `HX-Trigger: ui-toast` bridge to the existing `window.showToast(message, type)`, and the lightbox click trigger. Exposes `window.SupplyUi`. |
| `Views/Shared/_Layout.cshtml` | Loads the vendored CSS/JS, replaced inline nav/topbar SVGs with Bootstrap Icons, added the Alpine lightbox modal markup, added `site.js`-compatible delegated `data-confirm` handling. |
| `Views/Shared/_AuthLayout.cshtml`, `Views/Shared/_LayoutEmbed.cshtml` | Load Bootstrap Icons + `admin-ui.css` (and `print.css` in the auth layout). Motion / embed behaviour unchanged. |
| `Services/NavCatalog.cs` | Added `NavCatalog.BiIcon(key)` mapping nav icon keys to Bootstrap Icons classes. Existing `Icons` SVG paths kept for compatibility. |
| `wwwroot/js/site.js` | `form[data-confirm]` confirmation is now a delegated capture-phase `submit` listener so forms swapped in by HTMX are covered too; `window.showToast` signature unchanged. |
| `Views/Home/_DashboardTasks.cshtml` | New partial: the "My Tasks" card. Forms carry `hx-post` / `hx-target="#tasksCard"` / `hx-swap="outerHTML"`. |
| `Views/Home/Index.cshtml` | Uses the `_DashboardTasks` partial, Bootstrap Icons on quick actions, and a Chart.js `<canvas id="supplyComparisonChart">` above the detailed `.comparison-chart` rows. The "Category Indent vs Supply: FY Comparison" card shows four series per category (Last/Current FY × Indent/Supply) with separate Indent and Supply trend pills. The Sheets / Value toggle drives both the chart and the rows; axis colours follow dark/light theme. Existing `.comparison-chart`, `[data-chart-metric]`, `dataset.metric` hooks are untouched for the motion layer. |
| `Controllers/HomeController.cs` | Task actions (`AddTask`, `ToggleTask`, `DeleteTask`, `UpdateTaskPriority`) return the `_DashboardTasks` partial when `HX-Request: true` and set `HX-Trigger: ui-toast`; non-HTMX POSTs still redirect exactly as before. Extracted `BuildTasksModel()`. |
| `Views/Reports/Index.cshtml` | Wrapped filters + document in `#reportPage`; GET form uses `hx-get` / `hx-target="#reportPage"` / `hx-select="#reportPage"` / `hx-swap="outerHTML"` / `hx-push-url="true"` with `hx-trigger="submit, change from:..."`; Alpine collapsible filter panel; category → denomination fetch and `fitDocs` work after HTMX swaps (document-level listeners / `afterSwap`). Grouped report table is intentionally not a DataTable. |
| `Views/PSFile/Search.cshtml`, `Views/PSComm/Search.cshtml`, `Views/PSInvoice/Acknowledge.cshtml`, `Views/Supply/Index.cshtml`, `Views/Supply/Drafts.cshtml`, `Views/Indent/Index.cshtml` | Added `data-datatable data-page-length="10"` to the record table. Existing row click / hover-preview / auto-submit JS still works because DataTables keeps the original `<tr>` elements. |
| `Views/PSComm/SearchReport.cshtml`, `Views/PSFile/Print.cshtml`, `Views/PSInvoice/Report*.cshtml`, `Views/PSIssue/Print*.cshtml`, `Views/PSPhilatelic/Print*.cshtml`, `Views/Reports/DemandPrint.cshtml`, `Views/Supply/Performa.cshtml` | Added `<link rel="stylesheet" href="~/css/print.css" />` in `<head>` (all 21 standalone `Layout = null` print views). `DocumentPrintFormat.cs` and `ReportBuilder.cs` APIs are unchanged. |

## Feature map

### 1. Layout, icons, clean admin theme
- Bootstrap Icons replace the inline navigation / topbar SVGs (menu toggle, nav trigger chevron, nav item icons, menu search, theme toggle, sign out). Icons inherit `currentColor` and follow the active / hover accent.
- `admin-ui.css` layers rounded 16px cards, subtle card-head dividers, pill badges, softer buttons with clearer focus rings, hover borders on inputs, and consistent toolbar heights on top of the existing CSS variables, so dark and light themes both keep working.
- Decision: Tailwind / full Bootstrap 5 CSS was not swapped in over the existing custom theme. The app's Bootstrap 5 look is achieved by the `admin-ui.css` layer on the existing token system, which avoids rewriting every view and keeps the motion-layer and E2E selectors stable. The previously vendored `wwwroot/lib/bootstrap` files remain unused.

### 2. HTMX (no-reload dynamic updates)
- **Reports live filters**: changing Report / Denomination / Office / Status / dates / Financial year / Stock type (or pressing "Run report") fetches the updated report and swaps `#reportPage` in place, pushes the query string to the URL (back/forward works), shows an "Updating..." spinner (`#reportLoading`) and dims the panel while loading. Category change first reloads the denomination list, then triggers the same refresh. `fitDocs()` re-runs after every swap; the Print button uses the browser print flow with `print.css`.
- **Dashboard tasks**: Add task, toggle complete, delete and priority update POST through HTMX, return the `_DashboardTasks` partial, swap `#tasksCard` in place and show the existing toast style through `HX-Trigger: ui-toast` (`Task added.`, `Task deleted.`, `Task description is required.`). `data-confirm="Delete this task?"` still asks for confirmation before the request is sent (capture-phase delegated handler cancels the HTMX request when declined). Non-HTMX form posts still redirect with TempData toasts, so existing E2E flows are unchanged.
- Error handling: `htmx:responseError` / `htmx:sendError` show a danger toast. After a swap, DataTables is re-initialised for new content and a resize event is fired so the mirrored top scrollbar recalculates.

### 3. Alpine.js (modals, panels)
- **Stamp preview lightbox**: `ui.js` turns clicks on `[data-preview]` / `[data-lightbox]` elements (including `.ps-thumb` stamp thumbnails) into a `ui-lightbox` window event; the Alpine component in `_Layout.cshtml` opens a centered modal with backdrop, caption, close button and Escape / backdrop click to close, and locks body scrolling while open. The PSComm hover preview is untouched and still appears on mouse hover; clicking the thumbnail opens the full lightbox.
- **Report filter panel**: collapsible "Hide filters / Show filters" toggle with chevron icon, re-initialised automatically by Alpine after HTMX swaps.

### 4. DataTables 2 (record tables)
- Opt-in via `data-datatable` (optional `data-page-length`), initialised by `ui.js`. Provides per-page length (10 / 25 / 50 / 100 / All), instant search ("Filter records..."), column sorting and paging, themed with the app's dark/light tokens.
- Applied to: PS File Search (`table.data`), PS Comm Search (stamp records), PS Invoice Acknowledge (`#ackTable`), Supply Index, Supply Drafts and Indent Index.
- Intentionally **not** applied to:
  - grouped/colspan report documents in `Views/Reports/Index.cshtml` (row grouping breaks with client-side paging),
  - editable entry grids such as `PSIssue/Distribution`, `PSIssue/MailList`, `Supply/Entry`, `Indent/_IndentForm` (indexed `Rows[i]` inputs, row calculations, and Add/Remove-row scripts rely on every row being present and in order).
- Rows remain the original `<tr>` nodes, so existing click handlers (invoice row selection, stamp hover preview) and form posts keep working.

### 5. Chart.js (dashboard)
- Grouped bar chart (`#supplyComparisonChart`) above the detailed comparison rows, driven by the `.comparison-row` data attributes and the Sheets / Value toggle. Each category has four bars: Last FY Indent, Last FY Supply, Current FY Indent, Current FY Supply. Tooltips show `Rs.` formatting in Value mode; the Y axis switches to `Rs.` labels; the legend uses the HTML legend above the chart. Axis tick colours follow dark/light theme toggles.
- Data source: `SupplyDAL.GetCategorySupplyComparison(currentFY, lastFY)`. Supply = Approved / Issued supply rows (`SupplyMaster.StatusID IN (2, 3)`) for the stored `FinancialYear`. Indent = non-cancelled indent rows whose `IndentDate` falls in the FY (July 1 – June 30; `IndentMaster` has no `FinancialYear` column). Both sides use Sheets = `SheetQty` / `SupplyQty`, Pieces = `TotalPieces`, Value = `TotalPieces × Denomination`.
- The `.comparison-chart` DOM, `[data-chart-metric]` buttons, `dataset.metric` updates and pill-glide hooks are preserved, so the motion-layer browser test still passes.

### 6. Print views
- `print.css` is linked with `media="print"` in the main layout and unconditionally in the 21 standalone `Layout = null` print / report views (the file contains only `@media print` rules).
- It hides navigation, filter cards, toolbars, toasts, AI launcher, lightbox, DataTables controls and `.no-print` elements; flattens cards and wrappers; forces black-on-white bordered tables with repeating `thead`; avoids breaking rows/images across pages; removes report `zoom`; and prints `.rdlc-page` blocks one per page.
- Existing per-view inline print styles (e.g. A4 landscape `@@page` rules, specific column widths) still apply; `print.css` is linked last so its clean-output rules win where they overlap. `DocumentPrintFormat` / `ReportBuilder` were not changed.

## How to use / extend

| Task | What to do |
| --- | --- |
| Add DataTables to another record table | Add `data-datatable data-page-length="10"` to the `<table class="data">` element. Works automatically for server-rendered rows; no script changes needed. |
| Open the image lightbox from a thumbnail | Add `data-preview="<image url>"` (or `data-lightbox`) to the `<img>` or its clickable wrapper. |
| Add a no-reload action | Add `hx-post` / `hx-get`, `hx-target`, `hx-swap` to the form / button and return a partial view from the controller when the `HX-Request` header is `true` (see `HomeController.TaskResult` / `SetHtmxToast`). |
| Toast from an HTMX response | Set response header `HX-Trigger: {"ui-toast":{"message":"...","type":"success"}}`. |
| Icons | Use `<i class="bi bi-<name>" aria-hidden="true"></i>` (Bootstrap Icons 1.11.3). For nav items, add / adjust the mapping in `NavCatalog.BiIcon`. |
| Print | Link `~/css/print.css` in standalone print views and mark screen-only controls with `no-print`. |

## Verification

Build: `dotnet build SupplyBranchWeb\SupplyBranchWeb.csproj --nologo -v q --no-incremental` -> **0 errors, 101 warnings** (same count as before this work; the only warning in a touched file is the pre-existing `HomeController.AccessDenied()` hide warning).

New browser test `ui_modernization_test.ps1` (headless Chromium via DevTools protocol, real admin login, 1440x1000, LocalDB, rerun on the final build): **34/34 PASS**. It covers:
- jQuery + DataTables + HTMX + Alpine + Chart.js + `ui.js` loaded; Bootstrap Icons / `admin-ui.css` / DataTables CSS / `print.css` stylesheets present; nav icons rendered via `bi` classes with the bootstrap-icons font loaded and no nav SVGs left.
- Alpine lightbox initialised (x-cloak removed, data stack present); stamp thumbnail click opens the lightbox with the correct image, closes via the close button and unlocks body scrolling (local seed data has no stamp image paths, so the chain is exercised with a probe `data-preview` thumbnail appended to the PSComm Search page; 920 rows were shown via the DataTables API).
- Chart.js canvas exists with two datasets and 4 categories; Sheets / Value toggle updates both datasets and the axis formatting, and restores on toggle back.
- HTMX AddTask swaps `#tasksCard` without navigation, clears the input, shows the "Task added." toast and inserts the `ToDoList` row; ToggleTask swaps in place, flips the icon to `bi-check-square` and sets `IsCompleted = 1`; DeleteTask asks for confirmation (`Delete this task?`), swaps the row out, shows "Task deleted." and deletes the row.
- Reports: `#reportPage` renders with the HTMX form, Alpine filter card and print.css link; changing `#reportType` swaps the report in place, pushes `?reportType=pending-supplies...` to the URL, keeps the selected value and re-initialises Alpine on the swapped filter card; the Hide/Show filters toggle collapses and reopens the filter panel; changing Category reloads the Denomination list from `/Reports/Denominations` and then refreshes the report with the new `categoryId`.
- DataTables: PSFile Search initialises with controls, search filters to 0 records and clearing restores 10 visible rows of 962; PSComm Search (with results) initialises and shows 920 rows when length = All; Acknowledge initialises and row click still loads the invoice into the form (`btnUpdate` enabled, combo synced); Supply Index, Supply Drafts and Indent Index initialise.
- Print views: `/PSFile/Print`, `/Supply/Performa?id=0`, `/PSComm/SearchReport` return 200 and link `css/print.css`; `print.css` is served with HTTP 200 and contains `@media print` / `break-inside` rules.
- All 11 vendored assets served with HTTP 200; zero uncaught JS exceptions and zero console errors.

Motion layer regression: `motion_browser_test.ps1` -> **37/37 PASS** (rerun on the final build; all 10 effects, reduced motion, embed layout, zero console errors).

Existing regression suites rerun after the layout, script, view and controller changes:

| Suite | Result |
| --- | --- |
| `smoke_fab.ps1` | 15/15 PASS (rerun on final build) |
| `e2e_admin.ps1` | 120/120 PASS (rerun on final build) |
| `e2e_comm.ps1` | 33/33 PASS |
| `e2e_invoice.ps1` | 63/63 PASS |
| `e2e_ai_chat_phase11.ps1` | 159/159 PASS (rerun on final build) |
| `e2e_ai_chat_entry.ps1` | 77/77 PASS (rerun on final build) |
| `e2e_ai_chat_supply.ps1` | 113/113 PASS |
| `e2e_ai_chat_actions.ps1` | 160/160 PASS |
| `e2e_issue.ps1` | 137/137 PASS |
| `e2e_printing.ps1` | 43/43 PASS |
| `e2e_phil.ps1` | 46/46 PASS |
| `e2e_ai_chat_phase9.ps1` | 110/110 PASS |
| `e2e_ai_chat_tools.ps1` | 67/67 PASS |
| `e2e_ai_chat_lookup.ps1` | 128/128 PASS |
| `e2e_ai.ps1` | 49/49 PASS |
| `e2e_ai_chat.ps1` | 83/83 PASS |

Notes: the non-AI E2E scripts read the production connection string from `appsettings.json`; they were run from LocalDB-patched copies (originals untouched, stored as `_local_*.ps1` in the temp test folder) with the same LocalDB `ConnectionStrings__DefaultConnection` override used by the AI suites. The full batch ran before the last two dashboard-only touch-ups (Chart.js axis colours following the theme toggle and removing two unused local functions after moving the tasks markup to the partial); after the final rebuild the UI browser test, motion browser test, `smoke_fab`, `e2e_admin`, `e2e_ai_chat_entry` and `e2e_ai_chat_phase11` were rerun and are all green.

Post-test baseline: `appsettings.json` SHA256 unchanged (`600AA980...23C5`), DB row counts unchanged (UsersInfo 5 / `zz_` users 0, IndentMaster 129, IndentDetail 523, SupplyMaster 225, SupplyDetail 370, FileIndex 962, CommStamp 920, OfficeZone 8, UserRoles 0, DemandMaster 0), admin password hash restored, no `App_Data\ai-memory` folder left behind.

## Notes / limitations

- No Node.js / npm toolchain on this machine, so Tailwind was not compiled; the design uses the existing CSS-variable theme plus `admin-ui.css` instead (see "Decision" above). Libraries are vendored from jsDelivr / DataTables CDN at fixed versions; no runtime CDN calls are made.
- Verification was automated in headless Chromium; the new visuals (icon alignment, DataTables controls, Chart.js sizing, print preview) were not reviewed by eye in a visible browser or on a physical printout.
- The Chart.js canvas reads the `--muted` token for axis labels and refreshes on theme toggle, but bars keep their slate / indigo palette in both themes.
- HTMX requests degrade gracefully: if `htmx.min.js` fails to load, forms still submit normally (classic round-trip) because every HTMX form keeps its standard `method` / `action` / `asp-*` attributes.
- Report filters fire one request per change; there is no debounce on date inputs. On slow databases the previous request is not explicitly aborted (HTMX swaps the latest response).
- Editable issue/distribution/mail-list grids and the grouped report document are intentionally excluded from DataTables (see above).
- No new app settings, no NuGet packages, no database schema changes, nothing committed or published to Azure.
