# PS Branch Merge - Progress Log

Target: `D:\C_Sharp_Project\SupplyBranchWeb\SupplyBranchWeb` (ASP.NET Core MVC, .NET 10)
Source: `D:\C_Sharp_Project\PostalStampBranch\FileIndex` (WinForms, .NET 8)
Database: existing `ConnectionStrings:DefaultConnection` -> `SupplyDB` (Azure SQL)

## Confirmed decisions

- Existing web login, dashboard, tasks, navbar, permissions, layout remain unchanged.
- A new navbar dropdown **PS Branch** contains all legacy WinForms sub-options.
- One module code `POSTALSTAMP` gates all PS Branch pages (admin sees everything; other users need the module in `UserModuleAccess`).
- No separate PSDB connection string: all converted modules use `DBHelper` + `SupplyDB`.
- Source WinForms code is not modified or deleted.

## Database findings (important)

| Finding | Detail | Handling |
|---|---|---|
| Postal tables already in SupplyDB | FileIndex, FileType, CommStamp, BPS, Design, StockPhilQuantity, StockPrice, PhilatelicSupply, PhilitelicBuearu, InvoiceRegister, PendingInvoice, IssueMaleList, SinglMaleList, StationeryItems, StationeryTransactions, StockStationeryQuantity, SupplyType, DispatchType, SignatureAuthority, AcknowldeType, Roles, UserRoles, ToDoList, UsersInfo all exist with legacy data | No data copy needed for these tables |
| `Status` table is different | PSDB `Status` = legacy file statuses (1 Issued, 2 Pendding, 3 not relating to CommFile). SupplyDB `Status` = Supply Branch statuses (`StatusID`, `StatusName`: Draft/Approved/...). | Legacy status names reproduced in code: `Helpers/PostalStampLegacy.cs` (`CASE f.Status WHEN 1 ...`). Never join SupplyDB `dbo.Status` for Postal Stamp file statuses. |
| `FileIndex.Location` does not exist | WinForms `AddFileNo` / `FileCorrection` reference a `Location` column that is absent in PSDB and SupplyDB. | Converted screens do not read/write Location (desktop code would fail on that column). |
| `UsersInfo` shared | SupplyDB `UsersInfo` is the web login table (hashed passwords `P1:...`, `IsActive`). `UserRoles` is empty in SupplyDB. | PS Branch reuses web login; legacy Register/UserRoles mapped to existing user administration (see module docs). |

## Implemented

### 1. PS Branch navbar shell

- `Services/NavCatalog.cs`: `NavItem.Group` added; section **PS Branch** with 9 groups:
  Overview, File Index, Comm Details, Issue Printing Work, Philatelic Supply,
  Invoice Work, Address Book, Items, Administration, Reports.
- `Views/Shared/_Layout.cshtml`: grouped mega-menu rendering for sections whose items carry `Group`.
- `wwwroot/css/site.css`: `.top-nav-menu-mega`, `.top-nav-group`, `.top-nav-group-title` + mobile single-column layout.
- `wwwroot/js/site.js`: menu search hides empty groups.

### 2. File Index group (`PSFileController`) - done & verified

Source forms: `AddFileNo.cs`, `FileCorrection.cs`, `searchFile.cs`.

| Action | Route | Source logic preserved |
|---|---|---|
| Add GET/POST | `/PSFile/Add` | FileType 1-4 => auto file no `Ps.3-n/yyyy` from latest `FileType IN (1,2,3,4)` `LIKE 'Ps.3-%'`, status 2; other types => manual FileNo, status 3; default subject per type (1-4, 5/6 General File). |
| Correction GET/POST | `/PSFile/Correction` | File list ordered `Id DESC`; loads FileNo/Subject/Remark/FileType; types 1-4 => FileNo + FileType locked (server enforces), subject/remark editable; other types editable. |
| Search GET | `/PSFile/Search?q=&status=` | Grid joins FileType + legacy status; search on FileNo/Subject/Remark/FileType name/status name; status filter (1..3). |
| Print GET | `/PSFile/Print?q=&status=` | Browser print/PDF equivalent of `rptFileSearch.rdlc` / file register. |

Shared code:
- `Helpers/PostalStampLegacy.cs` (legacy statuses, subject defaults, type rules, status SQL expression)
- `DataAccess/PSFileDAL.cs`
- `Models/PostalStampFileViewModels.cs`
- `Views/PSFile/Add.cshtml`, `Correction.cshtml`, `Search.cshtml`, `Print.cshtml`
- `DataAccess/PostalStampDAL.cs`: dashboard recent files now return `StatusName` / search by status name.
- `Views/PostalStamp/Index.cshtml`: PS Branch heading, quick actions, status badge column.

### Verification done

