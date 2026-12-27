# 05 — Address Book, Administration, Items & Tasks (PS Branch)

Implementation spec for converting the WinForms **Address Book / Items / Administration / Tasks** group to ASP.NET Core MVC (.NET 10, ADO.NET `DBHelper`, cookie auth, existing permissions, target DB `SupplyDB`). This is a read-only analysis: no legacy source, web source, or database was modified while producing it.

| WinForms form | Files | NavCatalog entry (already wired, `Services/NavCatalog.cs` 108–115) | Web target |
|---|---|---|---|
| Add / Edit Address | `Address.cs` + `Address.Designer.cs` | `PSAddress` / `Index` — "Add / Edit Address" (Group `Address Book`) | new `PSAddressController.Index` / `SaveAddress` |
| Dispatch Type | `DispatchType.cs` + `.Designer.cs` | `PSAddress` / `DispatchType` — "Dispatch Type" | new `PSAddressController.DispatchType` / `SaveDispatchType` / `DeleteDispatchType` |
| Signature Authority | `Signature.cs` + `.Designer.cs` | `PSAddress` / `Signature` — "Signature Authority" | new `PSAddressController.Signature` / `SaveSignature` / `DeleteSignature` |
| Add New Items (launcher only) | `AddItems.cs` + `.Designer.cs` | `PSItems` / `Index` — "Add New Items" (Group `Items`) | new `PSItemsController.Index` landing page |
| Allow User (Roles) | `UserRoles.cs` + `.Designer.cs` | `PSAdmin` / `UserRoles` — "Allow User (Roles)" (`AdminOnly = true`) | new `PSAdminController.UserRoles` + POSTs |
| Register User | `Registor.cs` (class **`Register`**) + `.Designer.cs` | `PSAdmin` / `Register` — "Register User" (`AdminOnly = true`) | new `PSAdminController.Register`, reusing `UserDAL.AddUser` |
| My To-Do List | `frmDashboard.cs`, `AddTaskForm.cs`, `TaskHelper.cs` | none in PS Branch | **reuse existing web dashboard** `Home/Index` + `HomeController` tasks unchanged |
| Print address-type chooser | `AddressOption.cs` + `.Designer.cs` | none (dialog opened by `IssuePrinting`) | reference for the Issue Printing spec only (§5) |
| (unused) MDI shell | `DashBoard.cs` | none | not ported |
| (unused) inline task form | `ToDoListForm_Inline.cs` | none | not ported |
| Legacy authentication / entry point | `Login.cs`, `Program.cs`, `GlobalData.cs`, `Db.cs` | replaced by `AccountController`, `UserDAL.Login`, web `Program.cs`, `ICurrentUserService` | **not ported** |

- Module code for all six PS screens: **`POSTALSTAMP`**. The two `PSAdmin` screens additionally require `Permissions.IsAdmin` (§0.4).
- Legacy DB (`App.config` → `DBCon`): `Data Source=(localdb)\MSSQLLocalDB;Initial Catalog=PSDB;Integrated Security=True;`. Target DB: `SupplyDB` through `Helpers/DBHelper.cs` only. No `PSDB` connection is introduced.
- **Verification note (2026-12-26):** `PSDB` and the local `(localdb)\MSSQLLocalDB` `SupplyDB` copy were queried live, read-only. The Azure SQL production server (`supplybranch-sql-pk01.database.windows.net`) rejected the client IP with `SqlException 40615`, so production data/constraints could **not** be re-verified live. The local `SupplyDB` schema matches `C:\Users\Shauk\AppData\Local\Temp\opencode\ps_merge\supplydb_schema.txt` (that dump stores `max_length` in **bytes**; all character lengths in this document are converted to characters and re-checked with `INFORMATION_SCHEMA.COLUMNS` on the local copy). Anything marked "verify on Azure" must be checked before applying DDL.
- Produced in parallel with `01-comm-details.md`, `03-philatelic-stationery.md`, `04-invoice.md` and `schema-patches.sql`; cross-references to those documents are noted where they touch the same tables.

---

## 0. Shared context

### 0.1 Navigation in WinForms

`Main.cs` is a single shell with a top bar and a collapsible sidebar. Sidebar caption strings are assigned in `SetButtonsText` (`Main.cs` 411–420); clicks clear the tab control and bind long-lived forms as tabs:

| Sidebar button (caption) | Handler | Tabs opened | Form |
|---|---|---|---|
| **Address Book** (`btn_Address`) | `btn_Address_Click` (`Main.cs` 682–694) | `[+] Add/Edit Address` | `new Address()` |
| **User Management** (`btn_Admin`) | `btn_Admin_Click` (`Main.cs` 664–679) | `[+] Allow User`, `[?] Register User` | `new UserRoles()`, `new Register()` |
| **Add New Items** (`btn_Items`) | `btn_Items_Click` (`Main.cs` 1151–1174) | `[+] Add New Items` **and** `[▯] Edit / Update`, `[??] Search Records` | `new AddItems()` plus `new IssueCorrection()` and `new SearchComm()` (copy-paste from `btn_Com_Click`; those two comm-detail forms are specified in `01-comm-details.md`) |
| **Task** (top bar, `btn_task.Text = "Task"`, `Main.Designer.cs` 138) | `btn_task_Click` (`Main.cs` 757–772) | a **new** `?? My To-Do List` tab each click | `new frmDashboard()` (duplicate tabs possible) |

Other entry points:

- Startup (`Main.cs` 218–219 → `LoadDefaultDashboard`, 314–323): clears tabs and opens `frmDashboard` in `?? My To-Do List`.
- Toolbar menu item `registorToolStripMenuItem_Click` (`Main.cs` 499–502): `ShowOrActivateForm<Register>("Register")` opens `Register` as a separate form.
- `AddItems` buttons open `Signature` and `DispatchType` as **separate non-modal windows** (`new Signature().Show()`, `new DispatchType().Show()`), not as tabs.
- `UserRoles`/`Register` are long-lived tabs: their `Load` runs once per opening of the Admin sidebar button.
- `AddressOption` is opened modally only from `IssuePrinting.btn_OffierAddres_Click` (`IssuePrinting.cs` 779–846).
- `frmDashboard` is the only up-front "dashboard" actually instantiated. `DashBoard.cs` and `ToDoListForm_Inline.cs` are dead (§5.4).
- None of the forms in this group calls `ValidationHelper` or `ClearForm`; each has its own validation and clear helpers. `ThemeManager.ApplyTheme(this)` is cosmetic and is dropped in MVC.

### 0.2 Shared legacy helpers

- **`Db.ConString`** (`Db.cs` 12–33) reads `ConfigurationManager.ConnectionStrings["DBCon"]`. If missing it shows a MessageBox starting `XML nahi mil rahi! ...` and returns `""`. Not ported.
- **`GlobalData`** (`GlobalData.cs`): two static strings, `CurrentUser` (set to `UsersInfo.FullName` by `Login`) and `UerRole` (set to `UsersInfo.Athu_ID`). Read by `frmDashboard` (task owner name), `Main.DisplayUserInfo` and `Main.LogError`. Replaced by cookie claims + `ICurrentUserService`; not ported.
- **`ThemeManager`** cosmetic light/dark theming; ignore in MVC (use the web layout).
- **`App.config`**: only `DBCon` (→ `PSDB`) plus an empty `BackupFolderPath` user setting.

### 0.3 CRITICAL: legacy lookups / user model / table mismatches vs `SupplyDB`

All facts below were checked read-only against local `PSDB` and the local `SupplyDB` mirror on 2026-12-26 (Azure production not reachable — see the verification note at the top and §6).

