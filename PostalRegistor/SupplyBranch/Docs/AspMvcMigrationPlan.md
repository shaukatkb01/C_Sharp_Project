# SupplyBranch — ASP.NET MVC Migration Plan

## 1. Seedha jawab

**Haan, main kar sakta hoon** — lekin ye "WinForms ko button dabaa kar MVC bana dena" nahi hai.
Ye ek **web rewrite** hoga:

- Database (27 tables, 7 views) aur business rules **reuse** ho sakte hain.
- 32 WinForms screens ko **Controllers + Razor Views** me dobara banana hoga.
- 20 RDLC reports ka masla alag hai — ye Windows-only technology hai.

Is liye pehle ye decide karna zaroori hai ke **ASP.NET MVC 5 (.NET Framework 4.8)** chahiye ya
**ASP.NET Core MVC 8 (.NET 8)**.

---

## 2. Current project ka size

| Item | Count |
|---|---|
| WinForms forms | 32 |
| Designer files | 31 |
| DAL classes | 12 |
| Database tables | 27 |
| Views | 7 |
| RDLC reports | 20 |
| Target framework | .NET Framework 4.8 |
| Database | LocalDB `(localdb)\MSSQLLocalDB`, `SupplyDB` |
| Reports | Microsoft ReportViewer (RDLC) |
| Login | `UsersInfo` table, password **plain text** |
| Permissions | `SystemModules` + `UserModuleAccess` |

---

## 3. Do possible raaste

### Option A — ASP.NET MVC 5 (.NET Framework 4.8)

| Cheez | Detail |
|---|---|
| Framework | ASP.NET MVC 5, .NET Framework 4.8 |
| Purana DAL | **Direct reuse** ho sakta hai (project reference) |
| RDLC reports | ReportViewer ko WebForms page / iframe me host kar ke **almost same** reports chal sakte hain |
| Hosting | Sirf Windows / IIS |
| Speed | Sab se tez — kam rewrite |
| Risk | Kam |
| Future | Legacy; Microsoft ki nayi support limited |
| Estimate | **4–6 hafte** (full), **2–3 hafte** (MVP) |

### Option B — ASP.NET Core MVC 8 (.NET 8)

| Cheez | Detail |
|---|---|
| Framework | ASP.NET Core MVC 8 |
| Purana DAL | Port karna hoga (Dapper ya EF Core) |
| RDLC reports | **Direct support nahi** — reports dobara banane honge (FastReport / QuestPDF / HTML+PDF) |
| Hosting | Windows, Linux, Docker, cloud — sab |
| Speed | Zyada kaam, lekin modern |
| Risk | Medium (reports sab se bara risk) |
| Future | Best long-term choice |
| Estimate | **6–9 hafte** (full), **3–4 hafte** (MVP) |

### Meri recommendation

- Agar **reports bilkul same** chahiye aur app sirf office LAN/Windows par chalegi → **Option A (MVC 5)**.
- Agar long-term, cloud, mobile-friendly aur modern UI chahiye → **Option B (Core 8)**.
- Sab se safe approach: **Phase 1 MVC 5** me karo (DAL + reports reuse), baad me Core par shift kar sakte hain.

---

## 4. Target architecture (Option B — Core MVC)

```
SupplyBranch.Web/            (ASP.NET Core MVC)
  Controllers/
  Views/
  ViewModels/
  wwwroot/                  (CSS, JS, Bootstrap 5, theme)
  Program.cs
  appsettings.json

SupplyBranch.Core/           (Entities, interfaces, business rules)
  Entities/
  Interfaces/
  Services/
  Validation/

SupplyBranch.Infrastructure/ (Dapper/EF Core, repositories)
  Data/
  Repositories/
  Migrations/ or SQL scripts

SupplyBranch.Tests/          (Unit + integration tests)
```

Option A me purana `SupplyBranch` DAL project hi reference ho jayega, is liye alag
Infrastructure project ki zaroorat nahi.

---

## 5. WinForms → MVC mapping

| WinForms Form | MVC Controller / Views |
|---|---|
| `frmLogin` | `AccountController` → `Login` |
| `frmMain` | `_Layout.cshtml` + sidebar/header partials |
| `frmDashBoard` | `DashboardController` → `Index` |
| `frmOfficeZone` | `OfficeZoneController` (CRUD) |
| `frmOffice` | `OfficeController` (CRUD) |
| `frmStampCategory` | `StampCategoryController` (CRUD) |
| `frmDenomination` | `DenominationController` (CRUD) |
| `frmUnitConversionMaster` | `UnitConversionController` (CRUD) |
| `frmUserManagement` / `frmAddUser` / `frmEditUser` | `UsersController` + `PermissionsController` |
| `frmModuleManagement` | `ModulesController` |
| `frmStatus` | `StatusController` |
| `frmStockIn` | `StockInController` |
| `frmStockBalance` | `StockBalanceController` |
| `frmStockAdjustment` | `StockAdjustmentController` |
| `frmIndent` | `IndentController` → `Entry` |
| `frmIndentSearch` | `IndentController` → `Correction` |
| `frmSupplySearch` | `SupplyController` → `Search` |
| `frmDraftSupply` | `SupplyController` → `Draft` |
| `frmSupply` | `SupplyController` → `Details/Edit` |
| `frmSaleReturn` | `SaleReturnController` → `Index/Entry/List` |
| `frmReport` / `frmDemandPrint` | `ReportsController` |
| `frmReportPreview` | `ReportsController` → `Preview/Pdf` |
| `frmChangePassword` / `frmAdminChangePassword` | `AccountController` → `ChangePassword` |
| `frmUserGuide` / `frmKeyboardShortcuts` / `frmAbout` | `HelpController` |
| Backup / Restore | `AdminController` (admin-only) |