- `dotnet build` -> 0 errors.
- Temporary test user (with `POSTALSTAMP` permission) + HTTP login:
  - `/PostalStamp/Index` 200, nav shows PS Branch with 9 groups.
  - Add type 6 -> inserted, success toast; Add type 1 -> auto number `Ps.3-5/2026` (tampered posted number ignored), status 2.
  - Correction (editable type) updated; restricted type kept FileNo + FileType unchanged while subject updated.
  - Search by text, by status name, status filter; Print view heading + rows.
- All temporary rows and the temporary user were deleted after the test.

### 3. Schema patches (idempotent at startup)

- `Docs/ps-branch/schema-patches.sql`: creates `dbo.StampImage`; widens `dbo.Design.DesignRemark` to `nvarchar(1000) NULL`.
- `PSCommDAL.EnsureSchema()` runs those two patches at startup inside try/catch (also applies them against LocalDB).
- `schema-patches.sql` additionally contains the spec 05 §7.6.2 blocks (idempotent, guarded, **not auto-run** - apply manually at deployment): 3a `DispatchType` identity rebuild, 3b `SignatureAuthority` dedupe + PK, 3c `AcknowldeType` no-patch note, 3d `ToDoList` PK + `IsCompleted`/`Priority`/`CreatedDate` defaults, 3e `UserModuleAccess.UpdatedDate` default.
- Startup also seeds the `POSTALSTAMP` module (`ModuleDAL.EnsureModule("POSTALSTAMP", "Postal Stamp Branch", 80)`).
- LocalDB connection string in `appsettings.json`: `Server=(localdb)\MSSQLLocalDB;Database=SupplyDB;Integrated Security=True;TrustServerCertificate=True;` (`DBHelper.Configure` forces `Encrypt=true;TrustServerCertificate=true`).

### 4. Comm Details group (`PSCommController`) - done & verified

Source forms: `Form1.cs` (Add New Comm Details), `IssueCorrection.cs`, `SearchComm.cs`, `AddItems`.
Spec: `Docs/ps-branch/01-comm-details.md`.

- `Entry` GET/POST: FileNo + IssueNo (server always recomputes `IssueNo = COUNT(*) + 1` per `YEAR(DateOfIssue)` under `UPDLOCK, HOLDLOCK` in the save transaction), DateOfIssue, BPS, Design, remarks, stamp images.
- Images stored under `wwwroot/uploads/postalstamp/issues/{issueNo}/...`, served through `/PSComm/Image`; Correction upserts missing rows and preserves images when no new upload is supplied.
- `Search` accepts `search` as string (`1`/`true`/`on`) plus status/date filters; `Print` renders the search report.
- `MapDetailsToModel` sets `IssueId` from the row.
- E2E `e2e_comm.ps1`: 33/33 PASS, test rows cleaned up.

### 5. Philatelic Supply / Stationery group (`PSPhilatelicController`) - done & verified

Source forms: `PhilatelicSupply.cs`, `PhilatelicSupplyDetail.cs`, `AddStationeryItems.cs`, `StationeryTransactionscs.cs`, `StockManager.cs`.
Spec: `Docs/ps-branch/03-philatelic-stationery.md`.

- `Supply` GET/POST (Receive=1/Supply=3 types only), `Change Phil Supply` (`SupplyDetail` + `UpdateSupplyDetail`), `PrintSupplyDetail`, `AddStationeryItem`/`UpdateStationeryItem`, `StationeryIssue`, `AddStationeryTransaction`/`UpdateStationeryTransaction`, `PrintStationery`; JSON helpers `FileBalance` and `StationeryBalance`.
- Never queries `SupplyDB.dbo.SupplyType`; uses `PostalStampLegacy` supply-type helpers.
- Stock balances derived: types 1,3 add minus 2,4; fallback to `StockPhilQuantity` (StampFCQty -> Stamp) only when a file has zero `PhilatelicSupply` rows; stationery = SUM(type 3) - SUM(type 4).
- Stationery transactions use explicit named parameters.
- E2E `e2e_phil.ps1`: 45/45 PASS, test rows cleaned up.

### 6. Invoice Work group (`PSInvoiceController`) - done & verified

Source forms: `InvoiceEntrycs.cs`, `InvoiceCorection.cs`, `InvoiceAcknowlodge.cs`, `InvoicePrint.cs`, `PendingInvoicePrint.cs`.
(`PendingInvoice.cs` is an orphaned, broken legacy form referencing non-existent columns - intentionally not ported.)
Spec: `Docs/ps-branch/04-invoice.md`. Code: `Controllers/PSInvoiceController.cs`, `DataAccess/PSInvoiceDAL.cs`, `Models/PSInvoiceViewModels.cs`, `Helpers/PSInvoiceLegacy.cs`, `Views/PSInvoice/*` (8 views).

