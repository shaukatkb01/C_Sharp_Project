# Postal Stamp Branch - MVC Merge Plan

## Status

- Phase: Phase 4 core modules complete; Phase 5 reporting/print views complete; Phase 6 validation done via automated E2E; Phase 7 deployment (manual DB patches + smoke tests) pending
- Implementation: Nav shell + File Index, Comm Details, Philatelic Supply/Stationery, Invoice Work, Issue Printing Work, Address Book, Items, Administration (UserRoles, Register) and Reports index implemented and verified
- Target application: `D:\C_Sharp_Project\SupplyBranchWeb\SupplyBranchWeb`
- Source Windows Forms application: `D:\C_Sharp_Project\PostalStampBranch\FileIndex`
- Database: Existing web application's `SupplyDB` database (LocalDB connection string in `appsettings.json`)
- Separate Postal Stamp web prototype: `D:\C_Sharp_Project\PostalStampBranchWebApplication` is not the target and will not be used as a second application

## Implementation Progress

- Existing SupplyDB was confirmed as the target database; `POSTALSTAMP` module seeded at startup and all PS actions gated by `Can("POSTALSTAMP")`.
- Nav shell: one "PS Branch" mega-menu dropdown grouped like the WinForms sidebar (`Services/NavCatalog.cs`, `Views/Shared/_Layout.cshtml`).
- Schema patches applied idempotently at startup (`Docs/ps-branch/schema-patches.sql`): `dbo.StampImage` table; `dbo.Design.DesignRemark` widened to `nvarchar(1000)`. The spec 05 §7.6.2 blocks (3a `DispatchType` identity rebuild, 3b `SignatureAuthority` dedupe + PK, 3d `ToDoList` PK/defaults, 3e `UserModuleAccess.UpdatedDate` default) are in the same script as guarded idempotent blocks but are **not auto-run** - apply manually at deployment.
- **File Index** group (`PSFileController`): View/Add/Correction/Search/Print - done & verified.
- **Comm Details** group (`PSCommController`): Entry, Correction, Search, Print, image upload/serve - done & verified (E2E 33/33).
- **Philatelic Supply / Stationery** group (`PSPhilatelicController`): Supply, SupplyDetail, Stationery Items/Issue/Transactions, print views - done & verified (E2E 45/45).
- **Invoice Work** group (`PSInvoiceController`): Entry, Correction, Acknowledge, Print (single/register), Pending reminder - done & verified (E2E 63/63).
- **Issue Printing Work** group (`PSIssueController`): Distribution (admin-only, transactional invoice generation), Printing (orders, DG circular/qty, tags, invoices, officer address), MailList, SingleMail and WNS02 forms + 12 browser print views - done & verified (E2E 137/137). Post-merge enhancement: Salient Features auto-filled from SupplyDB issue data, form fields persisted in session across print/back and warning redirects, and Back to Printing links on all 9 print views - `e2e_printing.ps1` 43/43 PASS (see `Docs/ps-branch/00-progress.md` section 9).
- **Address Book** (`PSAddressController`): Address Book (`/PSAddress`), Dispatch Type (`/PSAddress/DispatchType`), Signature Authority (`/PSAddress/Signature`) - done & verified; legacy tables preserved as-is (non-identity `DispatchType` IDs allocated transactionally; duplicate `SignatureAuthority` rows handled with `DISTINCT` + `RTRIM`).
- **Items** (`PSItemsController`): `/PSItems` launcher linking to Signature Authority and Dispatch Type - done & verified.
- **Administration** (`PSAdminController`, admin-only): Allow User (Roles) `UserRoles` with per-role remove and protected Admin role; Register User using `UserDAL.AddUser` (hashed passwords, legacy role optional) - done & verified.
- **Reports index** (`PSReportsController`): `/PSReports` landing page linking to existing PS print/search entry points - done & verified.
- Spec 05 E2E (`e2e_admin.ps1`): **120/120 PASS** (access gates, Address/DispatchType/Signature CRUD + validation, Items, Reports, existing Home tasks unchanged, UserRoles, Register, permission removal); DB restored to clean state.
- Progress details and per-module decisions: `Docs/ps-branch/00-progress.md`.
- Full module migration is code-complete; all WinForms sub-options are ported and verified. Remaining: deployment-time manual schema patches (spec 05 §7.6.2) and Phase 7 smoke tests.

## Objective

Postal Stamp Branch ka WinForms UI aur business logic existing Supply Branch MVC web project mein convert aur integrate karna hai.

The result must preserve:

1. Existing web login.
2. Existing web dashboard.
3. Existing web navbar/top navigation.
4. Existing web task feature.
5. Existing web permissions and module-access system.
6. Existing `SupplyDB` connection string.
7. Existing web deployment and layout.

No separate login or dashboard will be created for Postal Stamp Branch.

## Existing Web Project