---

## 6. Phase-wise plan

### Phase 0 — Discovery + Database (2–3 din)
- Existing DB ka script nikaalna (schema + seed).
- `SupplyDB_Web` naam se alag development DB.
- LocalDB se SQL Server Express / Standard par shift.
- Purane plain-text passwords ka migration plan.

### Phase 1 — Solution skeleton + Login (3–4 din)
- MVC project, layers, DI, config, logging.
- Cookie authentication + claims.
- `SystemModules` / `UserModuleAccess` based permission policies.
- Layout, sidebar, header, light/dark theme.
- Dashboard ka basic version.

### Phase 2 — Masters (5–7 din)
- Office Zone, Office, Stamp Category, Denomination, Unit Conversion, Status.
- Users + permissions + module management.
- Server-side validation + duplicate checks.

### Phase 3 — Stock (5–7 din)
- Stock In, Stock Balance, Stock Adjustment.
- Unit conversion (Box/Packet/Sheet/Stamp) wohi logic.
- Transactions aur concurrency locks.

### Phase 4 — Indent + Supply (7–10 din)
- Indent entry/correction.
- Supply search, draft supply, supply details.
- Financial year logic.
- Permissions + audit trail.

### Phase 5 — Sale Return (3–5 din)
- Entry, draft, post, stock IN.
- Manual return number + duplicate validation.
- Stock lines derivation + transaction safety.

### Phase 6 — Reports (7–10 din Core / 2–3 din MVC 5)
- MVC 5: existing RDLC + ReportViewer reuse.
- Core: 20 reports ko FastReport / QuestPDF / HTML+PDF me dobara banana.
- Print/PDF/Excel export.

### Phase 7 — Dashboard, tasks, admin (3–5 din)
- Dashboard quick actions + permission filtering.
- Tasks, backup/restore (admin-only), help pages.

### Phase 8 — Testing + deployment (5–7 din)
- Module-wise testing, permission testing.
- Data migration dry run.
- IIS / hosting setup, HTTPS, backups.
- User training guide.

**Total estimate**
- MVC 5 full: **4–6 hafte**
- Core 8 full: **6–9 hafte**
- MVP (Login + Masters + Stock + Indent/Supply + Sale Return + 5 reports): **2–4 hafte**

---

## 7. Bade risks / dhyan dene wali cheezein

1. **RDLC reports** — ASP.NET Core me ReportViewer nahi chalta. Ye sab se bara decision point hai.
2. **Plain-text passwords** — web par aise nahi chal sakte. Hashing + migration zaroori.
3. **LocalDB** — web hosting ke liye theek nahi; SQL Server Express/Standard chahiye.
4. **Concurrency** — web par ek waqt me kai users; stock update transactions/row locks zaroori.
5. **Printing** — WinForms direct printer; web me browser print ya PDF.
6. **Backup/Restore** — web se raw `BACKUP/RESTORE DATABASE` dena risky; admin-only + confirmation.
7. **File paths** — reports, backups, attachments configurable storage par.
8. **Keyboard shortcuts / modal dialogs** — web UX alag hoga; 1:1 copy nahi.
9. **Auto-update/installer** — web app me is ki zaroorat nahi.

---

## 8. Kya reuse hoga, kya naya banega

### Reuse
- Database schema, tables, views.
- Business rules, validation, financial year logic.
- Module/permission model.
- SQL queries (Dapper ke zariye).
- RDLC report layouts (MVC 5 me direct; Core me reference ke liye).

### Naya banana hoga
- Razor views / HTML UI.
- Controllers, ViewModels.
- Authentication/authorization (cookie + claims).
- Password hashing + migration.
- Reports engine (agar Core chuna).
- Responsive layout, light/dark theme.

---

## 9. Project location (proposed)

Purana project bilkul untouched rahega:

```
D:\C_Sharp_Project\PostalRegistor\SupplyBranch          (existing WinForms)
D:\C_Sharp_Project\PostalRegistor\SupplyBranch.Mvc      (Option A - MVC 5)
D:\C_Sharp_Project\PostalRegistor\SupplyBranch.Web      (Option B - Core 8)
```

Development DB:
```
SupplyDB_Web   (copy of SupplyDB)
```

---

## 10. Approval ke liye zaroori decisions

1. **MVC version:** MVC 5 (.NET Framework 4.8) ya ASP.NET Core MVC 8?
2. **Reports:** purane RDLC same chahiye, ya naye PDF/HTML reports banane hain?
3. **Database:** SQL Server Express chalega? (LocalDB web ke liye nahi)
4. **Hosting:** sirf office LAN / Windows IIS, ya cloud bhi?
5. **Scope:** full 1:1 port ya pehle MVP?
6. **UI:** Bootstrap 5 (free) theek hai?
7. **Login:** purane users/passwords migrate karne hain ya fresh users banane hain?
8. **Folder name:** `SupplyBranch.Web` ya `SupplyBranch.Mvc`?

---

## 11. Pehla step (approval ke baad)

Main pehle ek **vertical slice** banaunga:

1. Solution + project structure.
2. Database script + `SupplyDB_Web`.
3. Login + permission-based layout.
4. Dashboard.
5. Ek master module (Office Zone) ka complete CRUD.

Is ke baad aap dekh kar bata sakte hain ke UI/UX direction theek hai ya nahi; phir baqi modules
usi pattern par banenge.