- **Entry** GET/POST + `EntryDetails` JSON. Server-side validation (FileId in FileIndex+CommStamp FileType 1-4, BureauId exists, Date valid, qty 0..32767, remarks <=100, total <= decimal(9,2)); total recomputed server-side `FDCQty*FDCPrice + LeafletQty*LeafletPrice + PostmarkQty*PostmarkPrice` (Stamp/FDC Cancelled do not count); invoice no `Ps.{next:D3}/{year}` generated in the save transaction; inserts `InvoiceRegister` (SupplyType=4), `PhilatelicSupply` (SupplyType=4, `InvoiceNo` = new `InvoiceRegister.Id`, Remark raw), `PendingInvoice` (AcknowledgeStatus=2, Remarks raw) atomically. Success `"Invoice {no} Saved Successfully!"`, LastInvoiceNo carried via TempData after PRG.
- **Correction** GET/POST (`SaveCorrection`): explicit-column load query (`PS.SupplyType IN (2,4)`), missing row -> `"Invoice Register Record not found"`; transaction updates `PhilatelicSupply` by `InvoiceNo=@in` and `InvoiceRegister`; total recalculated from quantities x StockPrice (fixes legacy stale total); remarks <=500; success `"Invoice Data sucessfully update"`; PRG. Dead legacy `combo_DT` DispatchType omitted.
- **Acknowledge** GET `status` (1 Accepted / 2 Pending, default 2), `AcknowledgeDetails` JSON, `AcknowledgeSave`, `AcknowledgeUpdate`. Save validates invoice is in the Pending list, ReceivingDate required, PageNo 0..255 optional, Remarks <=100 -> sets status 1; success `"Invoice Acknowledged successfully!"`, redirects to Accepted tab. Update keeps the current tab's `AcknowledgeStatus` (recommended clean rule in spec 4.3; legacy inverted Accepted->Pending branch intentionally not reproduced); Pending tab requires PageNo (`"must insert Page number"`) and ReceivingDate; Accepted tab date/page optional; success `"Record Update ho gaya!"`; redirects back to current tab.
- **Print** GET + `PrintSingle` / `PrintRegister`: Single report fixes `@dt` = resolved DispatchType name (legacy passed literal "ID") and adds `PS.InvoiceNo = I.Id`; no rows -> `"Is Issue ke liye koi  Invoice nahi mila."` (two spaces). Register keeps legacy behaviour: From/To are header values only (no date filter), type 3 = statuses 1+2, missing type -> `"Please slect type or Invoice"`.
- **Pending** GET/POST reminder letter: bureaus `Id<=19`, signatures trimmed, ReminderNo 1..100, LastReminderDate required < today when ReminderNo>1; pending rows by bureau (status 2); PMG circle mapping, ordinal superscript, verbatim first/second reminder paragraphs (`Helpers/PSInvoiceLegacy.cs`), letter layout in `ReportPendingInvoiceReminder.cshtml`; no rows -> `"There are no pending invoices for this address!"`.
- **Actual local DB column sizes (authoritative)**: `PendingInvoice.Remarks` nvarchar(100) (spec said 200), `PhilatelicSupply.Remark` nvarchar(500) (spec said 1000), `InvoiceRegister.Remarks` varchar(500). Validation limits follow the real columns (entry/pending remarks <=100, correction remarks <=500).
- All actions gated by `Can("POSTALSTAMP")`; POSTs `[ValidateAntiForgeryToken]`; forms use PRG + TempData toasts.
- E2E `e2e_invoice.ps1`: 63/63 PASS (Entry validations + 3-table insert + invoice no increment, Correction, Acknowledge save/update, PrintSingle, PrintRegister types 1/2/3, Pending reminder 1/2 + no-rows message, 403 without POSTALSTAMP); test rows cleaned up.

### 7. Issue Printing Work group (`PSIssueController`) - done & verified

Source forms: `DistributionList.cs`, `IssuePrinting.cs`, `IssueMaillist.cs`, `SingleMaillist.cs`, `WNS02.cs` and the 12 RDLC reports.
Spec: `Docs/ps-branch/02-issue-printing.md` (§0-§6; the file on disk ends at `<!-- PART5 -->` - §7/§8 are not present, decisions taken from §0-§6 plus the in-text recommendations are recorded here).
Code: `Controllers/PSIssueController.cs`, `DataAccess/PSIssueDAL.cs`, `Models/PSIssueViewModels.cs`, `Helpers/PSIssueLegacy.cs`, `Views/PSIssue/*` (16 views: 5 forms + 12 print views, `PrintMailList`/`PrintSingleMail` shared by MailList and SingleMail).