- Framework: ASP.NET Core MVC, .NET 10
- Authentication: ASP.NET Core cookie authentication
- Database access: ADO.NET through `DBHelper` and scoped DAL classes
- Database configuration: `ConnectionStrings:DefaultConnection`
- Current database: `SupplyDB`
- Primary layout: `Views/Shared/_Layout.cshtml`
- Navigation catalog: `Services/NavCatalog.cs`
- Permission catalog: `Services/PermissionService.cs` and `ModuleDAL.cs`
- Task feature: `HomeController` and dashboard view

### Authentication baseline

The existing login is in `AccountController.Login` and uses the `UsersInfo` table. It creates claims for:

- User ID
- User name
- Full name

Postal Stamp user identity must use this existing identity. A second WinForms-style login must not be added.

### Navigation baseline

Postal Stamp modules must be added to `NavCatalog.Sections` and rendered through the existing `_Layout.cshtml`. Visibility must use `PermissionService.Can(...)` and existing `SystemModules`/`UserModuleAccess` records.

## Postal Stamp Windows Forms Source

The source project is a .NET 8 Windows Forms application.

### Main source areas

- `Main.cs`: primary shell, backup, navigation and desktop dashboard integration
- `Login.cs`: old login workflow; not reused as the web login
- `DashBoard.cs` and `frmDashboard.cs`: legacy dashboard UI
- `Address.cs`, `AddressOption.cs`, `DistributionList.cs`, `distribution2.cs`: address/distribution workflows
- `AddFileNo.cs`, `searchFile.cs`, `SearchComm.cs`, `FileCorrection.cs`: file and correspondence index workflows
- `AddItems.cs`, `AddStationeryItems.cs`, `StationeryTransactionscs.cs`: item and stationery workflows
- `InvoiceEntrycs.cs`, `InvoiceCorection.cs`, `InvoiceAcknowlodge.cs`, `PendingInvoice.cs`, `InvoicePrint.cs`: invoice workflows
- `IssueCorrection.cs`, `IssueMaillist.cs`, `IssuePrinting.cs`, `SingleMaillist.cs`: issue and mailing workflows
- `PhilatelicSupply.cs`, `PhilatelicSupplyDetail.cs`: philatelic supply workflows
- `Registor.cs`, `UserRoles.cs`: old user/role administration
- `StockManager.cs`: stock workflows
- `WNS02.cs`: special WNS-02 workflow
- `TaskHelper.cs`, `ToDoListForm_Inline.cs`: task UI, while task data must use the existing web dashboard task implementation
- `Reports/*.rdlc`: desktop report definitions
- `Db.cs`: old `App.config` database access wrapper
- `GlobalData.cs`: global desktop user state

### Desktop-only dependencies

The following WinForms dependencies must not be copied into ASP.NET MVC:

- `System.Windows.Forms`
- `MessageBox`
- `OpenFileDialog`/`SaveFileDialog`
- `ReportViewerCore.WinForms`
- Designer form state
- `Application.DoEvents`
- MDI child forms
- Desktop global singleton state
- Direct local printer and physical Windows dialog assumptions

## Database Consolidation Decision

No second Postal Stamp connection string will be used.

All Postal Stamp MVC modules will use the existing web application's `ConnectionStrings:DefaultConnection`, therefore `SupplyDB`.

A migration must bring required data, tables, views and procedures from the current PSDB database into `SupplyDB`. The migration must be database/schema-aware and cannot overwrite existing tables or data.

### Current source database

The WinForms project currently declares the PSDB LocalDB connection in `PostalStampBranch/FileIndex/App.config`.

### Existing web database

The web project uses `SupplyDB` from `appsettings.json` through `DBHelper.Configure`.

Before implementation:

1. Back up `SupplyDB`.
2. Back up PSDB.
3. Capture a PSDB schema inventory.
4. Identify tables already shared with `SupplyDB`.
5. Identify naming collisions.
6. Identify duplicate keys and users.
7. Identify foreign keys and identity seed requirements.
8. Define prefixed names for Postal Stamp tables if needed.
9. Verify whether PSDB data should be copied or converted.

## Authentication and User Mapping

Postal Stamp has legacy tables `UsersInfo` and `UserRoles`, but the web project already uses `UsersInfo` and `UserModuleAccess`.

The implementation must reuse existing web users rather than adding a second login table.

Mapping requirements:

- Match existing and PSDB users by normalized username first.
- Preserve existing web users if names collide.
- Map postal roles to existing web module codes or new module codes.
- Do not store plain-text passwords.
- Do not migrate legacy passwords unchanged.
- Existing web password migration behavior must remain authoritative.
- Admin behavior should remain based on the existing web permission implementation.

## Module Integration Map

Postal Stamp modules should be exposed in the existing navbar and dashboard as separate named module groups.

Suggested MVC areas/controllers:

- `PostalStamp/FileIndex`
- `PostalStamp/Address`
- `PostalStamp/Distribution`
- `PostalStamp/Invoice`
- `PostalStamp/Issue`
- `PostalStamp/PhilatelicSupply`
- `PostalStamp/Stationery`
- `PostalStamp/Reports`
- `PostalStamp/UserRoles`

Names can be changed after a module-by-module confirmation, but the implementation must use the existing web layout and permission pattern.

## MVC Conversion Rules

Each WinForms form must be converted as follows:

| WinForms concept | MVC equivalent |
|---|---|
| Form | Controller action plus Razor view |
| TextBox | Razor `<input>` |
| ComboBox | Razor `<select>` |
| DataGridView | HTML table or server-side grid |
| Button click | POST/GET controller action |
| MessageBox | ViewModel validation or TempData toast |
| Form constructor/load | `OnGet` equivalent or controller action |
| Form fields | ViewModel |
| Code-behind | Controller/service/DAL |
| GlobalData | authenticated claims/current-user service |
| WinForms report viewer | MVC report HTML/PDF/print view |
| Local DB access | `DBHelper` and DAL classes |

## Implementation Phases

### Phase 1 - Database audit and migration plan

- Inventory PSDB and SupplyDB schemas.
- Produce table/column/key collision report.
- Add backup and rollback scripts.
- Define user and module mapping.
- Do not change application code in this phase.

### Phase 2 - Database migration

- Restore/attach PSDB data only after backup.
- Add Postal Stamp tables/views/procedures to SupplyDB.
- Resolve naming collisions.
- Seed module codes.
- Map existing and postal users.
- Validate row counts and relationships.
- Run read-only verification queries.

### Phase 3 - MVC foundation

- Add Postal Stamp controllers, view models and DAL classes.
- Register services in `Program.cs` if required.
- Use `DBHelper` and existing `SupplyDB` connection only.
- Reuse existing base controller/authentication/permission behavior.
- Add Postal Stamp module codes to `NavCatalog`.

### Phase 4 - Core modules

Status: **complete** - all modules below ported to MVC and verified by E2E runs (see `Docs/ps-branch/00-progress.md`; E2E totals: Comm 33/33, Philatelic 45/45, Invoice 63/63, Issue 137/137, Issue Printing autofill/persistence 43/43, Address/Admin/Items/Reports 120/120).

Convert and verify modules in priority order:

1. Dashboard integration
2. Address and distribution
3. File index/search/correction
4. Invoice entry/search/print
5. Issue, mailing and printing
6. Philatelic supply
7. Stationery transactions
8. Legacy task/workflow integration
9. Reports
10. Legacy role administration

### Phase 5 - Reporting and print workflows

- Replace WinForms-only report viewer dependencies with web-compatible reports.
- Recreate RDLC business data through server-side datasets/models.
- Preserve print layout and fields.
- Browser print/PDF output must be tested.
- Printing-only features must not depend on the web server's local printer.

### Phase 6 - Validation

- Build the web project.
- Run targeted MVC tests if test infrastructure is available.
- Run migration rollback test.
- Run login, authorization and module visibility tests.
- Run CRUD/create/edit/delete tests.
- Run search/filter/pagination tests.
- Run report generation tests.
- Run browser testing for desktop/mobile responsiveness.
- Run data comparison between source and migrated database.

### Phase 7 - Deployment

- Backup production SupplyDB.
- Deploy database changes before application deployment.
- Deploy web application.
- Smoke-test login and dashboard.
- Smoke-test at least one read and one write for every module.
- Monitor logs and database errors.
- Retain rollback scripts and previous deployment package.

## Required Safeguards

- Use parameterized SQL; never concatenate user input.
- Use anti-forgery tokens on POST actions.
- Apply authorization and module checks to every controller action.
- Avoid exposing raw SQL errors to users.
- Use server-side validation and CSRF protection.
- Add logging but never log passwords or connection strings.
- Use transactions for multi-table writes.
- Use row counts and concurrency checks for updates/deletes.
- Preserve existing web behavior unless a documented change is required.
- Do not modify or delete source WinForms code during conversion; retain it until acceptance.

## Current Risks

1. PSDB schema is still not inventoried against SupplyDB.
2. Legacy users and web users may overlap or conflict.
3. The WinForms app contains many direct SQL and UI-dependent workflows.
4. RDLC reports depend on WinForms ReportViewer and may require web-compatible rendering.
5. Desktop print/dialog behavior cannot be transferred unchanged.
6. Existing `ToDoList` table and web task implementation may already satisfy task requirements.
7. Table/data names may conflict between PSDB and SupplyDB.
8. Desktop backup code is Azure SQL incompatible and must not be reused literally.

## Acceptance Criteria

- User logs in only through the existing web login.
- Postal Stamp modules appear in existing navbar sections and are permission-controlled.
- Dashboard remains the existing web dashboard, with Postal Stamp links or widgets if approved.
- Existing task functionality remains intact.
- Postal Stamp data is stored in and read from `SupplyDB` through `ConnectionStrings:DefaultConnection`.
- No second Postal Stamp database connection is required.
- WinForms-only classes and controls are not referenced by the MVC project.
- Key workflows create, search, update and report data correctly.
- Existing Supply Branch modules continue to work after the merge.
- Database migration is repeatable and rollback-safe.
- No secrets or production connection strings are committed to source control.

## Next Action After Approval

The first implementation step will be a read-only PSDB and SupplyDB schema comparison, followed by a detailed table mapping and migration script. No application or database change is to be made until this inventory is complete.