| # | Area | Legacy WinForms assumption / behaviour | `SupplyDB` reality | Consequence → decision |
|---|---|---|---|---|
| 1 | `DispatchType.ID`, `AcknowldeType.ID` | `INSERT INTO DispatchType (DispatchType, Remarks)` omits `ID`; the table is treated like an identity table. `AcknowldeType` is the same shape (`04-invoice.md`). | `ID tinyint NOT NULL` PK, **no identity, no default** (both DBs; identical definitions). `IDENT_CURRENT('dbo.DispatchType')` and `IDENT_CURRENT('dbo.AcknowldeType')` are `NULL`. Rows 1–6 / 1–3 were seeded externally. | Legacy Dispatch Type **Add always fails** with SQL error 515 (NULL into `ID`). Decision: web allocates `ID` inside a transaction (`UPDLOCK, HOLDLOCK`) or applies the identity patch (§7.6). Never send an INSERT without `ID`. |
| 2 | `UsersInfo.Password` | `Register` stores trimmed **plaintext** (`(hash later)`); `Login` compares plaintext with `=`; no length limit in UI. PSDB rows are space-padded plaintext (`ss08011979`, `123`). | Local mirror has a **different set of 5 users** from PSDB (see §6.2) and started with plaintext passwords (`123`, `ss123`). During this session those 5 rows became **48-char `P1:` PBKDF2 hashes** because `UserDAL.MigrateLegacyPasswords()` ran at web-app startup against the local mirror — live proof the startup migration works. `Password` is `nvarchar(50)` in both DBs; the 48-char hash fits. | Web never writes plaintext. `PSAdmin/Register` must call `UserDAL.AddUser` (`PasswordCredential.Hash`), never port the legacy INSERT. `UserDAL.Login` + `AccountController` replace legacy `Login`. |
| 3 | User authorization (`UsersInfo.Athu_ID`, `Roles`, `UserRoles`) | `Login` additionally requires a `UserRoles` row (`RoleID IS NOT NULL`); `GlobalData.UerRole = Athu_ID` is display-only; any logged-in user can open `UserRoles`/`Register` via the Admin sidebar. | `Roles`: 1 Admin, 2 ASS, 3 UDC, 4 LDC, 5 Guest. `UserRoles`: **0 rows** in SupplyDB (PSDB: 2 rows for UserID 1). `UsersInfo.Athu_ID`: all NULL in SupplyDB (PSDB: `"Admin"` only for UserID 1). None of these tables is consulted by `PermissionService`. Web access = username `admin` superuser, else `UserModuleAccess` (`IsAllowed = 1`) + active `SystemModules` row (`POSTALSTAMP`, ModuleID 1003, SortOrder 80, IsActive 1). | Porting legacy `Login` unchanged would lock out every SupplyDB user (0 `UserRoles` rows). Decision: keep web auth/permissions; `PSAdmin` screens require `Can("POSTALSTAMP") && Permissions.IsAdmin`; `UserRoles` screen becomes legacy bookkeeping only with a clear note; real access is granted in `UserManagement`. |
| 4 | `UsersInfo.IsActive` | Column does not exist in PSDB; legacy `Login` has no active check. | SupplyDB adds `IsActive bit NOT NULL DEFAULT 1`; all 5 local users are active. Web `UserDAL.Login` rejects `IsActive = 0` ("User account is inactive…"). | Do not port "login regardless of status"; registration always inserts `IsActive = 1` via `UserDAL.AddUser`. |
| 5 | `ToDoList.UserName` (task owner) | `frmDashboard` loads/saves with `GlobalData.CurrentUser` = `UsersInfo.FullName` (PSDB rows: `"Shaukat Ali        "` padded, `"Ali"`). `AddTaskForm` never trims. | Web `HomeController` uses `_currentUser.UserName` (login name; local SupplyDB has 1 row for `saleem`). No SupplyDB row matches a PSDB `FullName`. | Reuse web Home tasks as-is; existing PSDB tasks are **invisible** to web users unless their `UserName` is remapped (one-off manual SQL, not automatic; §5.3.7, §7.6). |
| 6 | `ToDoList` columns | `AddTaskForm.txtRemarks` (max 500) is copied to a `Remarks` property but never saved. `txtTask` `MaxLength = 500`. | No `Remarks` column in either DB. `TaskDescription` is `nvarchar(250)` and `UserName` `nvarchar(50)` in **both** PSDB and SupplyDB (verified). Web Home task input has `maxlength="250"`. | Remarks cannot be persisted without a schema patch (§7.6, optional). Web keeps the 250-char UI limit, which fits `nvarchar(250)` (legacy dialog's 500-char limit can overflow the column). Legacy rows keep padded owner names. |
| 7 | `SignatureAuthority` | Self-join not used; UPDATE/DELETE by `Id`; assumes `Id` is unique. | PSDB: 4 rows, no PK/index, `Id tinyint identity`. Local SupplyDB copy: **8 rows — IDs 1,1,2,2,3,3,4,4** (identical text pairs), still no PK. `IDENT_CURRENT = 4`. | On the local mirror an UPDATE or DELETE by `Id` silently affects **two** rows. Verify Azure row count; patch (§7.6) dedupes and adds a primary key before going live. Grid should `ORDER BY Id` and trim `nchar(100)`. |
| 8 | `PhilitelicBuearu` | `Address` form edits only `Name, Address, City, BPS`; Add requires non-empty City. | SupplyDB has the same 134 rows as PSDB (Id 1..244 with gaps): `City` NULL in **130/134** rows, `PhilitelicBuearuName` NULL 109 / differs from `Name` 25, commas in `Address` 126, all `Remark` NULL. | Grid must render `City` blank for NULL; editing any of the 130 rows requires filling City (legacy does not validate Update, so legacy could save an empty City — it was stored as `""`, not NULL). Web validates City on both modes (explicit change, §1.8). Keep `PhilitelicBuearuName`/`Remark` untouched. |
| 9 | Other tables | — | `PhilitelicBuearu`, `BPS`, `DispatchType`, `SignatureAuthority`, `AcknowldeType`, `ToDoList`, `StationeryItems` have identical column names, types and widths in PSDB and SupplyDB (`UsersInfo` character columns are `nvarchar(50)` in both; SupplyDB adds `IsActive bit NOT NULL DEFAULT 1`). `Roles.RoleName` is `varchar(50)` in PSDB and `nvarchar(50)` in SupplyDB. `ToDoList`, `SignatureAuthority`, `SystemModules`, `UserModuleAccess` are heaps in SupplyDB (no PK/index); PSDB `ToDoList` has a PK and defaults `CreatedDate`, `IsCompleted`, `Priority`, SupplyDB `ToDoList` has neither. `SystemModules`/`UserModuleAccess` do not exist in PSDB. | No column renames needed for this group; see §6 for the full table. |

### 0.4 Target infrastructure to reuse (and existing auth / user-admin mapping)

- `Helpers/DBHelper.cs` — `ExecuteQuery` (DataTable), `ExecuteNonQuery`, `ExecuteScalar`, `ExecuteTransaction`; `CommandTimeout = 120`; registered scoped in `Program.cs` line 17.
- `Controllers/BaseController.cs` — `Can(string? moduleCode)` and `AccessDenied()` (redirects to `Home/AccessDenied`, HTTP 403 view). House pattern: `if (!Can(ModuleCode)) return AccessDenied();` at the top of every GET and POST.
- **Permissions**: `Services/PermissionService.cs` — `IsAdmin` is true only when the signed-in **username** equals `admin` (case-insensitive, line 23–24); `Can(code)` returns true for admin or when the user's `UserModuleAccess` rows joined to active `SystemModules` contain `IsAllowed = 1` for that code. All PS Branch screens are gated by the single module code `POSTALSTAMP`.
- **Existing user administration**: `UserManagementController` + `UserDAL` + `Views/UserManagement/Index.cshtml` manage users, passwords and per-module access. `PSAdmin/Register` and `PSAdmin/UserRoles` (legacy PS screens) must build on these rather than duplicate credentials logic. See §0.4, §6, §7.
- **Existing dashboard tasks**: `HomeController.Index/AddTask/ToggleTask/DeleteTask/UpdateTaskPriority` + `DashboardViewModel` + `Views/Home/Index.cshtml` (lines 100–192) already implement the legacy `frmDashboard` feature set against the same `ToDoList` table and are reused unchanged (§5.3).
- **Flash messages**: `Views/Shared/_Layout.cshtml` renders `TempData["Success"]`, `TempData["Warning"]` and `TempData["Error"]` as toasts (lines 164–175). Use these instead of `MessageBox`.
- **Confirmation dialogs**: `wwwroot/js/site.js` (lines 178–180) attaches a `confirm()` handler to every `form[data-confirm]`. Use `data-confirm="..."` on POST forms instead of `MessageBox.Show(..., YesNo)`.
- **POST style** (mirrors `PSCommController` / `UserManagementController`): `[HttpPost]`, `[ValidateAntiForgeryToken]`, `@Html.AntiForgeryToken()` in the form. Validation failures: add `ModelState.AddModelError(string.Empty, "<legacy message>")`, re-render the view with entered values (a red validation summary block, as in `Views/PSComm/Correction.cshtml` 33–38). Success / simple outcomes: `TempData[...]` + `RedirectToAction` (PRG). Exceptions: log via `ILogger`, show a friendly message; never echo raw `SqlException.Message` to the browser (the merge plan forbids exposing raw SQL errors).
- **Layout conventions**: `.card`, `.card-head`, `.form-grid`, `.field`, `.table-wrap`, `table.data`, `.btn btn-primary/btn-secondary`, `.badge`; page title via `ViewData["Title"]` and `ViewData["Subtitle"] = "PS Branch - ..."`.
- **What already exists / what is missing**: `Services/NavCatalog.cs` already lists the six routes (lines 108–115). Checked in the working tree on 2026-12-26: none of `PSAddressController`, `PSItemsController`, `PSAdminController`, `PSAddressDAL`, `PSAdminDAL`, `PSAddressViewModels`, `PSAdminViewModels`, `Views/PSAddress/*`, `Views/PSItems/*` or `Views/PSAdmin/*` exists yet. Sibling PS modules already converted by parallel work are present (`Controllers/PSCommController.cs`, `PSFileController.cs`, `PSInvoiceController.cs`, `PSPhilatelicController.cs`; matching `DataAccess/PS*DAL.cs`, `Models/PS*ViewModels.cs`, `Views/PS*`); they do not touch the tables of this group except where noted in §6.
- **`Program.cs`**: startup already calls `UserDAL.MigrateLegacyPasswords()` (hashes plaintext passwords into `P1:` PBKDF2) and `ModuleDAL.EnsureModule("POSTALSTAMP", "Postal Stamp Branch", 80)` (inserts the `SystemModules` row if missing) inside a scope with a `SqlException 40615` guard (lines 71–102). Add `builder.Services.AddScoped<PSAddressDAL>();` and `builder.Services.AddScoped<PSAdminDAL>();` to the DAL block (lines 17–33), next to `PSFileDAL`/`PSCommDAL`.

#### Legacy vs web authentication / user model

| Concern | Legacy WinForms (files in this group) | Web (existing, reused) |
|---|---|---|
| Login | `Login.cs`: plaintext `UserName` + `Password` match on `UsersInfo`; additionally requires a `UserRoles` row (`RoleID IS NOT NULL`). No `IsActive` check. | `AccountController.Login` → `UserDAL.Login`: case-insensitive lookup by `LOWER(UserName)`, rejects inactive accounts (`IsActive = 0`), verifies `PasswordCredential` (`P1:` PBKDF2-SHA256, 600 000 iterations, 16-byte salt/key, plaintext auto-upgraded on first login), sets auth cookie claims `NameIdentifier = UserID`, `Name = UserName`, `FullName`. |
| Password storage | `Register` (`Registor.cs`) inserts **plaintext**, trimmed password, comment `(hash later)`; no `IsActive` value. | `UserDAL.AddUser` hashes via `PasswordCredential.Hash`, inserts `IsActive = 1`; `UserDAL.MigrateLegacyPasswords` converts legacy plaintext rows at startup. `PasswordCredential.Hash` output is 48 chars (`P1:` + 22 + `:` + 22), which fits even the legacy `nvarchar(50)` `Password` column. |
| Authorization | None inside these forms. `Roles`/`UserRoles` only gate login (`RoleID IS NOT NULL`) and are displayed in `UserRoles` admin tab; `GlobalData.UerRole` (`Athu_ID`) is shown in the shell only. | `PermissionService`: `admin` username sees everything; all other users need `UserModuleAccess` (`IsAllowed = 1`) for an active `SystemModules.ModuleCode`. `Roles`, `UserRoles` and `Athu_ID` are **not consulted for authorization**. Real per-user access is granted in `UserManagement` (`SavePermissions` → `ModuleDAL.SaveUserModulePermissions`). |
| Admin-only screens | `Main.btn_Admin_Click` simply shows the two tabs for anyone who can log in. Buttons hidden by collapsing sidebar styling only; no role check in the forms. | Existing convention in `UserManagementController`: `private bool IsAdminUser => Permissions.IsAdmin;` and `if (!Can("Master") \|\| !IsAdminUser) return AccessDenied();` on every GET/POST (lines 24, 28, 50, 83, 114, 129). Layout additionally hides `AdminOnly` nav items from non-admins. |

**Decision for this group**

1. `PSAddressController` and `PSItemsController`: every action starts with `if (!Can("POSTALSTAMP")) return AccessDenied();`.
2. `PSAdminController`: every action starts with `if (!Can("POSTALSTAMP") || !Permissions.IsAdmin) return AccessDenied();` (mirrors `UserManagementController`; `Permissions.IsAdmin` == username `admin`, not `RoleID = 1`). NavCatalog already sets `AdminOnly = true` on both `PSAdmin` items (`NavCatalog.cs` 114–115), and `_Layout.cshtml` line 64 filters `AdminOnly` items by `Permissions.IsAdmin` and by `Permissions.Can(Code)`.
3. `PSAdmin/UserRoles` manages the legacy `Roles`/`UserRoles` tables for parity, but the page must carry a visible note that role assignments are **legacy bookkeeping only** and that actual access is granted through **UserManagement → user → Module permissions**. Do not change `PermissionService` to consult `UserRoles`.
4. `PSAdmin/Register` creates a real web login through `UserDAL.AddUser` (hashed password, `IsActive = 1`); optionally it also assigns one legacy role in `UserRoles`. New users get **no** module access until an admin grants `POSTALSTAMP` (and any other module) in `UserManagement` — this is the web equivalent of the legacy "You are registered but Connect Admin for login" behaviour.
5. Legacy `Login`, `Program.cs` entry point and `GlobalData` are **not** ported; no anonymous self-registration endpoint is added.

---

## 1. Address Book — `Address.cs`

### 1.1 Purpose and navigation

Master data screen (Add + Update + list, **no delete**) for postal bureau / officer postal addresses stored in `PhilitelicBuearu`. Rows are consumed by other PS screens and reports: `PhilatelicSupply.com_Address` (`03-philatelic-stationery.md` §1), Stationery Issue (`03` §4), Invoice Entry/Correction/Pending (`04-invoice.md`), and Issue Printing officer-address print (`§5`).

- WinForms: sidebar **Address Book** → `btn_Address_Click` → tab `[+] Add/Edit Address` → `new Address()`.
- Target route: `PSAddress/Index` — "Add / Edit Address" (`NavCatalog.cs` 108, code `POSTALSTAMP`, group `Address Book`).
- Form title `"Address"`; header label text `"Add Edit Adress"` (sic); `ClientSize 652 × 617`.

### 1.2 UI fields

| Control | Label / placeholder | Type | Default | Legacy constraints | `SupplyDB` column (chars) | Enabled / state rules |
|---|---|---|---|---|---|---|
| `txt_Name` | no label; placeholder `"Name"` | TextBox single-line | empty | required non-empty (`!= ""`) on **Add** only; no `MaxLength` | `PhilitelicBuearu.Name` `nvarchar(500)` NOT NULL | always enabled; receives focus after validation failure and after `ClearFields` |
| `txt_City` | no label; placeholder `"City"` | TextBox single-line | empty | required non-empty on **Add** only; no `MaxLength` | `PhilitelicBuearu.City` `nvarchar(255)` NULL (form treats it as required) | always enabled |
| `txt_Address` | no label; placeholder `"Address"` | TextBox single-line | empty | required non-empty on **Add** only; no `MaxLength` | `PhilitelicBuearu.Address` `nvarchar(max)` NOT NULL | always enabled |
| `cmb_BPS` | no label | ComboBox bound | WinForms auto-selects the **first** row after `DataSource` assignment (BPSID 23 in seed data, see §1.8) | **Add** requires `SelectedIndex != -1` | `PhilitelicBuearu.BPS` `tinyint` NOT NULL FK → `BPS.BPSID` | loaded in `Address_Load`; `DisplayMember = "BPS"`, `ValueMember = "BPSID"`; cleared to `SelectedIndex = -1` only by `ClearFields` after an Update |
| `btn_Add` | text `"Add"` | Button | enabled on load | — | — | disabled by `dataGridView1_CellClick`; re-enabled at the end of `btn_Assign_Click` (after Update, grid reload and clear) |
| `btn_Assign` | text `"Update"` | Button | **disabled** on load (`Address_Load`) | — | — | enabled by `dataGridView1_CellClick`; disabled in `updateAddress` after a successful save |
| `dataGridView1` | header label `label1` = `"Add Edit Adress"` | DataGridView, bound directly to a `DataTable` | — | auto-generated columns | — | row click loads the edit fields; widths set on load: `Address = 500`, `Name = 100`, `City = 100`; `Id.Visible = false` |

There is no label for BPS/City/Name/Address other than the placeholder text, and no delete control.

### 1.3 Workflow and events

#### 1.3.1 Load (`Address_Load`, lines 199–210)

1. `ThemeManager.ApplyTheme(this)`.
2. `btn_Assign.Enabled = false`.
3. `BPS(cmb_BPS)` — BPS dropdown SQL (lines 66–68):
   ```sql
   SELECT BPSID, BPS 
   FROM BPS
   ORDER BY BPSID DESC
   ```
   `DisplayMember = "BPS"`, `ValueMember = "BPSID"`. Errors (any `SqlException`): `"Proble in Database!" + ex.Message`, caption `"Error"`.
4. `AddressLoadgrid(dataGridView1)` — grid SQL (lines 89–93):
   ```sql
   SELECT A.Id, A.Name, A.City, A.Address, A.BPS,  
   B.BPS
   FROM PhilitelicBuearu A
   LEFT JOIN BPS B ON A.BPS = B.BPSID
   ORDER BY A.ID DESC
   ```
   Bound directly to `dataGridView1.DataSource`. Errors: same `"Proble in Database!" + ex.Message`, caption `"Error"`.
5. Column widths: `Address = 500`, `Name = 100`, `City = 100`; `Id` hidden. (The duplicate `BPS` column from `B.BPS` stays visible in the WinForms grid; `DataAdapter` fills the second one under a generated name while `row.Cells["BPS"]` resolves the **first** one, i.e. `A.BPS` = BPSID.)

#### 1.3.2 Row click (`dataGridView1_CellClick`, lines 214–239)

- Only when `e.RowIndex >= 0`:
  - `btn_Add.Enabled = false`; `btn_Assign.Enabled = true`;
  - `selectedRecordId = Convert.ToInt32(row.Cells["Id"].Value)`;
  - `txt_Name.Text = row.Cells["Name"].Value.ToString()`;
  - `txt_Address.Text = row.Cells["Address"].Value.ToString()`;
  - `txt_City.Text = row.Cells["City"].Value.ToString()` (`City` NULL → `""`);
  - `if (row.Cells["BPS"].Value != DBNull.Value) cmb_BPS.SelectedValue = row.Cells["BPS"].Value;` (first `BPS` column = `A.BPS` = `BPSID`). If BPS is NULL the combo keeps its previous selection.
- There is no Cancel/New button: once a row has been clicked, the only way back to Add mode is completing an Update.

#### 1.3.3 Add (`btn_Add_Click`, lines 254–283)

Validation (line 256): all of `txt_Name.Text != ""`, `txt_City.Text != ""`, `txt_Address.Text != ""`, `cmb_BPS.SelectedIndex != -1` must hold. Otherwise `MessageBox.Show("Please Fill all the fields")`, `txt_Name.Focus()`, return.

Insert (lines 261–262):

```sql
INSERT INTO PhilitelicBuearu(Name, Address,City,BPS)
VALUES(@name,@address,@city,@bps)
```

| Parameter | Value |
|---|---|
| `@name` | `txt_Name.Text` |
| `@address` | `txt_Address.Text` |
| `@city` | `txt_City.Text` |
| `@bps` | `cmb_BPS.SelectedValue` (BPSID) |

- Success: `MessageBox.Show("Address Added Successfully!")`. The form is **not** cleared and the grid is **not** reloaded; `selectedRecordId` and button states are untouched, so repeated clicks create duplicates and the new row is invisible until a later Update triggers a reload.
- `SqlException`: `"Proble in Database!" + ex.Message`, caption `"Error"`, OK, Error icon.
- Columns `PhilitelicBuearuName` and `Remark` are not written (stay NULL).

#### 1.3.4 Update (`btn_Assign_Click`, lines 241–252 → `updateAddress`, lines 33–60)

Button click calls `updateAddress(selectedRecordId, txt_Name.Text, txt_Address.Text, txt_City.Text, Convert.ToInt32(cmb_BPS.SelectedValue))`. If no BPS is selected, `Convert.ToInt32(null)` throws before any SQL is attempted (not caught).

Inside `updateAddress` (verbatim SQL, lines 38–43):

```sql
UPDATE PhilitelicBuearu
SET Name = @name,
    Address = @address,
    City = @city,
    BPS = @bps
WHERE Id = @id
```

| Parameter | Value |
|---|---|
| `@name` | `name` (from `txt_Name.Text`) |
| `@address` | `address` (from `txt_Address.Text`) |
| `@city` | `city` (from `txt_City.Text`) |
| `@bps` | `bps` (`Convert.ToInt32(cmb_BPS.SelectedValue)`) |
| `@id` | `id`; line 44 is `id = selectedRecordId;` — a redundant assignment of the same field the caller already passed |

- No validation, no trimming, no rows-affected check.
- Success: `"Address Updated Successfully!"`, then `btn_Assign.Enabled = false`.
- `SqlException`: `"Proble in Database!" + ex.Message`, caption `"Error"`, OK, Error icon.
- After `updateAddress` returns (also when it caught a `SqlException`), the click handler always runs: `AddressLoadgrid(dataGridView1)` → `ClearFields()` → if `btn_Add` was disabled, enable it.

#### 1.3.5 Clear (`ClearFields`, lines 18–32)

`txt_Name.Clear()`, `txt_Address.Clear()`, `txt_City.Clear()`, `cmb_BPS.SelectedIndex = -1`, `selectedRecordId = 0`, `txt_Name.Focus()`. It does not change button states.

### 1.4 Validations and messages (in order)

| # | Trigger | Exact text | Caption | Buttons / icon | Web equivalent |
|---|---|---|---|---|---|
| 1 | Add with any of Name / City / Address empty or BPS unselected | `Please Fill all the fields` | (none) | OK / none (default) | `ModelState` error `"Please Fill all the fields"`; focus stays on the Name field (re-render add form) |
| 2 | Insert success | `Address Added Successfully!` | (none) | OK | `TempData["Success"] = "Address Added Successfully!"` then redirect `Index` (fresh grid, cleared form — recommended, see §1.8) |
| 3 | Update success | `Address Updated Successfully!` | (none) | OK | `TempData["Success"] = "Address Updated Successfully!"` then redirect `Index` |
| 4 | Any SQL error (BPS load, grid load, Insert, Update) | `"Proble in Database!" + ex.Message` | `Error` | OK / Error | log exception; `ModelState`/`TempData["Error"] = "Address could not be saved. Please try again."` (no raw SQL text) |

Server-side validations to add (schema limits, not in legacy): trim Name/City/Address; Name required ≤ 500; City required ≤ 255; Address required (no practical limit, `nvarchar(max)`); BPS required and must exist in `BPS.BPSID`.

### 1.5 Grid columns

| Column (SQL alias) | Visible | Width | Notes |
|---|---|---|---|
| `Id` | hidden | — | PK `PhilitelicBuearu.Id` |
| `Name` | yes | 100 | display |
| `City` | yes | 100 | display (blank when NULL) |
| `Address` | yes | 500 | display |
| `BPS` (first, `A.BPS`) | yes | default | BPSID |
| `BPS` (second, `B.BPS`) | yes | default | duplicate header text; WinForms renames the bound column internally, `Cells["BPS"]` is the first |

No search, filter, sort or paging. Target: `SELECT A.Id, A.Name, A.City, A.Address, A.BPS, B.BPS AS BPSValue FROM dbo.PhilitelicBuearu A LEFT JOIN dbo.BPS B ON A.BPS = B.BPSID ORDER BY A.Id DESC` and render `BPS` and (optionally) `BPSValue` as separate columns so the visible output matches the legacy grid.

### 1.6 Reports

None on this form. `Address` values are printed from `IssuePrinting` via `rptOfficerAddress.rdlc` (see §5).

### 1.7 Tables / columns touched

| Table | Read | Insert | Update |
|---|---|---|---|
| `BPS` | `BPSID`, `BPS` | — | — |
| `PhilitelicBuearu` | `Id`, `Name`, `City`, `Address`, `BPS` | `Name`, `Address`, `City`, `BPS` (Id identity) | `Name`, `Address`, `City`, `BPS` by `Id` |

Never written here: `PhilitelicBuearu.PhilitelicBuearuName`, `PhilitelicBuearu.Remark`.

### 1.8 Legacy bugs / gaps (decide explicitly, do not fix silently)

1. **Add does not clear the form or reload the grid.** The row is only seen after a later Update reloads the grid; clicking Add twice creates duplicates. **Recommended:** redirect to `Index` after Add/Update with a fresh grid and cleared form.
2. **No way back to Add after a row click.** `btn_Add` stays disabled until an Update finishes; `ClearFields` does not restore it. **Recommended:** explicit edit mode (`?editId=`) with "New / Cancel" returning to Add mode.
3. **Update is unvalidated** (empty or whitespace values accepted; missing BPS throws an unhandled conversion before SQL). **Recommended:** same validation as Add on both modes; require `Id > 0`; check rows affected.
4. **Add accepts whitespace-only text** (`!= ""`) and none of the fields are trimmed; legacy also has no `MaxLength` controls. **Recommended:** trim and enforce schema lengths (Name 500, City 255).
5. **No rows-affected check** on UPDATE; stale/missing `Id` still reports "Address Updated Successfully!".
6. **Duplicate `BPS` column** in the grid query; the `LEFT JOIN` is redundant because `PhilitelicBuearu.BPS` is NOT NULL with an FK to `BPS.BPSID`.
7. **Raw SQL errors** shown as `"Proble in Database!" + ex.Message`. **Recommended:** log, show friendly text.
8. **BPS combo silently defaults to the first row** (BPSID 23, because the list is `ORDER BY BPSID DESC` and WinForms selects index 0 after binding), so a fresh Add defaults to BPS 23; after an Update `ClearFields` leaves it unselected. **Decision needed:** web either renders a `-- Select BPS --` placeholder (recommended; aligns with "all fields required") or preselects the highest BPSID to match the initial WinForms state. Record the choice in acceptance notes.
9. **`PhilitelicBuearuName` and `Remark` are never maintained here.** In seed data 25 rows have `PhilitelicBuearuName = Address`, 109 are NULL, all `Remark` are NULL. Do not add these fields to the Address screen; other screens keep using `Address`/`Name` as documented in `03` and `04`.
10. **Typo in header** `"Add Edit Adress"`; use a proper heading in the web view (`Address Book — Add / Edit Address`).

### 1.9 Suggested MVC (this form)

- `GET PSAddress/Index(int? editId)` → list (Id DESC) + dropdown (`BPSID`, `BPS` DESC) + form model; when `editId > 0`, load the row into edit mode; when the id no longer exists show a warning and open Add mode.
- `POST PSAddress/SaveAddress(PSAddressFormModel model)` → `model.Id == 0` → Insert; `model.Id > 0` → Update; validate, run SQL, set `TempData`, redirect `Index`.
- `DataAccess/PSAddressDAL.cs`: `GetAddresses()`, `GetAddress(int id)`, `GetBpsOptions()`, `BpsExists(byte bpsId)`, `InsertAddress(...)`, `UpdateAddress(...)`.
- `Views/PSAddress/Index.cshtml`: grid card (with "Select/Edit" link per row → `?editId=`) and Add/Edit card; hidden `Id`; `@Html.AntiForgeryToken()`.

---

## 2. Dispatch Type — `DispatchType.cs`

### 2.1 Purpose and navigation

CRUD lookup screen for dispatch modes in `DispatchType` (By Surface / By Air / By Hand / By Dispatch / ByAir/Surface / Others). The table is read by Invoice Entry / Invoice Print combos (`04-invoice.md` §1.4, §2); this screen is the only place it is edited.

- WinForms: **not** on the sidebar. Opened from `AddItems` button `"DispatchType"` (`AddItems.cs` 33–37 → `new DispatchType().Show()`, non-modal).
- Target route: `PSAddress/DispatchType` — "Dispatch Type" (`NavCatalog.cs` 109, module `POSTALSTAMP`).
- Form title `"DispatchType"`; header label `label7` = `"Add/Update Dispatch Type"`; `ClientSize 1194 × 662`; `WindowState = Maximized` on Load.

### 2.2 UI fields

| Control | Label / placeholder | Type | Default | Legacy constraints | `SupplyDB` column (chars) | Enabled / state rules |
|---|---|---|---|---|---|---|
| `txt_distype` | no label; placeholder `"DispatchType"` | TextBox | empty | required non-whitespace (`IsNullOrWhiteSpace`) on both Add and Update; no `MaxLength` | `DispatchType.DispatchType` `nvarchar(50)` NOT NULL | always enabled |
| `txt_Remarks` | no label; placeholder `"Remark"` | TextBox | empty | optional; no `MaxLength`; empty text is sent as `""` (not NULL) | `DispatchType.Remarks` `nvarchar(500)` NULL | always enabled |
| `btn_AddUpdate` | text `"Add"` | Button | `"Add"` | — | — | `"Add"` → INSERT; any non-`"Add"` text → UPDATE. Row click sets text to `"Update"` **unconditionally**; `Clear` resets it to `"Add"` |
| `button1` | text `"Delete"` | Button | enabled | — | — | silently returns when `btn_AddUpdate.Text == "Add"`; otherwise asks confirmation and deletes by `lbl_HiddenID.Text` |
| `lbl_HiddenID` | — | Label, `Visible = false` | text `"label1"` (designer) | used as the `@Id` string for UPDATE and DELETE | — | assigned only on row click with `e.RowIndex > 0` |
| `dataGridView1` | — | DataGridView bound to a `DataTable` | — | auto-generated columns from the load SQL | — | column widths not customised; no hidden columns |

### 2.3 Workflow and events

#### 2.3.1 Load (`DispatchType_Load`, lines 119–127)

`loadDistype(dataGridView1)`, `ThemeManager.ApplyTheme(this)`, `WindowState = Maximized`.

Load SQL (line 32, verbatim, **no ORDER BY**):

```sql
SELECT [ID], [DispatchType], [Remarks] FROM dbo.DispatchType
```

Errors (`catch Exception`): `MessageBox.Show("Error: " + ex.Message)`.

#### 2.3.2 Row click (`dataGridView1_CellClick`, lines 129–139)

```csharp
btn_AddUpdate.Text = "Update";
if (e.RowIndex > 0) // Ensure that the click is on a valid row
{
    DataGridViewRow row = dataGridView1.Rows[e.RowIndex];
    lbl_HiddenID.Text = row.Cells["ID"].Value.ToString();
    txt_distype.Text = row.Cells["DispatchType"].Value.ToString();
    txt_Remarks.Text = row.Cells["Remarks"].Value.ToString();
}
```

Consequences: any cell click (header included, `e.RowIndex = -1`) switches the button to Update mode; the first data row (`e.RowIndex == 0`) is **skipped** and only switches the mode; `Remarks` NULL becomes `""` via `DBNull.ToString()`. Only `Clear` returns to Add mode.

#### 2.3.3 Add / Update (`btn_AddUpdate_Click`, lines 58–117)

1. `if (string.IsNullOrWhiteSpace(txt_distype.Text))` → `MessageBox.Show("Please enter a dispatch type.")`; return.
2. If `btn_AddUpdate.Text == "Add"` → INSERT (lines 72, 75–76):
   ```sql
   INSERT INTO DispatchType (DispatchType, Remarks) VALUES (@Type, @remark)
   ```
   | Parameter | Value |
   |---|---|
   | `@Type` | `txt_distype.Text` |
   | `@remark` | `txt_Remarks.Text` (empty string when blank) |

   Success: `"Dispatch type added successfully!"` → `loadDistype(dataGridView1)` → `Clear(sender, e)`.
3. Else → UPDATE (lines 99, 102–104):
   ```sql
   UPDATE DispatchType SET DispatchType = @Type, Remarks = @remark WHERE Id = @Id
   ```
   | Parameter | Value |
   |---|---|
   | `@Type` | `txt_distype.Text` |
   | `@remark` | `txt_Remarks.Text` |
   | `@Id` | `lbl_HiddenID.Text` (string; SQL converts to `tinyint`) |

   Success: `"Dispatch type updated successfully!"` → `loadDistype(dataGridView1)` → `Clear(sender, e)`.
4. Errors in either branch (`catch Exception`): `MessageBox.Show("Error: " + ex.Message)`. No grid reload or clear on error.

> **CRITICAL schema incompatibility for INSERT.** `DispatchType.ID` is `tinyint NOT NULL` and the **primary key**, but it is **not an identity** and has **no default constraint** in both `PSDB` and `SupplyDB` (local copy; see §6). The legacy INSERT does not supply `ID`, so it fails on SQL Server with error 515 (`Cannot insert the value NULL into column 'ID', table '...dbo.DispatchType'; column does not allow nulls. INSERT fails.`), displayed by the catch as `"Error: Cannot insert the value NULL into column 'ID', ..."`. Existing seed rows 1–6 were clearly loaded externally; the legacy Add path has never worked against this schema. `04-invoice.md` §1.2 calls `DispatchType.ID` a "fixed lookup ID"; this screen allows Add, so the web implementation must reserve an ID (see §7.3) or the table must be given an identity (§7.6). Do not silently leave Add broken.

#### 2.3.4 Clear (`Clear`, lines 17–23)

`txt_distype.Clear()`, `txt_Remarks.Clear()`, `btn_AddUpdate.Text = "Add"`, `lbl_HiddenID.Text = ""`.

#### 2.3.5 Delete (`button1_Click`, lines 141–180)

1. `if (btn_AddUpdate.Text == "Add") return;` — silent no-op (no message, no confirmation).
2. Confirmation: `MessageBox.Show("Are you sure you want to delete this dispatch type?", "Confirm Deletion", MessageBoxButtons.YesNo, MessageBoxIcon.Warning)`.
3. **Yes** → DELETE (lines 158, 161):
   ```sql
   DELETE FROM dbo.DispatchType WHERE ID=@id
   ```
   `@id = lbl_HiddenID.Text` (string). Success: `"Dispatch type deleted successfully!"` → `loadDistype(dataGridView1)` → `Clear(sender, e)`. Errors: `"Error: " + ex.Message`.
4. **No** → `MessageBox.Show("Deletion cancelled.")`.

No FK references `DispatchType` (checked in both DBs), so a delete is not blocked by child rows. If `lbl_HiddenID.Text` is empty or `"label1"` (header click, or Update mode reached without a populated row), the `tinyint` conversion fails → `"Error: Error converting data type nvarchar to tinyint."` (Update with `@Id = ""` behaves the same; the message text depends on the SQL provider type).

### 2.4 Validations and messages (in order)

| # | Trigger | Exact text | Caption | Buttons / icon | Web equivalent |
|---|---|---|---|---|---|
| 1 | `txt_distype` null/whitespace (Add or Update) | `Please enter a dispatch type.` | (none) | OK | `ModelState` error `"Please enter a dispatch type."`; keep entered values |
| 2 | Add success | `Dispatch type added successfully!` | (none) | OK | `TempData["Success"]`, redirect `DispatchType` |
| 3 | Update success | `Dispatch type updated successfully!` | (none) | OK | `TempData["Success"]`, redirect `DispatchType` |
| 4 | Delete pressed in Add mode | *(no message)* | — | — | Delete button only rendered in edit mode (`Id > 0`) |
| 5 | Delete confirmation | `Are you sure you want to delete this dispatch type?` | `Confirm Deletion` | YesNo / Warning | `data-confirm="Are you sure you want to delete this dispatch type?"` on the delete form; browser Cancel = No (no toast needed; legacy `"Deletion cancelled."` is optional) |
| 6 | Delete success | `Dispatch type deleted successfully!` | (none) | OK | `TempData["Success"]`, redirect `DispatchType` |
| 7 | Delete cancelled | `Deletion cancelled.` | (none) | OK | not shown (browser stays on page); document |
| 8 | Any SQL/load error (Load, Add, Update, Delete) | `"Error: " + ex.Message` | (none) | OK | log; `ModelState`/`TempData["Error"]` with friendly text (no raw SQL) |

Server-side validations to add: trim both fields; `DispatchType` required ≤ 50 chars; `Remarks` ≤ 500 chars (blank → `DBNull.Value` recommended, or `""` for byte-parity with legacy — either renders blank; pick one and note it); `Id` in `0..255`.

### 2.5 Grid columns

| Column (SQL alias) | Visible | Notes |
|---|---|---|
| `ID` | yes | `tinyint` PK; grid order is undefined without `ORDER BY` (web: `ORDER BY ID`) |
| `DispatchType` | yes | `nvarchar(50)` NOT NULL (legacy rows 1–4 have trailing spaces in seed data, e.g. `"By Surface         "`; trim for display in web or keep raw — note it) |
| `Remarks` | yes | `nvarchar(500)` NULL; always NULL in seed rows |

No search, filter, sort or paging. No hidden columns.

### 2.6 Reports

None.

### 2.7 Tables / columns touched

| Table | Read | Insert | Update | Delete |
|---|---|---|---|---|
| `DispatchType` | `ID`, `DispatchType`, `Remarks` | `DispatchType`, `Remarks` (**ID missing → fails**) | `DispatchType`, `Remarks` by `Id` | by `ID` |

Read elsewhere: Invoice Print/Entry combos (`SELECT ID, DispatchType FROM DispatchType`, `04-invoice.md`). Rebuilding/renumbering rows must not change existing IDs 1–6.

### 2.8 Legacy bugs / gaps

1. **Add cannot succeed** on either database because `ID` is neither identity nor defaulted (§2.3). **Recommended web fix:** allocate `ID = ISNULL(MAX(ID), 0) + 1` inside a transaction with `UPDLOCK, HOLDLOCK`; reject when `> 255` with a clear message; or apply the identity patch (§7.6, preferred if DDL is allowed). No other table references `DispatchType`, so a table rebuild is safe.
2. **First data row cannot be edited/deleted.** `e.RowIndex > 0` skips row index 0: clicking it only changes the button text to `"Update"`; the hidden ID still holds the designer default `"label1"` or the previously selected row's ID, so Update/Delete fails with a conversion error or hits the **wrong row**. Web: every row has an explicit Edit/Delete action.
3. **Header clicks switch to Update mode** because the button text changes before the `RowIndex` check. Web: mode is driven by `Id` (`0` = Add, `> 0` = Update).
4. **Empty/stale hidden ID** is passed as a string; SQL conversion errors or wrong-row updates. Web: `SqlDbType.TinyInt` integer parameter, `Id > 0` guard, rows-affected check.
5. **No length limits in UI**: > 50 chars for `DispatchType` / > 500 for `Remarks` raises SQL truncation error 2628 (raw error shown). Web: validate before saving.
6. **Blank Remarks stored as `""`** rather than NULL. Web: normalise blank to NULL (recommended) or keep `""`; either is blank in the grid.
7. **No `ORDER BY`** on the grid query — order is whatever the clustered PK returns. Web: `ORDER BY ID`.
8. **Delete in Add mode is a silent no-op**; after any successful save the form clears and returns to Add mode (keep this behaviour).
9. **Raw SQL errors** (`"Error: " + ex.Message`). Web: log + friendly message.
10. Seed strings contain trailing spaces (legacy data); trim in the web grid and in the Invoice combo display, but do not rewrite the stored values unless a cleanup is approved.

### 2.9 Suggested MVC (this form)

- `GET PSAddress/DispatchType(int? editId)` → list (`ORDER BY ID`) + form for Add (`editId` null/0) or Edit.
- `POST PSAddress/SaveDispatchType(PSDispatchTypeFormModel model)` → validate → `Id == 0` → `InsertDispatchType` (allocated ID inside a transaction, returns new ID); `Id > 0` → `UpdateDispatchType`.
- `POST PSAddress/DeleteDispatchType(byte id)` → validate `id > 0` → delete → report rows affected; form carries `data-confirm`.
- DAL: `GetDispatchTypes()`, `InsertDispatchType(string type, string? remark)`, `UpdateDispatchType(byte id, string type, string? remark)`, `DeleteDispatchType(byte id)`.

---

## 3. Signature Authority — `Signature.cs`

### 3.1 Purpose and navigation

CRUD lookup screen for the signatory designations in `SignatureAuthority` (Chief Controller of Stamps, Deputy Controller of Stamps, Accounts Officer, A.S.S (Phil)). Consumed by Issue Printing (`FormLoadingData.SignatureAuthority(cmb_Signature, cmb_BPS)` → `SELECT Id, SignatureAuthority FROM SignatureAuthority ORDER BY Id ASC`, display `SignatureAuthority`, value `Id`) and by the officer-address print (§5); `04-invoice.md` also lists the table as a shared lookup.

- WinForms: **not** on the sidebar; opened from `AddItems` button `"Signature Authority"` (`AddItems.cs` 21–26 → `new Signature().Show()`, non-modal).
- Target route: `PSAddress/Signature` — "Signature Authority" (`NavCatalog.cs` 110, module `POSTALSTAMP`).
- Form title `"Signature"`; header label `label7` = `"Add/Update Signature Authority"`; `ClientSize 486 × 684`; `WindowState = Maximized` on Load.

### 3.2 UI fields

| Control | Label / placeholder | Type | Default | Legacy constraints | `SupplyDB` column (chars) | Enabled / state rules |
|---|---|---|---|---|---|---|
| `txt_Autority` | no label; placeholder `"Authority"` | TextBox | empty | **no validation at all** (whitespace/empty allowed even though the column is NOT NULL) | `SignatureAuthority.SignatureAuthority` `nchar(100)` NOT NULL | always enabled |
| `txt_name` | no label; placeholder `"Name"` | TextBox | empty | none; no `MaxLength` | `SignatureAuthority.Name` `nchar(100)` NULL (legacy stores `""` when blank) | always enabled |
| `txt_Remarks` | no label; placeholder `"Remark"` | TextBox | empty | none; no `MaxLength` | `SignatureAuthority.Remark` `nchar(100)` NULL (legacy stores `""` when blank) | always enabled |
| `btn_AddUpdate` | text `"Add"` | Button | `"Add"` | — | — | `"Add"` → INSERT; otherwise UPDATE. Row click sets text to `"Update"` unconditionally; `ClearFields` resets to `"Add"` |
| `button1` | text `"Delete"` | Button | enabled | — | — | silently returns in Add mode; otherwise confirmation + DELETE by `lbl_HiddenID.Text` |
| `lbl_HiddenID` | — | Label, `Visible = false` | `"label1"` (designer) | used as `@ID` for UPDATE/DELETE | — | assigned only on row click with `e.RowIndex > 0`; **never cleared** by `ClearFields` |
| `dataGridView1` | — | DataGridView bound to a `DataTable` | — | auto columns from `SELECT *` | — | no widths, no hidden columns |

### 3.3 Workflow and events

#### 3.3.1 Load (`Signature_Load`, lines 46–52)

`ThemeManager.ApplyTheme(this)`, `loadSignature(dataGridView1)`, `WindowState = Maximized`.

Load SQL (line 26, verbatim, **no ORDER BY**):

```sql
SELECT * FROM SignatureAuthority
```

Columns returned: `Id`, `SignatureAuthority`, `Name`, `Remark`. Errors (`catch Exception`): `MessageBox.Show("Error: " + ex.Message)`.

#### 3.3.2 Row click (`dataGridView1_CellClick`, lines 110–122)

```csharp
btn_AddUpdate.Text = "Update";
if (e.RowIndex > 0)
{
    DataGridViewRow row = dataGridView1.Rows[e.RowIndex];
    lbl_HiddenID.Text = row.Cells["Id"].Value.ToString();
    txt_name.Text = row.Cells["Name"].Value.ToString();
    txt_Autority.Text = row.Cells["SignatureAuthority"].Value.ToString();
    txt_Remarks.Text = row.Cells["Remark"].Value.ToString();
}
```

Same structural defects as §2: any click (header included) switches to Update mode; the first data row (`e.RowIndex == 0`) is skipped; NULL cells become `""`; `ClearFields` does **not** clear `lbl_HiddenID`, so after a save the stale ID survives until another row is clicked.

#### 3.3.3 Add / Update (`Add_Update_Click`, lines 54–99)

1. No validation of any field.
2. If `btn_AddUpdate.Text == "Add"` (line 65):
   ```sql
   INSERT INTO SignatureAuthority (SignatureAuthority, Name, Remark) VALUES (@Designation, @Name, @Remark)
   ```
3. Else (line 70, note `WHERE ID=@ID` resolves to column `Id` under the CI collation):
   ```sql
   UPDATE SignatureAuthority SET SignatureAuthority=@Designation, Name=@Name, Remark=@Remark WHERE ID=@ID
   ```
4. Parameters (both branches; `@ID` added only in Update mode):

   | Parameter | Value |
   |---|---|
   | `@Designation` | `txt_Autority.Text` |
   | `@Name` | `txt_name.Text` |
   | `@Remark` | `txt_Remarks.Text` |
   | `@ID` | `lbl_HiddenID.Text` (string; SQL converts to `tinyint`) |

5. Success: `MessageBox.Show(btn_AddUpdate.Text == "Add" ? "Added Successfully!" : "Updated Successfully!")` → `loadSignature(dataGridView1)` → `ClearFields()`.
6. Any exception: `MessageBox.Show("Error: " + ex.Message)`; no reload/clear.

#### 3.3.4 Clear (`ClearFields`, lines 102–108)

`txt_Autority.Clear()`, `txt_name.Clear()`, `txt_Remarks.Clear()`, `btn_AddUpdate.Text = "Add"`. `lbl_HiddenID.Text` is not touched.

#### 3.3.5 Delete (`button1_Click`, lines 124–161)

1. `if (btn_AddUpdate.Text == "Add") return;` (silent).
2. Confirmation: `MessageBox.Show("Are you sure you want to delete this record?", "Confirm Deletion", MessageBoxButtons.YesNo, MessageBoxIcon.Warning)`.
3. Yes → DELETE (lines 140, 143):
   ```sql
   DELETE FROM SignatureAuthority WHERE Id=@ID
   ```
   `@ID = lbl_HiddenID.Text`. Success: `"Deleted Successfully!"` → `loadSignature(dataGridView1)` → `ClearFields()`. Errors: `"Error: " + ex.Message`.
4. No → `MessageBox.Show("Deletion cancelled.")`.

No FK references `SignatureAuthority`.

### 3.4 Validations and messages (in order)

| # | Trigger | Exact text | Caption | Buttons / icon | Web equivalent |
|---|---|---|---|---|---|
| 1 | Add success | `Added Successfully!` | (none) | OK | `TempData["Success"]`, redirect `Signature` |
| 2 | Update success | `Updated Successfully!` | (none) | OK | `TempData["Success"]`, redirect `Signature` |
| 3 | Delete pressed in Add mode | *(no message)* | — | — | Delete only offered in edit mode (`Id > 0`) |
| 4 | Delete confirmation | `Are you sure you want to delete this record?` | `Confirm Deletion` | YesNo / Warning | `data-confirm="Are you sure you want to delete this record?"` |
| 5 | Delete success | `Deleted Successfully!` | (none) | OK | `TempData["Success"]`, redirect `Signature` |
| 6 | Delete cancelled | `Deletion cancelled.` | (none) | OK | not shown (browser stays) |
| 7 | Any SQL/load error | `"Error: " + ex.Message` | (none) | OK | log; friendly `ModelState`/`TempData["Error"]` |

Server-side validations to add (schema-based): trim all three fields; `SignatureAuthority` required ≤ 100 chars (the legacy form allowed empty and violated the NOT NULL intent); `Name` ≤ 100; `Remark` ≤ 100; blank Name/Remark → `DBNull.Value` (recommended) or store trimmed text; read values with `.Trim()` because `nchar(100)` pads with spaces (seed rows are 200 bytes each, `DATALENGTH = 200`).

### 3.5 Grid columns

| Column (SQL alias) | Visible | Notes |
|---|---|---|
| `Id` | yes | `tinyint` identity; seeds 1–4; web: `ORDER BY Id` |
| `SignatureAuthority` | yes | `nchar(100)` NOT NULL — trim for display |
| `Name` | yes | `nchar(100)` NULL — trim for display |
| `Remark` | yes | `nchar(100)` NULL — trim for display |

No search/filter/sort/paging. In the local `SupplyDB` copy the table currently contains **8 rows with duplicated IDs 1–4** (§6), which the legacy grid shows as eight rows and UPDATE/DELETE by `Id` would modify two rows each. Verify production row counts before choosing the PK patch.

### 3.6 Reports

None on this form. Rows feed Issue Printing (signature combo) and the officer-address print (§5).

### 3.7 Tables / columns touched

| Table | Read | Insert | Update | Delete |
|---|---|---|---|---|
| `SignatureAuthority` | `Id`, `SignatureAuthority`, `Name`, `Remark` | `SignatureAuthority`, `Name`, `Remark` (Id identity) | same by `Id` | by `Id` |

### 3.8 Legacy bugs / gaps

1. **No validation** although `SignatureAuthority` is NOT NULL; whitespace-only or > 100 chars goes straight to SQL (truncation error 2628 shown raw). Web: require trimmed designation ≤ 100; Name/Remark ≤ 100 optional.
2. **Update mode on header click + first data row skipped** (`e.RowIndex > 0`); stale/empty hidden ID → conversion error or wrong row. Web: explicit per-row Edit/Delete.
3. **`lbl_HiddenID` not cleared** in `ClearFields`; only button text resets. Web: mode from `Id`.
4. **Fixed-width `nchar(100)` padding** — legacy shows trailing spaces; web must trim on read and store trimmed text.
5. **No `ORDER BY`** — web: `ORDER BY Id`; decide how to present duplicate IDs if production also contains them (patch §7.6 dedupes and adds a PK).
6. **`Id` is `tinyint` identity (max 255)** — inserting beyond 255 fails with identity overflow. Acceptable legacy limit; return friendly error if hit.
7. **Silent no-op Delete in Add mode**, no rows-affected check, raw SQL errors.
8. Empty Name/Remark are stored as `""` (padded to 100 chars) rather than NULL — choose NULL for blank on the web side; existing rows stay as-is.

### 3.9 Suggested MVC (this form)

- `GET PSAddress/Signature(int? editId)` → list (`ORDER BY Id`) + Add/Edit form.
- `POST PSAddress/SaveSignature(PSSignatureFormModel model)` → validate → `Id` null/0 (empty hidden ID) Insert else Update → `TempData` → redirect.
- `POST PSAddress/DeleteSignature(byte id)` → validate id > 0 → delete → rows-affected check → `data-confirm`.
- DAL: `GetSignatureAuthorities()`, `InsertSignatureAuthority(string designation, string? name, string? remark)`, `UpdateSignatureAuthority(byte id, …)`, `DeleteSignatureAuthority(byte id)`.

---

## 4. Administration — User Roles & Register (`UserRoles.cs`, `Registor.cs`)

Both screens are reached from the sidebar **User Management** button (`btn_Admin_Click`, `Main.cs` 664–679 → tabs `[+] Allow User` = `UserRoles`, `[?] Register User` = `Register`) and map to the two `AdminOnly` routes already present in `NavCatalog`:

| Legacy form | Class / file | NavCatalog route (label) | Web controller / action | Module + role gate |
|---|---|---|---|---|
| Allow User | `UserRoles` (`UserRoles.cs`) | `PSAdmin/UserRoles` ("Allow User (Roles)", `AdminOnly = true`) | `PSAdminController.UserRoles` + `AssignRole` / `RemoveRole` (POST) | `Can("POSTALSTAMP") && Permissions.IsAdmin` |
| Register User | `Register` (`Registor.cs`, designer class `Register`) | `PSAdmin/Register` ("Register User", `AdminOnly = true`) | `PSAdminController.Register` (GET + POST) | `Can("POSTALSTAMP") && Permissions.IsAdmin` |

Neither form checks who is logged in; in WinForms any authenticated user could open the Admin sidebar. The web version must enforce `if (!Can("POSTALSTAMP") || !Permissions.IsAdmin) return AccessDenied();` on every GET and POST (§0.4).

### 4.1 Legacy `Login` / `Program` / `GlobalData` and their web replacement

These files are **not ported**; they are documented so the user-management mapping is explicit.

- **`Login.cs`** (borderless login dialog, `ShowDialog()`):
  1. Empty username/password (`IsNullOrWhiteSpace`) → `MessageBox.Show("Please enter both username and password.", "Missing Info", OK, Warning)`; return.
  2. Password check (plaintext, both trimmed):
     ```sql
     SELECT COUNT(1) FROM UsersInfo
     WHERE UserName = @userName AND Password = @Password
     ```
     If count is 0 → `MessageBox.Show("Invalid username or password.", "Login Failed", OK, Error)`.
  3. Role/name lookup (the **only** place legacy login checks a role):
     ```sql
     SELECT
         I.FullName,
         I.Athu_ID,
         R.RoleID
     FROM UsersInfo I
     LEFT JOIN UserRoles R ON I.UserID = R.UserID
     WHERE UserName = @userName AND RoleID IS NOT NULL
     ```
     No row → `MessageBox.Show("You are registered but Connect Admin for login", "Error")`.
  4. Row found → `GlobalData.CurrentUser = FullName`, `GlobalData.UerRole = Athu_ID`; `MessageBox.Show("Login successful. Welcome " + GlobalData.CurrentUser, "Success")`; `DialogResult = OK`.
  5. `NullReferenceException` → `"Error: App.config mein connection string nahi mili. Check karein ke wahan name='DBCon' sahi likha hai."` title `"Config Error"`; any other exception → `"Database Error: " + ex.Message` title `"Error"`.
  - The "show password" checkbox toggles `passwordTxt.UseSystemPasswordChar` only.
  - The Login dialog also links to `Register` via `regForm.ShowDialog()` (anonymous self-registration was possible in WinForms). **Not ported:** registration is admin-only in the web app (`PSAdmin/Register`), with no anonymous self-signup endpoint.
- **`Program.cs`**: `[STAThread] Main()` → `EnableVisualStyles`, `SetCompatibleTextRenderingDefault(false)`, `if (new Login().ShowDialog() == DialogResult.OK) Application.Run(new Main()); else Application.Exit();`. **Not ported** (ASP.NET Core `Program.cs` is the host).
- **`GlobalData.cs`**: `public static string CurrentUser; public static string UerRole;` — **not ported**. Web equivalent: authenticated cookie principal (`UserDAL.Login` sets `NameIdentifier = UserID`, `Name = UserName`, `FullName`) + `ICurrentUserService.UserName` / `FullName`.
- **`Db.cs` / `App.config`**: legacy `PSDB` connection string — **not ported**; the web app uses `Helpers/DBHelper.cs` against `SupplyDB`.

**Mapping to the existing web user model** (do not duplicate it):

| Legacy concept | Existing web component (reuse) | Behaviour / note |
|---|---|---|
| `UsersInfo` row + plaintext password | `UsersInfo` with `Password` hashed `P1:` by `Helpers/PasswordCredential.cs`; `UserDAL.Login`, `UserDAL.AddUser`, `UserDAL.MigrateLegacyPasswords`, `UserDAL.UserNameExists`, `UserDAL.UpdateUser`, `UserDAL.ToggleStatus` | `AccountController.Login` shows `"Invalid username or password, or the account is inactive."` on failure. On the local `SupplyDB` mirror all 5 legacy plaintext passwords were upgraded to 48-char `P1:` hashes by startup migration during this analysis; PSDB still holds plaintext and must never be written by the web app. |
| `UserRoles` gate at login | **dropped** | SupplyDB `UserRoles` has 0 rows; requiring a row would block every user. |
| `Roles` / `UserRoles` maintenance | new read/write on `Roles`, `UserRoles` only through `PSAdmin/UserRoles` (this section) | Legacy bookkeeping; `PermissionService` does not read it. |
| `Athu_ID` ("Admin" etc.) | `UsersInfo.Athu_ID` shown and edited in `UserManagement` as a free-text "Authority ID" | Not an authorization input. |
| Which modules a user may open | `UserModuleAccess` + `SystemModules`; admin assigns in `UserManagement → SavePermissions` (`ModuleDAL.SaveUserModulePermissions`) | All PS screens need `POSTALSTAMP` (`ModuleID 1003`, `SortOrder 80`, `IsActive 1`; inserted by `ModuleDAL.EnsureModule("POSTALSTAMP", "Postal Stamp Branch", 80)` at startup). |
| Superuser | `Permissions.IsAdmin` = signed-in **UserName** equals `admin` (case-insensitive) | Not `RoleID = 1`, not `Athu_ID`. Existing `UserManagementController` pattern: `if (!Can("Master") \|\| !IsAdminUser) return AccessDenied();`. |

### 4.2 User Roles — `UserRoles.cs` (PSAdmin/UserRoles)

#### 4.2.1 Purpose and navigation

Assigns legacy roles (`Roles`: 1 Admin, 2 ASS, 3 UDC, 4 LDC, 5 Guest) to users (`UserRoles`) and removes non-Admin roles. Legacy sidebar: **User Management** → tab `[+] Allow User` (`Main.cs` 664–679). Web route: `PSAdmin/UserRoles`, label "Allow User (Roles)", `AdminOnly = true`. ClientSize 800 × 450; header `label1` = `"Assign Users Role"`.

#### 4.2.2 UI fields

| Control | Label / text | Type | Default | Legacy constraints | `SupplyDB` column (chars) | Enabled / state rules |
|---|---|---|---|---|---|---|
| `cmb_User` | `label2` "User Name" | ComboBox `DropDownList` | `SelectedIndex = -1` | users loaded `ORDER BY UserID DESC`; display `FullName`, value `UserID` | `UsersInfo.UserID` int identity, `FullName` nvarchar(50) | always enabled; used for both Save and Delete; never reset after operations |
| `cmb_Roles` | `label3` "User Role" | ComboBox `DropDownList` | `SelectedIndex = -1` | `SELECT RoleID, RoleName FROM Roles`; display `RoleName`, value `RoleID` | `Roles.RoleID` int identity, `RoleName` nvarchar(50) (PSDB: varchar(50)) | always enabled; not used by Delete |
| `btn_Assign` | text `"Save"` | Button | enabled | inserts (`UserID`, `RoleID`) | `UserRoles.UserID`, `UserRoles.RoleID` | always enabled |
| `btn_delet` | text `"Delet"` (sic) | Button | enabled | deletes **all** non-Admin roles (`RoleID != 1`) for the selected user; **no confirmation dialog** | `UserRoles` | always enabled |
| `DataGridView` | `DataGridView` (bound) | DataGridView | — | bound to a `DataTable`; `AutoSizeColumnsMode = Fill` | reads `UsersInfo`, `Roles`, `UserRoles.AssignedAt` | display only; **no `CellClick` handler** — clicking a grid row does nothing |

#### 4.2.3 Workflow and events

1. **Load** (`UserRoles_Load`, lines 58–102):
   - `if (this.Visible) { ThemeManager.ApplyTheme(this); LoadUserRolesGrid(); }` — grid loaded only if the form is visible at Load time.
   - User combo SQL:
     ```sql
     SELECT UserID,FullName
     FROM UsersInfo
     ORDER BY UserID DESC
     ```
     Errors: `MessageBox.Show(ex.Message)` (no caption, raw SQL text).
   - Roles combo SQL:
     ```sql
     SELECT RoleID, RoleName FROM Roles
     ```
     Errors: `MessageBox.Show(ex.Message)`.
   - Both combos reset to `SelectedIndex = -1`.
2. **Grid load** (`LoadUserRolesGrid`, lines 104–122), verbatim, **no `ORDER BY`**, no filter for unassigned users:
   ```sql
   SELECT U.FullName, R.RoleName, UR.AssignedAt
   FROM UserRoles UR
   JOIN UsersInfo U ON UR.UserID = U.UserID
   JOIN Roles R ON UR.RoleID = R.RoleID
   ```
   Errors: `MessageBox.Show(ex.Message)`.
3. **Save / assign** (`btn_Assign_Click`, lines 123–164):
   - `int user_ID = Convert.ToInt32(cmb_User.SelectedValue); int role_ID = Convert.ToInt32(cmb_Roles.SelectedValue);` — executed **before** any check. With nothing selected, `SelectedValue` is `null` → `Convert.ToInt32(null)` = `0` (no throw; if a provider returns `DBNull.Value` an uncaught `InvalidCastException` escapes). No try/catch around this conversion.
   - `if (user_ID > 0 && role_ID > 0)`:
     ```sql
     INSERT INTO UserRoles(UserID, RoleID)
     VALUES(@uID,@rID)
     ```
     `cmd.Parameters.AddWithValue("uID", cmb_User.SelectedValue)` and `AddWithValue("rID", cmb_Roles.SelectedValue)` (parameter names are written without `@`; values are the bound `UserID`/`RoleID`). `AssignedAt` is not supplied — it relies on `DEFAULT (getdate())`, present in both PSDB and SupplyDB.
     - Success: `MessageBox.Show("Role Assigned Successfully!")` → `LoadUserRolesGrid()`. Combos keep their selection; the form stays open.
     - `catch (SqlException ex)`:
       - `ex.Number == 2627 || ex.Number == 2601` → `MessageBox.Show("Perhaps this role has already been assigned!", "Duplicate Entry", OK, Information)`.
       - otherwise → `MessageBox.Show("Proble in Database!" + ex.Message, "Error", OK, Error)`.
     - Non-`SqlException` exceptions are uncaught.
   - `else` → `MessageBox.Show("Please Selecte User and Assigned a role first")` (sic) → `cmb_User.Focus()`.
4. **Delete** (`btn_delet_Click` lines 167–174 → `DeleteUserRole(int userId)` lines 19–51):
   - `int userId = Convert.ToInt32(cmb_User.SelectedValue); DeleteUserRole(userId); LoadUserRolesGrid();` — grid reloads even when nothing was selected/deleted.
   - Inside `DeleteUserRole`:
     - `if (cmb_User.SelectedValue == null)` → `MessageBox.Show("Please Select User first")`; return.
     - SQL (verbatim):
       ```sql
       DELETE FROM UserRoles WHERE UserID = @id AND RoleID != 1
       ```
       `@id` = `userId` (`int`).
     - `rowsAffected > 0` → `MessageBox.Show("Role removed successfully!")`; else → `MessageBox.Show("No role was removed (User might be Admin).")`.
     - Exception → `MessageBox.Show("Error: " + ex.Message)`.
   - **No confirmation prompt.** One click removes **all** non-Admin roles of the selected user (e.g. LDC + UDC) and leaves `RoleID = 1` (Admin) in place. If the user has only Admin, or no roles at all, the "No role was removed (User might be Admin)." message is shown (misleading for the no-roles case).

#### 4.2.4 Validations and messages (in order)

| # | Trigger | Exact text | Caption | Buttons / icon | Web equivalent |
|---|---|---|---|---|---|
| 1 | Save with user or role unselected (both `> 0` check fails) | `Please Selecte User and Assigned a role first` | (none) | OK | `ModelState` error / `TempData["Warning"]` with the same text (keep the typo only if byte-parity is required; recommended corrected `"Please select a user and a role first."` — record the choice) |
| 2 | Save success | `Role Assigned Successfully!` | (none) | OK | `TempData["Success"]`, redirect `UserRoles` |
| 3 | Save duplicate PK (2627/2601) | `Perhaps this role has already been assigned!` | `Duplicate Entry` | OK / Information | `ModelState`/`TempData["Warning"]` `"Perhaps this role has already been assigned!"` (or pre-check the pair) |
| 4 | Save other SQL error | `"Proble in Database!" + ex.Message` | `Error` | OK / Error | log; `TempData["Error"] = "Role could not be assigned. Please try again."` |
| 5 | Delete with no user selected (button) | `Please Select User first` | (none) | OK | Delete disabled until a user is selected; server-side `"Please Select User first"` |
| 6 | Delete removed ≥ 1 row | `Role removed successfully!` | (none) | OK | `TempData["Success"]`, redirect |
| 7 | Delete removed 0 rows | `No role was removed (User might be Admin).` | (none) | OK | `TempData["Warning"]`/`["Error"]` (keep `"No role was removed (User might be Admin)."` or split no-roles vs Admin-only; record the choice) |
| 8 | Delete SQL error | `"Error: " + ex.Message` | (none) | OK | log; friendly `TempData["Error"]` |
| 9 | Combo / grid load SQL error | raw `ex.Message` | (none) | OK | log; friendly `TempData["Error"]` |

Server-side rules to add (web): `userId > 0`, `roleId > 0` and both must exist (`UsersInfo.UserID`, `Roles.RoleID`); `AssignedAt` left to default; duplicate pair is reported or pre-checked; `RoleID = 1` is never deleted by this screen (preserve legacy `RoleID != 1` rule).

#### 4.2.5 Grid columns

| Column (SQL alias) | Visible | Notes |
|---|---|---|
| `FullName` | yes (Fill) | user display name (not `UserName`) |
| `RoleName` | yes (Fill) | role text |
| `AssignedAt` | yes (Fill) | `datetime` default `getdate()`; rendered with WinForms default date/time format; web format `dd-MMM-yyyy HH:mm` |

No hidden columns, no widths, no ordering. Recommend `ORDER BY U.FullName, R.RoleID` in the web query (display order only).

#### 4.2.6 Reports

None.

#### 4.2.7 Tables / columns touched

| Table | Read | Insert | Delete |
|---|---|---|---|
| `UsersInfo` | `UserID`, `FullName` | — | — |
| `Roles` | `RoleID`, `RoleName` | — | — |
| `UserRoles` | `UserID`, `RoleID`, `AssignedAt` | `UserID`, `RoleID` (`AssignedAt` default) | `WHERE UserID = @id AND RoleID != 1` |

#### 4.2.8 Legacy bugs / gaps

1. **Roles are not authorization in the web app.** Porting this screen without a warning would let admins believe assigning a role grants access (it does not; `UserModuleAccess` does). Show an info notice on `PSAdmin/UserRoles` + a link to `UserManagement/Index` and keep roles as legacy bookkeeping only.
2. **No delete confirmation and bulk removal.** One click deletes all non-Admin roles of the user. Web: show the user's current roles as rows with a per-role Remove button (each `data-confirm="Are you sure you want to remove this role?"`), keeping the `RoleID = 1` (Admin) row non-removable; alternatively a single "Remove non-Admin roles" button with `data-confirm` matching the legacy `DELETE ... RoleID != 1`. Record which variant is implemented. (Per-role removal is recommended because it avoids destroying multiple roles by accident; it changes the SQL to `WHERE UserID = @id AND RoleID = @roleId AND RoleID != 1`, which is a deliberate improvement.)
3. **Grid is not interactive**; clicking a row does not populate the combos. Web: `?userId=` selection (Edit link per user row) pre-selects the user.
4. **Ambiguous user labels** — only `FullName` is displayed; PSDB has duplicate FullName-style rows and SupplyDB's `FullName` need not be unique. Web: display `FullName (UserName)`; value remains `UserID`.
5. **No cleanup of combo selection after Save**; duplicate insert relies on PK error 2627/2601. Web: pre-check or catch; clear role combo after success.
6. **Uncaught non-SQL exceptions** around `Convert.ToInt32(cmb_*.SelectedValue)`; **raw SQL error text** shown with no caption during combo/grid load. Web: parameterised ints + logging.
7. **Misleading "No role was removed (User might be Admin)."** for a user with no roles at all. Web: either keep exact string (parity) or distinguish `"This user has no removable roles."`; record the choice.
8. **Typo `Delet` / `Selecte`** and inconsistent action names; use proper labels in the view.
9. **Data**: SupplyDB has **0** `UserRoles` rows while PSDB has 2 (UserID 1 → RoleID 1 Admin, RoleID 4 LDC, assigned 2026-01-03 / 2026-01-18). The web `admin` user (`UserID 4`, UserName `admin`) has no `UserRoles` row and does not need one. Migrating PSDB role rows is a separate optional data task, not a code dependency.

#### 4.2.9 Suggested MVC (this form)

- `GET PSAdmin/UserRoles(int? userId)` → users (`UserID, FullName, UserName` DESC), roles (`RoleID, RoleName` ordered), assignments grid, optionally selected user's roles highlighted.
- `POST PSAdmin/UserRoles/AssignRole(int userId, int roleId)` → validate both selected and existing → `INSERT`; duplicate → warning; success → `TempData["Success"] = "Role Assigned Successfully!"`; redirect.
- `POST PSAdmin/UserRoles/RemoveRole(int userId, int roleId)` (per-role; or `RemoveLegacyRoles(int userId)` for bulk parity) → block `roleId == 1`; `DELETE FROM UserRoles WHERE UserID = @UserId AND RoleID = @RoleId AND RoleID != 1`; rows > 0 → `TempData["Success"] = "Role removed successfully!"`, else `TempData["Warning"] = "No role was removed (User might be Admin)."`; redirect.
- DAL (`PSAdminDAL`): `GetUsersForRoles()`, `GetRoles()`, `GetUserRoles()`, `UserExists(int)`, `RoleExists(int)`, `AssignRole(int userId, int roleId)`, `RemoveRole(int userId, int roleId)`, `RemoveNonAdminRoles(int userId)` (if bulk parity chosen).
- View `Views/PSAdmin/UserRoles.cshtml`: notice card ("Role assignments on this page are legacy bookkeeping and do not grant access; manage module access in User Management"), Assign card (User select, Role select, Save), Assignments table (User, Role, AssignedAt, Remove per row; `@Html.AntiForgeryToken()` in each POST form).

### 4.3 Register User — `Registor.cs` (class `Register`, PSAdmin/Register)

#### 4.3.1 Purpose and navigation

Creates a row in `UsersInfo` (FullName, UserName, Password, UserEmail). WinForms entry points: sidebar **User Management** → tab `[?] Register User`; toolbar menu `registorToolStripMenuItem`; and the Login dialog's register link (anonymous). Web route: `PSAdmin/Register` (label "Register User", `AdminOnly = true`, module `POSTALSTAMP`). **No anonymous self-registration in the web app.**

Form: `ClientSize 400 × 600`, `FormBorderStyle.None`, `CenterScreen`; title label `label3` = `"REGISTER NOW"`; footer `label7` = `"Already have an account?"` + `linkLabel1` `"Login"`.

#### 4.3.2 UI fields

| Control | Label / text | Type | Default | Legacy constraints | `SupplyDB` column (chars) | Enabled / state rules |
|---|---|---|---|---|---|---|
| `textFullName` | `label1` "Full Name" | TextBox | empty | required non-whitespace; no `MaxLength`; trimmed on insert | `UsersInfo.FullName` nvarchar(50) NOT NULL (PSDB and SupplyDB) | always enabled |
| `texUserName` | `label2` "User Name" | TextBox (note the typo in the control name) | empty | required non-whitespace; trimmed; duplicate check (`NVarChar 50` parameter); no `MaxLength` | `UsersInfo.UserName` nvarchar(50) NOT NULL, `UQ_UserName` (both DBs) | always enabled; receives focus on duplicate |
| `textEmail` | `label4` "Email" | TextBox | empty | required non-whitespace; `Validating` requires `@`; no `MaxLength`; trimmed | `UsersInfo.UserEmail` nvarchar(50) NULL (both DBs) | always enabled |
| `textPassword` | `label5` "Password" | TextBox, `UseSystemPasswordChar = true` | empty | required non-whitespace; trimmed; **inserted as plaintext**; no `MaxLength` | `UsersInfo.Password` nvarchar(50) NOT NULL (both DBs; web stores a 48-char `P1:` hash) | always enabled |
| `textConfPassword` | `label6` "Confirm Password" | TextBox, `UseSystemPasswordChar = true` | empty | **no validation, never compared with `textPassword`, not required** | — (not saved) | always enabled |
| `checkRegisterAgree` | text `"I agree to the Terms && Conditions"` | CheckBox | unchecked | checking opens the terms confirmation; `No` unchecks it | — | always enabled |
| `btnRegister` | text `"Register"` | Button | **disabled** | becomes enabled only after the terms dialog is answered `Yes`; disabled again when unchecked/`No` | — | enabled state controlled by checkbox handler |
| `linkLabel1` | text `"Login"` | LinkLabel | — | hides Register, shows Login | — | — |
| `CloseBtn` | text `"Close"` | Button | — | `Application.Exit()` | — | — |

Decorative panels `flowLayoutPanel1`, `pictureBox1`–`pictureBox5` carry icons/colors only (`BackColor` 44,62,80; accent 34,167,240 / 0,165,255); dropped in the web view.

#### 4.3.3 Workflow and events

1. **Load** (`Register_Load`): `ThemeManager.ApplyTheme(this)` only.
2. **Terms checkbox** (`checkRegisterAgree_CheckedChanged`):
   - Checked → `MessageBox.Show(agreement, "User Agreement", YesNo, Information)` with the exact text:
     ```
     Terms of Service:

     1. Data will be stored in SQL Server.
     2. User is responsible for password security.
     3. Unauthorized access is prohibited.

     Do you accept these terms?
     ```
   - `Yes` → `btnRegister.Enabled = true`.
   - `No` → `checkRegisterAgree.Checked = false` (recurses into the handler and disables the button) and `btnRegister.Enabled = false`.
   - Unchecked → `btnRegister.Enabled = false`.
3. **Email validating** (`textEmail_Validating`): if `!textEmail.Text.Contains("@")` → `e.Cancel = true` (focus stays in the box); `MessageBox.Show("Email adress must have '@'!")` (sic).
4. **Register** (`button1_Click`, lines 38–119):
   1. Whitespace check on `textFullName`, `texUserName`, `textEmail`, `textPassword` (confirm password is **not** checked) → `MessageBox.Show("All fields are required. Please complete the form.", "Missing Information", OK, Warning)`; return.
   2. `using (SqlConnection con = new SqlConnection(Db.ConString)) { con.Open(); ... }` — the whole DB block has **no try/catch**; any SQL error escapes as an unhandled exception.
   3. Duplicate check, verbatim:
      ```sql
      SELECT COUNT(*) FROM UsersInfo WHERE UserName = @UserName
      ```
      `@UserName` = `texUserName.Text.Trim()` (`SqlDbType.NVarChar, 50`). If count > 0 → `MessageBox.Show("This username is already registered.\nPlease choose a different username.", "Username Already Exists", OK, Information)`; `texUserName.Focus()`; return.
   4. Insert, verbatim:
      ```sql
      INSERT INTO UsersInfo (FullName, UserName, Password, UserEmail)
      VALUES (@FullName, @UserName, @Password, @UserEmail)
      ```
      | Parameter | SqlDbType / size | Value |
      |---|---|---|
      | `@FullName` | `NVarChar(100)` | `textFullName.Text.Trim()` |
      | `@UserName` | `NVarChar(50)` | `texUserName.Text.Trim()` |
      | `@Password` | `NVarChar(100)` | `textPassword.Text.Trim()` — source comment: `// (hash later)` |
      | `@UserEmail` | `NVarChar(100)` | `textEmail.Text.Trim()` |

      The `NVarChar(100)` sizes are only the legacy parameter declarations; every `UsersInfo` character column is `nvarchar(50)` in both PSDB and SupplyDB, so longer values raise a truncation error (unhandled in legacy).
      Not supplied: `Athu_ID` (NULL), any `UserRoles` row, and (on SupplyDB) `IsActive` (defaults to 1). On the legacy `PSDB` schema there is no `IsActive` column, so porting this INSERT to `SupplyDB` without `IsActive` would still succeed through the default — but it would store plaintext, which is forbidden in the web app.
   5. Success: `MessageBox.Show("Registration was successful.\nYou can now log in.", "Success", OK, Information)`.
   6. `ClearAllTextboxes(this)` — recursively clears every TextBox (including both password boxes). The checkbox keeps its state, `btnRegister` stays enabled, and focus is not set.
5. **Login link** (`linkLabel1_LinkClicked`): creates `Main regmain = new Main()` only to check `regmain.Visible == true` and hide it (pointless), then `regForm.Show(); this.Hide();` — shows `Login`.
6. **Close** (`CloseBtn_Click`): `Application.Exit()`.

#### 4.3.4 Validations and messages (in order)

| # | Trigger | Exact text | Caption | Buttons / icon | Web equivalent |
|---|---|---|---|---|---|
| 1 | Terms checkbox checked | `Terms of Service:\n\n1. Data will be stored in SQL Server.\n2. User is responsible for password security.\n3. Unauthorized access is prohibited.\n\nDo you accept these terms?` | `User Agreement` | YesNo / Information | Required "I agree" checkbox + terms text shown inline/collapsible; `required` on checkbox; server-side `acceptTerms == true` check |
| 2 | Email box loses focus without `@` | `Email adress must have '@'!` | (none) | OK | client `type="email"` + server validation (`MailAddress` or `Contains('@')`); message `"Email adress must have '@'!"` or a corrected `"Email address must contain '@'."` — record choice |
| 3 | Register with missing FullName / UserName / Email / Password (legacy does not check Confirm Password) | `All fields are required. Please complete the form.` | `Missing Information` | OK / Warning | `ModelState` error; page shows validation summary |
| 4 | Confirm Password differs / is empty | *(legacy: never checked — bug)* | — | — | **new web validation**: `"Password is required and must match the confirmation."` (existing `UserManagementController.AddUser` wording) |
| 5 | Username already exists | `This username is already registered.\nPlease choose a different username.` | `Username Already Exists` | OK / Information | `ModelState` error on UserName (or `TempData["Error"]`), keep entered values except passwords |
| 6 | Success | `Registration was successful.\nYou can now log in.` | `Success` | OK / Information | `TempData["Success"]`; PRG back to `Register` (form cleared) |
| 7 | Any SQL error | *(legacy unhandled exception / WinForms error dialog)* | — | — | log; `TempData["Error"] = "The user could not be registered. Please try again."` |

Server-side rules to add (web): trim FullName/UserName/Email; FullName ≤ 50 (column is `nvarchar(50)` in both DBs); UserName ≤ 50 and unique (existing `UserDAL.UserNameExists`); Email ≤ 50 and contains `@`; Password non-empty and equal to Confirm Password (stored hashed as 48 chars); store `PasswordCredential.Hash(password)` via `UserDAL.AddUser`; insert `IsActive = 1`; no `UserRoles` row needed (optionally assign a selected legacy role after the user is created — see §4.3.9). Note `UserDAL.AddUser(fullName, userName, password, email, authorityID)` stores `Athu_ID` NULL when the authority argument is blank.

#### 4.3.5 Grid columns

None — the legacy form has no grid and no user list. The web page should stay a single registration form (the user list lives in `UserManagement/Index`).

#### 4.3.6 Reports

None.

#### 4.3.7 Tables / columns touched

| Table | Read | Insert |
|---|---|---|
| `UsersInfo` | `COUNT(*)` by `UserName` | `FullName`, `UserName`, `Password`, `UserEmail` (`UserID` identity; `IsActive` default 1 in SupplyDB; `Athu_ID` NULL) |

Never touched: `UserRoles`, `Roles`, `UserModuleAccess`.

#### 4.3.8 Legacy bugs / gaps

1. **Plaintext passwords.** Legacy stores the trimmed password (`// (hash later)`). Web must call `UserDAL.AddUser` → `PasswordCredential.Hash` (`P1:`). Never port the legacy INSERT.
2. **Confirm Password is dead.** `textConfPassword` is never read in `button1_Click` and not required. Web: required + equality check (`"Password is required and must match the confirmation."`).
3. **No `IsActive` written.** SupplyDB defaults it to 1; the web path sets it explicitly through `UserDAL.AddUser`. Fine for SupplyDB; note PSDB lacks the column (never target PSDB).
4. **No role/access granted.** Legacy registers a user who then cannot log in until an admin adds a `UserRoles` row ("You are registered but Connect Admin for login"). Web equivalent: user can sign in (AccountController) but sees no modules until `UserModuleAccess` grants `POSTALSTAMP` (or other modules) in `UserManagement`. Show a success hint: "User registered. Grant module access in User Management." (or optional legacy role assignment).
5. **Anonymous self-registration reachable from Login.** In WinForms the Login dialog can open `Register` without authentication. Web: admin-only `PSAdmin/Register` (and no register link on `Account/Login`); accounts are otherwise created by admins in `UserManagement`.
6. **No try/catch around any SQL.** Duplicate race (between COUNT and INSERT) or length overflow raises an unhandled exception. Web: rely on `UQ_UserName` too, catch + friendly message, enforce lengths before save.
7. **Weak e-mail validation** (`Contains("@")` only, and it blocks leaving the field with a modal popup — awkward UX). Web: `type="email"` + server check.
8. **Terms dialog is a blocking Yes/No on every check**; `No` unchecks. Web: inline checkbox + mandatory terms text; server validates agreement.
9. **`ClearAllTextboxes` does not reset the checkbox or button state** and gives no focus. Web: PRG clears the whole form.
10. **`linkLabel1_LinkClicked` constructs a throwaway `Main` form** just to test `Visible`; dead weight; drop.
11. **`Close` calls `Application.Exit()`** (closes the whole app); drop in MVC.
12. **Lengths**: legacy parameters are declared `NVarChar(100)` for FullName/Password/Email and `NVarChar(50)` for UserName, but **every `UsersInfo` character column is `nvarchar(50)` in both PSDB and SupplyDB** (the local SupplyDB widths were re-checked in `INFORMATION_SCHEMA.COLUMNS`, not byte lengths). Values longer than 50 chars fail with SQL truncation error 2628 and there is no try/catch. Web: enforce ≤ 50 for FullName, UserName and Email before calling `UserDAL.AddUser`; the hashed password is 48 chars and fits.
13. **No `Resident`/authority/role selection** on the legacy form; don't add fields beyond the legacy four + confirm + terms (optional legacy role is the only extension, clearly marked).

#### 4.3.9 Suggested MVC (this form)

- `GET PSAdmin/Register` → `PSRegisterViewModel` (empty form; optional legacy role dropdown from `Roles` if role assignment is wanted, plus a note/link to `UserManagement`).
- `POST PSAdmin/Register(PSRegisterViewModel model)` → validate (FullName, UserName, Email with `@`, Password, ConfirmPassword equality, Terms accepted, lengths) → `UserNameExists` → `UserDAL.AddUser(model.FullName, model.UserName, model.Password, model.Email ?? "", "")` → optional `RoleID`: `INSERT INTO UserRoles (UserID, RoleID) VALUES (@UserID, @RoleID)` with the new `UserID` (fetch via `SELECT UserID FROM UsersInfo WHERE UserName = @UserName` or `SCOPE_IDENTITY`) → `TempData["Success"] = "Registration was successful.\nYou can now log in."` → redirect `Register`.
- DAL: reuse `UserDAL.AddUser`, `UserDAL.UserNameExists`; add `PSAdminDAL.GetRoles()` and `PSAdminDAL.GetUserIdByUserName` / `AssignRole` for the optional role. Because `UserDAL.AddUser` and `PSAdminDAL.AssignRole` are separate calls, an optional role insert is non-atomic; if role assignment fails, log + warn "User created, but the legacy role could not be assigned." (or wrap in a transaction in `PSAdminDAL` with the same hashing helper; do not duplicate hashing logic outside `PasswordCredential`).
- View `Views/PSAdmin/Register.cshtml`: card form with FullName, UserName, Email, Password, Confirm Password (password inputs), optional Legacy Role select, Terms checkbox with the legacy terms text, Register button, `@Html.AntiForgeryToken()`, validation summary (`.alert.alert-danger` pattern as in `PSComm/Correction`). Note in the card: "The user can sign in after registration; module access must be granted in User Management."

### 4.4 What not to port (summary)

| Legacy file | Reason | Replacement |
|---|---|---|
| `Login.cs` / `Login.Designer.cs` | Plaintext compare, requires `UserRoles` row, no `IsActive` check | `AccountController.Login` + `UserDAL.Login` + `PasswordCredential` |
| `Registor.cs`'s raw INSERT / plaintext password / confirm-password bug | Security | `UserDAL.AddUser` from `PSAdmin/Register` |
| `Program.cs` (WinForms entry) | Not applicable to ASP.NET Core | web `Program.cs` |
| `GlobalData.cs` | Static per-process user state | cookie claims + `ICurrentUserService` |
| `Db.cs`, `App.config` | Hard-coded `PSDB` connection | `Helpers/DBHelper.cs` + `appsettings.json` (`SupplyDB`) |
| Legacy `UserRoles` as a permission gate | SupplyDB has 0 rows; `PermissionService` ignores roles | `UserModuleAccess`/`SystemModules` + username `admin` |

---

## 5. Items launcher, Address Option, Tasks and unported shells

### 5.1 Add New Items (launcher only) — `AddItems.cs` → `PSItems/Index`

#### 5.1.1 Purpose and navigation

`AddItems` is **not a data-entry screen**. It has no SQL, no fields and no validation; it is a launcher with two buttons that open the two lookup-maintenance forms as separate non-modal windows:

- sidebar **Add New Items** → `btn_Items_Click` (`Main.cs` 1151–1174) → tab `[+] Add New Items` (`new AddItems()`). The same handler also opens two unrelated copy-pasted tabs (`[▯] Edit / Update` = `IssueCorrection`, `[??] Search Records` = `SearchComm`, from `btn_Com_Click`) — those belong to `01-comm-details.md` and are **not** part of this group.
- target route: `PSItems/Index`, label "Add New Items", group `Items`, module code `POSTALSTAMP` (`NavCatalog.cs` 112).
- form: `ClientSize 800 × 450`, header `label7` = `"Add/Update Items"`.

Not to be confused with `03-philatelic-stationery.md` §3 (`AddStationeryItems`, route `PSPhilatelic/...`), which is a real stationery stock-entry form.

#### 5.1.2 UI fields

| Control | Text | Type | Action |
|---|---|---|---|
| `SignatureName` | `"Signature Authority"` | Button | `new Signature().Show()` → opens §3 `PSAddress/Signature` |
| `button1` | `"DispatchType"` | Button | `new DispatchType().Show()` → opens §2 `PSAddress/DispatchType` |
| `label7` | `"Add/Update Items"` | Label (header) | — |

No inputs, no grid, no DB connection, no messages. `AddItems_Load` only applies the theme.

#### 5.1.3 Suggested MVC (`PSItems/Index`)

- `PSItemsController.Index()` → `if (!Can("POSTALSTAMP")) return AccessDenied();` → returns a landing view with two link cards: **Signature Authority** → `PSAddress/Signature` and **Dispatch Type** → `PSAddress/DispatchType` (each gated by the same module code in `PSAddressController`).
- No DAL, no view model beyond a static title. No POST/anti-forgery needed on the landing page itself.
- Do not link `IssueCorrection`/`SearchComm` from here (legacy copy-paste bug); if convenience links are wanted, point to the `01-comm-details.md` routes after confirming they exist, otherwise omit.

### 5.2 Address Option (dialog) — `AddressOption.cs` (reference for Issue Printing)

#### 5.2.1 Purpose and navigation

`AddressOption` is a modal choice dialog that is **not** a navigation page and touches no database. Its only caller is `IssuePrinting.btn_OffierAddres_Click` (`IssuePrinting.cs` 779–846):

- `AddressOption` title `"AddressOption"`, `ClientSize 558 × 353`; header `label5` = `"Select Address Type"`; group box `groupBox1` text `"AddressType"`; button `btnOK` text `"Print"`. There is no Cancel button and no default radio selection.
- The caller opens it with `ShowDialog()` after checking `cmb_BPS.SelectedIndex != -1` (otherwise `MessageBox.Show("Select BPS first")`, focus + drop down the combo).
- The dialog is also described in `02-issue-printing.md` §0.2 and its caller in `02-issue-printing.md` §2.4.9 (`btn_OffierAddres`). This section adds the RDLC detail and web recommendation; `AddressOption` does **not** get its own route in `PSAddressController`.

#### 5.2.2 UI fields

| Control | Text | Type | Default | Behaviour |
|---|---|---|---|---|
| `radio1` | `"NameWithAddress"` | RadioButton | unchecked | sets `SelectedOption = "WithNameAddress"` |
| `radio2` | `"OnlyAddress"` | RadioButton | unchecked | sets `SelectedOption = "OnlyAddress"` |
| `radio3` | `"Tag"` | RadioButton | unchecked | sets `SelectedOption = "Tag"` |
| `btnOK` | `"Print"` | Button | enabled | sets `SelectedOption` from the checked radio (or leaves `""` if none), sets `DialogResult = OK`, closes |
| `SelectedOption` | — | public string property | `""` | returned to the caller |

`btnOK_Click` logic (verbatim):
```csharp
if (radio1.Checked) SelectedOption = "WithNameAddress";
else if (radio2.Checked) SelectedOption = "OnlyAddress";
else if (radio3.Checked) SelectedOption = "Tag";
this.DialogResult = DialogResult.OK;
this.Close();
```
(Quirk: the visible radio text is `"NameWithAddress"` but the returned value is `"WithNameAddress"` — no `e` after `With`.)

#### 5.2.3 Caller workflow and print data (`IssuePrinting.cs` 779–846)

1. If the dialog does not return `OK` (e.g. closed with X), the caller returns and prints nothing.
2. Otherwise `printOption = optForm.SelectedOption` (may be `""` if the user pressed Print without selecting a radio).
3. `int bpsId = Convert.ToInt32(cmb_BPS.SelectedValue);`
4. Query (verbatim), parameter `@id = bpsId`:
   ```sql
   SELECT 
       P.Name,
       P.Address, 
       B.BPS
      FROM PhilitelicBuearu P
      LEFT JOIN BPS B ON P.BPS = B.BPSID
      WHERE BPSID=@id
   ```
   Notes: `BPSID` resolves to `B.BPSID` (P has only `BPS`); the `LEFT JOIN` behaves as an inner join because of the WHERE; there is **no `ORDER BY`**; all bureaus with that BPSID are returned as rows (seed data: BPS 17 → 60 rows, 18 → 26, 19 → 21, 20 → 2, 23 → 25, so a print can contain dozens of address blocks). `Name` and `Address` come straight from `PhilitelicBuearu` (no trimming; `City` is not selected; `Address` may contain commas).
5. If rows > 0 → `frmReportView.LoadReport(dt, "dtOfficerAddress", "Report/rptOfficerAddress.rdlc", [ReportParameter("p_PrintType", printOption)])` and `reportForm.Show()` (non-modal WinForms RDLC viewer).
6. If 0 rows → `MessageBox.Show("Is BPS kay koy Address nahi mila.")`.
7. Any exception → `MessageBox.Show("Error: " + ex.Message)`.

`rptOfficerAddress.rdlc` (read-only inspection of the RDLC XML):

| Element | Usage |
|---|---|
| DataSet | `dtOfficerAddress` (fields `Name`, `Address`, `BPS`) |
| Parameter | `p_PrintType` (string) |
| `Name` text box | `=First(Fields!Name.Value, "dtOfficerAddress")`; `Hidden = IIF(Parameters!p_PrintType.Value = "OnlyAddress" OR Parameters!p_PrintType.Value = "Tag", True, False)` |
| `Address` text box | `=Fields!Address.Value.ToString().Replace(",", "," & "<br/>")` — each comma is replaced by a comma followed by a line break |
| `BPS` text box | `=Fields!BPS.Value`, but the element has a hard-coded `<Hidden>true</Hidden>` — never printed |

**Critical observation:** the RDLC contains only one `p_PrintType` expression (the `Name` visibility). `"OnlyAddress"` and `"Tag"` therefore render **identically** (Name hidden, Address with comma line-breaks), and an empty `p_PrintType` (`""`, Print clicked with no radio) renders like `"WithNameAddress"` (Name shown). If "Tag" is supposed to produce a different label layout, that layout does not exist in this RDLC — confirm with the business before inventing one.

#### 5.2.4 Legacy bugs / gaps

1. **Print with no radio selected** closes with `SelectedOption = ""` and prints the full name+address (no validation). Web: require an explicit option (`NameWithAddress` / `OnlyAddress` / `Tag`) or default visibly; do not allow an invisible fourth mode.
2. **`Tag` is a no-op distinct from `OnlyAddress`** in the RDLC (see above). Web: either render both the same and document it, or get a specification for Tag.
3. **Naming inconsistency** `NameWithAddress` (label) vs `WithNameAddress` (value).
4. **Print button does not print** — it only closes the dialog; the query runs afterwards in the caller and the viewer opens non-modally. Web: submit the chosen option together with BPS to the Issue Printing print action and render the printable view directly.
5. **No `ORDER BY`** and **implicit join on `BPSID`**; `LEFT JOIN` is misleading. Web: `WHERE B.BPSID = @BpsId ORDER BY P.Id`.
6. **Raw SQL error text** (`"Error: " + ex.Message`); web: log + friendly message.
7. No RDLC/ReportViewer package exists in `SupplyBranchWeb.csproj`; the web app's reports are HTML print views (see `03` §5.4). A print CSS page with the address blocks is the intended replacement.

#### 5.2.5 Suggested web (to be placed in the `02-issue-printing.md` spec)

- On the Issue Printing page, add an address-print action taking `bpsId` (the existing BPS combo value) and `printType` (`NameWithAddress` | `OnlyAddress` | `Tag`), with a radio/segmented chooser or a small modal using the same three labels. `printType` is required; reject with a validation message if missing.
- Query: `SELECT P.Name, P.Address, B.BPS FROM dbo.PhilitelicBuearu P INNER JOIN dbo.BPS B ON P.BPS = B.BPSID WHERE B.BPSID = @BpsId ORDER BY P.Id`. If no rows → show `"Is BPS kay koy Address nahi mila."` (or an inline empty-state with the same text).
- HTML print view: repeat each row; show the bureau name only for `NameWithAddress`; render Address with commas converted to `<br/>` after the comma (as RDLC); do not print the BPS value. Print via the browser print dialog.
- Do not add an `AddressOption` route under `PSAddressController`.

### 5.3 My To-Do List (tasks) — `frmDashboard.cs`, `AddTaskForm.cs`, `TaskHelper.cs` → reuse `Home/Index` tasks

#### 5.3.1 Purpose and navigation

WinForms personal task list: `frmDashboard` is a single tab with a task grid, an Add button, a completed-task dropdown + Delete button and (dead) statistics; `AddTaskForm` is a modal dialog for new tasks; `TaskHelper` is a static helper holding the SQL and styling.

- WinForms navigation: top-bar **Task** button (`btn_task_Click`, `Main.cs` 757–772) opens a **new** `frmDashboard` tab `[?] My To-Do List` on every click (duplicate tabs possible); startup (`LoadDefaultDashboard`, `Main.cs` 314–323) also opens it.
- Web target: **no new route** — reuse `Home/Index` (`HomeController.Index` + task actions) and the task card in `Views/Home/Index.cshtml` (lines 100–192) unchanged. No `NavCatalog` entry exists for tasks. Do not port `frmDashboard`/`AddTaskForm`/`TaskHelper` as new controllers or views.

#### 5.3.2 UI fields

`frmDashboard` (`ClientSize 800 × 450`, header/labels built in code; statistics labels are commented out):

| Control | Text / label | Type | Default | Notes |
|---|---|---|---|---|
| `dgvTasks` | task grid | DataGridView | — | custom columns configured in `ConfigureDataGridView`; double-click on a cell toggles completion |
| `btnAdd` | `"Add"` | Button | enabled | opens `AddTaskForm(currentUserName)` modally |
| `cmb_Task` | (no label) | ComboBox (drop-down) | empty | lists **completed** tasks of the current user; display `TaskDescription`, value `TaskID` |
| `button1` | `"Delet"` (sic) | Button | enabled | deletes the task selected in `cmb_Task` (not the grid row); double confirmation |

`AddTaskForm` (built in code, `ClientSize 500 × 450`, `FormBorderStyle.FixedDialog`, `CenterParent`, caption `"📝 Add New Task"`):

| Control | Label / text | Type | Default | Constraints / rules |
|---|---|---|---|---|
| `txtTask` | `lblTask` `"Task Description: *"` | Multiline TextBox, vertical scrollbar | empty | `MaxLength = 500`; required non-whitespace on Save; trimmed via `TaskDescription` |
| `cmbPriority` | `lblPriority` `"Priority: *"` | ComboBox `DropDownList` | index 1 (Medium) | items: `🟢 Low Priority`, `🟠 Medium Priority`, `🔴 High Priority`, `🔥 Critical Priority` → saved as 1..4 (`SelectedIndex + 1`) |
| `pnlPriorityPreview` / `lblPriorityPreview` | preview text `"MEDIUM PRIORITY"` etc. | Panel + Label | Medium (orange) | colors/textes Low green `"LOW PRIORITY"`, Medium orange `"MEDIUM PRIORITY"`, High red `"HIGH PRIORITY"`, Critical dark red `"CRITICAL PRIORITY"` |
| `chkDueDate` | `"📅 Set Due Date"` | CheckBox | unchecked | enables `dtpDueDate` |
| `dtpDueDate` | (no label) | DateTimePicker, Long format | `DateTime.Now.AddDays(7)` | enabled only while `chkDueDate` is checked; `DueDate` property returns `.Date` when checked, else `null` |
| `txtRemarks` | `lblRemarks` `"Remarks (Optional):"` | Multiline TextBox | empty | `MaxLength = 500`; **collected in the `Remarks` property but never sent to SQL and never read by the caller — no `Remarks` column exists in `ToDoList`** |
| `btnSave` | `"💾 Save"` (AcceptButton) | Button | enabled | runs validation, calls `TaskHelper.AddNewTask(...)`; on success sets `DialogResult = OK` and closes |
| `btnCancel` | `"❌ Cancel"` (CancelButton, `DialogResult = Cancel`) | Button | enabled | closes without saving |

#### 5.3.3 Workflow and SQL

1. **Owner**: `frmDashboard` has `private string currentUserName = "Ali";`; in `frmDashboard_Load`, if `!string.IsNullOrEmpty(GlobalData.CurrentUser)` then `currentUserName = GlobalData.CurrentUser` (`UsersInfo.FullName` from legacy `Login`). Tasks are always filtered by this name. The web uses `_currentUser.UserName` (login name) instead — see §5.3.7.
2. **Load tasks** — `LoadTasksToGrid(dgvTasks, currentUserName, showCompleted: true)` (`TaskHelper.cs` 44–155). Verbatim SQL with `showCompleted == true`:
   ```sql
   SELECT
   TaskID,
   TaskDescription,
   Priority,
   IsCompleted,
   CreatedDate,
   DueDate
   FROM ToDoList
   WHERE UserName = @user
   ORDER BY IsCompleted ASC, Priority DESC, DueDate ASC
   ```
   (`showCompleted = false` would append ` AND IsCompleted = 0` before the ORDER BY; `frmDashboard` always passes `true`.) `@user = currentUserName`.
3. **Grid display** (`TaskHelper.ApplyPriorityColors` / `GetPriorityText`):
   - `PriorityText`: 1 → `"🟢 Low"`, 2 → `"🟠 Medium"`, 3 → `"🔴 High"`, 4 → `"🔥 Critical"`, anything else/`DBNull` → `"🟠 Medium"`.
   - Row colors: Low RGB(39,174,96), Medium RGB(243,156,18), High RGB(231,76,60), Critical RGB(192,57,43), Completed RGB(149,165,166) with white text; completed rows are gray; the completed task text is struck through (font style), white text on all colored rows.
   - Columns: `Task` (`TaskDescription`, Fill, minimum width 200 — legacy `TaskHelper`), `Priority` (`PriorityText`, width 100, centered, display index 1), `Created` (`CreatedDate`, width 100, format `dd-MMM-yyyy`), `Due Date` (`DueDate`, width 100, format `dd-MMM-yyyy`). `TaskID`, `Priority` (numeric) and `IsCompleted` are hidden.
   - Load error: `MessageBox.Show($"❌ Error loading tasks:\n{ex.Message}", "Load Error", OK, Error)`.
4. **Completed-task combo** (`FillCompletedTasksCombo`, `frmDashboard.cs` 173–204), verbatim:
   ```sql
   SELECT TaskID, TaskDescription, Priority
   FROM ToDoList
   WHERE IsCompleted = 1 AND UserName = @user
   ORDER BY Priority DESC, TaskID DESC
   ```
   `DisplayMember = "TaskDescription"`, `ValueMember = "TaskID"`. Error: `MessageBox.Show($"⚠️ Combo box error:\n{ex.Message}", "Error", OK, Error)`.
5. **Toggle complete** (`dgvTasks_CellDoubleClick`, lines 249–285): on a valid row, reads `TaskID` and current `IsCompleted`, calls `TaskHelper.UpdateTaskStatus(taskId, !isCompleted)`:
   ```sql
   UPDATE ToDoList SET IsCompleted = @status WHERE TaskID = @id
   ```
   `@status = true/false`, `@id = taskId`. Success message is commented out; grid + combo + stats refresh. Errors: TaskHelper `"❌ Error updating task status:\n" + msg` title `"Error"`; handler `"⚠️ Error updating task status:\n" + msg` title `"Error"`.
6. **Add** (`btnAdd_Click` lines 216–241): opens `AddTaskForm(currentUserName)`; `if (form.ShowDialog() == DialogResult.OK)` → `RefreshData()` (grid + completed combo + `UpdateStatistics()`) and `MessageBox.Show("✅ Task added successfully!", "Success", OK, Information)`. Opening error: `"⚠️ Error opening add task form:\n" + ex.Message`, title `"Error"`.
7. **Save new task** (`AddTaskForm.btnSave_Click` → `TaskHelper.AddNewTask`):
   1. `string.IsNullOrWhiteSpace(txtTask.Text)` → `MessageBox.Show("⚠️ Please enter task description!", "Validation Error", OK, Warning)`; `txtTask.Focus()`; return.
   2. `cmbPriority.SelectedIndex == -1` → `"⚠️ Please select priority!"`, `"Validation Error"`, Warning; focus + drop down combo; return.
   3. `chkDueDate.Checked && dtpDueDate.Value.Date < DateTime.Now.Date` → YesNo confirm `"⚠️ Due date is in the past!\n\nDo you want to continue?"`, `"Warning"`, Warning; `No` → `dtpDueDate.Focus()`, return.
   4. `TaskHelper.AddNewTask(task: TaskDescription, userName: UserName, priority: SelectedPriority, dueDate: DueDate)`:
      - Inside helper: empty/whitespace task → `MessageBox.Show("⚠️ Task description cannot be empty!", "Validation", OK, Warning)`, return `false`; priority outside 1–4 → silently reset to 2.
      - SQL verbatim (note `Remarks` is not in the column list):
        ```sql
        INSERT INTO ToDoList
        (UserName, TaskDescription, Priority, CreatedDate, DueDate, IsCompleted)
        VALUES (@user, @task, @priority, @created, @due, 0)
        ```
        | Parameter | Value |
        |---|---|
        | `@user` | `userName` (= FullName) |
        | `@task` | `task.Trim()` |
        | `@priority` | 1..4 |
        | `@created` | `DateTime.Now` |
        | `@due` | `dueDate ?? DBNull.Value` |
      - Error: `MessageBox.Show("❌ Error adding task:\n" + ex.Message, "Error", OK, Error)`; return `false`.
   5. Success → dialog returns `OK` and closes; the `"✅ Task added successfully!"` box is shown by `frmDashboard`.
8. **Delete** (`frmDashboard.button1_Click` lines 294–338):
   1. Selected value `cmb_Task.SelectedValue`; if null → `MessageBox.Show("⚠️ Please select a task to delete!", "Validation", OK, Warning)`; return.
   2. First confirmation: `MessageBox.Show("Are you sure you want to delete this completed task?\n\nThis action cannot be undone.", "Confirm Delete", YesNo, Question)`.
   3. `Yes` → `TaskHelper.DeleteTask(taskId)` (lines 373–415), which asks a **second** confirmation: `MessageBox.Show("Are you sure you want to delete this task?\n\nThis action cannot be undone.", "Confirm Delete", YesNo, Question)`; `No` → returns `false` (no message).
   4. Second `Yes` → SQL:
      ```sql
      DELETE FROM ToDoList WHERE TaskID = @id
      ```
      `rowsAffected > 0` → `MessageBox.Show("✅ Task deleted successfully!", "Success", OK, Information)`; else `"⚠️ Task not found!"`, `"Warning"`, OK, Warning. Error → `"❌ Error deleting task:\n" + ex.Message`, `"Error"`, OK, Error.
   5. Handler then calls `RefreshData()` on success and on failure? (`RefreshData()` is called after `DeleteTask` in the success path; error text `"⚠️ Error deleting task:\n" + ex.Message`, `"Error"` on exception).
9. **Priority change (dead code)**: `SetupContextMenu()` (lines 391–445) builds a context menu with `"🎨 Change Priority"` (1–4 submenu) → `ChangePriority_Click` (lines 448–526) opens a `"🎨 Change Priority"` dialog and calls `TaskHelper.UpdateTaskPriority(int taskId, int newPriority)`:
   ```sql
   UPDATE ToDoList SET Priority = @priority WHERE TaskID = @id
   ```
   (helper validates 1–4 → `"⚠️ Priority must be between 1 and 4!"`; success `"✅ Priority updated!"`, `"Success"`, OK, Information). **`SetupContextMenu` is never attached to `dgvTasks`** (no `ContextMenuStrip` assignment found), so this feature is unreachable in WinForms.
10. **Statistics** (`UpdateStatistics`, lines 346–386 → `TaskHelper.GetTaskStatistics`, lines 425–475), SQL verbatim:
    ```sql
    SELECT
    COUNT(*) as Total,
    SUM(CASE WHEN IsCompleted = 1 THEN 1 ELSE 0 END) as Completed,
    SUM(CASE WHEN IsCompleted = 0 THEN 1 ELSE 0 END) as Pending,
    SUM(CASE WHEN IsCompleted = 0 AND Priority = 4 THEN 1 ELSE 0 END) as CriticalPending,
    SUM(CASE WHEN IsCompleted = 0 AND Priority = 3 THEN 1 ELSE 0 END) as HighPending,
    SUM(CASE WHEN IsCompleted = 0 AND DueDate < GETDATE() THEN 1 ELSE 0 END) as Overdue
    FROM ToDoList
    WHERE UserName = @user
    ```
    `@user = currentUserName`. The labels that would display these numbers are commented out, so only the query and `TaskStats` object exist. Error: `"⚠️ Error getting statistics:\n" + ex.Message`, `"Error"`.

#### 5.3.4 Validations and messages (in order, both forms)

| # | Trigger | Exact text | Caption | Buttons / icon | Web equivalent (existing Home) |
|---|---|---|---|---|---|
| 1 | Save task with blank description | `⚠️ Please enter task description!` | `Validation Error` | OK / Warning | `TempData["Warning"] = "Task description is required."` + redirect |
| 2 | Save task with priority unselected | `⚠️ Please select priority!` | `Validation Error` | OK / Warning | cannot happen (select always posts 1..4; server clamps to 1..4) |
| 3 | Save task with checked due date before today | `⚠️ Due date is in the past!\n\nDo you want to continue?` | `Warning` | YesNo / Warning | not asked; a past due date is accepted and shown as overdue (badge/row red in Home view) |
| 4 | `TaskHelper.AddNewTask` blank description | `⚠️ Task description cannot be empty!` | `Validation` | OK / Warning | same as #1 |
| 5 | New task saved successfully | `✅ Task added successfully!` | `Success` | OK / Information | `TempData["Success"] = "Task added."` |
| 6 | Toggle complete | *(no success message — commented out)* | — | — | silent redirect (checkbox/button reflects new state) |
| 7 | Delete with no completed task selected | `⚠️ Please select a task to delete!` | `Validation` | OK / Warning | not applicable (delete button is per task row) |
| 8 | Delete 1st confirmation | `Are you sure you want to delete this completed task?\n\nThis action cannot be undone.` | `Confirm Delete` | YesNo / Question | single browser confirm: `Delete this task?` via `data-confirm` on the per-row form (`Views/Home/Index.cshtml` line 180) |
| 9 | Delete 2nd confirmation (`TaskHelper.DeleteTask`) | `Are you sure you want to delete this task?\n\nThis action cannot be undone.` | `Confirm Delete` | YesNo / Question | merged into the single confirm above (double-confirm bug removed) |
| 10 | Delete success | `✅ Task deleted successfully!` | `Success` | OK / Information | `TempData["Success"] = "Task deleted."` |
| 11 | Delete rows affected 0 | `⚠️ Task not found!` | `Warning` | OK / Warning | currently silent success; optional warning if rows affected = 0 (Home controller unchanged → document as accepted divergence) |
| 12 | Delete cancelled | *(no message; returns false)* | — | — | browser stays on page |
| 13 | Priority change success (dead UI) | `✅ Priority updated!` | `Success` | OK / Information | `HomeController.UpdateTaskPriority` exists but is not exposed in the view |
| 14 | Priority outside 1–4 inside helper | `⚠️ Priority must be between 1 and 4!` | (none) | OK | `Math.Clamp(priority, 1, 4)` silently |
| 15 | Task list load error | `❌ Error loading tasks:\n{ex.Message}` | `Load Error` | OK / Error | log + generic error toast (Home `Error` handling) |
| 16 | Completed-combo load error | `⚠️ Combo box error:\n{ex.Message}` | `Error` | OK / Error | not applicable (no combo) |
| 17 | Add dialog open error | `⚠️ Error opening add task form:\n{ex.Message}` | `Error` | OK / Error | not applicable |
| 18 | Insert / toggle / delete / priority / stats SQL error | `❌ Error adding task:\n…`, `❌ Error updating task status:\n…`, `❌ Error deleting task:\n…`, `❌ Error updating priority:\n…`, `⚠️ Error getting statistics:\n…` | `Error` | OK / Error | log + generic error toast |

#### 5.3.5 Grid columns (`dgvTasks`)

| Column | Source | Visible / width | Format / style |
|---|---|---|---|
| Task | `TaskDescription` | visible, Fill, min width 200 (legacy `TaskHelper` default) | strikethrough when completed; white text |
| Priority | computed `PriorityText` | visible, width 100, centered, DisplayIndex 1 | text + row background by priority (Low/Medium/High/Critical colors), gray when completed |
| Created | `CreatedDate` | visible, width 100 | `dd-MMM-yyyy`; blank when NULL |
| Due Date | `DueDate` | visible, width 100 | `dd-MMM-yyyy`; blank when NULL |
| TaskID, Priority (numeric), IsCompleted | SQL columns | hidden | — |

#### 5.3.6 Tables / columns touched

| Table | Read | Insert | Update | Delete |
|---|---|---|---|---|
| `ToDoList` | `TaskID`, `TaskDescription`, `Priority`, `IsCompleted`, `CreatedDate`, `DueDate` by `UserName` | `UserName`, `TaskDescription`, `Priority`, `CreatedDate`, `DueDate`, `IsCompleted = 0` | `IsCompleted` by `TaskID`; `Priority` by `TaskID` (dead UI) | by `TaskID` |

No `Remarks` column exists; `AddTaskForm.Remarks` is discarded. No FK/user-name validation exists on the table.

#### 5.3.7 Mapping to existing web tasks and gaps

Existing web implementation (`Controllers/HomeController.cs` 25–155, `DashboardViewModel`, `Views/Home/Index.cshtml` 100–192) against the **same** `ToDoList` table:

| Aspect | Legacy `frmDashboard`/`AddTaskForm`/`TaskHelper` | Existing web Home (reused unchanged) | Gap / decision |
|---|---|---|---|
| Owner key | `GlobalData.CurrentUser` = `UsersInfo.FullName`, e.g. `"Shaukat Ali        "` (padded), `"Ali"` | `_currentUser.UserName` = login `UserName` (e.g. `saleem`, `admin`) | **Legacy PSDB tasks (4 rows, 3 owners) are not visible to any web user.** Local SupplyDB has only 1 task already keyed by `saleem`. No automatic remap. Optional one-off manual SQL only if production SupplyDB contains FullName-keyed rows: `UPDATE dbo.ToDoList SET UserName = <web login> WHERE UserName IN ('Shaukat Ali', ...)` — must be done deliberately, with `RTRIM` in the WHERE, because names are space-padded. Do not put this in startup code. |
| Load SQL | `... WHERE UserName = @user ORDER BY IsCompleted ASC, Priority DESC, DueDate ASC` | `SELECT TaskID, TaskDescription, Priority, IsCompleted, CreatedDate, DueDate FROM ToDoList WHERE UserName = @UserName ORDER BY IsCompleted ASC, Priority DESC, DueDate ASC, TaskID DESC` | Web adds `TaskID DESC` tie-break; add `ORDER BY` is fine. |
| Completed tasks | Shown in same grid (gray/strikethrough) **and** a separate `cmb_Task` completed-only dropdown drives delete | Shown in same card/list; no separate completed dropdown | Accepted divergence: no completed-only picker; delete is per task row. All completed tasks remain visible. |
| Toggle complete | Double-click any grid cell; no success toast | `ToggleTask(id)` POST with `AND UserName = @UserName`; redirect | Accepted divergence (checkbox/button vs double-click). Web is safer (owner-scoped). |
| Add | `AddTaskForm` modal: multiline task (max 500), priority 1–4 default Medium, optional due date (past-date confirm), non-persisted Remarks | Inline task input (`maxlength="250"`), priority select 1–4 (Low/Medium/High/Critical), optional due date; trims description; whitespace → `"Task description is required."`; priority clamped 1–4; `CreatedDate = DateTime.Now`; `IsCompleted = 0`; success toast `"Task added."` | Remarks field omitted (no column). Web UI max 250 fits `nvarchar(250)` (both DBs); Home has no explicit server-side length check beyond the view's `maxlength="250"`. Legacy 500-char input can overflow the column (SQL error 2628) → keep web limit. Past due date accepted (no confirm) and shown overdue. |
| Delete | Completed-combo selection + **two** confirms (first says "delete this completed task", second says generic "delete this task"); `DELETE ... WHERE TaskID = @id` (no owner filter) | Per-row delete form with `data-confirm="Delete this task?"` (single confirm); `DELETE FROM ToDoList WHERE TaskID = @TaskID AND UserName = @UserName`; toast `"Task deleted."` | Double confirm removed; owner filter added (security improvement). |
| Priority change | Context menu `"🎨 Change Priority"` is dead code (never attached) | `UpdateTaskPriority(id, priority)` POST exists, clamps 1..4, owner-scoped, but **no UI control calls it** | Parity today (priority editable only on create in UI). Optional future UI in Home view, out of scope for this group (Home reused unchanged). |
| Statistics | `GetTaskStatistics` computes Total/Completed/Pending/CriticalPending/HighPending/Overdue; labels commented out → unused | `PendingTasks` count computed for the dashboard "Pending Tasks" card | Web shows pending count only; legacy unused stats need no port. Overdue is visual only in Home. |
| Styling | Row background colors by priority; gray + strikethrough when completed | Priority badges; overdue highlighted red; completed styled in the task list | Presentation only; keep web styling. |
| `CreatedDate` NULL legacy rows | Blank date cell | `Convert.ToDateTime`/format must handle DBNull (view presumably formats defensively; verify on production rows) | Local SupplyDB task has a CreatedDate; PSDB rows 1002/1003 have NULL `CreatedDate`. No code change unless nulls appear in SupplyDB. |
| Schema | `ToDoList`: `UserName nvarchar(50)`, `TaskDescription nvarchar(250)`, PK on `TaskID`, defaults `IsCompleted 0`, `Priority 2`, `CreatedDate getdate()` | Same columns and widths (`nvarchar(50)` / `nvarchar(250)`); **heap, no PK, no defaults** (verified local mirror) | Web insert supplies `UserName`, `TaskDescription`, `Priority`, `CreatedDate`, `DueDate`, `IsCompleted` explicitly, so missing defaults are harmless. 250-char UI fits the column. Patch §7.6 optionally adds a PK to `ToDoList` on SupplyDB (performance/consistency), not required by the code. |

**Recommendation:** Do not add a `PSHome`/`PSTasks` controller. Keep Home tasks as the single task feature and document in the module README that legacy PSDB tasks need a deliberate owner remap before cut-over if they must be retained.

#### 5.3.8 Legacy bugs / gaps

1. **Hard-coded fallback user `"Ali"`** when `GlobalData.CurrentUser` is empty; can write tasks to a bogus owner. Web uses authenticated `UserName`.
2. **Owner is FullName, not login**: breaks the link to web accounts and duplicates identities when FullNames repeat (see §5.3.7); `"Shaukat Ali        "` stored with trailing spaces.
3. **Duplicate tabs** each time Task is clicked (a new `frmDashboard` is created without checking existing ones).
4. **Double confirmation on delete** ("completed task" wording on the first, generic on the second) and the second dialog comes from a helper that is also called by the dead context menu.
5. **No owner filter on UPDATE/DELETE** (`WHERE TaskID = @id` only) — any task ID could be toggled, re-prioritized or deleted regardless of owner. Web actions correctly add `AND UserName = @UserName`.
6. **`Remarks` is a dead field** — collected and never saved; misleading UI. Web omits it (or requires an approved `ToDoList.Remarks` patch; not recommended for this port because Home UI is reused unchanged).
7. **Task description limit mismatch**: `AddTaskForm` allows 500 chars, but the `ToDoList.TaskDescription` column is `nvarchar(250)` in both DBs → SQL truncation error in legacy; web input caps at 250.
8. **Priority change is unreachable** (`SetupContextMenu` never attached); `UpdateTaskPriority` is dead code in WinForms.
9. **Statistics computed but never displayed** (labels commented out); wasted query on every refresh.
10. **Completed-only combo can go stale** if the grid is toggled and `FillCompletedTasksCombo` is not called (refresh paths call `RefreshData`, but the combo has no `SelectedIndexChanged` cleanup); after a delete the combo may still hold the deleted item until reload. Web avoids the separate combo.
11. **No empty-state for no tasks**; grid just shows blank. Home view has an empty state.
12. **`dgvTasks` selection vs `cmb_Task` disconnect**: delete acts on the dropdown, not the clicked grid row — users can delete a different task than the one they clicked. Removing the combo on the web fixes this.

### 5.4 Unported / dead legacy files in this group

| File | What it is | Decision |
|---|---|---|
| `DashBoard.cs` (+ Designer) | Stock Visual Studio "Multiple-Document Interface (MDI)" template shell (`ShowNewForm`, `OpenFile`, `SaveAsToolStripMenuItem_Click`, etc.); not referenced by `Main.cs` or any nav handler (`Main` uses `frmDashboard`) | **Not ported**; nothing in the web app corresponds to an MDI shell. |
| `ToDoListForm_Inline.cs` | Entirely commented out (checked: zero non-comment lines); no compiled code | **Not ported**. |
| `Login.cs`, `Program.cs`, `GlobalData.cs`, `Db.cs`, `App.config`, `ThemeManager` | Legacy auth/entry/connection/theming | **Not ported**; mapped in §4.1 / §0.4. |
| `Main.cs` shell | WinForms tab/sidebar shell | Replaced by `_Layout.cshtml` + `NavCatalog`; not ported. |

---

## 6. PSDB vs SupplyDB — schema comparison and mismatches

Checked read-only on 2026-12-26 against local `PSDB` and the local `(localdb)\MSSQLLocalDB` `SupplyDB` mirror using `INFORMATION_SCHEMA.COLUMNS`, `sys.columns` (`max_length` is **bytes** for nvarchar/nchar; character lengths below are already converted), `sys.indexes`, `sys.foreign_keys`, `sys.default_constraints`, `sys.triggers` and row queries. Azure production rejected the client IP (`SqlException 40615`), so **anything below must be re-verified on Azure before running DDL or a data fix**.

### 6.1 Table definitions

| Table | PSDB (verified) | SupplyDB local mirror (verified) | Verdict / impact |
|---|---|---|---|
| `BPS` | `BPSID` tinyint identity PK; `BPS` tinyint NOT NULL; `Remark` nvarchar(50) NULL | Identical | No change. |
| `PhilitelicBuearu` | `Id` int identity PK; `Name` nvarchar(500) NOT NULL; `PhilitelicBuearuName` nvarchar(1000) NULL; `Address` nvarchar(max) NOT NULL; `City` nvarchar(255) NULL; `BPS` tinyint NOT NULL FK → `BPS.BPSID`; `Remark` nvarchar(1000) NULL | Identical | No change. |
| `DispatchType` | `ID` tinyint NOT NULL PK, **no identity, no default**; `DispatchType` nvarchar(50) NOT NULL; `Remarks` nvarchar(500) NULL | Identical | Legacy Add is broken on both. Patch §7.6.2(a) or app-side ID allocation. No FK references `DispatchType` in either DB. |
| `AcknowldeType` | `ID` tinyint NOT NULL PK, **no identity, no default**; `AcknowledgeType` nvarchar(50) NOT NULL; `Remarks` nvarchar(500) NULL; FK `FK_PendingInvoice_AcknowldeType` from `PendingInvoice.AcknowledgeStatus` | Identical | Same ID problem, but **not** edited by any form in this group. Any patch must preserve the FK and existing IDs 1–3; owned by the invoice work (`04-invoice.md`). |
| `SignatureAuthority` | `Id` tinyint identity, **no PK/unique index**; `SignatureAuthority` nchar(100) NOT NULL; `Name` nchar(100) NULL; `Remark` nchar(100) NULL | Same definition, also **no PK/index (heap)**; contains duplicate IDs | Dedupe + PK patch §7.6.2(b). Read with `RTRIM`. |
| `Roles` | `RoleID` int identity PK; `RoleName` **varchar(50)** NOT NULL | `RoleID` int identity PK; `RoleName` **nvarchar(50)** NOT NULL | Minor type difference only (ASCII role names). |
| `UserRoles` | `UserID` int NOT NULL; `RoleID` int NOT NULL; `AssignedAt` datetime NULL DEFAULT `getdate()`; PK (`UserID`, `RoleID`); FKs → `UsersInfo`, `Roles` | Identical | No change. |
| `UsersInfo` | `UserID` int identity PK; `FullName`, `UserName`, `Password`, `UserEmail`, `Athu_ID` all **nvarchar(50)** (`UserEmail`/`Athu_ID` NULL); UQ `UQ_UserName`; **no `IsActive`** | Same 6 columns with the same `nvarchar(50)` widths + **`IsActive` bit NOT NULL DEFAULT 1**; PK `PK_UserInfo`, UQ `UQ_UserName` | SupplyDB-only `IsActive` is required by `UserDAL.Login`/`AddUser`. 48-char `P1:` hash fits `nvarchar(50)`. Web validation ≤ 50 chars for FullName/UserName/Email. |
| `ToDoList` | `TaskID` int identity PK; `UserName` nvarchar(50) NULL; `TaskDescription` nvarchar(250) NULL; `IsCompleted` bit NULL DEFAULT 0; `Priority` tinyint NOT NULL DEFAULT 2; `CreatedDate` datetime NULL DEFAULT `getdate()`; `DueDate` datetime NULL | Same 7 columns and widths; **heap, no PK/index, no defaults**; no `Remarks` | No column change needed. Home inserts all values explicitly. Optional PK/defaults patch §7.6.2(d). |
| `StationeryItems` | `ItemId` int identity PK; `ItemName` nvarchar(100) NOT NULL UQ `UQ_ItemName`; `Remarks` nvarchar(255) NULL | Identical | Used by `03`/`04`, not by this group's forms. |
| `SystemModules` | *does not exist* | `ModuleID` int identity (heap, no PK); `ModuleCode` varchar(50) NOT NULL; `ModuleName` varchar(100) NOT NULL; `SortOrder` int NOT NULL; `IsActive` bit NOT NULL; `CreatedDate` datetime NOT NULL | Web-only. Row `POSTALSTAMP` (ModuleID 1003) inserted by `ModuleDAL.EnsureModule("POSTALSTAMP", "Postal Stamp Branch", 80)` at startup. |
| `UserModuleAccess` | *does not exist* | `AccessID` int identity (heap, no PK); `UserID` int NOT NULL; `ModuleID` int NOT NULL; `IsAllowed` bit NOT NULL; `UpdatedDate` datetime NOT NULL DEFAULT `getdate()` | Web-only. The default exists in the local mirror, so `ModuleDAL.SaveUserModulePermissions` (which does not list `UpdatedDate`) works; verify the default on Azure (§7.6.2(e)). |

Other facts checked in both DBs: no triggers and no check constraints on any of these tables; no FKs reference `ToDoList`, `DispatchType`, `SignatureAuthority`, `SystemModules` or `UserModuleAccess`; FKs on `PhilitelicBuearu` → `BPS`, `UserRoles` → `UsersInfo`/`Roles`, `PendingInvoice` → `AcknowldeType`, `StationeryTransactions` → `StationeryItems`/`PhilitelicBuearu` exist in both.

### 6.2 Data snapshot

| Table | PSDB (read-only verified) | SupplyDB local mirror (verified 2026-12-26) |
|---|---|---|
| `BPS` | 23 rows; BPSID 1–23; row 23 remark `"Not Officeial or Officere"`; others NULL | Same 23 rows. |
| `PhilitelicBuearu` | 134 rows, Id 1–244 (gaps); City NULL 130; `PhilitelicBuearuName` NULL 109, differs from `Name` 25; BPS distribution 17:60, 18:26, 19:21, 20:2, 23:25; addresses with commas 126 (PSDB verified earlier in the analysis) | 134 rows, same Id range, City NULL 130, `PhilitelicBuearuName` NULL 109 / differs 25, addresses with commas 126, same BPS distribution. |
| `DispatchType` | 6 rows: 1 `By Surface`, 2 `By Air`, 3 `By Hand`, 4 `By Dispatch`, 5 `ByAir/Surface`, 6 `Others`; every value has trailing spaces (each stored value is 19 chars, e.g. `"By Surface         "`); all `Remarks` NULL | Same 6 rows with the same trailing spaces, all `Remarks` NULL. (`LEN` trims trailing spaces; trim for display in the web grid.) |
| `AcknowldeType` | 3 rows: 1 `Accepted`, 2 `Pending`, 3 `All`; Remarks NULL | Same 3 rows (trailing spaces on `Accepted`/`Pending`; `All` has none). |
| `SignatureAuthority` | 4 rows: 1 Chief Controller of Stamps / Yasir Ali Wasti; 2 Deputy Controller of Stamps / Imran Khan; 3 Accounts Officer / Farrukh Ali; 4 A.S.S (Phil) / Shakil Ahmed; all `Remark` NULL | **8 rows** with IDs 1, 1, 2, 2, 3, 3, 4, 4 — each pair identical (e.g. two rows Id 1 = Chief Controller of Stamps / Yasir Ali Wasti); all `Remark` NULL; `DATALENGTH(SignatureAuthority) = 200` (nchar padding). |
| `Roles` | 1 Admin, 2 ASS, 3 UDC, 4 LDC, 5 Guest | Same 5 rows. |
| `UserRoles` | UserID 1 → RoleID 1 (Admin) assigned 2026-01-03 10:07:49; UserID 1 → RoleID 4 (LDC) assigned 2026-01-18 10:12:51 | **0 rows.** |
| `UsersInfo` | 5 rows, **different user set from SupplyDB**, plaintext space-padded passwords: 1 `Shaukat Ali`/`Shaukatkb`/`ss08011979`/`shaukatkb01@gmail.com`/`Athu_ID Admin`; 6 `M Hussain`/`hussain123`/`123`; 36 `Hussain786`/`Hussain786`/`123`; 37 `M.Hunain`/`Hunainkb`/`123`; 38 `Hunainss`/`m.hunain`/`123` (emails in `UsersInfo`) | 5 rows: 1 `Shaukat`/`Admin11`; 4 `Administrator`/`Admin`; 5 `Muhammad Saleem`/`saleem`; 1005 `Saleem ASS`/`saleemass`; 1006 `Naveed`/`naveed`; `IsActive = 1` for all; `Athu_ID` all NULL. Passwords were plaintext at session start (`123` / `ss123`) and are now 48-char `P1:` hashes after `UserDAL.MigrateLegacyPasswords()` ran against the local mirror during this session. `IDENT_CURRENT('UsersInfo') = 1006`. |
| `ToDoList` | 4 rows, all owned by `FullName` strings: 1002 `"Shaukat Ali        "` "3-56 Promt Printer PPF PrintOrders", Priority 2, CreatedDate NULL; 1003 `"Shaukat Ali        "` "3-01 and 3-02 remdiners to PSPC", Priority 2, CreatedDate NULL; 2003 `"Ali"` "Add new file No", Priority 4, CreatedDate 2026-02-06 10:28:04, DueDate 2026-02-14; 2004 `"Shaukat Ali        "` "test task", Priority 4, CreatedDate 2026-02-06 19:19:33. All `IsCompleted = 0`. | 1 row: TaskID 2009, `UserName = "saleem"`, "sadf", `IsCompleted = 0`, Priority 2, CreatedDate 2026-11-23 15:42:19, DueDate NULL. `IDENT_CURRENT('ToDoList') = 3009` (identity value advanced beyond the one visible row). |
| `StationeryItems` | 2 rows: 1 Presentation Box, 2 Album (3Pages x 3 Strips); Remarks NULL | Same 2 rows. |
| `SystemModules` | *n/a* | 27 rows (IDs 1–25, 1001–1003); `POSTALSTAMP` = ModuleID 1003, `"Postal Stamp Branch"`, SortOrder 80, IsActive 1. |
| `UserModuleAccess` | *n/a* | 75 rows across 3 distinct users (AccessID sample 1007+; `UpdatedDate` populated; default `getdate()`). No `POSTALSTAMP` rows yet at the time of checking. |

### 6.3 Key mismatches and risks

1. **`DispatchType.ID` is not an identity and has no default.** Legacy Insert omits `ID` → SQL error 515; the screen's Add path has never worked against this schema. Fix by app-side ID allocation (works with no DDL) and/or the identity patch (§7.6.2(a)).
2. **`AcknowldeType.ID` has the same shape** and is referenced by `PendingInvoice.AcknowledgeStatus`. No form in this group writes it; leave it to the invoice work and never renumber IDs 1–3.
3. **`SignatureAuthority` duplicate IDs (local SupplyDB only, verify Azure).** 8 rows with IDs 1..4 duplicated; no PK. Editing/deleting by `Id` touches two rows on the mirror. Run dedupe + PK patch (§7.6.2(b)) before enabling the screen on any database that has duplicates.
4. **`UsersInfo` has different users and password storage per database.** PSDB users are not SupplyDB users; only SupplyDB is the target. Never port the legacy plaintext INSERT; `MigrateLegacyPasswords` converts plaintext rows to `P1:` hashes at startup (48 chars fit `nvarchar(50)`). `IsActive` exists only in SupplyDB and is required by `UserDAL.Login`.
5. **Roles are not authorization.** SupplyDB `UserRoles` has 0 rows and `Athu_ID` is NULL for everyone; the legacy Login would reject every SupplyDB user. Web access comes from `UserModuleAccess`/`SystemModules` (+ username `admin`), and the two PSAdmin screens are gated by `Can("POSTALSTAMP") && Permissions.IsAdmin`.
6. **`ToDoList` owner key mismatch.** Legacy rows are keyed by `FullName` (`"Shaukat Ali        "`, `"Ali"`), web Home by `UserName` (`"saleem"`, `"admin"`). Legacy PSDB tasks are invisible to the web; SupplyDB's single task is already keyed correctly. Any owner remap is a deliberate one-off data operation (with `RTRIM`), not code.
7. **`ToDoList` schema differences are constraints only.** Same columns/widths in both DBs; SupplyDB is a heap without PK/defaults while PSDB has a PK and three defaults. Home supplies every column except `TaskID`, so no code change is needed; an optional PK patch adds consistency. There is **no `Remarks` column** in either DB.
8. **Description length trap.** `AddTaskForm` allows 500 chars but the column is `nvarchar(250)` in both DBs; the web view limits input to 250. Legacy records are unaffected.
9. **`PhilitelicBuearu.City` is NULL in 130/134 rows** and `Name`/`Address` are unchanged. The Address grid must show blank City; the web Add/Edit form requires City (legacy Add required it too; legacy Update did not, so an old Update could store `""`). Changing an existing row now requires filling City.
10. **Seed text contains padding/spacing** (`DispatchType` trailing spaces, `SignatureAuthority` nchar padding) and `UserRoles.AssignedAt`/`ToDoList.CreatedDate` can be NULL in PSDB. Trim for display; never rewrite seed text unless a cleanup is approved.
11. **Local mirror is not production.** The heap/no-PK state of `ToDoList`, `SignatureAuthority`, `SystemModules`, `UserModuleAccess` and the duplicate `SignatureAuthority` rows are verified on the local mirror only. Re-check Azure (`sys.indexes`, `sys.identity_columns`, `sys.default_constraints`, duplicate query) before applying DDL.
12. **`UserModuleAccess.UpdatedDate` default** exists in the local mirror (`(getdate())`). `ModuleDAL.SaveUserModulePermissions` does not list the column, so inserts depend on this default; the guarded patch §7.6.2(e) guarantees it on Azure. (Updates never refresh `UpdatedDate`; out of scope here.)

---

## 7. Suggested MVC implementation (consolidated)

### 7.1 Files and registrations

| Action | File | Contents |
|---|---|---|
| **Add** | `Controllers/PSAddressController.cs` | `Index` / `SaveAddress` (Address Book), `DispatchType` / `SaveDispatchType` / `DeleteDispatchType`, `Signature` / `SaveSignature` / `DeleteSignature`; all gated by `if (!Can("POSTALSTAMP")) return AccessDenied();` |
| **Add** | `Controllers/PSItemsController.cs` | `Index` landing view (links to `PSAddress/Signature` and `PSAddress/DispatchType`); gated by `Can("POSTALSTAMP")` |
| **Add** | `Controllers/PSAdminController.cs` | `UserRoles` GET, `AssignRole` POST, `RemoveRole` POST (and/or `RemoveLegacyRoles` POST), `Register` GET/POST; every action starts with `if (!Can("POSTALSTAMP") \|\| !Permissions.IsAdmin) return AccessDenied();`; injects `PSAdminDAL`, `UserDAL`, `ILogger<PSAdminController>` |
| **Add** | `DataAccess/PSAddressDAL.cs` | Address, BPS lookup, DispatchType, SignatureAuthority queries (§7.3) |
| **Add** | `DataAccess/PSAdminDAL.cs` | Legacy Roles / UserRoles queries; optional registration helpers; uses `UserDAL` for user creation |
| **Add** | `Models/PSAddressViewModels.cs` | §7.4 |
| **Add** | `Models/PSAdminViewModels.cs` | §7.4 |
| **Add** | `Views/PSAddress/Index.cshtml` | Address list + Add/Edit form |
| **Add** | `Views/PSAddress/DispatchType.cshtml` | Dispatch Type list + Add/Edit form + Delete form |
| **Add** | `Views/PSAddress/Signature.cshtml` | Signature Authority list + Add/Edit form + Delete form |
| **Add** | `Views/PSItems/Index.cshtml` | Two link cards |
| **Add** | `Views/PSAdmin/UserRoles.cshtml` | Legacy-bookkeeping notice, Assign card, assignments table with per-row Remove |
| **Add** | `Views/PSAdmin/Register.cshtml` | Registration form (admin-only) |
| **Modify** | `Program.cs` | In the DAL block after `builder.Services.AddScoped<PSPhilatelicDAL>();` add `builder.Services.AddScoped<PSAddressDAL>();` and `builder.Services.AddScoped<PSAdminDAL>();` (`UserDAL`, `ModuleDAL`, `DBHelper`, `PermissionService` already registered) |
| **Modify** | `Docs/ps-branch/schema-patches.sql` | Append §7.6 patches after DBA review (do not auto-apply at startup) |
| **Unchanged** | `HomeController.cs`, `Views/Home/Index.cshtml`, `AccountController.cs`, `UserManagementController.cs`, `UserDAL.cs`, `ModuleDAL.cs`, `PermissionService.cs`, `NavCatalog.cs`, `_Layout.cshtml` | Reused as-is; Home tasks and web auth/user admin are not forked |

All views follow the house layout: `.card` / `.card-head`, `.table-wrap` + `table.data`, `.form-grid` + `.field`, `.btn btn-primary` / `.btn-secondary`, validation summary in `.alert.alert-danger` when `!ViewData.ModelState.IsValid`, `@Html.AntiForgeryToken()` in every POST form, delete forms with `data-confirm="..."`. Set `ViewData["Title"]` and `ViewData["Subtitle"]` (e.g. `"PS Branch - Address Book"`). Every POST is PRG: validation errors re-render the same view with the posted form + fresh dropdown/grid data; success and simple outcomes redirect back to the GET action with `TempData`.

### 7.2 Controllers and actions

#### `PSAddressController`

```csharp
public sealed class PSAddressController : BaseController
{
    private const string ModuleCode = "POSTALSTAMP";
    private readonly PSAddressDAL _dal;
    private readonly ILogger<PSAddressController> _logger;

    public PSAddressController(PermissionService permissions, PSAddressDAL dal,
        ILogger<PSAddressController> logger) : base(permissions)
    { _dal = dal; _logger = logger; }

    [HttpGet] public IActionResult Index(int? editId) { if (!Can(ModuleCode)) return AccessDenied(); /* ... */ }
    [HttpPost, ValidateAntiForgeryToken] public IActionResult SaveAddress(PSAddressFormModel model) { if (!Can(ModuleCode)) return AccessDenied(); /* ... */ }

    [HttpGet] public IActionResult DispatchType(int? editId) { if (!Can(ModuleCode)) return AccessDenied(); /* ... */ }
    [HttpPost, ValidateAntiForgeryToken] public IActionResult SaveDispatchType(PSDispatchTypeFormModel model) { if (!Can(ModuleCode)) return AccessDenied(); /* ... */ }
    [HttpPost, ValidateAntiForgeryToken] public IActionResult DeleteDispatchType(byte id) { if (!Can(ModuleCode)) return AccessDenied(); /* ... */ }

    [HttpGet] public IActionResult Signature(int? editId) { if (!Can(ModuleCode)) return AccessDenied(); /* ... */ }
    [HttpPost, ValidateAntiForgeryToken] public IActionResult SaveSignature(PSSignatureFormModel model) { if (!Can(ModuleCode)) return AccessDenied(); /* ... */ }
    [HttpPost, ValidateAntiForgeryToken] public IActionResult DeleteSignature(byte id) { if (!Can(ModuleCode)) return AccessDenied(); /* ... */ }
}
```

| Action | Method / body | Validation | Success | Failure |
|---|---|---|---|---|
| `Index(int? editId)` | GET. Load `Addresses` (Id DESC), `BpsOptions` (BPSID DESC). If `editId > 0`: load row into `Form`; if it no longer exists → `TempData["Warning"] = "The selected address no longer exists."` and open Add mode (`Form.Id = 0`) | — | `View(page)`; `Form.Id > 0` puts the card in Edit mode with `Update` button and `Cancel` link (`Index`) | — |
| `SaveAddress(PSAddressFormModel model)` | POST. `model.Id == 0` → Insert; `> 0` → Update | Trim Name/City/Address; require all three non-empty and `Bps.HasValue`; else `ModelState.AddModelError("", "Please Fill all the fields")`. Lengths: Name ≤ 500, City ≤ 255; `BpsExists(model.Bps.Value)` | `TempData["Success"] = "Address Added Successfully!"` / `"Address Updated Successfully!"`; redirect `Index`. Update rows == 0 → `TempData["Warning"] = "The selected address no longer exists."` + redirect `Index` | Re-render `Index` with reloaded lists and `ModelState` errors; log exceptions, `ModelState.AddModelError("", "Address could not be saved. Please try again.")` |
| `DispatchType(int? editId)` | GET. Load `Items` (`ORDER BY ID`); load row for `editId > 0` | — | `View(page)` | — |
| `SaveDispatchType(PSDispatchTypeFormModel model)` | POST. Validate → `Id == 0` insert (`InsertDispatchType` returns new ID) else update | Trim; `DispatchType` non-whitespace and ≤ 50; `Remarks` trimmed, blank → `null`, ≤ 500. Empty type message `ModelState.AddModelError(nameof(model.DispatchType), "Please enter a dispatch type.")` | `TempData["Success"] = "Dispatch type added successfully!"` / `"Dispatch type updated successfully!"`; redirect `DispatchType` | Re-render with lists reloaded; update rows 0 → warning; exceptions logged + `"Dispatch type could not be saved. Please try again."` |
| `DeleteDispatchType(byte id)` | POST from a `data-confirm="Are you sure you want to delete this dispatch type?"` form | `id > 0` | rows > 0 → `TempData["Success"] = "Dispatch type deleted successfully!"`; redirect `DispatchType` | rows == 0 → `TempData["Warning"] = "The dispatch type was not found (it may have already been deleted)."`; exception → log + `TempData["Error"] = "Dispatch type could not be deleted. Please try again."` |
| `Signature(int? editId)` | GET. Load `Items` (`ORDER BY Id`); load row for `editId > 0` | — | `View(page)` | — |
| `SaveSignature(PSSignatureFormModel model)` | POST. Validate → `Id` null/0 insert else update | Trim all; `Designation` non-whitespace ≤ 100 (`ModelState.AddModelError(nameof(model.Designation), "Authority is required.")` — new web validation; legacy had none); `Name`/`Remark` ≤ 100, blank → `null` | `TempData["Success"] = "Added Successfully!"` / `"Updated Successfully!"`; redirect `Signature` | Re-render; rows == 0 → warning `"The selected signature authority no longer exists."`; rows > 1 (pre-patch duplicate IDs) → log a data-integrity warning; exceptions logged + friendly error |
| `DeleteSignature(byte id)` | POST from a `data-confirm="Are you sure you want to delete this record?"` form | `id > 0` | rows > 0 → `TempData["Success"] = "Deleted Successfully!"`; redirect `Signature` | rows == 0 → `TempData["Warning"] = "The selected signature authority no longer exists."`; exception → log + `TempData["Error"] = "Signature authority could not be deleted. Please try again."` |

Notes:
- Use explicit `SqlDbType.TinyInt` parameters for `DispatchType.ID` and `SignatureAuthority.Id`, and `SqlDbType.Int` for `PhilitelicBuearu.Id`.
- The Address form posts `Id = 0` for Add, `Id > 0` for Update (no hidden string ID, no button-text mode). `Cancel`/`New` returns to `Index` without `editId`.
- Signature delete after dedupe affects at most one row; before the patch, check rows affected and log if `> 1` rather than silently updating duplicates.
- For `DispatchType` delete: no FK exists, so no dependency check is required.

#### `PSItemsController`

```csharp
public sealed class PSItemsController : BaseController
{
    public PSItemsController(PermissionService permissions) : base(permissions) { }

    [HttpGet]
    public IActionResult Index()
    {
        if (!Can("POSTALSTAMP")) return AccessDenied();
        return View();
    }
}
```

#### `PSAdminController`

```csharp
public sealed class PSAdminController : BaseController
{
    private const string ModuleCode = "POSTALSTAMP";
    private readonly PSAdminDAL _dal;
    private readonly UserDAL _userDal;
    private readonly ILogger<PSAdminController> _logger;

    public PSAdminController(PermissionService permissions, PSAdminDAL dal, UserDAL userDal,
        ILogger<PSAdminController> logger) : base(permissions)
    { _dal = dal; _userDal = userDal; _logger = logger; }

    [HttpGet] public IActionResult UserRoles(int? userId)
    { if (!Can("POSTALSTAMP") || !Permissions.IsAdmin) return AccessDenied(); /* ... */ }

    [HttpPost, ValidateAntiForgeryToken] public IActionResult AssignRole(int userId, int roleId)
    { if (!Can("POSTALSTAMP") || !Permissions.IsAdmin) return AccessDenied(); /* ... */ }

    [HttpPost, ValidateAntiForgeryToken] public IActionResult RemoveRole(int userId, int roleId)
    { if (!Can("POSTALSTAMP") || !Permissions.IsAdmin) return AccessDenied(); /* ... */ }

    // optional bulk-parity alternative to RemoveRole:
    [HttpPost, ValidateAntiForgeryToken] public IActionResult RemoveLegacyRoles(int userId)
    { if (!Can("POSTALSTAMP") || !Permissions.IsAdmin) return AccessDenied(); /* ... */ }

    [HttpGet] public IActionResult Register()
    { if (!Can("POSTALSTAMP") || !Permissions.IsAdmin) return AccessDenied(); /* ... */ }

    [HttpPost, ValidateAntiForgeryToken] public IActionResult Register(PSRegisterViewModel model)
    { if (!Can("POSTALSTAMP") || !Permissions.IsAdmin) return AccessDenied(); /* ... */ }
}
```

| Action | Method / body | Validation / logic | Success | Failure |
|---|---|---|---|---|
| `UserRoles(int? userId)` | GET. Load `Users`, `Roles`, `Assignments`; highlight `SelectedUserId` | — | `View(page)` | — |
| `AssignRole(int userId, int roleId)` | POST | If `userId <= 0 \|\| roleId <= 0` → `TempData["Warning"] = "Please Selecte User and Assigned a role first"` (legacy text; or corrected text — keep one and document). Then `UserExists(userId)` and `RoleExists(roleId)`; missing → warning `"Please select a valid user and role."`. Pre-check `RoleAssigned`; duplicate → `TempData["Warning"] = "Perhaps this role has already been assigned!"` | `TempData["Success"] = "Role Assigned Successfully!"`; redirect `UserRoles(userId)` | Catch `SqlException` 2627/2601 → duplicate warning; other exception → log + `TempData["Error"] = "Role could not be assigned. Please try again."`; redirect `UserRoles(userId)` |
| `RemoveRole(int userId, int roleId)` | POST from a per-row `data-confirm` form. (Legacy parity alternative: `RemoveLegacyRoles(int userId)` for `DELETE ... AND RoleID != 1` behind one confirm) | `userId > 0 && roleId > 0`; `roleId == 1` → `TempData["Warning"] = "The Admin role cannot be removed from this screen."` (preserves legacy `RoleID != 1` protection) | rows > 0 → `TempData["Success"] = "Role removed successfully!"`; redirect `UserRoles(userId)` | rows == 0 → `TempData["Warning"] = "No role was removed (User might be Admin)."`; exception → log + `TempData["Error"] = "Role could not be removed. Please try again."`; redirect `UserRoles(userId)` |
| `Register()` GET | GET. Load `Roles` for optional legacy role dropdown | — | `View(new PSRegisterViewModel { Roles = roles })` | — |
| `Register(PSRegisterViewModel model)` POST | POST | Trim and check, in order: (1) Terms unchecked → `ModelState.AddModelError(nameof(model.AcceptTerms), "You must accept the Terms of Service to register.")`; (2) any of FullName/UserName/Email/Password whitespace → `ModelState.AddModelError("", "All fields are required. Please complete the form.")`; (3) FullName/UserName/Email > 50 → length error; (4) Email lacks `@` → `ModelState.AddModelError(nameof(model.Email), "Email adress must have '@'!")`; (5) Password != ConfirmPassword (or confirm blank) → `ModelState.AddModelError(nameof(model.ConfirmPassword), "Password is required and must match the confirmation.")`; (6) `_userDal.UserNameExists(model.UserName)` → `ModelState.AddModelError(nameof(model.UserName), "This username is already registered.\nPlease choose a different username.")` | `_userDal.AddUser(fullName, userName, password, email ?? "", "")` → if optional `LegacyRoleId` chosen, look up new `UserID` and `AssignRole`; `TempData["Success"] = "Registration was successful.\nYou can now log in."`; redirect `Register` | `AddUser` false → `ModelState.AddModelError("", "The user could not be registered. Please try again.")`; log exceptions. Optional role insert failure: user still created → `TempData["Warning"] = "User registered, but the legacy role could not be assigned. Assign it on the User Roles page."` → redirect `UserRoles` or `Register` |

Note: the two-line legacy messages (`"This username is already registered.\nPlease choose a different username."`, `"Registration was successful.\nYou can now log in."`) render with the newline collapsed to a space in `_Layout` toasts and validation summaries (Razor encodes `TempData` without `Html.Raw`). Accept the single-line rendering or show a dedicated alert block with `<br/>`; never emit raw HTML from user-influenced text.

### 7.3 DAL design

Both DALs take `DBHelper` via constructor injection, use `SqlParameter` arrays with explicit `SqlDbType`/sizes, call `_db.ExecuteQuery` / `ExecuteNonQuery` / `ExecuteScalar` / `ExecuteTransaction`, and never build SQL from user input. Controllers catch exceptions, log via `ILogger`, and surface friendly messages only. `AssignedAt`, `UpdatedDate` etc. stay database-side defaults.

#### `PSAddressDAL`

| Method | SQL (verbatim for legacy-compatible parts) | Parameters / returns |
|---|---|---|
| `DataTable GetAddresses()` | `SELECT A.Id, A.Name, A.City, A.Address, A.BPS, B.BPS AS BPSValue FROM dbo.PhilitelicBuearu A LEFT JOIN dbo.BPS B ON A.BPS = B.BPSID ORDER BY A.Id DESC` | — |
| `DataRow? GetAddress(int id)` | `SELECT Id, Name, City, Address, BPS FROM dbo.PhilitelicBuearu WHERE Id = @Id` | `@Id` Int |
| `DataTable GetBpsOptions()` | `SELECT BPSID, BPS FROM dbo.BPS ORDER BY BPSID DESC` | — |
| `bool BpsExists(byte bpsId)` | `SELECT COUNT(*) FROM dbo.BPS WHERE BPSID = @BpsId` | `@BpsId` TinyInt |
| `int InsertAddress(string name, string address, string city, byte bps)` | `INSERT INTO dbo.PhilitelicBuearu (Name, Address, City, BPS) VALUES (@Name, @Address, @City, @Bps)` | `@Name` NVarChar(500); `@Address` NVarChar(-1); `@City` NVarChar(255); `@Bps` TinyInt |
| `int UpdateAddress(int id, string name, string address, string city, byte bps)` | `UPDATE dbo.PhilitelicBuearu SET Name = @Name, Address = @Address, City = @City, BPS = @Bps WHERE Id = @Id` | `@Id` Int + same 4; returns rows affected |
| `DataTable GetDispatchTypes()` | `SELECT ID, DispatchType, Remarks FROM dbo.DispatchType ORDER BY ID` | — |
| `DataRow? GetDispatchType(byte id)` | `SELECT ID, DispatchType, Remarks FROM dbo.DispatchType WHERE ID = @Id` | `@Id` TinyInt |
| `bool IsDispatchTypeIdentity()` | `SELECT COUNT(*) FROM sys.identity_columns WHERE object_id = OBJECT_ID(N'dbo.DispatchType') AND name = N'ID'` | — (makes the DAL work before and after patch §7.6.2(a)) |
| `byte InsertDispatchType(string dispatchType, string? remarks)` | **If identity:** `INSERT INTO dbo.DispatchType (DispatchType, Remarks) VALUES (@Type, @Remark); SELECT CAST(SCOPE_IDENTITY() AS int);` — **else:** `SET XACT_ABORT ON; BEGIN TRANSACTION; DECLARE @NewId int; SELECT @NewId = ISNULL(MAX(ID), 0) + 1 FROM dbo.DispatchType WITH (UPDLOCK, HOLDLOCK); IF @NewId > 255 THROW 51000, N'DispatchType ID range is full.', 1; INSERT INTO dbo.DispatchType (ID, DispatchType, Remarks) VALUES (@NewId, @Type, @Remark); COMMIT TRANSACTION; SELECT @NewId;` | `@Type` NVarChar(50); `@Remark` NVarChar(500) or `DBNull.Value`; returns new ID |
| `int UpdateDispatchType(byte id, string dispatchType, string? remarks)` | `UPDATE dbo.DispatchType SET DispatchType = @Type, Remarks = @Remark WHERE ID = @Id` (legacy used `WHERE Id = @Id`; same column under CI collation) | `@Id` TinyInt; `@Type`; `@Remark` |
| `int DeleteDispatchType(byte id)` | `DELETE FROM dbo.DispatchType WHERE ID = @Id` | `@Id` TinyInt; returns rows |
| `DataTable GetSignatureAuthorities()` | `SELECT Id, SignatureAuthority, Name, Remark FROM dbo.SignatureAuthority ORDER BY Id` | Display `RTRIM(...)` (nchar padding) |
| `DataRow? GetSignatureAuthority(byte id)` | `SELECT TOP (1) Id, SignatureAuthority, Name, Remark FROM dbo.SignatureAuthority WHERE Id = @Id` | `@Id` TinyInt; `TOP (1)` only matters before the dedupe patch |
| `int InsertSignatureAuthority(string designation, string? name, string? remark)` | `INSERT INTO dbo.SignatureAuthority (SignatureAuthority, Name, Remark) VALUES (@Designation, @Name, @Remark)` | `@Designation` NVarChar(100); `@Name`/`@Remark` NVarChar(100) or DBNull |
| `int UpdateSignatureAuthority(byte id, string designation, string? name, string? remark)` | `UPDATE dbo.SignatureAuthority SET SignatureAuthority = @Designation, Name = @Name, Remark = @Remark WHERE Id = @Id` | `@Id` TinyInt + three NVarChar(100); rows |
| `int DeleteSignatureAuthority(byte id)` | `DELETE FROM dbo.SignatureAuthority WHERE Id = @Id` | `@Id` TinyInt; rows |

Notes:
- `Address` read query exposes `B.BPS AS BPSValue` so both legacy grid columns (BPSID and BPS label) can be rendered without the duplicate-column ambiguity; the editable value is always `A.BPS`.
- `InsertDispatchType` and `UpdateDispatchType` normalise blank `Remarks` to `NULL` (legacy inserted `""`); either way the grid shows blank. Record the choice.
- Signature blank Name/Remark are stored as `NULL` (legacy stored `""` padded in nchar); reading still uses `RTRIM`.
- Do not add `EnsureSchema` DDL to these DALs; schema changes belong in `schema-patches.sql` after DBA review.

#### `PSAdminDAL`

| Method | SQL | Parameters / returns |
|---|---|---|
| `DataTable GetUsersForRoles()` | `SELECT UserID, FullName, UserName FROM dbo.UsersInfo ORDER BY UserID DESC` | — |
| `DataTable GetRoles()` | `SELECT RoleID, RoleName FROM dbo.Roles ORDER BY RoleID` | — |
| `DataTable GetUserRoles()` | `SELECT U.UserID, U.FullName, U.UserName, R.RoleID, R.RoleName, UR.AssignedAt FROM dbo.UserRoles UR JOIN dbo.UsersInfo U ON UR.UserID = U.UserID JOIN dbo.Roles R ON UR.RoleID = R.RoleID ORDER BY U.FullName, R.RoleID` (legacy had no `ORDER BY`; added for stable display) | — |
| `bool UserExists(int userId)` | `SELECT COUNT(*) FROM dbo.UsersInfo WHERE UserID = @UserID` | `@UserID` Int |
| `bool RoleExists(int roleId)` | `SELECT COUNT(*) FROM dbo.Roles WHERE RoleID = @RoleID` | `@RoleID` Int |
| `bool RoleAssigned(int userId, int roleId)` | `SELECT COUNT(*) FROM dbo.UserRoles WHERE UserID = @UserID AND RoleID = @RoleID` | pre-check for the friendly duplicate message (the PK still protects against races) |
| `int AssignRole(int userId, int roleId)` | `INSERT INTO dbo.UserRoles (UserID, RoleID) VALUES (@UserID, @RoleID)` (`AssignedAt` default; duplicate raises 2627/2601) | Int + Int; rows |
| `int RemoveRole(int userId, int roleId)` | `DELETE FROM dbo.UserRoles WHERE UserID = @UserID AND RoleID = @RoleID AND RoleID != 1` | Int + Int; rows (per-role variant recommended, §4.2.8) |
| `int RemoveNonAdminRoles(int userId)` | `DELETE FROM dbo.UserRoles WHERE UserID = @UserID AND RoleID != 1` | optional bulk-parity variant |
| `int? GetUserIdByUserName(string userName)` | `SELECT UserID FROM dbo.UsersInfo WHERE UserName = @UserName` | used only for optional legacy-role assignment after `UserDAL.AddUser` |
| `int AssignRoleByUserName(string userName, int roleId)` | `INSERT INTO dbo.UserRoles (UserID, RoleID) SELECT UserID, @RoleID FROM dbo.UsersInfo WHERE UserName = @UserName` | alternative for optional legacy-role assignment |

Registration itself uses **`UserDAL`** (`UserNameExists`, `AddUser`), not raw SQL, so hashing, trimming and `IsActive = 1` stay in one place. If the optional legacy role assignment must be atomic with user creation, add a `PSAdminDAL.CreateUserWithLegacyRole(...)` that hashes via `PasswordCredential.Hash` inside one `ExecuteTransaction`; otherwise the non-atomic path with the warning message in §7.2 is acceptable for this bookkeeping field.

### 7.4 View models

Use properties (`{ get; set; }`), non-nullable strings initialised to `string.Empty`, and nullable types only where the database allows NULL / the form needs "not selected". No data-annotation messages for the legacy texts — validate in the controller and add exact `ModelState` errors so the text mapping in §7.5 stays in one place.

```csharp
// Models/PSAddressViewModels.cs
public sealed class PSBpsOptionViewModel { public byte BpsId { get; set; } public byte Bps { get; set; } }

public sealed class PSAddressRowViewModel
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? City { get; set; }
    public string Address { get; set; } = string.Empty;
    public byte Bps { get; set; }
    public byte? BpsValue { get; set; }
}

public sealed class PSAddressFormModel
{
    public int Id { get; set; }                 // 0 = Add, > 0 = Edit
    public string? Name { get; set; }
    public string? City { get; set; }
    public string? Address { get; set; }
    public byte? Bps { get; set; }
}

public sealed class PSAddressPageViewModel
{
    public PSAddressFormModel Form { get; set; } = new();
    public List<PSAddressRowViewModel> Addresses { get; set; } = new();
    public List<PSBpsOptionViewModel> BpsOptions { get; set; } = new();
}

public sealed class PSDispatchTypeRowViewModel { public byte Id { get; set; } public string DispatchType { get; set; } = string.Empty; public string? Remarks { get; set; } }
public sealed class PSDispatchTypeFormModel { public byte Id { get; set; } public string? DispatchType { get; set; } public string? Remarks { get; set; } }
public sealed class PSDispatchTypePageViewModel { public PSDispatchTypeFormModel Form { get; set; } = new(); public List<PSDispatchTypeRowViewModel> Items { get; set; } = new(); }

public sealed class PSSignatureRowViewModel { public byte Id { get; set; } public string Designation { get; set; } = string.Empty; public string? Name { get; set; } public string? Remark { get; set; } }
public sealed class PSSignatureFormModel { public byte? Id { get; set; } public string? Designation { get; set; } public string? Name { get; set; } public string? Remark { get; set; } }
public sealed class PSSignaturePageViewModel { public PSSignatureFormModel Form { get; set; } = new(); public List<PSSignatureRowViewModel> Items { get; set; } = new(); }

// Models/PSAdminViewModels.cs
public sealed class PSUserOptionViewModel
{
    public int UserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string DisplayName => $"{FullName} ({UserName})";
}
public sealed class PSRoleOptionViewModel { public int RoleId { get; set; } public string RoleName { get; set; } = string.Empty; }

public sealed class PSUserRoleRowViewModel
{
    public int UserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public int RoleId { get; set; }
    public string RoleName { get; set; } = string.Empty;
    public DateTime? AssignedAt { get; set; }
}

public sealed class PSUserRolesPageViewModel
{
    public List<PSUserOptionViewModel> Users { get; set; } = new();
    public List<PSRoleOptionViewModel> Roles { get; set; } = new();
    public List<PSUserRoleRowViewModel> Assignments { get; set; } = new();
    public int? SelectedUserId { get; set; }
}

public sealed class PSRegisterViewModel
{
    public string? FullName { get; set; }
    public string? UserName { get; set; }
    public string? Email { get; set; }
    public string? Password { get; set; }
    public string? ConfirmPassword { get; set; }
    public bool AcceptTerms { get; set; }
    public int? LegacyRoleId { get; set; }
    public List<PSRoleOptionViewModel> Roles { get; set; } = new();
}
```

View-binding hints:
- Row displays: Address grid shows `Id` hidden; columns Name, City, Address, BPS (BPSID), BPS label (`BpsValue`); actions `Edit` (`?editId=@row.Id`). DispatchType grid shows ID, trimmed DispatchType, Remarks, actions Edit (`?editId=`) and a Delete form (`data-confirm`). Signature grid shows Id, trimmed Designation, Name, Remark, actions Edit and Delete form. UserRoles grid shows user (`FullName (UserName)`), role, `AssignedAt` (`dd-MMM-yyyy HH:mm`), Remove form (hidden `userId`, `roleId`; disabled/withheld when `RoleId == 1`).
- The Register form uses `type="password"` inputs with `autocomplete="new-password"` and never re-populates password fields after a failed post; the terms checkbox has `name="AcceptTerms"` and is validated server-side.
- Active navigation state is already handled by `NavCatalog`/layout; views do not need to build their own sidebars.

### 7.5 Message mapping (legacy `MessageBox` → web)

| Legacy message (verbatim) | Caption / buttons | Web mechanism | Suggested web text |
|---|---|---|---|
| `Please Fill all the fields` | OK | `ModelState` error → `.alert.alert-danger` summary, re-render `PSAddress/Index` | same text |
| `Address Added Successfully!` | OK | `TempData["Success"]` toast + PRG to `Index` | same |
| `Address Updated Successfully!` | OK | `TempData["Success"]` + PRG | same |
| `"Proble in Database!" + ex.Message` (Address) | `Error` / OK / Error | log exception; `ModelState` error (re-render) or `TempData["Error"]` | `Address could not be saved. Please try again.` |
| `Please enter a dispatch type.` | OK | `ModelState` error on `DispatchType`, re-render | same |
| `Dispatch type added successfully!` | OK | `TempData["Success"]` + PRG | same |
| `Dispatch type updated successfully!` | OK | `TempData["Success"]` + PRG | same |
| `Are you sure you want to delete this dispatch type?` | `Confirm Deletion` / YesNo / Warning | `data-confirm` on the delete form | same |
| `Dispatch type deleted successfully!` | OK | `TempData["Success"]` + PRG | same |
| `Deletion cancelled.` | OK | browser cancel = stay on page (no toast) | — (documented omission) |
| `Added Successfully!` | OK | `TempData["Success"]` + PRG to `Signature` | same |
| `Updated Successfully!` | OK | `TempData["Success"]` + PRG | same |
| `Are you sure you want to delete this record?` | `Confirm Deletion` / YesNo / Warning | `data-confirm` | same |
| `Deleted Successfully!` | OK | `TempData["Success"]` + PRG | same |
| `"Error: " + ex.Message` (DispatchType / Signature / UserRoles delete) | OK | log exception; `ModelState`/`TempData["Error"]` | e.g. `Dispatch type could not be saved. Please try again.` / `Signature authority could not be deleted. Please try again.` / `Role could not be removed. Please try again.` |
| `Please Selecte User and Assigned a role first` | OK | `TempData["Warning"]` + PRG | same text (or corrected `Please select a user and a role first.` — keep one, record choice) |
| `Please Select User first` | OK | `TempData["Warning"]` (+ Remove disabled until user chosen) | same |
| `Role Assigned Successfully!` | OK | `TempData["Success"]` + PRG | same |
| `Perhaps this role has already been assigned!` | `Duplicate Entry` / OK / Information | `TempData["Warning"]` (pre-check and 2627/2601 catch) | same |
| `Role removed successfully!` | OK | `TempData["Success"]` + PRG | same |
| `No role was removed (User might be Admin).` | OK | `TempData["Warning"]` | same (or split no-roles vs Admin-only — record choice) |
| `"Proble in Database!" + ex.Message` (UserRoles) | `Error` / OK / Error | log; `TempData["Error"]` | `Role could not be assigned. Please try again.` |
| raw `ex.Message` (UserRoles combo/grid load) | OK | log; `TempData["Error"]` | `User roles could not be loaded. Please try again.` |
| Terms text | `User Agreement` / YesNo / Information | inline checkbox + terms text; server-side required check | new error: `You must accept the Terms of Service to register.` |
| `Email adress must have '@'!` | OK | `ModelState` error on `Email` (+ `type="email"` client hint) | same legacy text (or corrected `Email address must contain '@'.` — record choice) |
| `All fields are required. Please complete the form.` | `Missing Information` / OK / Warning | `ModelState` error → summary | same |
| *(new web validation)* | — | `ModelState` error on `ConfirmPassword` | `Password is required and must match the confirmation.` |
| `This username is already registered.\nPlease choose a different username.` | `Username Already Exists` / OK / Information | `ModelState` error on `UserName` (keeps entered values) | same text (newline may render as a space — see §7.2 note) |
| `Registration was successful.\nYou can now log in.` | `Success` / OK / Information | `TempData["Success"]` + PRG to `Register` (clears form) | same text |
| *(legacy unhandled SQL exception on Register)* | — | log; `ModelState` error / `TempData["Error"]` | `The user could not be registered. Please try again.` |
| Tasks (legacy messages) | various | **not remapped** — existing Home toasts: `Task description is required.`, `Task added.`, `Task deleted.`; single `data-confirm` on delete | see §5.3.4 |

### 7.6 Legacy bugs consolidated and recommended schema patches

#### 7.6.1 Behaviour fixes (decide explicitly; do not "fix silently" without noting it)

| Area | Legacy defect | Web fix |
|---|---|---|
| Address | Add does not clear/reload; no path back to Add after row click; Update unvalidated; whitespace accepted; no length checks; unhandled `Convert.ToInt32(null)`; stale ID reports success; duplicate `BPS` column; BPS defaults to first row | `editId` add/edit split; full validation on both; trim + lengths ≤ 500/255; `BPS` required placeholder in dropdown (`-- Select BPS --`, no accidental default); `BPSValue` alias; rows-affected check; PRG reload + clear; `Cancel`/`New` |
| DispatchType | Add fails (no ID); first data row skipped (`RowIndex > 0`); header click flips to Update mode; string hidden ID; no `ORDER BY`; no length checks; trailing spaces | web ID allocation or identity patch; `Id` typed tinyint; per-row Edit; `ORDER BY ID`; trimmed display; validation; rows-affected checks |
| Signature | No validation at all; `RowIndex > 0` skip; header Update mode; `lbl_HiddenID` never cleared; nchar padding; no `ORDER BY`; duplicate IDs in local DB; no PK | required designation ≤ 100; typed `Id`; per-row Edit/Delete; `ORDER BY Id`; `RTRIM`; dedupe + PK patch before use on a DB with duplicates |
| UserRoles | Legacy roles not consulted for web access; no delete confirmation and bulk non-Admin delete; grid not clickable; ambiguous `FullName`; raw SQL errors; typos | notice + link to `UserManagement`; per-role Remove with `data-confirm` and Admin role locked; `?userId=` highlight; `FullName (UserName)`; logging + friendly errors |
| Register | Plaintext password; confirm password dead; anonymous reachability from Login; no `IsActive`; no try/catch; weak email check; throwaway `Main` in Login link; `Application.Exit()`; length overflow | `UserDAL.AddUser` (hashed, `IsActive = 1`); confirm equality; admin-only route; full validation with lengths ≤ 50; friendly errors; PRG |
| Tasks | Hard-coded `"Ali"`; FullName owner vs web `UserName`; no owner filter on UPDATE/DELETE; double confirm; dead Remarks field; unreachable priority-change; unused stats; stale completed combo; 500 vs 250 length | **existing Home** already fixes owner scoping, single confirm, owner filter, remarks; legacy PSDB tasks require a deliberate one-off owner remap if retention is required (not automatic) |
| All forms | raw `SqlException.Message` shown to user | log via `ILogger`; friendly text only |

#### 7.6.2 Suggested additions to `Docs/ps-branch/schema-patches.sql`

Add the following only after verifying the target Azure database. Existing precedent: the two patches already in `schema-patches.sql` (StampImage, Design.DesignRemark) are mirrored by `PSCommDAL.EnsureSchema()` and applied at startup with a non-fatal catch. None of the patches below is needed for the PSAddress/PSItems/PSAdmin screens to function (DispatchType handles the missing identity app-side; SignatureAuthority dedupe is a data fix that must be reviewed, not auto-run), so they are documented here for the DBA and must **not** be added to a startup `EnsureSchema`. Each block is guarded and should be run in a transaction with `SET XACT_ABORT ON`. Order: identity patch (optional) → SignatureAuthority dedupe/PK (recommended) → ToDoList PK/defaults (optional) → UserModuleAccess default guard (safety).

**(a) `DispatchType.ID` → identity (optional; preferred if DDL is allowed).** The DAL detects identity at runtime, so the code works with or without this patch. No FK references `DispatchType` (verified both DBs), so a table rebuild is safe. Existing IDs 1–6 and their trailing-space text are preserved (do **not** trim here).

```sql
IF NOT EXISTS (SELECT 1 FROM sys.identity_columns
               WHERE object_id = OBJECT_ID(N'dbo.DispatchType') AND name = N'ID')
BEGIN
    SET XACT_ABORT ON;
    BEGIN TRY
        BEGIN TRANSACTION;

        CREATE TABLE dbo.DispatchType_new (
            ID           TINYINT       IDENTITY(1,1) NOT NULL,
            DispatchType NVARCHAR(50)  NOT NULL,
            Remarks      NVARCHAR(500) NULL,
            CONSTRAINT PK_DispatchType PRIMARY KEY (ID)
        );

        SET IDENTITY_INSERT dbo.DispatchType_new ON;
        INSERT INTO dbo.DispatchType_new (ID, DispatchType, Remarks)
        SELECT ID, DispatchType, Remarks FROM dbo.DispatchType;
        SET IDENTITY_INSERT dbo.DispatchType_new OFF;

        DROP TABLE dbo.DispatchType;
        EXEC sp_rename N'dbo.DispatchType_new', N'DispatchType';

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH
END
GO
```

If the patch is applied, the next `IDENTITY` value after copying rows 1–6 is 7 (SQL Server advances the identity seed when `IDENTITY_INSERT` inserts explicit values). If it is **not** applied, the DAL's `SELECT ISNULL(MAX(ID), 0) + 1 ... WITH (UPDLOCK, HOLDLOCK)` path allocates IDs and fails cleanly when the `tinyint` range is exhausted.

**(b) `SignatureAuthority` dedupe + primary key (recommended before enabling the screen).** Verified duplicates on the local mirror (IDs 1–4 each twice, identical pairs). Verify on Azure first:

```sql
-- Pre-check (read-only):
-- SELECT Id, COUNT(*) AS Copies FROM dbo.SignatureAuthority GROUP BY Id HAVING COUNT(*) > 1;

BEGIN
    SET XACT_ABORT ON;
    BEGIN TRY
        BEGIN TRANSACTION;

        ;WITH Ranked AS (
            SELECT *,
                   ROW_NUMBER() OVER (PARTITION BY Id
                                      ORDER BY SignatureAuthority, Name, Remark) AS rn
            FROM dbo.SignatureAuthority
        )
        DELETE FROM Ranked WHERE rn > 1;

        IF NOT EXISTS (SELECT 1 FROM sys.indexes
                       WHERE object_id = OBJECT_ID(N'dbo.SignatureAuthority') AND is_primary_key = 1)
        BEGIN
            ALTER TABLE dbo.SignatureAuthority
                ADD CONSTRAINT PK_SignatureAuthority PRIMARY KEY (Id);
        END

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH
END
GO
```

Do not run this if the business says the duplicate rows are meaningful; in that case the page must operate on a composite key and the spec must be revised.

**(c) `AcknowldeType` — no patch in this group.** It has the same non-identity `ID`, but no form here writes it and `FK_PendingInvoice_AcknowldeType` references it. Any identity/rebuild must be coordinated with `04-invoice.md` and must keep IDs 1–3 stable.

**(d) `ToDoList` primary key + legacy defaults (optional, consistency only).** Local SupplyDB has a heap with no defaults; PSDB has a clustered primary key on `TaskID` and defaults on `IsCompleted` (0), `Priority` (2) and `CreatedDate` (`getdate()`). Home supplies all values explicitly. Verify no duplicate `TaskID` before adding the PK.

```sql
IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE object_id = OBJECT_ID(N'dbo.ToDoList') AND is_primary_key = 1)
BEGIN
    ALTER TABLE dbo.ToDoList
        ADD CONSTRAINT PK_ToDoList PRIMARY KEY (TaskID);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc
               JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
               WHERE dc.parent_object_id = OBJECT_ID(N'dbo.ToDoList') AND c.name = N'IsCompleted')
BEGIN
    ALTER TABLE dbo.ToDoList ADD CONSTRAINT DF_ToDoList_IsCompleted DEFAULT (0) FOR IsCompleted;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc
               JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
               WHERE dc.parent_object_id = OBJECT_ID(N'dbo.ToDoList') AND c.name = N'Priority')
BEGIN
    ALTER TABLE dbo.ToDoList ADD CONSTRAINT DF_ToDoList_Priority DEFAULT (2) FOR Priority;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc
               JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
               WHERE dc.parent_object_id = OBJECT_ID(N'dbo.ToDoList') AND c.name = N'CreatedDate')
BEGIN
    ALTER TABLE dbo.ToDoList ADD CONSTRAINT DF_ToDoList_CreatedDate DEFAULT (GETDATE()) FOR CreatedDate;
END
GO
```

**No `ToDoList.Remarks` patch is recommended** for this conversion: the legacy dialog collected Remarks but never saved it, `ToDoList` has no such column in either DB, and the existing Home task UI (reused unchanged) has no input for it. Adding the column without updating Home would create another dead field. If the business explicitly requires task remarks later, that is a separate change to Home + a new column `Remarks nvarchar(500) NULL`.

**(e) `UserModuleAccess.UpdatedDate` default guard (safety; owned by `ModuleDAL`).** The local mirror already has `DEFAULT (getdate())`, but verify/ensure on Azure because `ModuleDAL.SaveUserModulePermissions` does not list the column:

```sql
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc
               JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
               WHERE dc.parent_object_id = OBJECT_ID(N'dbo.UserModuleAccess') AND c.name = N'UpdatedDate')
BEGIN
    ALTER TABLE dbo.UserModuleAccess
        ADD CONSTRAINT DF_UserModuleAccess_UpdatedDate DEFAULT (GETDATE()) FOR UpdatedDate;
END
GO
```

Out of scope but observed on the local mirror (report to the owner, do not patch here): `SystemModules` and `UserModuleAccess` are heaps without PK/unique indexes; `ToDoList`, `SignatureAuthority` likewise (covered by (b)/(d)). No `UsersInfo` patch is needed — every character column is `nvarchar(50)` and the 48-char `P1:` hash fits; the legacy `MigrateLegacyPasswords` check (`< 96` bytes for nvarchar = 50 chars = 100 bytes) correctly leaves the column as-is.

#### 7.6.3 Optional data hygiene (not code; only with business approval)

- Remap legacy `ToDoList` owners from `FullName` to web `UserName` if they must be visible after cut-over:
  ```sql
  -- One-off, manual, verified against the actual user list first. Never in startup code.
  -- SELECT DISTINCT RTRIM(UserName) AS LegacyOwner FROM dbo.ToDoList
  -- WHERE RTRIM(UserName) NOT IN (SELECT UserName FROM dbo.UsersInfo);
  -- UPDATE dbo.ToDoList SET UserName = N'<web-login>' WHERE RTRIM(UserName) = N'Shaukat Ali';
  ```
- Do **not** trim `DispatchType` seed text or rewrite `SignatureAuthority` nchar values as part of this work; trim for display only.
- Do not copy PSDB `UsersInfo`/`UserRoles` rows into SupplyDB as part of deployment; the local SupplyDB user set is the live web user base.

### 7.7 Acceptance checklist

**Shared / authorization**
- [ ] All six new routes exist and match `NavCatalog` exactly: `PSAddress/Index`, `PSAddress/DispatchType`, `PSAddress/Signature`, `PSItems/Index`, `PSAdmin/UserRoles`, `PSAdmin/Register` (labels unchanged; `PSAdmin` items stay `AdminOnly`).
- [ ] Every `PSAddressController` and `PSItemsController` GET/POST returns `AccessDenied()` when `!Can("POSTALSTAMP")`.
- [ ] Every `PSAdminController` GET/POST returns `AccessDenied()` when `!Can("POSTALSTAMP") || !Permissions.IsAdmin`; verified with a non-admin user who has `POSTALSTAMP` (must be denied) and with `admin` without `POSTALSTAMP` access (must be denied by `Can`).
- [ ] All POST actions carry `[HttpPost]` + `[ValidateAntiForgeryToken]`; every view form renders `@Html.AntiForgeryToken()`; delete forms use `data-confirm`.
- [ ] No legacy `Login`/`Program`/`GlobalData`/`Db.ConString`/`PSDB` connection string is ported; no plaintext password is ever written.
- [ ] `Program.cs` registers `PSAddressDAL` and `PSAdminDAL` as scoped; app starts cleanly; `ModuleDAL.EnsureModule("POSTALSTAMP", "Postal Stamp Branch", 80)` remains in place.

**Address Book (`PSAddress/Index`)**
- [ ] Grid lists `PhilitelicBuearu` `ORDER BY Id DESC` with columns Id (hidden), Name, City, Address, BPS (BPSID), BPS label; duplicate-column ambiguity removed by `BPSValue` alias; NULL City renders blank.
- [ ] BPS dropdown loads `SELECT BPSID, BPS FROM dbo.BPS ORDER BY BPSID DESC`; empty placeholder present and BPS is required (no silent preselection of BPSID 23).
- [ ] Add: Name, City, Address and BPS all required (trimmed); failure shows `Please Fill all the fields`; success inserts only `Name, Address, City, BPS`, shows `Address Added Successfully!`, reloads grid and clears the form (PRG).
- [ ] Edit: `?editId=` loads row; Update validates the same four fields, runs `UPDATE dbo.PhilitelicBuearu SET Name=@Name, Address=@Address, City=@City, BPS=@Bps WHERE Id=@Id`, shows `Address Updated Successfully!`, and a stale/missing Id does not report success; `Cancel` returns to Add mode.
- [ ] Length checks: Name ≤ 500, City ≤ 255; Address unrestricted (`nvarchar(max)`); SQL errors logged, friendly message only.
- [ ] `PhilitelicBuearuName` and `Remark` are never modified by this screen.

**Dispatch Type (`PSAddress/DispatchType`)**
- [ ] Grid lists `ID, DispatchType, Remarks` `ORDER BY ID`; display trims trailing spaces; Remarks NULL/blank renders blank.
- [ ] Add works on a DB where `ID` is **not** identity (allocated via `MAX(ID)+1` with `UPDLOCK, HOLDLOCK` in a transaction) **and** on a DB where patch §7.6.2(a) has made `ID` identity (detected at runtime); new row is assigned an ID and the grid/redirect shows it.
- [ ] Empty/whitespace type shows `Please enter a dispatch type.`; type ≤ 50, remarks ≤ 500; blank remarks stored NULL (or documented `""` if parity chosen).
- [ ] Add success `Dispatch type added successfully!`; update success `Dispatch type updated successfully!`; update of a missing ID does not report success.
- [ ] Delete: `data-confirm="Are you sure you want to delete this dispatch type?"`; success `Dispatch type deleted successfully!`; missing ID → warning; rows-affected checked; legacy silent no-op in Add mode is replaced by rendering Delete only in Edit mode.
- [ ] Editing row index 0 works (legacy `e.RowIndex > 0` bug gone).

**Signature Authority (`PSAddress/Signature`)**
- [ ] Grid lists `Id, SignatureAuthority, Name, Remark` `ORDER BY Id` with `RTRIM` on all `nchar(100)` values.
- [ ] Empty designation is rejected (new validation; message documented); Name/Remark optional ≤ 100; blank stored as NULL (or documented parity choice).
- [ ] Add success `Added Successfully!`; update success `Updated Successfully!`; delete confirm `Are you sure you want to delete this record?`; delete success `Deleted Successfully!`.
- [ ] Editing row index 0 works; typed `tinyint` Id used; stale ID does not report success.
- [ ] Duplicate-ID check on the target database completed; §7.6.2(b) applied or an explicit decision recorded if duplicates exist; after patch UPDATE/DELETE affect exactly one row.
- [ ] Seed designations and names (4 rows) render unchanged after `RTRIM`; no truncation/alteration of existing `SignatureAuthority` values.

**Add New Items (`PSItems/Index`)**
- [ ] Landing page only: two links/cards to `PSAddress/Signature` and `PSAddress/DispatchType`; no data entry, no DAL, no POST.
- [ ] No links to `IssueCorrection`/`SearchComm` copied from the legacy `btn_Items_Click` bug.

**User Roles (`PSAdmin/UserRoles`)**
- [ ] Page shows a clear notice that legacy roles do not grant web access and links to `UserManagement` for module permissions.
- [ ] User dropdown shows `FullName (UserName)` with `UserID` value; role dropdown lists 1 Admin, 2 ASS, 3 UDC, 4 LDC, 5 Guest.
- [ ] Assign: unselected user/role gives `Please Selecte User and Assigned a role first` (or documented corrected text); valid new pair inserts `(UserID, RoleID)` with `AssignedAt` default and shows `Role Assigned Successfully!`.
- [ ] Duplicate pair (including under race) shows `Perhaps this role has already been assigned!` (pre-check and/or 2627/2601 catch); other DB errors logged with friendly message.
- [ ] Remove: per-role remove with `data-confirm` (or documented bulk parity); `RoleID = 1` can never be removed; removed > 0 → `Role removed successfully!`; 0 → `No role was removed (User might be Admin).`; grid refreshes and `AssignedAt` displays in `dd-MMM-yyyy HH:mm`.
- [ ] Verified on local `SupplyDB` where `UserRoles` has 0 rows: page loads with an empty-state table and still allows assigning roles to the SupplyDB users.
- [ ] `PermissionService` is unchanged and still ignores `Roles`/`UserRoles`/`Athu_ID`.

**Register User (`PSAdmin/Register`)**
- [ ] GET/POST are admin-only; no link on `Account/Login`; no anonymous registration endpoint exists.
- [ ] Terms checkbox + inline legacy terms text; unchecked post is rejected with a validation error (no registration).
- [ ] Missing FullName / UserName / Email / Password shows `All fields are required. Please complete the form.`; Confirm Password mismatch/blank shows `Password is required and must match the confirmation.`; email without `@` is rejected with `Email adress must have '@'!` (or documented corrected text).
- [ ] Duplicate username (case-insensitive under DB collation) shows `This username is already registered.\nPlease choose a different username.` with entered non-password values preserved; verified both by pre-check and by relying on `UQ_UserName` under a race.
- [ ] Lengths: FullName, UserName, Email ≤ 50 enforced before `UserDAL.AddUser`; no truncation error surfaces to the user.
- [ ] Success calls `UserDAL.AddUser` (password stored as a 48-char `P1:` hash, `IsActive = 1`, `Athu_ID` NULL unless supplied), shows `Registration was successful.\nYou can now log in.`, PRG clears the form; the new user can sign in through `Account/Login` and sees no modules until access is granted in `UserManagement`.
- [ ] Optional legacy role (if implemented): inserted after user creation; failure keeps the user and shows the warning "User registered, but the legacy role could not be assigned…"; if not implemented, no LegacyRoleId field is shown.
- [ ] No plaintext password appears in the database after registration (`SELECT Password FROM UsersInfo` starts with `P1:` for the new row).

**Tasks (existing Home — verification only, no new code)**
- [ ] `Home/Index` task card still lists, adds, toggles, deletes and (via existing POST) updates priority for `_currentUser.UserName` only; all four task POST actions are anti-forgery protected.
- [ ] Single browser confirm on delete (legacy double confirm intentionally not ported); no Remarks input.
- [ ] Task description > 250 chars is blocked by the view (`maxlength="250"`); a manual over-250 POST does not truncate data silently (existing Home behaviour documented/verified).
- [ ] Decision recorded on legacy PSDB `ToDoList` rows keyed by `FullName` (either explicit one-off remap SQL executed with approval, or documented as not migrated). Local SupplyDB task for `saleem` is visible to user `saleem`.
- [ ] Optional ToDoList PK patch §7.6.2(d) not required for the page to work; if applied, Home tasks still work.

**Schema / data / deployment**
- [ ] Target database re-verified on Azure (not just the local mirror) for: `DispatchType`/`AcknowldeType` identity, `SignatureAuthority` indexes + duplicate IDs, `ToDoList` indexes/defaults, `UserModuleAccess.UpdatedDate` default, `UsersInfo.IsActive` and `UsersInfo` column lengths (50).
- [ ] `schema-patches.sql` additions (§7.6.2) reviewed by the DBA; tested on a copy first; none executed automatically by the app.
- [ ] No changes made to `PSDB`; no PSDB connection string in the web app; all new SQL targets `SupplyDB` through `DBHelper`.
- [ ] New pages render correctly in the existing layout/toasts, with validation summaries for invalid posts, empty states for empty grids, and no raw SQL error text in any response.
- [ ] Build passes (`dotnet build`), manual smoke test performed for each route with: admin user, non-admin user with `POSTALSTAMP`, non-admin without `POSTALSTAMP`, and unauthenticated request (redirect to login).