- **Distribution** (`/PSIssue/Distribution`, admin-only; JSON `/PSIssue/DistributionFile?fileId=`):
  - Non-admin GET sees the form read-only (file combo disabled, notice "Only Admin users can select a file and save a supply distribution."); non-admin POST -> `AccessDenied()` (403).
  - Candidate files: `FileIndex` join `CommStamp`, `FileType IN (1,2,3,4)`, no `PhilatelicSupply`/`InvoiceRegister` rows, `StockPrice` exists; server rejects any file outside the allowed list with `"Please select a valid File."`.
  - 26 rows; rows 1-20 except row 2 require Dispatch Type (`IssueMaleList.DispatchType` is NOT NULL), row 26 bureau is pinned to `Id = 24`; dispatch control ignored for rows 21-24,26; opening stock quantities are copied server-side into rows 21 (`StampFCQty` -> Stamps), 22 (`FDCQty` -> FDC, `LeafletQty` -> Leaflet) and 23 (`PostMarkQty` -> Postmark); totals only for rows 1-19 and 25; `SupplyType` 2 for rows 1-20,25,26 else 1; `InvoiceRegister.SupplyType` always 2; invoices `Ps.{next:D3}/{year}` generated inside the save transaction with `UPDLOCK, HOLDLOCK`; `PendingInvoice` inserts only `InvoiceRegisterId` (status 2); `PhilatelicSupply.InvoiceNo` FK only for rows 1-19 with an invoice. All inserts/updates happen in one transaction.
  - Validation messages: `"Row {i}: quantities must be between 0 and 32767."`, `"Row {i}: total amount exceeds the maximum allowed value."`, `"Please select Dispatch Type for row(s) {list}."`; success `TempData["Success"] = "Saved Successfully!"`; failure `"Save Error: Unable to save the distribution. Please try again."`.
- **Printing** (`/PSIssue/Printing` + POST actions `PrintDistribution`, `PrintPromptOrder`, `PrintFoundationOrder`, `PrintNspcOrder`, `PrintDgCircular`, `PrintDgQty`, `PrintTags`, `PrintInvoices`, `PrintOfficerAddress`; JSON `IssueFile?fileId=`):
  - One form with `formaction` per button; `IssueFile` returns `{fileType, enableSouvenir}` (souvenir inputs enabled only for FileType 2/4 and forced empty server-side otherwise).
  - Guards return `TempData["Warning"]` + redirect to `Printing` with the exact legacy messages: `"Select an Issue Number."`, `"No Distribution record found for this issue."`, `"Please select an Issue Number."`, `"Please select Issue Number and Signature first."`, `"Please select an Issue Number and Signature Authority."`, `"Please insert Stamp or Souvenir Option and Joborder number fist"`, `"Please fill in all the required fields: Stamp Option, Job Order No, Souvenir Option, and DG Reference."`, `"Reference  mein kuch naya likhna lazmi hai!"` (DgRefer length <= 57), `"Please insert in silent feture msut!"` (DGCircular rejects SalientLength <= 595; DGQty rejects == 595), `"Record nahi mila! Check karein ID: {id}"`, `"Pahly Distribution List ki entry kary (No data found for this Issue).{id}"`, `"No invoices found for this issue."`, `"Select BPS first"`, `"Is BPS kay koy Address nahi mila."`; officer-address load failure -> `"Error: Unable to load officer address."`.
  - NSPC validation follows the legacy guard order: only Stamp Option / Job Order No / DG Reference are checked for emptiness (souvenir fields are not rejected by the server, matching §2.4.4); the rendered letter depends on `FileType` (1/3 stamp-only, 2 combined, 4 souvenir-only).
  - Delivery: `DeliveryChecked` enables the Delivery Date (default 2026-01-01); otherwise `"Immediately"`. NSPC order queries match legacy SQL (DGCircular uses the issue row; PrintDistribution rewrite maps `PS.SupplyType` to legacy supply-type names via `PostalStampLegacy`).
  - Print views are standalone A4 documents (`Layout = null`, `.sheet`, `.print-toolbar no-print`, auto `window.print()`): `PrintDistribution`, `PrintPromptOrder`, `PrintFoundationOrder`, `PrintNspcOrder`, `PrintDgCircular` (3 pages), `PrintDgQty` (notice + covering letter per row), `PrintTags`, `PrintIssueInvoice`, `PrintOfficerAddress`, `PrintMailList`, `PrintSingleMail`, `PrintWns02`.
  - RDLC files contain literal U+FFFD corruption; views use clean spacing and the Urdu lines from spec §6.9 for `PrintIssueInvoice`. Print issue invoice shows `FileNo` as the `FileIndex.FileNo` string (e.g. `Ps.3-56/2025`) - `PSIssueDAL.MapIssueInvoices` fixed to map it as string.
- **Mail List** (`/PSIssue/MailList`, POST `MailListPrint`):
  - Rows 1, 3-20 (row 2 absent); dispatch preselected from `SELECT Address, MIN(DispatchType) ... GROUP BY Address`; Save SQL scoped by `MaleListFileId = @fid AND Address = @ad`; success `"MaleList Data successfully updated!"`, zero affected -> `"No record found to update for this Issue."`; errors `"Select Issue No first!"`, `"Row {n}: K must be 0-255 and G must be 0-32767."`, `"Row {n}: please select Dispatch Type."`, failure `"Could not save mail list. Please try again."`.
  - `MailListPrint` requires a valid Dispatch Type (`"Please select Dispatch Type first."`), scopes the report by `MaleListFileId` when a FileId is posted (web fix per §3.8), no rows -> `"no data found in mailist relating to this issue."`, otherwise renders `PrintMailList` directly.
- **Single Mail** (`/PSIssue/SingleMail`):
  - Requires FileId + FilterDispatchTypeId (`"Please select Issue No and Dispatch Type first!"`) and at least one row (`"Please add at least one row before saving!"`); rows with no bureau are skipped; errors `"Row {n}: please select a valid Bureau."`, `"Row {n}: K and G must be between 0 and 100."`, `"Row {n}: please select Dispatch Type."`; `ReplaceSingleMail` truncates + inserts in one transaction; report query is the legacy one (only dispatch filter, `ORDER BY M.Id ASC`); no rows -> `"No data found for report."`; save failure -> `"Error during saving: Could not save the single mail list."`.
- **WNS02** (`/PSIssue/Wns02`):
  - GET preselects first signature, `Mr.`, From/To today; signature combo is the 4 distinct trimmed `SignatureAuthority` rows; From.Date >= today -> `"Select date first"`; missing signature -> `"Please select Signature first."`; valid title values `Mr.`/`Mrs.`/`Ms.` (checkbox glyphs rendered as `&#x2611;`/`&#x2610;`); no rows -> `"No any Commemorative Stamp Issue found in selected Dates."`; otherwise renders `PrintWns02` directly (one page per row, `FileType IN (1,2,3)`, `DateOfIssue` inclusive, ordered ascending).
- All actions gated by `Can("POSTALSTAMP")`; POSTs `[ValidateAntiForgeryToken]`; forms use PRG + TempData toasts.
- E2E `e2e_issue.ps1`: **137/137 PASS** (nav + access gates for every PSIssue page/JSON, MailList save/print, SingleMail validations/save/print, WNS02 guards and print, Distribution non-admin 403/read-only + admin validations + valid save + full DB assertions on IssueMaleList/InvoiceRegister/PendingInvoice/PhilatelicSupply, Printing GET/JSON + all 9 print guards and print views). DB restored afterwards: IssueMaleList 38, SinglMaleList 4, InvoiceRegister 20, PendingInvoice 20, PhilatelicSupply 248; no test users left.

### 8. Address Book, Items, Administration, Reports (`PSAddress`, `PSItems`, `PSAdmin`, `PSReports`) - done & verified

Source forms: `AddressOption.cs` (Address Book), `AddressOption.cs` (Dispatch Type / Signature Authority), `AddItems.cs`, `UserRoles.cs` (Allow User / Roles), `Registor.cs` (Register User).
Spec: `Docs/ps-branch/05-address-admin-items.md` (§7.1-§7.7).
Code: `Models/PSAddressViewModels.cs`, `Models/PSAdminViewModels.cs`, `DataAccess/PSAddressDAL.cs`, `DataAccess/PSAdminDAL.cs`, `Controllers/PSAddressController.cs`, `Controllers/PSItemsController.cs`, `Controllers/PSAdminController.cs`, `Controllers/PSReportsController.cs`, `Views/PSAddress/{Index,DispatchType,Signature}.cshtml`, `Views/PSItems/Index.cshtml`, `Views/PSAdmin/{UserRoles,Register}.cshtml`, `Views/PSReports/Index.cshtml`. `PSAddressDAL` and `PSAdminDAL` registered scoped in `Program.cs`.

- **Address Book** (`/PSAddress`, `/PSAddress/Index`, POST `SaveAddress`): grid lists `PhilitelicBuearu` newest first (`Id DESC`, including a hidden `Id` column) with trimmed City (NULL shown blank); BPS dropdown is `-- Select BPS --` + `BPS.BPSID DESC`, never preselected. Add/Update both validate all four fields as required (City required per spec §7.2 even though 130 seed rows have NULL City); messages `"Please Fill all the fields"`, `"Name must be 500 characters or fewer."`, `"City must be 255 characters or fewer."`, `"Please select a valid BPS."`; trimmed values; long `nvarchar(max)` Address preserved. Insert leaves legacy `PhilitelicBuearuName`/`Remark` NULL; Update touches only `Name, Address, City, BPS` so legacy values on existing rows are preserved. Stale `editId` / update -> warning `"The selected address no longer exists."`; success `"Address Added Successfully!"` / `"Address Updated Successfully!"`.
- **Dispatch Type** (`/PSAddress/DispatchType`, POST `SaveDispatchType`, `DeleteDispatchType`): rows ordered by `ID`, display/input values `RTRIM`-trimmed (`By Surface`, `ByAir/Surface`, ...) while DB padding is untouched; Remarks blank -> NULL. `DispatchType` has **no identity column** in the legacy schema, so new IDs are allocated inside the save transaction with `SELECT @NewId = ISNULL(MAX(ID),0)+1 ... WITH (UPDLOCK, HOLDLOCK)`; if the column is later made identity (patch 3a) the DAL switches to `SCOPE_IDENTITY()` at runtime (`sys.identity_columns` check) and returns a translated message when `tinyint` > 255 (`THROW 51000`). Validation `"Please enter a dispatch type."`, `"Dispatch type must be 50 characters or fewer."`, `"Remarks must be 500 characters or fewer."`; stale update / missing delete -> `"The dispatch type was not found (it may have already been deleted)."`; success `"Dispatch type added successfully!"`, `"Dispatch type updated successfully!"`, `"Dispatch type deleted successfully!"`; delete links use `data-confirm="Are you sure you want to delete this dispatch type?"`.
- **Signature Authority** (`/PSAddress/Signature`, POST `SaveSignature`, `DeleteSignature`): legacy table stores 8 duplicate rows (each `Id` 1-4 twice, `nchar(100)` padded, no PK). Reads use `DISTINCT` + `RTRIM` so the grid/edit form show the 4 logical rows; Update/Delete by `Id` affect all duplicate rows, log a warning when rows affected > 1, and still report success. New IDs come from the `tinyint` identity (unaffected by patch 3b). Validation `"Authority is required."` (Designation, new explicit guard), `"Authority must be 100 characters or fewer."`, `"Name must be 100 characters or fewer."`, `"Remark must be 100 characters or fewer."`; blank Name/Remark stored as NULL; stale edit/update/delete -> `"The selected signature authority no longer exists."`; success `"Added Successfully!"`, `"Updated Successfully!"`, `"Deleted Successfully!"`; delete links use `data-confirm="Are you sure you want to delete this record?"`.
- **Items launcher** (`/PSItems`): landing page with exactly two links - `/PSAddress/Signature` and `/PSAddress/DispatchType` - mirroring the desktop "Add New Items" form; no data-entry form and no other module links.
- **Allow User (Roles)** (`/PSAdmin/UserRoles`, admin only; POST `AssignRole`, `RemoveRole`): username `admin` only (`Can("POSTALSTAMP") && Permissions.IsAdmin`); shows a notice that legacy roles are bookkeeping only plus a link to the web `/UserManagement` page; user dropdown `FullName (UserName)` ordered `UserID DESC`; roles 1 Admin, 2 ASS, 3 UDC, 4 LDC, 5 Guest. Legacy texts kept verbatim including `"Please Selecte User and Assigned a role first"`; invalid IDs -> `"Please select a valid user and role."`; duplicate -> `"Perhaps this role has already been assigned!"`; success `"Role Assigned Successfully!"` (DB `AssignedAt` default); `?userId=` selects and highlights. Per-role Remove (`userId` + `roleId`, `data-confirm="Are you sure you want to remove this role?"`): `RoleID 1` is protected - no Remove form rendered, grid shows `Admin (protected)`, posted Remove RoleID 1 -> `"The Admin role cannot be removed from this screen."`; missing user -> `"Please Select User first"`; no row removed -> `"No role was removed (User might be Admin)."`; success `"Role removed successfully!"`. Legacy `UserRoles` rows (even RoleID 1) do **not** grant web PSAdmin access.
- **Register User** (`/PSAdmin/Register`, admin only): uses `UserDAL.AddUser` (PBKDF2 `P1:` hash, 48 chars, `IsActive = 1`, `Athu_ID` NULL) and `UserDAL.UserNameExists` (case-insensitive); never writes plaintext passwords; duplicate race (SQL 2627/2601) mapped to the duplicate message. No registration link added to `/Account/Login`. Validation order: terms -> `"You must accept the Terms of Service to register."`; required -> `"All fields are required. Please complete the form."`; lengths -> `"Full Name/User Name/Email must be 50 characters or fewer."`; email `@` -> `"Email adress must have '@'!"` (legacy typo/quoting kept); password -> `"Password is required and must match the confirmation."`; duplicate -> `"This username is already registered."` + `"Please choose a different username."` with non-password values preserved and password inputs never refilled. Optional LegacyRoleId assigned after creation (warning logged on failure). Success toast `"Registration was successful."` + `"You can now log in."`; new users can sign in immediately with no modules.
- **Reports index** (`/PSReports`): landing page (not in spec 05) linking to the existing PS print/search entry points: File search print, Comm search, Issue printing, Philatelic supply detail, Invoice print, Pending invoices.
- **Gating**: every PS page/action is gated by `Can("POSTALSTAMP")`; `PSAdmin` actions additionally require `Permissions.IsAdmin` (true only for username `admin`, which also short-circuits `Can` - so "admin without POSTALSTAMP" cannot be denied and is inherently satisfied). `AccessDenied()` -> 403. All POSTs `[ValidateAntiForgeryToken]`; missing token -> 400. PRG + TempData `Success`/`Warning`/`Error` toasts. Raw exception messages are never shown to users.
- Existing login, Home dashboard and Home tasks were verified untouched during the E2E run (task add/blank validation/toggle/priority 4/delete, `saleem` task untouched).
- E2E `e2e_admin.ps1`: **120/120 PASS** (A access gates/nav/antiforgery, B Address CRUD + validation + legacy column preservation, C DispatchType CRUD + validation + non-identity ID allocation, D Signature CRUD + validation + duplicate-row update, E Items launcher, F Reports index, G Home tasks, H admin nav + UserRoles assign/duplicate/protected Remove + legacy Admin role does not grant web access, I Register validation/duplicate/valid with & without legacy role/login, J permission removal revokes access). DB restored afterwards: `PhilitelicBuearu` 134 rows (max Id 244, IDENT 244), `DispatchType` 6 rows IDs 1-6 (trailing spaces intact, no identity), `SignatureAuthority` 8 rows / 4 distinct IDs (IDENT 4, no PK), `UserRoles` 0, `UsersInfo` 5 rows (IDENT 1006), `ToDoList` 1 row (IDENT 3009); admin password restored, no test users left.

### 9. Issue Printing Work - Salient Features auto-fill & form-state persistence (post-merge enhancement)

Follow-up request on `/PSIssue/Printing`: (1) fill the Salient Features ("Silent feature") textarea with the issue information that is available in SupplyDB instead of always showing the static WinForms sample template; (2) keep every entered field (Issue No, Signature, BPS, Officer Address Type, DG Reference, Stamp/Souvenir Option, Job Order / Souvenir Job Order, Delivery Date / checked, Salient text) when the user clicks a print option, views the printout and comes back, or when a legacy validation warning redirects back to the form.

Code:
- `Helpers/PSIssueLegacy.cs`: the 12-line template builder now takes optional DB values while keeping the exact legacy column layout (label padded to 28 chars, `": "` separator, CRLF line endings) and line order. `DefaultSalientText` is still the untouched legacy template (593 raw characters without a trailing CRLF; `SalientLength` still counts the untouched template as 595, unchanged from section 7). New `PSIssueSalientData` + `BuildSalientText(data)` replace only the lines that have a database source; all other lines (Size of Stamp, Number of Stamps in a sheet, Colors, Printing Technology, Format, Paper, Gum, Stamp Design) and missing values keep the legacy template text.
- `DataAccess/PSIssueDAL.cs` `GetSalientFeatureInfo(issueId)`: Date of Issue <- `CommStamp.DateOfIssue` formatted `dd/MM/yyyy`; Denomination <- `StockPrice.StampPrice` (fallback `SouvenirPrice`) as `Rs.{price}/-`; Quantity of Stamp <- `StockPhilQuantity.StampQty` (the actual stamp quantity) formatted `#,##0 (LakhAmountToWords Only)`, with the legacy template quantity when 0/NULL; Printers <- distinct trimmed `PhilitelicBuearu.PhilitelicBuearuName` values from `PhilatelicSupply` `SupplyType = 1` rows with `StampsQty > 0` (comma-separated). Read-only, parameterised SQL on the existing connection. Follow-up correction: the first implementation used `SUM(PhilatelicSupply.StampsQty)` for `SupplyType = 1`, but the user identified that as the free-of-cost (FOC) quantity (`StockPhilQuantity.StampFCQty` / the receive rows 21-23 are FOC stock); it was replaced by `StockPhilQuantity.StampQty` (e.g. issue 971/973 now show `50,000 (Fifty Thousand Only)` instead of the FOC `5,000`, issue 1988 shows `100,000 (One Lac Only)`), and only the `PSIssueSalientData` property name moved from `IssuedReceiveStamps` to `StampQuantity`.
- `Controllers/PSIssueController.cs`: `IssueFile?fileId=` now returns `{fileType, enableSouvenir, salientText}` (invalid file id returns the legacy template). `Views/PSIssue/Printing.cshtml` auto-fills the textarea from `IssueFile` when the Issue No changes and the user has not edited it (restored hand-edited text is treated as edited), and adds an "Auto-fill from Issue" button to re-apply the DB template on demand.
- Legacy guards kept verbatim: `PrintDgCircular` still rejects `SalientLength <= 595`, `PrintDgQty` still rejects `SalientLength == 595`, both with `"Please insert in silent feture msut!"`. Both actions additionally reject the untouched DB-autofilled text for the selected issue (`IsUnchangedIssueSalient`), so at least one edit is still required before printing DG Circular / Quantity DG Circular; the help text under the textarea says so. `PrintPromptOrder` / `PrintFoundationOrder` DG Reference guard (`"Reference  mein kuch naya likhna lazmi hai!"`) is unchanged.
- Form persistence: `Program.cs` registers in-memory distributed cache + ASP.NET session (`AddDistributedMemoryCache`, `AddSession` 8h idle timeout, `UseSession`) - still the single existing web login/cookie auth. Session key `PSIssue.Printing.State.{username}` stores JSON `PSIssuePrintingState` (IssueId, SignatureId, BpsId, AddressOption, DgRefer, StampOption, SouvenirOption, Joborder, JoborderSouv, Salient, DeliveryDate, DeliveryChecked). All 9 print POST actions (`PrintDistribution`, `PrintPromptOrder`, `PrintFoundationOrder`, `PrintNspcOrder`, `PrintDgCircular`, `PrintDgQty`, `PrintTags`, `PrintInvoices`, `PrintOfficerAddress`) call `RememberPrintingState(model)` before validation, so direct print views and `TempData["Warning"]` redirects both preserve the submitted values. `BuildPrintingModel()` rehydrates them on GET `/PSIssue/Printing`; a fresh browser session starts with the legacy defaults. When a restored Issue No has `FileType` 1 or 3, the souvenir inputs are rendered disabled server-side (`PSIssuePrintingViewModel.SouvenirEnabled`) as well as by the existing JS FileType toggle; unchecked delivery keeps the date input disabled and restored to the default date.
- The 9 print views used by the Printing form (`PrintSupply`, `PrintPromptOrder`, `PrintFoundationOrder`, `PrintNspcOrder`, `PrintDgCircular`, `PrintDgQty`, `PrintTags`, `PrintIssueInvoice`, `PrintOfficerAddress`) now have a `Back to Printing` link to `/PSIssue/Printing` in the no-print toolbar beside Close / Print. Browser Back also returns to the restored form.
- Limitation: saved form state is in server memory (`AddDistributedMemoryCache`), so it survives print/back navigation and warning redirects but not an application restart; it is scoped per logged-in username in the current browser session.

Verification:
- New E2E `e2e_printing.ps1`: **43/43 PASS** (re-run after the stamp-quantity correction) - fresh form defaults; `IssueFile` autofill for 973 (date 05/02/2026, Rs.30/-, `50,000 (Fifty Thousand Only)` - explicitly not the FOC `5,000` - template printers), 1988 (date 27/12/2026, Rs.100/-, `100,000 (One Lac Only)`), 971 (date 28/01/2026, Rs.30 fallback, `50,000 (Fifty Thousand Only)`, PSPC printers), 942 (FileType 2 souvenir, date, `StampQty = 0` -> template quantity), 1 and 999999 (legacy template); full field round-trip after `PrintNspcOrder` 896 (issue/signature/BPS/address option/DG ref/stamp & souvenir options/job orders/delivery checked + date/custom salient, souvenir enabled for FileType 2); warning redirect on default DG Reference keeps all fields and server-disables souvenir inputs for FileType 1; DG Circular / DG Qty reject the unchanged DB-autofilled salient (including 1988's autofilled text, which is below the legacy 595 threshold, via `IsUnchangedIssueSalient`) and keep fields, while an edited autofilled salient prints 3 DG Circular pages; DB-autofilled salient persisted after `PrintOfficerAddress` 1988; unchecked delivery restored disabled with default date; Back link present on all 9 print views (Supply 971, Prompt/Foundation 973, Nspc 896, DgCircular 973, DgQty 971, Tags 971, Invoices 971, OfficerAddress 1988); a new login session starts fresh.
- Existing E2E `e2e_issue.ps1`: **137/137 PASS**; `e2e_admin.ps1`: **120/120 PASS**; final build 0 errors. DB restored clean: IssueMaleList 38 (IDENT 26), SinglMaleList 4 (IDENT 2), InvoiceRegister 20 (IDENT 5021), PendingInvoice 20 (IDENT 5021), PhilatelicSupply 248 (IDENT 17345), UsersInfo 5 (IDENT 1006, no test users), port 5099 free.

## Pending

- None for code: all spec 05 items and all WinForms modules are ported (plus the section 9 Issue Printing autofill / persistence enhancement). Remaining deployment tasks: apply the manual §7.6.2 blocks of `Docs/ps-branch/schema-patches.sql` to the target database (3a-3e) on a backup, then smoke-test per the merge plan Phase 7.
