# 02 - Issue Printing Work (PS Branch) - WinForms to ASP.NET Core MVC Spec

Implementation spec for converting the WinForms **Issue Printing Work** group to ASP.NET Core MVC (.NET 10, ADO.NET `DBHelper`, cookie auth, existing permissions, target DB `SupplyDB`).

| WinForms form | Source file | NavCatalog entry (already wired) | Target MVC route |
|---|---|---|---|
| Distribution List | `DistributionList.cs` + `.Designer.cs` | `PSIssue / Distribution` - "Add Supply Distribution" | `GET/POST /PSIssue/Distribution` |
| Issue Printing Work (9 print buttons) | `IssuePrinting.cs` + `.Designer.cs` | `PSIssue / Printing` - "Issue Printing Work" | `GET /PSIssue/Printing` + `POST` print actions |
| Issue Mail List | `IssueMaillist.cs` + `.Designer.cs` | `PSIssue / MailList` - "Issue Mail List" | `GET/POST /PSIssue/MailList` + `POST /PSIssue/MailListPrint` |
| Single Mail List | `SingleMaillist.cs` + `.Designer.cs` | `PSIssue / SingleMail` - "Single Mail List" | `GET/POST /PSIssue/SingleMail` + `POST /PSIssue/SingleMailPrint` |
| WNS02 Form | `WNS02.cs` + `.Designer.cs` | `PSIssue / Wns02` - "WNS02 Form" | `GET/POST /PSIssue/Wns02` |

- Module code for all five: **`POSTALSTAMP`** (`Services/NavCatalog.cs` lines 91-95, group "Issue Printing Work").
- Shared helpers used by these forms: `frmReportView.cs` (`LoadReport`), `FileIndex\FormLoadingData.cs` (`FillIssueNumbers`, `SignatureAuthority`), `FileIndex\AddressOption.cs` (dialog), `ThemeManager.ApplyTheme` (cosmetic, drop in web).
- Reports: 12 RDLC files in `FileIndex\Report\` - `rptSupply`, `rptPromtPPO`, `rptFoundtionPO`, `rptNSPCPrintOrder`, `rptDGCircular`, `rptDGQty`, `rptTag`, `rptIssueInvoice`, `rptOfficerAddress`, `rptIssueMailList`, `rptSingleMailList`, `rptWNS02` (§6).
- `distribution2.cs` is an empty, unreferenced shell (no logic; duplicate designer labels only). Do **not** port it (§5.8).
- Source behaviour was read from every listed `.cs` / `.Designer.cs` / `.rdlc`. PSDB was inspected live on `(localdb)\MSSQLLocalDB`. The live Azure `SupplyDB` was **not reachable from the analysis machine** (firewall); the target schema below comes from `Docs/ps-branch` schema dump (`supplydb_schema.txt`, `max_length` is **bytes**, so `nvarchar` 510 = 255 chars) and the sibling specs (especially `04-invoice.md` §1.2, `03-philatelic-stationery.md` §6). Anything marked **[verify]** must be confirmed against live `SupplyDB` before coding/tests.
- No WinForms source is modified by this spec.

---

## 0. Shared context

### 0.1 Navigation in WinForms

`Main.cs` sidebar button **"Issue Printing Work"** (`btn_Issue_Click`, lines 528-616) creates the five forms offscreen with `Opacity = 0`, calls `Show()` then `Hide()` (so each `Load` event fires once), then binds them to tabs:

| Tab | Form | Tab caption (`Main.cs` lines 588-592) |
|---|---|---|
| `tab_1` | `DistributionList` | `[+] Add Supply Distribution` |
| `tab_2` | `IssuePrinting` | `[??] Issue Printing Work` |
| `tab_3` | `IssueMaillist` | `[??] Issue MailList` |
| `tab_4` | `SingleMaillist` | `Single Mail List` |
| `tab_6` | `WNS02` | `[??] WNS02 Form` |

`tab_1` is selected after binding. Forms stay alive inside their tabs (Load fires once per session; tab switches do not reload). Some forms can also be opened standalone: `addDistributionListToolStripMenuItem_Click` (line 519) opens `ShowOrActivateForm<DistributionList>("DistributionList")`.

Every print button creates a **new non-modal** `frmReportView` window (`reportForm.Show()`), loads a DataTable + RDLC, and the user prints/saves from the ReportViewer toolbar. Closing the report window does not close the form. There is no cross-form event; the forms communicate only through the database (`DistributionList` inserts `PhilatelicSupply`/`InvoiceRegister`/`IssueMaleList`, which the `IssuePrinting` queries read; `IssueMaillist`/`SingleMaillist` read `IssueMaleList`/`SinglMaleList`).

### 0.2 Shared helpers

#### `frmReportView.LoadReport(DataTable dataSource, string dataSetName, string reportPath, List<ReportParameter>? parameters = null)` (`frmReportView.cs` lines 52-77)

```csharp
reportViewer1.Reset();
reportViewer1.LocalReport.ReportPath = reportPath;
ReportDataSource rds = new ReportDataSource(dataSetName, dataSource);
reportViewer1.LocalReport.DataSources.Clear();
reportViewer1.LocalReport.DataSources.Add(rds);
if (parameters != null && parameters.Count > 0)
    reportViewer1.LocalReport.SetParameters(parameters);
reportViewer1.RefreshReport();
// catch (Exception ex) { MessageBox.Show($"Error: {ex.Message}"); }
```

`frmReportView` ctor creates a `ReportViewer` (`Dock = Fill`). No `.rdlc` used here has filters, subreports or non-detail groups (checked across all 12). All filtering is done in the SQL that fills the `DataTable`; only `rptOfficerAddress` takes a parameter (`p_PrintType`). Web equivalent: Razor print view with browser print (§6.15).

#### `FormLoadingData.FillIssueNumbers(ComboBox cmb)` (`FormLoadingData.cs` lines 16-46)

Used by `IssuePrinting` (`cmb_Issue_No`) and `IssueMaillist` (`Cmb_IssueNo`); `SingleMaillist` loads its issue combo differently (§4.3).

```sql
SELECT
    F.Id AS FileId,
    C.IssueId,
    (C.IssueNo + ' - ' + F.FileSubject) AS IssueDetail
 FROM CommStamp C
 LEFT JOIN FileIndex F ON F.Id = C.FileNo
 ORDER BY C.IssueId DESC
```

- `DisplayMember = "IssueDetail"`, `ValueMember = "FileId"`, `DropDownWidth = 1000`, `SelectedIndex = -1`.
- **The selected value is `FileIndex.Id`, not `CommStamp.IssueId`.** All five forms bind/issue-filter on that `FileId` (the code variable is misleadingly named `issueId`). On insert, `MaleListFileId` / `IssueMaleList.MaleListFileId` / `SinglMaleList.MaleListFileId` receive `FileIndex.Id`.
- Error: `"Error loading Issues: " + ex.Message` (raw SQL error shown).

#### `FormLoadingData.SignatureAuthority(ComboBox cmb, ComboBox cmb2)` (`FormLoadingData.cs` lines 48-90)

Used only by `IssuePrinting` (`cmb_Signature`, `cmb_BPS`):

```sql
SELECT
    Id, SignatureAuthority
    FROM SignatureAuthority
    ORDER BY Id ASC
```

`DisplayMember = "SignatureAuthority"`, `ValueMember = "Id"`, `SelectedIndex = -1`.

```sql
SELECT
    BPSID, BPS
    FROM BPS
    WHERE BPSID >=17
    AND BPSID <=22
    ORDER BY BPSID ASC
```

`DisplayMember = "BPS"`, `ValueMember = "BPSID"`, `SelectedIndex = -1`. (The displayed text is the numeric `BPS` column, values 17..22 in PSDB sample data; not the `Remark`.) Both combos fail with `"Error loading Issues: " + ex.Message`.

#### `AddressOption` dialog (`AddressOption.cs` + `.Designer.cs`)

Modal dialog opened by "Print Officer address". Title label `"Select Address Type"`, group `"AddressType"`, three radios:

| Control | `Text` | `SelectedOption` when OK |
|---|---|---|
| `radio1` | `NameWithAddress` | `"WithNameAddress"` **(note difference from radio text)** |
| `radio2` | `OnlyAddress` | `"OnlyAddress"` |
| `radio3` | `Tag` | `"Tag"` |

`btnOK` (`Text = "Print"`): sets `SelectedOption` from checked radio and `DialogResult = OK`. If no radio is checked, `SelectedOption` remains `""` and the dialog still returns OK. Cancel (`DialogResult != OK`) makes the caller `return` without querying. Only `rptOfficerAddress` consumes the value (`p_PrintType`).

#### `ThemeManager.ApplyTheme(Control)`

Cosmetic only (all forms except `SingleMaillist` Designer call it on Load). Ignore in MVC; use the web layout.

#### Load-time snapshot fields

`IssuePrinting` captures two field lengths **once on Load** and compares against them on button clicks:

- `silnt = txt_salient.Text.Length` (default 12-line text, §2.3; with Windows `\r\n` line endings the default length is **595**).
- `Dgref = txt_DgRefer.Text.Length` (default text length **57**).

Because `IssuePrinting_Load` only runs its body `if (this.Visible)`, and `Main` calls `Show()` before `Hide()`, both snapshots are set in the normal flow. They never change afterwards, even if the user edits the boxes. Web: compare posted lengths against the same constants/default lengths (do not recompute from a prior request); normalise textarea line endings to `\r\n` before comparing the salient text.

### 0.3 CRITICAL: legacy lookups vs `SupplyDB` lookup tables

#### `SupplyType` - incompatible in `SupplyDB` (only `rptSupply` query is affected)

`IssuePrinting.btn_Distribution` joins `LEFT JOIN SupplyType S ON S.Id = PS.SupplyType` and filters/labels with `S.Id`, `S.SupplyType`, `WHERE ... S.Id IN (1,2)`.

- Source `PSDB.dbo.SupplyType`: `ID tinyint, SupplyType nvarchar(50), Remark nvarchar(50)`; rows `1 Issued-receive`, `2 Issued-Supply`, `3 Receive`, `4 Supply`.
- Target `SupplyDB.dbo.SupplyType` belongs to the **Supply Branch** module: `SupplyTypeID int IDENTITY, SupplyTypeCode, SupplyTypeName, IsActive` - it has **no `Id`/`SupplyType` columns** and different meanings. The legacy query **fails on SupplyDB** (`Invalid column name 'Id'`).
- **Do not join `dbo.SupplyType`.** `Helpers/PostalStampLegacy.cs` already centralises the PS lookup: `SupplyTypeOptions` (1 Issued-receive, 2 Issued-Supply, 3 Receive, 4 Supply), `SupplyTypeSql` (`CASE {0} WHEN 1 ...`) and `SupplyTypeName(int?)`. The rewritten report SQL must derive `S_Id` = `PS.SupplyType` and `SupplyType` text via `PostalStampLegacy.SupplyTypeSql` (or map in C# after query) and filter `PS.SupplyType IN (1,2)`.
- `PhilatelicSupply.SupplyType` numeric codes written by `DistributionList`: `2` for rows 1-20, 25, 26; `1` for rows 21-24 (§1.6). `InvoiceRegister.SupplyType` is hard-coded `2` (§1.6).
- For reference, target `SupplyType` IDs 1..4 collide numerically with legacy names (03 §6) - never display target names for these values.

#### `Status` - not joined by these forms, do not add it

`DistributionList.FillFileDropdown` filters `F.Status = 1` (legacy "Issued") as a literal. `SupplyDB.dbo.Status` is the Supply Branch status table (`StatusID, StatusName`) and must not be joined here. `PostalStampLegacy.Statuses` / `FileStatusSql` document the legacy meanings.

#### Lookups that are compatible (read-only here)

- `DispatchType`: `ID tinyint` (not identity), `DispatchType nvarchar(100)` (PSDB `nvarchar(50)`), `Remarks nvarchar(1000)` (PSDB `nvarchar(500)`). IDs 1..6 (`By Surface`, `By Air`, `By Hand`, `By Dispatch`, `ByAir/Surface`, `Others` per `04-invoice.md` §1.4; verify rows in SupplyDB).
- `SignatureAuthority`: `Id tinyint IDENTITY`, `SignatureAuthority nchar(200)` (PSDB `nchar(100)`), `Name nchar(200) NULL`, `Remark nchar(200) NULL`. `nchar` values are blank-padded - trim for display and for report parameters. PSDB 4 rows: 1 `Chief Controller of Stamps`, 2 `Deputy Controller of Stamps`, 3 `Accounts Officer`, 4 `A.S.S (Phil)`.
- `BPS`: `BPSID tinyint IDENTITY`, `BPS tinyint`, `Remark nvarchar(100)` (PSDB `nvarchar(50)`).
- `PhilitelicBuearu`: `Id int IDENTITY`, `Name nvarchar(1000)`, `PhilitelicBuearuName nvarchar(2000) NULL`, `Address nvarchar(max)`, `City nvarchar(510)` (510 bytes = 255 chars), `BPS tinyint`, `Remark nvarchar(2000)`. Its `Id` is the bureau/address key used in `PhilatelicSupply.Address`, `InvoiceRegister.PhiliticBureauName`, `IssueMaleList.Address`, `SinglMaleList.Address`. `PhilitelicBuearuName` is the display name; `Address` is the free-text postal address (used in the Officer Address report).
- `AcknowldeType`: `ID tinyint`, `AcknowledgeType nvarchar(100)`, `Remarks nvarchar(1000)`. Only relevant to `PendingInvoice.AcknowledgeStatus` (§7).

### 0.4 Target infrastructure to reuse

- `Program.cs` already registers `DBHelper` and the converted PS DALs as scoped (`PSFileDAL`, `PSCommDAL`, `PSPhilatelicDAL`); add `builder.Services.AddScoped<PSIssueDAL>();` beside them (after line 33). `POSTALSTAMP` is ensured by `ModuleDAL.EnsureModule("POSTALSTAMP", "Postal Stamp Branch", 80)` at startup; no schema change is required for this module (all tables already exist in SupplyDB, §7).
- Controller pattern (see `PSCommController`, `PSFileController`, `PSPhilatelicController`):
  - `public sealed class PSIssueController : BaseController` with `private const string ModuleCode = "POSTALSTAMP";`, ctor `(PermissionService permissions, PSIssueDAL dal)` calling `base(permissions)`.
  - Every GET and POST starts with `if (!Can(ModuleCode)) return AccessDenied();` (`BaseController.AccessDenied()` redirects to `Home/AccessDenied`). For the Distribution admin rule, also use `Permissions.IsAdmin` (§1.9).
  - Every POST has `[ValidateAntiForgeryToken]`; the form has `@Html.AntiForgeryToken()`.
  - POST/Redirect/Get: on success set `TempData["Success"] = ...` and `return RedirectToAction(...)`; on validation failure set `ModelState.AddModelError(string.Empty, ...)` or `TempData["Warning"]` and re-render (or redirect) per §8.6. Never expose raw `ex.Message` / SQL errors - log via `ILogger<PSIssueController>` and show a generic message.
  - Use `SqlParameter` with explicit `SqlDbType` (`TinyInt`, `SmallInt`, `Int`, `Date`, `Decimal`, `NVarChar`) for every value; never concatenate.
- `DBHelper` API: `ExecuteQuery(string, SqlParameter[]?)`, `ExecuteNonQuery`, `ExecuteScalar`, `ExecuteTransaction(Action<SqlConnection, SqlTransaction>)` / `ExecuteTransaction(Func<SqlConnection, SqlTransaction, bool>)` (`Helpers/DBHelper.cs` lines 75-131).
- Print views: no ReportViewer/RDLC package exists in `SupplyBranchWeb`. Sibling modules render reports as standalone Razor print views (`Layout = null`, inline CSS, `window.print()`), e.g. `Views/PSComm/SearchReport.cshtml`, `Views/PSPhilatelic/PrintSupplyDetail.cshtml`. Follow that pattern (§6.15). `Helpers/DocumentPrintFormat.cs` provides RDLC-style `Int`, `Decimal`, `Number("#,##0")`, `Denomination`, `ReportDate(dd-MM-yyyy)`, `ShortDate(dd-MM-yy)` helpers.
- `Services/NavCatalog.cs` entries already point to `PSIssue`/`Distribution`, `Printing`, `MailList`, `SingleMail`, `Wns02` - do not change the action names.

---

## 1. Add Supply Distribution - `DistributionList.cs`

### 1.1 Purpose and navigation

Single-screen data-entry form for allocating a commemorative-issue file to philatelic bureaus/offices (rows 1-26) and saving, in one transaction:

1. one `InvoiceRegister` + `PendingInvoice` per row **1-20** whose `text_i_TA` parses to an amount **> 0**;
2. one `IssueMaleList` row per selected row **1-20 except row 2**;
3. one `PhilatelicSupply` row per selected row **1-26** (with `InvoiceNo` FK only for rows **1-19** that got an invoice; `SupplyType = 2` for rows 1-20, 25, 26 and `1` for rows 21-24).

WinForms tab: `[+] Add Supply Distribution` (`Main.cs` line 588); also reachable from the menu item `addDistributionListToolStripMenuItem_Click`. Target: `GET/POST /PSIssue/Distribution` (`PSIssue / Distribution` in NavCatalog).

### 1.2 UI fields (`DistributionList.Designer.cs`)

Form: `ClientSize 1263 x 1060`, `Text` not set in Designer (form name `DistributionList`). `DoubleBuffered = true`, `WS_EX_COMPOSITED` (cosmetic).

**Header `panel1`** (`Dock = Top`, 1263 x 156):

| Control | Type | Text / label | Location | Size | State / notes |
|---|---|---|---|---|---|
| `label38` | Label | `DistributionList` | - | - | form title |
| `label34` | Label | `Select File No First` | 819, 3 | - | caption for `combFileNo` |
| `combFileNo` | ComboBox `DropDownList` | - | 1052, 3 | 167 x 33 | `Tag = "PhilName"`, `DropDownWidth = 1500`; `DropDownStyle = DropDownList`; initially no items; enabled for Admin, disabled for non-Admin |
| `groupBox2` | GroupBox | `Philatelic Price` | 38, 34 | 259 x 114 | contains 3 prices |
| `textFDCPrice` | TextBox `ReadOnly` | - | - | - | FDC price, formatted `"0.00"` |
| `textLeafletPrice` | TextBox `ReadOnly` | - | - | - | Leaflet price, formatted `"0.00"` |
| `textPostmarkPrice` | TextBox `ReadOnly` | - | - | - | Postmark price, formatted `"0.00"` |
| `groupBox1` | GroupBox | `Balance` | 814, 34 | 405 x 106 | contains 5 balances |
| `label41` | Label | `Stamp` | 16, 35 | - | caption for `text_Ba_St` |
| `label39` | Label | `FDC` | 98, 35 | - | caption for `text_Ba_FDC` |
| `label40` | Label | `Leaflet ` | 165, 35 | - | caption for `text_Ba_Leaflet` |
| `label37` | Label | `Postmark` | 238, 35 | - | caption for `text_Ba_PM` |
| `label42` | Label | `FDC(Can)` | 316, 35 | - | caption for `text_Ba_Fc` |
| `text_Ba_St` | TextBox `ReadOnly` | - | - | - | remaining Stamp = `sfcQty - tS` |
| `text_Ba_FDC` | TextBox `ReadOnly` | - | - | - | remaining FDC = `fQty - tF` |
| `text_Ba_Leaflet` | TextBox `ReadOnly` | - | - | - | remaining Leaflet = `lQty - tL` |
| `text_Ba_PM` | TextBox `ReadOnly` | - | - | - | remaining Postmark = `pmQty - tPM` |
| `text_Ba_Fc` | TextBox `ReadOnly` | - | - | - | `num_20_FDC.Value - tFC` (see §1.5) |
| `button1` | Button | `Save` | 428, 80 | 197 x 46 | **`Enabled = false`** in Designer; enabled on file selection (and load for Admin as above) |

**Body `panel2`** (`Dock = Fill`, 1263 x 904, `AutoScroll = true`):

Column captions: `label31` `Sr#` (3, 18); `label3` `Philitelic Buearu and Office Name` (38, 10); `label46` `Stamp` (462, 10); `label4` `Stamp` (572, 6); `label5` `FDC` (663, 6); `label6` `Leaflet` (724, 6); `label7` `Postmark` (804, 6); `label8` `FDC(Cancelled)` (884, 6); `label9` `Total Amount` (961, 6); `label10` `Dispatch Type` (1078, 6).

An **unused** ComboBox `comboBox2` (`Tag = "PhilControl"`, 1089, 64, disabled) exists in the Designer - ignore.

**Rows 1-26.** Every row is made of controls named `drop_{i}_Phil` (388 x 29), `drop_{i}_DisType` (132 x 29), five `NumericUpDown` (`num_{i}_Stamp`, `num_{i}_FDC`, `num_{i}_Leaflet`, `num_{i}_FDCCanccelled`, `num_{i}_Postmark`; width 111 x 29, `Minimum 0`, `Maximum 100000`, `DecimalPlaces 0`, default 0), the sr# label (`1`..`26`), a caption label at x=443 (`Supply Issue` / `Supply Receive`), and a result TextBox (`ReadOnly = true`, `Enabled = false`). Every control carries `Tag = "PhilControl"` except the result boxes for rows 1-19 and 25 which carry `Tag = "InvoiceControl"`.

| Row(s) | Caption label text (x=443) | `drop_i_Phil` (Designer) | `drop_i_DisType` (Designer) | NumericUpDowns enabled in Designer | Result TextBox (name, ReadOnly/Disabled) |
|---|---|---|---|---|---|
| 1-19 | `Supply Issue` (`label52` row 1 at y=204 ... `label47` row 20 at y=831) | all rows present, **`Enabled = false`** | rows 1-20 **enabled** | all five enabled | `text_i_TA`, RightAlign, `Tag = "InvoiceControl"` |
| 20 | `Supply Issue` (`label47`, y=831) | present, disabled | enabled | Stamp, FDC, Leaflet, FDCCancelled enabled; **Postmark disabled** | `text_20` (`Tag = "PhilControl"`) - *not* named `text_20_TA` |
| 21 | `Supply Receive` (`label51`, y=171) | present, disabled | **disabled** | all five **disabled** | `text_21` (`Tag = "PhilControl"`) |
| 22 | `Supply Receive` (`label50`, y=138) | present, disabled | **disabled** | all five **disabled** | `text_22` (`Tag = "PhilControl"`) |
| 23 | `Supply Receive` (`label49`, y=105) | present, disabled | **disabled** | all five **disabled** | `text_23` (`Tag = "PhilControl"`) |
| 24 | `Supply Receive` (`label70`, y=37) | present, disabled | **disabled** | **only `num_24_FDCCanccelled` enabled**; Stamp/FDC/Leaflet/Postmark disabled | `text_24_TA` (`Tag = "PhilControl"`) |
| 25 | `Supply Issue` (`label69`, y=864) | present, disabled | enabled | Stamp, FDC, Leaflet, FDCCancelled enabled; **Postmark disabled** | `text_25_TA`, `Tag = "InvoiceControl"` |
| 26 | `Supply Issue` (`label48`, y=72) | present, disabled | **absent** | Stamp, FDC, Postmark enabled; **Leaflet, FDCCancelled disabled** | `text_26` (`Tag = "PhilControl"`) |

Sr# labels: `1`..`20`, `label2` `21`, `label35` `22`, `label36` `23`, `label43` `24`, `label73` `25`, `label11` `26`.

> Because every `drop_i_Phil` is disabled in the Designer and `drop_i_DisType`/numerics for rows 21-24 are mostly disabled, in practice the user only chooses the file number, the Dispatch Types (rows 1-20, 25) and the quantities for rows 1-20/25/26 (with the columns noted disabled). All 26 rows are still **preselected programmatically** by `LoadAllDropdowns` and **all 26 are saved** (zero quantities included) because the Save loop only checks `drop_i_Phil.SelectedValue != null`. In the web version render all 26 rows with the same enabled/disabled matrix and the same captions (see §8.5); keep disabled inputs disabled (and also ignore/validate them server-side - never trust client-side `disabled`, since disabled fields are not posted).

### 1.3 Load, selection and dropdown behaviour

`DistributionList_Load`:

```csharp
ComboBoxHelper.SetLeftDropdown(combFileNo, 400);
ThemeManager.ApplyTheme(this);
FillFileDropdown();
if (GlobalData.UerRole != "Admin")
{
    combFileNo.Enabled = false;
    button1.Enabled = false;
}
combFileNo.EnableLeftDropdown();
AttachEventsToAllNumericControls(this);
LoadAllDropdowns();
```

- `ComboBoxHelper.SetLeftDropdown` / `EnableLeftDropdown` are visual (left-positioned dropdown); ignore.
- **Admin restriction (UI only in WinForms)**: non-Admin users get a disabled file combo and Save button. In the web app this must be enforced server-side (§1.9, §8.7 #1).

`AttachEventsToAllNumericControls(Control parent)` (recursive):

- every `ComboBox` gets `Enter += (s, e) => combo.DroppedDown = true;` (auto-open on focus); if its name starts with `drop_` it also gets `SelectedIndexChanged += (s, e) => UpdateRemainingStock();`
- every `NumericUpDown` gets `Enter += SelectOnEnter` (`nud.Select(0, nud.Text.Length)`); if `Tag == "StockControl"` **or** name starts with `num_`, it gets `ValueChanged += ...` which parses the row number from `num_{row}_{type}` and calls `CalculateRowTotal(rowNo)` then `UpdateRemainingStock()`.

#### `FillFileDropdown()` - file choices (verbatim SQL)

```sql
SELECT F.Id, F.FileNo, C.IssueNo,
       CONCAT(F.FileNo, ' - ', ISNULL(C.IssueNo, ''), ' - ', ISNULL(F.FileSubject, '')) AS Filedetail
       FROM FileIndex F
       INNER JOIN CommStamp C ON F.Id = C.FileNo
       WHERE F.FileType IN (1,2,3,4) AND F.Status = 1
       AND NOT EXISTS (SELECT 1 FROM PhilatelicSupply P WHERE P.FileNo = F.Id)
       AND NOT EXISTS (SELECT 1 FROM InvoiceRegister I WHERE I.FileNo = F.Id)
       AND EXISTS (SELECT 1 FROM StockPrice PR WHERE PR.FileNo = F.Id)
       ORDER BY C.IssueId DESC
```

- `DisplayMember = "Filedetail"`, `ValueMember = "Id"`, `SelectedIndex = -1`.
- A file disappears from the list once it has any `PhilatelicSupply` or `InvoiceRegister` row (so a saved distribution removes the file). `F.Status = 1` is the legacy "Issued" literal (do not join `Status`).

#### `LoadAllDropdowns()`

```sql
SELECT ID, Dispatchtype FROM DispatchType
```

```sql
SELECT Id, PhilitelicBuearuName FROM PhilitelicBuearu
```

- For `i = 1..41` (only controls up to 26 exist):
  - `drop_{i}_DisType` (if present): `DisplayMember = "Dispatchtype"`, `ValueMember = "ID"`, `DataSource = new BindingSource(dt1, null)`, `SelectedIndex = -1`.
  - `drop_{i}_Phil` (if present): `DisplayMember = "PhilitelicBuearuName"`, `ValueMember = "Id"`, `DataSource = new BindingSource(dt2, null)` (each combo shares the same `BindingSource`/`dt2`), then `SelectedIndex = i - 1` if `dt2.Rows.Count >= i`, else `-1`.
- After the loop: `drop_26_Phil.SelectedValue = 24;` (row 26 is forced to bureau whose **`PhilitelicBuearu.Id = 24`**, regardless of its name/index; row 26 was just set to `SelectedIndex = 25` if 26+ rows exist, then overridden). **[verify]** that `Id = 24` exists in SupplyDB `PhilitelicBuearu` and its `PhilitelicBuearuName` matches the `SortTable` literal for `rptSupply` (§6.3) - the report sorts/joins by name.
- Both queries have no `ORDER BY`: the index-based preselection (`SelectedIndex = i - 1`, i.e. row `i` gets the i-th row returned, normally `Id = i` because of the clustered PK) depends on `Id` order. Web: replicate by ordering `Id ASC` and selecting the i-th row (1-based) so row `i` maps to the i-th bureau row (row 26 pinned to `Id = 24`, or `-1` if fewer rows than `i`). Document the chosen equivalent explicitly.
- Error: `MessageBox.Show("Drop Error: " + ex.Message)`.

#### `combFileNo_SelectedIndexChanged`

```csharp
if (combFileNo.SelectedValue == null || combFileNo.SelectedValue is DataRowView) return;
button1.Enabled = true;
```

1. `SELECT * FROM StockPrice WHERE FileNo = @No` (`@No = combFileNo.SelectedValue` = `FileIndex.Id`): if a row exists, sets
   - `textFDCPrice.Text = Convert.ToDecimal(r["FDCPrice"]).ToString("0.00")`
   - `textLeafletPrice.Text = Convert.ToDecimal(r["LeafletPrice"]).ToString("0.00")`
   - `textPostmarkPrice.Text = Convert.ToDecimal(r["PostmarkPrice"]).ToString("0.00")`
2. `SELECT * FROM StockPhilQuantity WHERE FileNo=@No`: if a row exists, sets
   - `sfcQty = Convert.ToInt32(r2["StampFCQty"])` (note: **`StampFCQty`**, the "FDC cancelled" column, is used as the Stamp opening/floor value - legacy quirk)
   - `fQty = Convert.ToInt32(r2["FDCQty"])`
   - `lQty = Convert.ToInt32(r2["LeafletQty"])`
   - `pmQty = Convert.ToInt32(r2["PostMarkQty"])`
   - `num_21_Stamp.Value = sfcQty; num_22_FDC.Value = fQty; num_22_Leaflet.Value = lQty; num_23_Postmark.Value = pmQty;`
3. `UpdateRemainingStock();`
4. Any exception: `MessageBox.Show(ex.Message)` (raw).

Note the opening quantities are written into rows 21-23 (Receive rows): `num_21_Stamp`, `num_22_FDC`, `num_22_Leaflet`, `num_23_Postmark`; rows 21-23 are skipped by `UpdateRemainingStock` so these values only show on screen/are saved as the `PhilatelicSupply` quantities for rows 21-23. `sfcQty/fQty/lQty/pmQty` persist from a previous selection if the new file has no `StockPhilQuantity` row (the `if (r2.Read())` block is skipped; fields keep old values) - a legacy state quirk.

### 1.4 Row total and balance calculations

`UpdateRemainingStock()` (called on any `drop_*` selection change, any `num_*` value change, and after file selection):

```csharp
decimal tS = 0, tF = 0, tL = 0, tPM = 0, tFC = 0;
for (int i = 1; i <= 41; i++)
{
    if (i == 21 || i == 22 || i == 23) continue;
    // values from num_{i}_Stamp / _FDC / _Leaflet / _Postmark / _FDCCanccelled, missing control => 0
    if (i == 24) { tS -= valS; tF -= valF; tL -= valL; tPM -= valP; tFC -= valFC; }
    else         { tS += valS; tF += valF; tL += valL; tPM += valP; tFC += valFC; }
}
text_Ba_St.Text      = (sfcQty - tS).ToString();
text_Ba_FDC.Text     = (fQty - tF).ToString();
text_Ba_Leaflet.Text = (lQty - tL).ToString();
text_Ba_PM.Text      = (pmQty - tPM).ToString();
if (num_20_FDC != null) text_Ba_Fc.Text = (num_20_FDC.Value - tFC).ToString();
```

- Loop runs to 41 but only rows 1-26 exist; rows 21-23 are skipped (their opening quantities never reduce balances). Row 24 is **subtracted** (adjustment row); every other row is added.
- `text_Ba_Fc` uses `num_20_FDC.Value` as its base - **not** `fQty` and not a `StockPhilQuantity` FDCC column (there is none). Quirk to preserve or fix deliberately (§8.7 #5).
- With default zero numerics: balances = `sfcQty`, `fQty`, `lQty`, `pmQty`, and `text_Ba_Fc` = 0.

`CalculateRowTotal(rowNum)`:

```csharp
var nF = GetControl($"num_{rowNum}_FDC") as NumericUpDown;
var nL = GetControl($"num_{rowNum}_Leaflet") as NumericUpDown;
var nP = GetControl($"num_{rowNum}_Postmark") as NumericUpDown;
var tA = GetControl($"text_{rowNum}_TA") as TextBox;
decimal fP = decimal.TryParse(textFDCPrice.Text, out decimal d1) ? d1 : 0;
decimal lP = decimal.TryParse(textLeafletPrice.Text, out decimal d2) ? d2 : 0;
decimal pP = decimal.TryParse(textPostmarkPrice.Text, out decimal d3) ? d3 : 0;
if (nF != null && nL != null && nP != null && tA != null)
    tA.Text = ((nF.Value * fP) + (nL.Value * lP) + (nP.Value * pP)).ToString("N2");
```

- Total = `FDC qty * FDC price + Leaflet qty * Leaflet price + Postmark qty * Postmark price`, formatted with thousands separators and 2 decimals (`"N2"`, current culture). Stamp quantity and FDCCancelled quantity have no price and do not enter the total.
- Only rows whose result box is named `text_{i}_TA` are calculated: rows **1-19** and **25** (and `text_24_TA` exists, but row 24's FDC/Leaflet/Postmark numerics are disabled at 0 and never fire ValueChanged, so it stays empty / would show `0.00` only if those values changed programmatically). Rows 20-23 and 26 have result boxes `text_20`, `text_21`, `text_22`, `text_23`, `text_26`, so their totals are **never computed**; they remain blank and their Save "amount" is 0.

### 1.5 Save workflow (`button1_Click`) - verbatim SQL and transaction order

Preconditions in legacy UI: user is Admin (else combo/Save disabled) and has selected a file (which sets `button1.Enabled = true`). No other validation, no confirmation dialog.

```csharp
using (SqlConnection con = new SqlConnection(Db.ConString))
{
    con.Open();
    SqlTransaction trans = con.BeginTransaction();
    Dictionary<int, int> invoiceIdMap = new();
    try
    {
        new SqlCommand("TRUNCATE TABLE IssueMaleList", con, trans).ExecuteNonQuery();
        // Loop 1: i = 1..20  (invoices + PendingInvoice + IssueMaleList)
        // Loop 2: i = 1..26  (PhilatelicSupply)
        trans.Commit();
        MessageBox.Show("✅ Saved Successfully!");
        ClearFormControls();
        FillFileDropdown();
    }
    catch (Exception ex)
    {
        trans.Rollback();
        MessageBox.Show("❌ Save Error: " + ex.Message);
    }
}
```

**Step 1 (inside transaction):** `TRUNCATE TABLE IssueMaleList` (destroys mail-list rows for **every** file/issue in the database - §8.7 #2).

**Loop 1, `i = 1..20`:**

```csharp
var dP = GetControl($"drop_{i}_Phil") as ComboBox;
var tA = GetControl($"text_{i}_TA") as TextBox;
var dD = GetControl($"drop_{i}_DisType") as ComboBox;
if (dP?.SelectedValue == null) continue;          // skip unselected row
decimal.TryParse(tA?.Text, out decimal amount);    // text_i_TA only; row 20 has no text_20_TA => amount 0
if (amount > 0)
{
    string invNo = GetNextInvoiceNoWithConnection(con, trans);
    // INSERT InvoiceRegister ...; SELECT SCOPE_IDENTITY();  -> int id
    invoiceIdMap.Add(i, id);
    // INSERT INTO PendingInvoice (InvoiceRegisterId) VALUES(@id)
}
if (i != 2)   // row 2 (second bureau) gets NO IssueMaleList row
{
    // INSERT INTO IssueMaleList (MaleListFileId, Address, DispatchType) VALUES (@mf, @ad, @dt)
}
```

Verbatim SQL/parameters:

```sql
INSERT INTO InvoiceRegister (FileNo, InvoiceNo, SupplyType, PhiliticBureauName, IssueDate, Totalamount)
VALUES (@file, @inv, 2, @phil, @date, @amount); SELECT SCOPE_IDENTITY();
```

| Param | Value / source |
|---|---|
| `@file` | `combFileNo.SelectedValue` (`FileIndex.Id`) |
| `@inv` | generated `InvoiceNo` (`GetNextInvoiceNoWithConnection`, §1.6) |
| `SupplyType` | literal `2` (**always 2**, independent of `PhilatelicSupply.SupplyType`) |
| `@phil` | `dP.SelectedValue` - `drop_{i}_Phil.SelectedValue` = `PhilitelicBuearu.Id` (stored in `InvoiceRegister.PhiliticBureauName`, a tinyint) |
| `@date` | `DateTime.Now` (column is `date` -> date part) |
| `@amount` | parsed `text_i_TA.Text` decimal |

Identity retrieval: `SELECT SCOPE_IDENTITY()` returns the new `InvoiceRegister.Id` (same command/scope), stored in `invoiceIdMap[i]` and used for `PendingInvoice`.

```sql
INSERT INTO PendingInvoice (InvoiceRegisterId) VALUES(@id)
```

| Param | Value |
|---|---|
| `@id` | `invoiceIdMap[i]` = new `InvoiceRegister.Id` |

Only `InvoiceRegisterId` is supplied; `ReceivingDate`, `PageNoInFile`, `AcknowledgeStatus`, `Remarks` are left to defaults. In PSDB `AcknowledgeStatus` had `DEFAULT ((2))` ("Pending"); SupplyDB dump shows no default and nullable - see §7/§8.7.

```sql
INSERT INTO IssueMaleList (MaleListFileId, Address, DispatchType) VALUES (@mf, @ad, @dt)
```

| Param | Value |
|---|---|
| `@mf` | `combFileNo.SelectedValue` (`FileIndex.Id`) |
| `@ad` | `dP.SelectedValue` (`drop_{i}_Phil.SelectedValue` = `PhilitelicBuearu.Id`) |
| `@dt` | `dD?.SelectedValue ?? DBNull.Value` (`drop_{i}_DisType.SelectedValue` = `DispatchType.ID`, or NULL when not chosen) |

Row 2 is skipped for `IssueMaleList` only; rows 1 and 3-20 each get one row (19 rows) if selected. No invoice row 20 is created because `text_20` is not found by `GetControl("text_20_TA")` (so `amount` is 0) even though the Designer shows a result box `text_20`.

**Loop 2, `i = 1..26`:**

```csharp
var dP = GetControl($"drop_{i}_Phil") as ComboBox;
if (dP?.SelectedValue == null) continue;
// INSERT INTO PhilatelicSupply (...) VALUES (@phil, @file, @inv, @rstype, @date, @sq, @fq, @lq, @fcq, @pmq)
```

```sql
INSERT INTO PhilatelicSupply (Address, FileNo, InvoiceNo, SupplyType, Supply_Date, StampsQty, FDCQty, LeafletQty, FDCCQty, PostmarkQty)
VALUES (@phil, @file, @inv, @rstype, @date, @sq, @fq, @lq, @fcq, @pmq)
```

| Param | Value / source |
|---|---|
| `@phil` | `dP.SelectedValue` (`PhilitelicBuearu.Id`) |
| `@file` | `combFileNo.SelectedValue` (`FileIndex.Id`) |
| `@inv` | `(i <= 19 && invoiceIdMap.ContainsKey(i)) ? invoiceIdMap[i] : DBNull.Value` - the `InvoiceRegister.Id`, **not** the invoice number string. Row 20's invoice id (if any were ever created) is not linked; rows 21-26 never get an invoice FK. |
| `@rstype` | `((i >= 1 && i <= 20) || i == 25 || i == 26) ? 2 : 1` -> `2` for rows 1-20, 25, 26; `1` for rows 21-24 |
| `@date` | `DateTime.Now` (column `date` -> date part) |
| `@sq` | `num_{i}_Stamp.Value` (`?? 0`) |
| `@fq` | `num_{i}_FDC.Value` (`?? 0`) |
| `@lq` | `num_{i}_Leaflet.Value` (`?? 0`) |
| `@fcq` | `num_{i}_FDCCanccelled.Value` (`?? 0`) |
| `@pmq` | `num_{i}_Postmark.Value` (`?? 0`) |

`PhilatelicSupply.Remark` is not set (NULL). Identity `PhilatelicSupply.Id` is not retrieved.

**Commit & post-save:**

- `trans.Commit();`
- success message `"✅ Saved Successfully!"` (includes the ✅ emoji)
- `ClearFormControls()`: for `i = 1..41` clears `text_{i}_TA` text, sets every `num_{i}_{Stamp|FDC|Leaflet|FDCCanccelled|Postmark}` to 0, sets `drop_{i}_DisType.SelectedIndex = -1`; then `combFileNo.SelectedIndex = -1`. It does **not** reset `drop_{i}_Phil`, `textFDCPrice/textLeafletPrice/textPostmarkPrice`, the `text_Ba_*` balances, the `sfcQty/fQty/lQty/pmQty` fields, or `text_20..text_26` result boxes.
- `FillFileDropdown()`: re-queries the file list, reassigns DataSource, `SelectedIndex = -1` (the just-saved file is now excluded by the NOT EXISTS filters).
- On exception: `trans.Rollback()` and message `"❌ Save Error: " + ex.Message` (raw SQL error; including the TRUNCATE having been rolled back).

### 1.6 Invoice number generation (`GetNextInvoiceNoWithConnection`)

```csharp
string year = DateTime.Now.Year.ToString();
string q = "SELECT TOP 1 InvoiceNo FROM InvoiceRegister WITH (UPDLOCK) WHERE InvoiceNo LIKE '%/" + year + "' ORDER BY InvoiceNo DESC";
object res = new SqlCommand(q, con, trans).ExecuteScalar();
int n = (res != null) ? int.Parse(res.ToString().Split('.')[1].Split('/')[0]) + 1 : 1;
return "Ps." + n.ToString("D3") + "/" + year;
```

- Runs inside the save transaction, once per invoice created (rows in ascending order), with `UPDLOCK` (not `HOLDLOCK`) on the `SELECT TOP 1 ... ORDER BY InvoiceNo DESC` string sort.
- Format: `Ps.` + zero-padded 3-digit sequence (`D3`, 4+ digits beyond 999) + `/` + current year, e.g. `Ps.001/2026`. Parsing assumes the latest row contains a `.` and `/`; string ordering breaks numeric order after 999 (`Ps.1000/...` sorts before `Ps.999/...`).
- The full analysis of this algorithm and the recommended safer implementation live in `04-invoice.md` §1.5; implement the same generator in `PSIssueDAL` as a shared helper (e.g. `PSCommDAL`/`PostalStampDAL` already may have one - **[verify]** and reuse rather than duplicate if a generator exists). If keeping the legacy exact logic, keep the `WITH (UPDLOCK)` inside the same transaction.

### 1.7 Validations and messages

| # | Trigger | Message (exact) | Notes |
|---|---|---|---|
| 1 | Load, non-Admin | - (no message) | `combFileNo.Enabled = false`, `button1.Enabled = false` (UI-only restriction) |
| 2 | Load, dropdown query error | `Drop Error: {ex.Message}` | raw |
| 3 | File selection query error | `{ex.Message}` | raw |
| 4 | Save success | `✅ Saved Successfully!` | toast/alert |
| 5 | Save exception | `❌ Save Error: {ex.Message}` | raw; transaction rolled back |

There are **no** other validations: no "select file first" on Save (Save is only enabled after selection), no quantity/balance check, no negative validation (NumericUpDown minimum 0), no check that a Dispatch Type is chosen, no requirement for any amount > 0. Multiple rows may raise invoices for the same file (one per row).

### 1.8 Tables / columns touched

| Table | Operation | Columns |
|---|---|---|
| `FileIndex` | read (dropdown) | `Id, FileNo, FileType, FileSubject, Status` |
| `CommStamp` | read (dropdown) | `FileNo, IssueId, IssueNo` |
| `StockPrice` | read (dropdown EXISTS, selection) | `FileNo, FDCPrice, LeafletPrice, PostmarkPrice` (also `*`) |
| `StockPhilQuantity` | read (selection) | `FileNo, StampFCQty, FDCQty, LeafletQty, PostMarkQty` (also `*`) |
| `PhilatelicSupply` | read (EXISTS), **insert** | `Address, FileNo, InvoiceNo, SupplyType, Supply_Date, StampsQty, FDCQty, LeafletQty, FDCCQty, PostmarkQty` (identity `Id` skipped) |
| `InvoiceRegister` | read (EXISTS, next number), **insert** | `FileNo, InvoiceNo, SupplyType (2), PhiliticBureauName, IssueDate, Totalamount` (identity `Id` via `SCOPE_IDENTITY()`) |
| `PendingInvoice` | **insert** | `InvoiceRegisterId` (identity `Id` skipped) |
| `IssueMaleList` | **TRUNCATE**, **insert** | `MaleListFileId, Address, DispatchType` (identity `Id` skipped) |
| `PhilitelicBuearu` | read (dropdown) | `Id, PhilitelicBuearuName` |
| `DispatchType` | read (dropdown) | `ID, Dispatchtype` |

No triggers on these tables in PSDB or SupplyDB (per 03 §6 / 00-progress). `StockPrice`/`StockPhilQuantity` rows are only read.

### 1.9 Suggested MVC for Distribution (summary; full details in §8)

- `GET /PSIssue/Distribution`: `Can("POSTALSTAMP")`; if `!Permissions.IsAdmin` render the page read-only (or return `AccessDenied()` - decide, §8.7 #1). Build `PSIssueDistributionViewModel`: file options (same `FillFileDropdown` SQL), all bureau options (`Id, PhilitelicBuearuName ORDER BY Id`), all dispatch options, default row state (26 rows with bureau preselect `i-1`/row 26 -> Id 24; only rows 1-20 & 25 publish a `_DisType` value), captions.
- File selection details (`prices`, `StockPhilQuantity`, balances): either a JSON endpoint `GET /PSIssue/DistributionFile?fileId=` returning prices, opening quantities and balances, or full POST-back. Simpler and robust: `GET` JSON for prices/opening quantities (rows 21-23 values), with client JS computing the totals/balances exactly like §1.3/§1.4, **and** recompute/validate amounts server-side on save (§8.7).
- `POST /PSIssue/Distribution` (`[ValidateAntiForgeryToken]`): `Can("POSTALSTAMP")` + `Permissions.IsAdmin`; validate fileId is in the allowed list (same SQL as `FillFileDropdown`), re-read prices/StockPhilQuantity from DB (never trust posted prices/amounts); build rows 1-26 from the posted model (bureau pinning, dispatch only for rows 1-20/25, quantities only for the enabled columns per row matrix; force 0 for disabled cells/rows); compute `amount = fdcQty*fdcPrice + leafletQty*leafletPrice + postmarkQty*postmarkPrice` for rows 1-19 and 25 only, rounded to 2 decimals (`Math.Round(..., 2, MidpointRounding.AwayFromZero)` vs `ToString("N2")` - use decimal rounding); run the save transaction in `PSIssueDAL.SaveDistribution(...)`; on success `TempData["Success"] = "Saved Successfully!"` (decide whether to keep the ✅/❌ emoji; siblings use plain text - §8.6) and redirect to `Distribution` (PRG); on failure `TempData["Error"] = ...` (generic message + logged exception) and redirect/re-render with posted values preserved.

---
## 2. Issue Printing Work - `IssuePrinting.cs` (9 print buttons)

### 2.1 Purpose and navigation

One form that reads an issue (`CommStamp` via `FileIndex.Id`), a signature authority, optional BPS and job-order inputs, and produces any of **nine** report printouts (distribution list, three printer/foundation letters, DG circular, DG quantity circular, tags, invoices, officer address). It never writes to the database; every button runs a `SELECT` (some with literal parameters) and opens `frmReportView`.

WinForms tab: `[??] Issue Printing Work` (`Main.cs` line 589). Target: `GET /PSIssue/Printing` (`PSIssue / Printing` in NavCatalog) with `POST` print actions (§2.6, §8.2).

### 2.2 UI fields (`IssuePrinting.Designer.cs`)

Form `ClientSize 915 x 749`, `AutoScaleMode = Font`.

| Control | Type | Text / placeholder / default | Location | Size | Notes |
|---|---|---|---|---|---|
| `label2` | Label | `Issue No:-` | 27, 4 | 79 x 21 | caption for `cmb_Issue_No` |
| `cmb_Issue_No` | ComboBox `DropDownList` | - | 9, 38 | 127 x 29 | filled by `FormLoadingData.FillIssueNumbers` (§0.2): Display `IssueDetail` (`IssueNo - FileSubject`), Value `FileId` (`FileIndex.Id`), order `CommStamp.IssueId DESC`, `SelectedIndex = -1` |
| `label1` | Label | `Signature` | 168, 4 | 77 x 21 | caption for `cmb_Signature` |
| `cmb_Signature` | ComboBox `DropDownList` | - | 149, 38 | 127 x 29 | filled by `FormLoadingData.SignatureAuthority` (§0.2): Display `SignatureAuthority`, Value `Id`, `SelectedIndex = -1` |
| `label4` | Label | `BPS` | 463, 4 | 37 x 21 | caption for `cmb_BPS` |
| `cmb_BPS` | ComboBox `DropDownList` | - | 421, 38 | 127 x 29 | `SELECT BPSID, BPS FROM BPS WHERE BPSID >=17 AND BPSID <=22 ORDER BY BPSID ASC`; Display `BPS`, Value `BPSID`, `SelectedIndex = -1` |
| `label5` | Label | `Printing Job` | 258, 0 | 399 x 87 | title; Segoe UI 20.25 Bold, colour rgb(0,165,255), centered |
| `flowLayoutPanel1` | FlowLayoutPanel | - | 258, 106 | 399 x 3 | empty designer artifact |
| `checkBox1` | CheckBox | `Dilver Date` | 300, 3 | 106 x 25 | unchecked; checked -> enables `picker_DilverDate` |
| `picker_DilverDate` | DateTimePicker | default value `2026-01-01`, `Format = Short` | 289, 38 | 126 x 29 | **`Enabled = false`** in Designer (and initial runtime state) |
| `txt_DgRefer` | TextBox | `Director General Pakistan Post Islamabad letter No./Email` (57 chars) | 9, 144 | 885 x 29 | `PlaceholderText = "DG office letter Refrence"`; Load-time length snapshot `Dgref = 57` |
| `txt_StmOption` | TextBox | empty | 9, 90 | 170 x 29 | `PlaceholderText = "Stamp option"` |
| `txt_SouvOption` | TextBox | empty | 185, 90 | 153 x 29 | `PlaceholderText = "Souvenir Option"`, `Tag = "souveControll"` |
| `txt_Joborder` | TextBox | empty | 345, 90 | 271 x 29 | `PlaceholderText = "Joborder Stamp"` |
| `txt_JoborderSouv` | TextBox | empty | 622, 90 | 271 x 29 | `PlaceholderText = "Souvenir Joborder "`, `Tag = "souveControll"` |
| `label3` | Label | `Issue No:-` | 12, 455 | 79 x 21 | caption above `txt_salient` (designer text as-is) |
| `txt_salient` | TextBox | default 12-line salient-features text (below) | 12, 479 | 1114 x 344 | `Multiline = true`, `ScrollBars = Horizontal`, no MaxLength; Load-time length snapshot `silnt = 595` with CRLF |
| `btn_Invoices` | Button | `Print Invoices` | 12, 195 | 167 x 62 | -> §2.4.8 |
| `btn_DGQty` | Button | `Print Quantity DG Circular` | 199, 195 | 167 x 62 | -> §2.4.6 |
| `btn_OffierAddres` | Button | `Print Officer address` | 379, 195 | 167 x 62 | -> §2.4.9 |
| `btn_Distribution` | Button | `Print Distribution` | 12, 260 | 167 x 62 | -> §2.4.1 |
| `btn_Printorder` | Button | `NSPC PrintOrder` | 199, 260 | 167 x 62 | -> §2.4.4 |
| `btn_Tags` | Button | `Print Tags` | 12, 325 | 167 x 62 | -> §2.4.7 |
| `btn_Promtprinter` | Button | `PromtPrinter PrintOrder` | 199, 325 | 167 x 62 | -> §2.4.2 |
| `btn_DGCircular` | Button | `Print DG Circular` | 12, 391 | 167 x 62 | -> §2.4.5 |
| `btn_Foundation` | Button | `Foundation PrintOrder` | 199, 391 | 167 x 62 | -> §2.4.3 |

`panel1` (`Dock = Top`, 0,0, 915 x 197) holds the header; `panel2` (`Dock = Fill`, 0,197, 915 x 552, `AutoScroll = true`) holds `txt_salient` and the buttons.

#### Default salient text set on Load (exact 12 lines)

```text
Size of Stamp               : 56 mm x 35 mm.
Number of Stamps in a sheet : 3 x 5 (15 Stamps)
Denomination                : Rs.30/-
Colors                      : CMYK
Printing Technology         : Lithography (Offset)
Format                      : Vertical
Paper                       : 100 GSM W/M Gummed Paper
Gum                         : PVA
Quantity of Stamp           : 0.0.3 million (Thirty Thousand Only)
Stamp Design                : Supplied by Customer
Printers                    : Pakistan Security Printing Corporation, Karachi.
Date of Issue               : 10/12/2025
```

All twelve descriptions are padded to column 28 before `:` (verified: `colonAt = 28`). Built with `StringBuilder.AppendLine` (Windows `\r\n`), so the Load text length is `571 + 12*2 = 595` and `silnt = 595`. The text is a static template, not loaded from any table.

### 2.3 Load and selection events

`IssuePrinting_Load`:

```csharp
if (this.Visible)
{
    silnt = txt_salient.Text.Length;      // before txt_salient is replaced => 0 on first load would be the Designer text; after AppendLine block sets default, txt_salient.Text is the 12-line text
    Dgref = txt_DgRefer.Text.Length;      // 57
    ThemeManager.ApplyTheme(this);
    FormLoadingData.FillIssueNumbers(cmb_Issue_No);
    FormLoadingData.SignatureAuthority(cmb_Signature, cmb_BPS);
    // StringBuilder with the 12 AppendLine lines above; txt_salient.Text = sb.ToString();
}
```

> Order detail: `silnt` is actually read **before** the default text is assigned. In the Designer `txt_salient.Text` is empty, so on the first visible Load `silnt = 0`! (`AppendLine` then fills 595 chars.) `silnt` is therefore **0** at runtime unless the form is loaded again while hidden and later shown again (the `if (this.Visible)` branch does not run again on tab switches). This makes the "salient features must be changed" guards effectively "length > 0" (DGCircular) and "length != 0" (DGQty) in normal use. In the web version, decide explicitly whether the snapshot is the default length (595, the apparent intent) or 0 (actual first-load behaviour); recommended: compare against the default template length (§8.7 #10).

`cmb_Issue_No_SelectedIndexChanged`:

```csharp
if (cmb_Issue_No.SelectedValue == null || cmb_Issue_No.SelectedIndex == -1) return;
try {
    string query = "SELECT FileType FROM FileIndex WHERE Id = @Id";
    // @Id = cmb_Issue_No.SelectedValue (FileId)
    currentFileType = Convert.ToInt32(cmd.ExecuteScalar());
    bool shouldEnable = (currentFileType == 2 || currentFileType == 4);
    EnableSouveControls(this, shouldEnable);
} catch { }
```

`EnableSouveControls(Control parent, bool enable)` recursively sets `parent.Enabled = enable` for every control whose `Tag == "souveControll"` (`txt_SouvOption`, `txt_JoborderSouv`). Both are enabled in the Designer, so they stay enabled until the user selects an issue whose `FileIndex.FileType` is not 2 or 4 (types: 1 Commemorative stamp, 2 Commemorative stamp + souvenir sheet, 3 Special stamp, 4 Commemorative souvenir sheet). Exceptions are swallowed. **Disabling is visual only**: later buttons still read `.Text` and pass the values of disabled boxes to SQL (and the browser will not submit disabled inputs), so the web version must decide how to carry souvenir values for non-souvenir files (§8.7 #11).

`checkBox1_CheckedChanged`: `picker_DilverDate.Enabled = checkBox1.Checked;` (no other effect). The delivery-date text passed to reports depends on `picker_DilverDate.Enabled`, not on `checkBox1.Checked` directly, and formats the picker value `"dd-MM-yyyy"` - default `01-01-2026` if ticked without changing.

### 2.4 Button-by-button workflow (guards in exact order, SQL verbatim, parameters, messages)

Common to all buttons: no confirmation, no clearing, no state change after printing. A report opens only when the query returns rows; otherwise a `MessageBox.Show`.

#### 2.4.1 `btn_Distribution` - "Print Distribution" -> `dtSupply` -> `Report/rptSupply.rdlc`

1. Guard: `cmb_Issue_No.SelectedIndex == -1` -> `"Select an Issue Number."`, return. (No signature, no BPS, no text guards.)
2. `int issueId = Convert.ToInt32(cmb_Issue_No.SelectedValue);` (`FileIndex.Id`).

```sql
SELECT F.Id AS F_Id, F.FileNo, F.FileSubject,
       P.PhilitelicBuearuName AS BureauName,
       C.IssueNo,
       PS.StampsQty, PS.FDCQty, PS.LeafletQty,PS.FDCCQty,PS.PostmarkQty,
       S.Id AS S_Id, S.SupplyType,
       SortTable.OrderNo
FROM PhilatelicSupply PS
LEFT JOIN PhilitelicBuearu P ON P.Id = PS.Address
LEFT JOIN FileIndex F ON F.Id = PS.FileNo
LEFT JOIN SupplyType S ON S.Id = PS.SupplyType
LEFT JOIN CommStamp C ON C.FileNo = PS.FileNo
LEFT JOIN (
    VALUES
    ('Philatelic Branch, Karachi', 1, 1),
    ('Philatelic Branch, Karachi', 2, 2),
    ('M/S Pakistan Security Printing Corporation, Karachi', Null,  3),
    ('M/S Promt Printer, Karachi', NULL, 4),
    ('M/s Post Foundation Press, Karachi', NULL, 5),
    ('Manager National Philatelic Bureau, Islamabad G.P.O.', NULL, 6),
    ('Manager Philatelic Bureau, Karachi G.P.O.', NULL, 7),
    ('Manager Philatelic Bureau, Lahore G.P.O.', NULL, 8),
    ('Manager Philatelic Bureau, Rawalpindi G.P.O. ', NULL, 9),
    ('Manager Philatelic Bureau, Peshawar G.P.O. ', NULL, 10),
    ('Manager Philatelic Bureau, Quetta G.P.O.', NULL, 11),
    ('Manager Philatelic Bureau, Khairpur G.P.O.', NULL, 12),
    ('Manager Philatelic Bureau, Faisalabad G.P.O.', NULL, 13),
    ('Manager Philatelic Bureau, Sialkot G.P.O.', NULL, 14),
    ('Manager Philatelic Bureau, Sargodha G.P.O.', NULL, 15),
    ('Manager Philatelic Bureau, Multan G.P.O.', NULL, 16),
    ('Manager Philatelic Bureau, Hyderabad G.P.O.', NULL, 17),
    ('Manager Philatelic Bureau, Gujranwala G.P.O.', NULL, 18),
    ('Manager Philatelic Bureau, Gujrat G.P.O.', NULL, 19),
    ('Manager Philatelic Bureau, Bahawalpur G.P.O.', NULL, 20),
    ('Manager Philatelic Bureau, Murree G.P.O.', NULL, 21),
    ('Manager Philatelic Bureau, Mardan G.P.O.', NULL, 22),
    ('Manager Philatelic Bureau,Sukkur G.P.O.', NULL, 23),
    ('Manager Post Mall Gulberg, Lahore.', NULL, 24),
    ('The Asstt. Director (Phil), Dte-General Pakistan Post Islamabad', NULL, 25)
)
AS SortTable(BName, SID, OrderNo)
ON (P.PhilitelicBuearuName = SortTable.BName AND (SortTable.SID IS NULL OR S.Id = SortTable.SID))
WHERE PS.FileNo = @id AND S.Id IN(1,2) -- Sirf issue receive or issue supply ke liye
ORDER BY SortTable.OrderNo ASC
```

- Parameter `@id` = `issueId` (`FileIndex.Id`).
- Target problem: `SupplyType S` join/filter does not work on `SupplyDB` (§0.3). SupplyDB-ready rewrite: drop the `LEFT JOIN SupplyType S`, select `PS.SupplyType AS S_Id`, `PostalStampLegacy.SupplyTypeSql` formatted on `PS.SupplyType AS SupplyType`, `SortTable.SID` condition becomes `(SortTable.SID IS NULL OR PS.SupplyType = SortTable.SID)`, filter `PS.SupplyType IN (1,2)`, `ORDER BY SortTable.OrderNo ASC` (or `ISNULL(SortTable.OrderNo, 99)` only if the fix in §8.7 #9 is approved). The `SortTable` literals have one trailing space (`Rawalpindi G.P.O. `, `Peshawar G.P.O. `); SQL Server `=` comparison ignores trailing spaces, so the match still works against trimmed names; the `Murree G.P.O.` (row 21) name and others must exist in `PhilitelicBuearu.PhilitelicBuearuName` **[verify in SupplyDB]**. Rows whose name matches none have `OrderNo NULL` and - under SQL Server `ASC` - sort **first**, not last (the code comment says otherwise); `LEFT JOIN CommStamp C ON C.FileNo = PS.FileNo` duplicates rows only if a file has more than one `CommStamp` (normally 1:1).
- Rows: `dtSupply` can contain `PS.SupplyType` values 1 and 2 only (DistributionList writes 1 for rows 21-24 and 2 for the rest; other modules can write 3/4 but they are excluded here). `Address`/`P_Id`/`Remark` are not selected.
- Empty result: `"No Distribution record found for this issue."`
- Report: `reportForm.LoadReport(dt, "dtSupply", "Report/rptSupply.rdlc")` (§6.3).

#### 2.4.2 `btn_Promtprinter` - "PromtPrinter PrintOrder" -> `dtPrintOrder` -> `Report/rptPromtPPO.rdlc`

1. `cmb_Issue_No.SelectedIndex == -1 || cmb_Signature.SelectedIndex == -1` -> `"Please select an Issue Number."`, return.
2. `int NesDgref = txt_DgRefer.Text.Length; if (NesDgref <= Dgref)` (`<= 57` in practice) -> `"Reference  mein kuch naya likhna lazmi hai!"` (two spaces after "Reference"), return.
3. `int issueId = Convert.ToInt32(cmb_Issue_No.SelectedValue);`
4. `deliveryText`:
   - `picker_DilverDate.Enabled == true`: `"Please supply of above items should be by the First half of " + picker_DilverDate.Value.ToString("dd-MM-yyyy")`
   - else: `"Please supply of above items should be Immediately"`
5. SQL:

```sql
SELECT
F.Id AS F_Id,
F.FileNo,
F.FileSubject,
F.FileType,
C.DateOfIssue,

@sg AS SignatureAuthority,
@rf AS DGReference,
@so AS StampOption,
@jo AS JoborderNo,
@su AS SouvenirOption,
@sjo AS SouvenirJoborderNo,
@dd AS DeliveryDate,
P.StampPrice,
P.SouvenirPrice,
Q.StampQty,
Q.SouvenirQty,
Q.FDCQty,
Q.LeafletQty,
Q.PostMarkQty

FROM CommStamp C
INNER JOIN FileIndex F ON F.Id = C.FileNo
LEFT JOIN StockPrice P ON P.FileNo = C.FileNo
LEFT JOIN StockPhilQuantity Q ON Q.FileNo = C.FileNo
WHERE C.FileNo = @id AND F.FileType IN(1,2,3,4)
```

| Param | Source |
|---|---|
| `@id` | `issueId` (`FileIndex.Id`) |
| `@sg` | `cmb_Signature.Text` (the `SignatureAuthority` display text, NOT the selected Id) |
| `@so` | `txt_StmOption.Text` |
| `@jo` | `txt_Joborder.Text` |
| `@su` | `txt_SouvOption.Text` |
| `@sjo` | `txt_JoborderSouv.Text` |
| `@dd` | `deliveryText` (above) |
| `@rf` | `txt_DgRefer.Text` |

6. Empty: `"Record nahi mila! Check karein ID: " + issueId.ToString()`
7. Report: `LoadReport(dt, "dtPrintOrder", "Report/rptPromtPPO.rdlc")` (§6.4).

#### 2.4.3 `btn_Foundation` - "Foundation PrintOrder" -> `dtPrintOrder` -> `Report/rptFoundtionPO.rdlc`

1. Same guard as Promtprinter: `cmb_Issue_No.SelectedIndex == -1 || cmb_Signature.SelectedIndex == -1` -> `"Please select an Issue Number."`
2. Same reference guard: `NesDgref <= Dgref` -> `"Reference  mein kuch naya likhna lazmi hai!"`
3. `deliveryText`:
   - picker enabled: `"by the first half of " + picker_DilverDate.Value.ToString("dd-MM-yyyy")`
   - else: `"Immediately"`
4. SQL: identical SELECT/FROM/WHERE and identical 8 parameters/values as §2.4.2 (`@id`, `@sg`, `@so`, `@jo`, `@su`, `@sjo`, `@dd`, `@rf`).
5. Empty: `"Record nahi mila! Check karein ID: " + issueId.ToString()`
6. Report: `LoadReport(dt, "dtPrintOrder", "Report/rptFoundtionPO.rdlc")` (§6.5).

#### 2.4.4 `btn_Printorder` - "NSPC PrintOrder" -> `dtPrintOrder` -> `Report/rptNSPCPrintOrder.rdlc`

1. `cmb_Issue_No.SelectedIndex == -1 || cmb_Signature.SelectedIndex == -1` -> `"Please select an Issue Number."`, return.
2. `if (string.IsNullOrWhiteSpace(txt_StmOption.Text) && string.IsNullOrWhiteSpace(txt_SouvOption.Text) || (string.IsNullOrWhiteSpace(txt_Joborder.Text) && string.IsNullOrWhiteSpace(txt_JoborderSouv.Text)))` -> `"Please insert Stamp or Souvenir Option and Joborder number fist"`, return. (Both stamp pair and souvenir pair must not both be empty; precedence: `&&` binds tighter than `||`.)
3. `NesDgref <= Dgref` -> `"Reference  mein kuch naya likhna lazmi hai!"`, return.
4. `if (IsNullOrWhiteSpace(txt_StmOption) || IsNullOrWhiteSpace(txt_Joborder) || IsNullOrWhiteSpace(txt_DgRefer))` -> `"Please fill in all the required fields: Stamp Option, Job Order No, Souvenir Option, and DG Reference."`, return. (Message mentions Souvenir Option, but the condition does not require it; stamp option + stamp job order are always required.)
5. `deliveryText`:
   - picker enabled: `"Please supply of above items should be by the First half of " + dd-MM-yyyy`
   - else: `"Please supply of above items should be Immediately"`
6. SQL: identical SELECT/FROM/WHERE and identical 8 parameters/values as §2.4.2.
7. Empty: `"Record nahi mila! Check karein ID: " + issueId.ToString()`
8. Report: `LoadReport(dt, "dtPrintOrder", "Report/rptNSPCPrintOrder.rdlc")` (§6.6 - the template shown depends on `FileType`: 1/3 -> first letter, 2 -> combined letter, 4 -> souvenir-only letter).

#### 2.4.5 `btn_DGCircular` - "Print DG Circular" -> `dtDGCircular` -> `Report/rptDGCircular.rdlc`

1. `cmb_Issue_No.SelectedIndex == -1 || cmb_Signature.SelectedIndex == -1` -> `"Please select Issue Number and Signature first."`, return.
2. `int newSilnt = txt_salient.Text.Length; if (newSilnt <= silnt)` -> `"Please insert in silent feture msut!"`, return. (See §2.3: `silnt` is 0 in normal use, so this passes whenever the text is non-empty. `txt_salient` is **not** passed to the query or report.)
3. SQL:

```sql
SELECT
F.Id AS F_Id,
F.FileNo,
F.FileSubject,
C.DateOfIssue,

@sg AS SignatureAuthority,

P.StampPrice,
P.SouvenirPrice,
P.FDCPrice,
P.LeafletPrice
FROM CommStamp C
LEFT JOIN FileIndex F ON F.Id = C.FileNo

LEFT JOIN StockPrice P ON P.FileNo = C.FileNo
WHERE C.FileNo = @id
```

| Param | Source |
|---|---|
| `@id` | `issueId` (`FileIndex.Id`) |
| `@sg` | `cmb_Signature.Text` |

(The code comment says `@sl AS SalientFeatures` was added, but no `@sl` parameter exists in this query.)
4. Empty: `"Record nahi mila! Check karein ID: " + issueId.ToString()`
5. Report: `LoadReport(dt, "dtDGCircular", "Report/rptDGCircular.rdlc")` (§6.7).

#### 2.4.6 `btn_DGQty` - "Print Quantity DG Circular" -> `dtDGQty` -> `Report/rptDGQty.rdlc`

1. `cmb_Issue_No.SelectedIndex == -1 || cmb_Signature.SelectedIndex == -1` -> `"Please select an Issue Number."`, return.
2. `int newSilnt = txt_salient.Text.Length; if (newSilnt == silnt)` -> `"Please insert in silent feture msut!"`, return. (**equality** check, not `<=`; with `silnt = 0` this blocks only an empty text.)
3. SQL:

```sql
SELECT
                F.Id AS F_Id,
                F.FileNo,
                F.FileSubject,
                C.DateOfIssue,

                @sg AS SignatureAuthority,
                 @sl AS SalientFeatures,  -- Naya dynamic column
                PB.PhilitelicBuearuName AS BureauName,
                PS.StampsQty,
                PS.FDCQty,
                PS.LeafletQty,
                PS.FDCCQty,
                P.StampPrice,
                P.SouvenirPrice,
                P.FDCPrice,
                P.LeafletPrice
FROM PhilatelicSupply PS  -- Ab humne main table isay banaya hai
INNER JOIN CommStamp C ON C.FileNo = PS.FileNo  -- Sirf matching records
INNER JOIN FileIndex F ON F.Id = C.FileNo        -- File ki maloomat lazmi ho
LEFT JOIN StockPrice P ON P.FileNo = C.FileNo        -- Price agar na bhi ho toh chalega
LEFT JOIN PhilitelicBuearu PB ON PB.Id = PS.Address
WHERE C.FileNo = @id AND PS.SupplyType=2
AND PS.Address NOT IN(24,25)
```

| Param | Source |
|---|---|
| `@id` | `issueId` (`FileIndex.Id`) |
| `@sg` | `cmb_Signature.Text` |
| `@sl` | `txt_salient.Text` (full multiline text, sent as one nvarchar parameter; RDLC prints it in a Courier New textbox) |

- Rows = one per `PhilatelicSupply` row with `SupplyType = 2` and `Address NOT IN (24,25)` for that file (bureaus/offices 1-23, 26 in practice). If a file has duplicate `SupplyType=2` rows (e.g. a second distribution save, or `InvoiceEntrycs` rows with SupplyType 4 are excluded), all are returned.
4. Empty: `"Pahly Distribution List ki entry kary (No data found for this Issue)." + issueId.ToString()` (no space before the id).
5. Report: `LoadReport(dt, "dtDGQty", "Report/rptDGQty.rdlc")` (§6.8).

#### 2.4.7 `btn_Tags` - "Print Tags" -> `dtTag` -> `Report/rptTag.rdlc`

1. Guard: only `cmb_Issue_No.SelectedIndex == -1` -> `"Please select an Issue Number."` (signature not required; `@sg` still takes `cmb_Signature.Text`).
2. SQL:

```sql
SELECT
F.Id AS F_Id,
F.FileNo,
PS.FileNo AS InvoiceFileNo,
PS.InvoiceNo,
PS.Address,
@sg AS SignatureAuthority, -- C# se pass kiya gaya parameter
P.PhilitelicBuearuName AS BureauName,
D.ID AS D_Id,
D.DispatchType AS D_DispatchType,
M.DispatchType AS M_DispatchType
FROM PhilatelicSupply PS
LEFT JOIN FileIndex F ON F.Id = PS.FileNo
LEFT JOIN PhilitelicBuearu P ON P.Id = PS.Address
-- Pehle M (MaleList) ko join karna lazmi hai
LEFT JOIN IssueMaleList M ON M.MaleListFileId = PS.FileNo
-- Phir D (DispatchType) ko M ke sath jorein
LEFT JOIN DispatchType D ON D.ID = M.DispatchType
WHERE PS.SupplyType IN (1, 2)
AND PS.Address <=20
AND PS.FileNo = @id
ORDER BY PS.Address ASC
```

| Param | Source |
|---|---|
| `@id` | `issueId` (`FileIndex.Id`) |
| `@sg` | `cmb_Signature.Text` |

- Rows: every `PhilatelicSupply` row for the file with `SupplyType IN (1,2)` and `Address <= 20` (bureaus/offices 1-20). The `IssueMaleList` join is only by file (`MaleListFileId = PS.FileNo`), not by address: if the file has N mail-list rows (normally 19, see §1.5), each supply row is repeated N times with different `D_DispatchType`. The report layout prints one tag per returned row. Legacy `D_DispatchType` is whatever the mail-list row's `DispatchType` is (NULL if not set); `D_Id`/`InvoiceNo` are declared in the dataset.
3. Empty: `"Record nahi mila! Check karein ID: " + issueId.ToString()`
4. Report: `LoadReport(dt, "dtTag", "Report/rptTag.rdlc")` (§6.9).

#### 2.4.8 `btn_Invoices` - "Print Invoices" -> `dtIssueInvoice` -> `Report/rptIssueInvoice.rdlc`

1. `cmb_Issue_No.SelectedIndex == -1 || cmb_Signature.SelectedIndex == -1` -> `"Please select an Issue Number and Signature Authority."`, return.
2. SQL:

```sql
SELECT
F.Id AS F_Id,
F.FileNo,
F.FileSubject,
@sg AS SignatureAuthority,
P.PhilitelicBuearuName AS BureauName,
I.InvoiceNo,
I.IssueDate,
M.DispatchType,
I.Totalamount,
I.Remarks,
D.ID AS D_Id,
D.DispatchType AS D_DispatchType,
PR.FDCPrice,
PR.LeafletPrice,
PR.PostmarkPrice,
PS.StampsQty,
PS.FDCQty,
PS.LeafletQty,
PS.FDCCQty,
PS.PostMarkQty
FROM PhilatelicSupply PS
-- Pehle FileIndex join karein taake baaki tables 'F.Id' use kar saken
INNER JOIN FileIndex F ON F.Id = PS.FileNo

-- Phir PriceList aur baaki tables
LEFT JOIN StockPrice PR ON PR.FileNo = F.Id
LEFT JOIN PhilitelicBuearu P ON P.Id = PS.Address

-- Invoice ko join karte waqt FileNo ke sath sath Bureau (Address) ka bhi khayal rakhen
LEFT JOIN InvoiceRegister I ON I.FileNo = F.Id AND I.PhiliticBureauName = P.Id
INNER JOIN IssueMaleList M ON M.MaleListFileId=I.FileNo
LEFT JOIN DispatchType D ON D.ID = M.DispatchType
WHERE I.SupplyType IN (1, 2) -- Sirf issue receive or issue supply ke liye
AND PS.FileNo = @id
ORDER BY I.InvoiceNo ASC
```

| Param | Source |
|---|---|
| `@id` | `issueId` (`FileIndex.Id`) |
| `@sg` | `cmb_Signature.Text` |

- `INNER JOIN IssueMaleList M ON M.MaleListFileId = I.FileNo` plus `WHERE I.SupplyType IN (1,2)` means: only `PhilatelicSupply` rows whose bureau has an `InvoiceRegister` row for this file with `SupplyType` 1 or 2, and each such invoice is repeated for **every** `IssueMaleList` row of the file (not restricted to the same address). With the rows written by `DistributionList` (one invoice per row with amount > 0, 19 mail-list rows), each invoice appears 19 times in `dtIssueInvoice`, which prints 19 copies (page break per detail row, §6.10). Flagged in §8.7 #7.
- `InvoiceRegister.IssueDate` (invoice issue date) is separate from `StockPrice`/`PS.Stock_Date`.
- Empty: `"No invoices found for this issue."`
- Report: `LoadReport(dt, "dtIssueInvoice", "Report/rptIssueInvoice.rdlc")` (§6.10).

#### 2.4.9 `btn_OffierAddres` - "Print Officer address" -> `dtOfficerAddress` -> `Report/rptOfficerAddress.rdlc` with parameter `p_PrintType`

1. `cmb_BPS.SelectedIndex == -1` -> `"Select BPS first"`; `cmb_BPS.Focus(); cmb_BPS.DroppedDown = true;` return.
2. Open `AddressOption` modal dialog (§0.2): if `ShowDialog() != DialogResult.OK` -> return (no message). Otherwise `printOption = optForm.SelectedOption` (`"WithNameAddress"`, `"OnlyAddress"`, `"Tag"`, or `""` if no radio was checked).
3. `int bpsId = Convert.ToInt32(cmb_BPS.SelectedValue);` (`BPS.BPSID`, 17..22).
4. SQL inside `try { ... } catch (Exception ex) { MessageBox.Show("Error: " + ex.Message); }`:

```sql
SELECT
            P.Name,
            P.Address,
            B.BPS
           FROM PhilitelicBuearu P
           LEFT JOIN BPS B ON P.BPS = B.BPSID
           WHERE BPSID=@id
```

| Param | Source |
|---|---|
| `@id` | `bpsId` = `cmb_BPS.SelectedValue` (`BPS.BPSID`) |

- Returns every `PhilitelicBuearu` row whose `BPS` equals the selected `BPSID` (0, 1 or more rows); `BPSID` is unqualified and resolves to `B.BPSID` (the left join acts as an inner filter). `P.Name` (full officer/bureau name), `P.Address` (comma-separated address lines), `B.BPS` (numeric).
5. `dt.Rows.Count > 0` -> `List<ReportParameter>{ new ReportParameter("p_PrintType", printOption) }`; `LoadReport(dt, "dtOfficerAddress", "Report/rptOfficerAddress.rdlc", reportParams)` (§6.11).
6. Else: `"Is BPS kay koy Address nahi mila."`
7. Any exception (connection/query): `"Error: " + ex.Message` (raw; no logger).

### 2.5 Validations and messages summary (in button order)

| Button | Guard order | Exact message |
|---|---|---|
| Distribution | issue not selected | `Select an Issue Number.` |
| | no rows | `No Distribution record found for this issue.` |
| PromtPrinter | issue or signature not selected | `Please select an Issue Number.` |
| | `txt_DgRefer.Length <= 57` | `Reference  mein kuch naya likhna lazmi hai!` |
| | no rows | `Record nahi mila! Check karein ID: {issueId}` |
| Foundation | issue or signature not selected | `Please select an Issue Number.` |
| | `txt_DgRefer.Length <= 57` | `Reference  mein kuch naya likhna lazmi hai!` |
| | no rows | `Record nahi mila! Check karein ID: {issueId}` |
| NSPC PrintOrder | issue or signature not selected | `Please select an Issue Number.` |
| | stamp option & souvenir option both blank, OR stamp joborder & souvenir joborder both blank | `Please insert Stamp or Souvenir Option and Joborder number fist` |
| | `txt_DgRefer.Length <= 57` | `Reference  mein kuch naya likhna lazmi hai!` |
| | stamp option blank OR stamp joborder blank OR DG reference blank | `Please fill in all the required fields: Stamp Option, Job Order No, Souvenir Option, and DG Reference.` |
| | no rows | `Record nahi mila! Check karein ID: {issueId}` |
| DG Circular | issue or signature not selected | `Please select Issue Number and Signature first.` |
| | `txt_salient.Length <= silnt` (0 in practice) | `Please insert in silent feture msut!` |
| | no rows | `Record nahi mila! Check karein ID: {issueId}` |
| DG Qty | issue or signature not selected | `Please select an Issue Number.` |
| | `txt_salient.Length == silnt` (0 in practice) | `Please insert in silent feture msut!` |
| | no rows | `Pahly Distribution List ki entry kary (No data found for this Issue).{issueId}` |
| Tags | issue not selected | `Please select an Issue Number.` |
| | no rows | `Record nahi mila! Check karein ID: {issueId}` |
| Invoices | issue or signature not selected | `Please select an Issue Number and Signature Authority.` |
| | no rows | `No invoices found for this issue.` |
| Officer Address | BPS not selected | `Select BPS first` |
| | AddressOption cancelled | (silent return) |
| | no rows | `Is BPS kay koy Address nahi mila.` |
| | exception | `Error: {ex.Message}` |

Load/selection errors from `FormLoadingData`: `"Error loading Issues: " + ex.Message`. No field lengths are validated (textboxes have no `MaxLength`).

### 2.6 Tables / columns touched (all read-only)

| Table | Used by | Columns |
|---|---|---|
| `FileIndex` | all + issue combo | `Id, FileNo, FileSubject, FileType` |
| `CommStamp` | issue combo, all reports except Officer Address | `IssueId, IssueNo, FileNo, DateOfIssue` |
| `StockPrice` | Promt/Foundation/NSPC, DGCircular, DGQty, Invoices | `FileNo, StampPrice, SouvenirPrice, FDCPrice, LeafletPrice, PostmarkPrice` |
| `StockPhilQuantity` | Promt/Foundation/NSPC | `FileNo, StampQty, SouvenirQty, FDCQty, LeafletQty, PostMarkQty` |
| `PhilatelicSupply` | Distribution, DGQty, Tags, Invoices | `Id/Address/FileNo/SupplyType`, `StampsQty, FDCQty, LeafletQty, FDCCQty, PostmarkQty`, `InvoiceNo` |
| `PhilitelicBuearu` | Distribution, DGQty, Tags, Invoices, Officer Address | `Id, PhilitelicBuearuName`, `Name, Address, BPS` |
| `IssueMaleList` | Tags, Invoices | `MaleListFileId, Address, DispatchType` |
| `DispatchType` | Tags, Invoices | `ID, DispatchType` |
| `InvoiceRegister` | Invoices | `FileNo, PhiliticBureauName, InvoiceNo, IssueDate, Totalamount, Remarks, SupplyType` |
| `SignatureAuthority` | signature combo | `Id, SignatureAuthority` |
| `BPS` | BPS combo, Officer Address | `BPSID, BPS` |
| `SupplyType` (PSDB legacy) | Distribution only | `Id, SupplyType` - **not available in SupplyDB; rewrite** |

### 2.7 Suggested MVC for Printing (summary; full details in §8)

- `GET /PSIssue/Printing`: `Can("POSTALSTAMP")`; populate `PSIssuePrintingViewModel` with issue options (FileId/IssueDetail/FileType), signature authorities (Id/name, trimmed), BPS options (BPSID 17..22), default DG reference, default salient text, delivery date default/toggle, and the nine button targets. The form posts (`[ValidateAntiForgeryToken]`) to one of nine actions (or one action with a `Report` key); each returns the corresponding print view directly (no redirect - the print view is the response; `Layout = null` + auto `window.print()` like `Views/PSComm/SearchReport.cshtml`), or re-renders/redirects with `TempData["Warning"]` on guard/no rows.
- Server recomputes `FileType` on issue selection (`GET /PSIssue/IssueFile?fileId=` JSON) to toggle the souvenir inputs; guard checks and texts exactly per §2.5. Use the issue dropdown's `FileId` (validate it exists).
- Suggested controller actions / DAL methods / view models: §8.2-§8.4; print views: §6.15.

---

## 3. Issue Mail List - `IssueMaillist.cs`

### 3.1 Purpose and navigation

Shows one row per controlled bureau (rows 1, 3-20; row 2 has no controls), each with a fixed bureau (preselected), `K` (kg) and `G` (grams) numeric fields, and a Dispatch Type dropdown; Save updates `IssueMaleList` rows for the selected bureau addresses; Print opens the consolidated "MAIL LIST" report filtered only by the selected Dispatch Type.

WinForms tab: `[??] Issue MailList` (`Main.cs` line 590). Target: `GET/POST /PSIssue/MailList` + print action (`PSIssue / MailList`). The print is triggered by the "Print" button (`button1`).

### 3.2 UI fields (`IssueMaillist.Designer.cs`)

Form `ClientSize 863 x 1049`, `AutoScaleMode = Font`. `panel1` (Dock Top) holds header/title and `panel2` (Dock Fill, `AutoScroll = true`) holds the rows.

| Control | Type | Text / placeholder | Location | Size | State / notes |
|---|---|---|---|---|---|
| `label10` | Label | `Issue Mail List` | 262, 13 | 312 x 87 | form title |
| `label6` | Label | `Select IssueNo` | 2, 31 | 89 x 15 | caption for `Cmb_IssueNo` |
| `Cmb_IssueNo` | ComboBox `DropDownList` | - | 127, 17 | 129 x 29 | `Tag = "InvoiceControl"`; `FormLoadingData.FillIssueNumbers`: Display `IssueNo - FileSubject`, Value `FileId` (`FileIndex.Id`), `SelectedIndex = -1` |
| `label16` | Label | `DispatchType` | 2, 66 | 81 x 15 | caption for `drop_DisType` |
| `drop_DisType` | ComboBox `DropDownList` | - | 127, 52 | 129 x 29 | `Tag = "InvoiceControl"`; `SELECT ID, DispatchType FROM DispatchType`, Display `DispatchType`, Value `ID`, `SelectedIndex = -1` |
| `button1` | Button | `Print` | 602, 17 | 184 x 43 | print via selected `drop_DisType` (§3.4) |
| `btn_Save` | Button | `Save` | 602, 66 | 184 x 43 | save updates (§3.5) |
| `label31` | Label | `Sr#` | 5, -3 | 26 x 15 | header |
| `label3` | Label | `Philitelic Buearu and Office Name` | 42, -3 | 388 x 29 | header |
| `label2` | Label | `KG` | 494, -3 | 24 x 15 | header above `num_i_K` |
| `label4` | Label | `Gram` | 571, -3 | 38 x 15 | header above `num_i_G` |
| `label5` | Label | `DispatchType` | 649, -3 | 81 x 15 | header above `drop_i_DisType` |
| `flowLayoutPanel1` | FlowLayoutPanel | - | 284, 106 | 270 x 3 | unused in this form |

**Rows** (controls at y = 32, 74, 116, 158, ... 42 px apart; row 2 is completely missing from the Designer, and there are no controls for rows 21-31 even though the code loops to 20/31):

| Row | `drop_i_Phil` (x=42, 388 wide, `Tag = "Phil"`, Designer **`Enabled = false`**) | `num_i_K` (x=480, 60 wide) | `num_i_G` (x=561, 60 wide) | `drop_i_DisType` (x=640, 150 wide) |
|---|---|---|---|---|
| 1 | present | present, max 100000, value 0 | present, max 100000, value 0 | present |
| 2 | **absent** (only the `2` sr# label exists) | absent | absent | absent |
| 3-20 | present | present, max 100000 | present, max 100000 | present |
| 21-31 | absent | absent | absent | absent |

Sr# labels: `label15` `1` (5,36), `label17` `2` (5,74), `label18` `3` (5,124), `label19` `4` (3,166), `label20` `5` (5,208), `label21` `6` (5,250), `label22` `7` (5,292), `label24` `8` (3,334), `label23` `9` (5,376), `label27` `10` (5,418), `label1` `11` (5,460), `label44` `12` (5,502), `label12` `13` (5,544), `label13` `14` (5,586), `label14` `15` (5,628), `label26` `16` (5,670), `label7` `17` (5,712), `label8` `18` (5,754), `label25` `19` (3,796). (Label y-positions do not exactly line up with the control rows because row 2 controls are absent; labels are as in the Designer.) Labels `1`-`19` exist; there is no `20` label text found even though row 20 controls exist at y=788.

NumericUpDown defaults: `Minimum = 0`, `Maximum = 100000`, `DecimalPlaces = 0`; target `IssueMaleList.K` is `tinyint` (0-255) and `G` is `smallint` (0-32767) - values above those limits will fail on Save (§8.7 #12).

### 3.3 Load behaviour and dropdown initialisation

`IssueMaillist_Load`:

```csharp
ThemeManager.ApplyTheme(this);
FormLoadingData.FillIssueNumbers(Cmb_IssueNo);
FillBureauDropdowns();
FillDisTypeDropdowns();
num_1_K.Text = num_1_K.Value.ToString("00");   // "00"
num_1_G.Text = num_1_G.Value.ToString("00");
ApplyGlobalBehavior(this);                      // visual: selects all on Enter (TextBox/NumericUpDown), auto-opens combos on Enter
// then loads drop_DisType:
using (SqlConnection con = new SqlConnection(Db.ConString))
{
    try
    {
        con.Open();
        string query = "SELECT ID, DispatchType FROM DispatchType";
        // fill dt; drop_DisType.DataSource = dt.Copy(); DisplayMember = "DispatchType"; ValueMember = "ID"; SelectedIndex = -1;
    }
    catch (Exception ex) { MessageBox.Show("Error loading Dispatch Types: " + ex.Message); }
}
```

`num_1_K_ValueChanged` (and the G counterpart wired in the Designer) reformats `num_1_K.Text = num_1_K.Value.ToString("00")`; no other numeric formatting.

#### `FillBureauDropdowns()` (no try/catch)

```sql
SELECT Id, PhilitelicBuearuName FROM PhilitelicBuearu
```

For `i = 1..31`, skipping `i == 2, 21, 22, 23`: finds `drop_{i}_Phil`; if present, sets `combo.DataSource = dt.Copy()` (independent copy per combo), `DisplayMember = "PhilitelicBuearuName"`, `ValueMember = "Id"`, then:

```csharp
int targetIndex = i - 1;
if (targetIndex >= 0 && targetIndex < dt.Rows.Count) combo.SelectedIndex = targetIndex;
else combo.SelectedIndex = 23; // literal; throws if fewer than 24 rows
```

So rows 1, 3..20 get the 1st, 3rd..20th returned bureau rows (again index-based; with clustered PK order that is `Id = 1, 3..20`), and the dropdown is disabled so the user cannot change the bureau (it can still be read in code and posted by JS tampering).

#### `FillDisTypeDropdowns()` (no try/catch)

```sql
SELECT ID, DispatchType FROM DispatchType
```

loaded once into `dtAllTypes`. Then for `i = 1..20` (row 2 controls are null, so effectively 1, 3..20):

```csharp
var combo = this.Controls.Find($"drop_{i}_DisType", true).FirstOrDefault() as ComboBox;
var bureauCombo = this.Controls.Find($"drop_{i}_Phil", true).FirstOrDefault() as ComboBox;
if (combo != null && bureauCombo?.SelectedValue != null)
{
    combo.DataSource = dtAllTypes.Copy();
    combo.DisplayMember = "DispatchType";
    combo.ValueMember = "ID";
    // existing saved value for this bureau address (any file, any row):
    string querySelected = "SELECT DispatchType FROM IssueMaleList WHERE Address = @add";
    // @add = bureauCombo.SelectedValue (PhilitelicBuearu.Id)
    // ExecuteScalar -> selectedID
    if (selectedID != null && selectedID != DBNull.Value) combo.SelectedValue = selectedID;
    else combo.SelectedIndex = -1;
}
```

- The preselection is the first `IssueMaleList.DispatchType` for that `Address` across the whole table (not scoped to the selected issue/file, not ordered), so other files' rows for the same bureau can preselect a dispatch type. If no row exists, the combo starts unselected. `SELECT DispatchType` can also return `DBNull.Value` for a row with NULL DispatchType - `ExecuteScalar` returns `DBNull.Value`, treated as "no selection".
- `FillBureauDropdowns` and `FillDisTypeDropdowns` have no `try/catch`; SQL errors surface as unhandled WinForms exceptions.

### 3.4 Print workflow (`button1_Click_1` - "Print")

1. `drop_DisType.SelectedIndex == -1` -> `MessageBox.Show("Please select Dispatch Type first.")`, `drop_DisType.Focus()`, `drop_DisType.DroppedDown = true`, return.
2. `int DistypId = Convert.ToInt32(drop_DisType.SelectedValue);` (`DispatchType.ID`).
3. SQL:

```sql
SELECT
    M.Id AS M_Id,
    M.MaleListFileId,
    M.Address,
    M.K,
    M.G,
    M.DispatchType AS M_DispatchType,
    P.PhilitelicBuearuName AS BureauName,
    D.ID,
    D.DispatchType,
    F.Id AS F_Id,
    F.FileNo

FROM IssueMaleList M  -- Ye wo main table hai jahan se data shuru ho raha hai

LEFT JOIN PhilitelicBuearu P ON M.Address = P.Id
LEFT JOIN DispatchType D ON M.DispatchType = D.ID
LEFT JOIN FileIndex F ON M.MaleListFileId = F.Id

     WHERE M.DispatchType = @dtId
```

| Param | Source |
|---|---|
| `@dtId` | `DistypId` = `drop_DisType.SelectedValue` |

- **Not filtered by the selected issue/file and no `ORDER BY`**: every `IssueMaleList` row in the table with that `DispatchType` is included, even rows belonging to other files (a direct consequence of the update-by-address bug §3.5). Rows print in whatever order SQL Server returns.
- Empty (`dt.Rows.Count == 0`): `"no data found in mailist relating to this issue."`
- Rows > 0: `LoadReport(dt, "dtIssueMaleList", "Report/rptIssueMailList.rdlc")` (§6.12).

### 3.5 Save workflow (`btn_Save_Click_1` - "Save")

1. `Cmb_IssueNo.SelectedIndex == -1` -> `MessageBox.Show("Select Issue No first!", "Missing Information", MessageBoxButtons.OK, MessageBoxIcon.Information)`, return.
2. Opens one connection, no transaction, no `try/catch`, then `for (i = 1; i <= 20; i++)`:

```csharp
var comK = this.Controls.Find($"num_{i}_K", true).FirstOrDefault() as NumericUpDown;
var comG = this.Controls.Find($"num_{i}_G", true).FirstOrDefault() as NumericUpDown;
var dropPhil = this.Controls.Find($"drop_{i}_Phil", true).FirstOrDefault() as ComboBox;
var dropDT = this.Controls.Find($"drop_{i}_DisType", true).FirstOrDefault() as ComboBox;
if (comK != null && comG != null && dropPhil?.SelectedValue != null)
{
    string query = @"UPDATE IssueMaleList
            SET MaleListFileId=@fid,
                K = @k,
                G = @g,
                DispatchType = @DT
            WHERE Address = @ad
            ";
    cmd.Parameters.AddWithValue("@k", (int)comK.Value);
    cmd.Parameters.AddWithValue("@g", (int)comG.Value);
    cmd.Parameters.AddWithValue("@DT", dropDT?.SelectedValue ?? DBNull.Value);
    cmd.Parameters.AddWithValue("@ad", dropPhil.SelectedValue);
    cmd.Parameters.AddWithValue("fid", Cmb_IssueNo.SelectedValue);   // parameter name without '@'
    cmd.ExecuteNonQuery();
}
```

3. After the loop (always, if a connection opened): `MessageBox.Show("MaleList Data successfully updated!")`.

Behavioural facts:

- The `WHERE` clause uses **only `Address`**. Every `IssueMaleList` row for that bureau - across all files and regardless of the issue selected - gets `MaleListFileId` overwritten to the selected `FileId` and `K`/`G`/`DispatchType` overwritten. `K`/`G` are also written onto rows that the selected issue did not create. There is no `MaleListFileId` filter in `WHERE`; there is no rowcount check, so bureaus with no existing row silently do nothing, and the success message is shown regardless. If the target database has rows from multiple issues (or the user saves twice with different issues), earlier issues' rows are reassigned to the latest selected issue.
- `@DT` is `drop_{i}_DisType.SelectedValue` (`DispatchType.ID`) or `DBNull.Value` when the row's dispatch type is unselected.
- `Parameters.AddWithValue("fid", ...)` works because `Microsoft.Data.SqlClient` accepts a parameter name without `@` and matches `@fid`.
- No conversion guard on K/G: the NumericUpDown maximum is 100000 but target `K` is `tinyint` (max 255) and `G` is `smallint` (max 32767); larger values throw a SQL overflow exception (unhandled in WinForms).
- The successfully updated row count is not checked; missing rows (e.g. files distributed before mail-list rows existed, or row for Address 2 which is never inserted by `DistributionList`) produce no error.

### 3.6 Validations and messages

| Trigger | Message (exact) |
|---|---|
| Load `drop_DisType` query fails | `Error loading Dispatch Types: {ex.Message}` (raw) |
| Print, `drop_DisType` not selected | `Please select Dispatch Type first.` |
| Print, no rows | `no data found in mailist relating to this issue.` |
| Save, `Cmb_IssueNo` not selected | `Select Issue No first!` (caption `Missing Information`, Information icon) |
| Save finished loop | `MaleList Data successfully updated!` |
| Save SQL exception | unhandled WinForms exception dialog (no message box in code) |

### 3.7 Tables / columns touched

| Table | Operation | Columns |
|---|---|---|
| `CommStamp` | read (issue combo) | `IssueId, IssueNo, FileNo` |
| `FileIndex` | read (issue combo, print join) | `Id, FileNo, FileSubject` |
| `PhilitelicBuearu` | read (bureau dropdowns, print join) | `Id, PhilitelicBuearuName` |
| `DispatchType` | read (dropdown, preselect, print join) | `ID, DispatchType` |
| `IssueMaleList` | read (present selection + print), **UPDATE** | print: `Id, MaleListFileId, Address, K, G, DispatchType`; update sets `MaleListFileId, K, G, DispatchType` where `Address = @ad` |

### 3.8 Suggested MVC for Mail List (summary; full details in §8)

- `GET /PSIssue/MailList`: build 19 row VMs (rows 1, 3-20; keep the same sr# numbering and bureaus preselect `i-1`), per-row dispatch options with preselection from `SELECT TOP 1 DispatchType FROM IssueMaleList WHERE Address = @add` (or all matching distinct values - decide), header dispatch options, issue options (FileId).
- `POST /PSIssue/MailList` (Save): validate issue selected (`Select Issue No first!`), posted rows for allowed indices only (ignore row 2), numeric bounds `K 0..255`, `G 0..32767`; execute the same update SQL in one transaction. Recommended deliberate fix: scope the `WHERE` by `MaleListFileId = @fid AND Address = @ad` (or rewrite as `UPDATE` by `MaleListFileId` + `Address`; never update other files). If legacy parity is mandatory, keep `WHERE Address = @ad` and document the hazard. Either way set `TempData["Success"] = "MaleList Data successfully updated!"` only if `rowsAffected > 0` (or keep legacy unconditional message; recommended: warn when nothing was updated), then redirect (`MailList`).
- `POST /PSIssue/MailListPrint` (`[ValidateAntiForgeryToken]`): `dispatchTypeId` required (`Please select Dispatch Type first.`); query `IssueMaleList` filtered by `DispatchType` (recommended: also by the selected issue when one is chosen in `Cmb_IssueNo`; legacy ignores it - decide, §8.7 #8) and render `PrintMailList` view (§6.15) with rows or redirect back with `TempData["Warning"] = "no data found in mailist relating to this issue."`.

---
---

## 4. Single Mail List - `SingleMaillist.cs`

### 4.1 Purpose and navigation

Dynamic-row form that builds a **single-file mail list** separate from the controlled-bureau `IssueMaleList`:

1. user selects a file (`Cmb_IssueNo`, labelled `File No`), and a dispatch-type filter (`drop_DisType`);
2. `Add` appends a row of controls to `flowLayoutPanel1`: serial label, bureau dropdown (`drop_n_Phil`, loaded from `PhilitelicBuearu.Address`), `K`, `G`, dispatch dropdown (`drop_n_DisType`);
3. `Print` **truncates the whole `SinglMaleList` table**, inserts the dynamic rows that have a bureau selected, then queries `SinglMaleList` for the selected filter dispatch type and opens `rptSingleMailList.rdlc`.

There is no separate Save button - saving and printing are the same click.

WinForms tab: `tab_4` `Single Mail List` (`Main.cs` line 591). Target: `GET/POST /PSIssue/SingleMail` + print (`PSIssue / SingleMail` in NavCatalog, "Single Mail List").

### 4.2 UI fields (`SingleMaillist.Designer.cs`)

Form `ClientSize 974 x 634`, `AutoScaleDimensions = 9F, 21F`, `AutoScaleMode = Font`, `Text = "SingleMaillist"`.

| Control | Type | Text / label | Location | Size | Notes |
|---|---|---|---|---|---|
| `label6` | Label (bold, underlined) | `File No` | 1, 26 | 45 x 15 | caption for `Cmb_IssueNo` |
| `Cmb_IssueNo` | ComboBox `DropDownList` | - | 115, 12 | 129 x 29 | `Tag = "InvoiceControl"`; at Load filled by `ComboLoad` from `SELECT Id, FileNo FROM FileIndex` (Display `FileNo`, Value `Id`, `SelectedIndex = -1`) - **not** `CommStamp` issue numbers |
| `label16` | Label (bold, underlined) | `DispatchType` | 1, 61 | 81 x 15 | caption for `drop_DisType` |
| `drop_DisType` | ComboBox `DropDownList` | - | 115, 47 | 129 x 29 | `Tag = "InvoiceControl"`; filled at Load from `SELECT ID, DispatchType FROM DispatchType` (Display `DispatchType`, Value `ID`, `SelectedIndex = -1`); this is the **report filter / required selection** |
| `btn_ADDRow` | Button | `Add` | 279, 12 | 184 x 43 | appends one row (§4.3) |
| `btn_Print` | Button | `Print` | 279, 61 | 184 x 43 | truncate + insert + query + report (§4.4) |
| `flowLayoutPanel1` | FlowLayoutPanel | - | 1, 110 | 972 x 469 | empty in Designer; holds the dynamically created rows (no `AutoScroll` set in Designer) |

All dynamic row controls are created in code (§4.3): `lbl` (`"{rowCounter}."`, `AutoSize = true`, `Margin = Padding(0, 8, 0, 0)`), `drop_{n}_Phil` (width 400, `Tag = "Phil"`, `DropDownList`), `num_{n}_K` (width 60, **default** `NumericUpDown`: Minimum 0, Maximum 100, DecimalPlaces 0 - not set in code), `num_{n}_G` (width 60, same defaults), `drop_{n}_DisType` (width 150, `DropDownList`, **no Tag**), `flowLayoutPanel1.SetFlowBreak(dropDis, true)`.

### 4.3 Load and Add workflow

#### `SingleMaillist_Load`

```csharp
ThemeManager.ApplyTheme(this);
ComboLoad(null, drop_DisType, Cmb_IssueNo);
```

#### `ComboLoad(ComboBox? cmb_Phil = null, ComboBox? cmb_DisType = null, ComboBox? cmb_FileNo = null)`

Opens one connection; for each non-null combo runs its query and sets `DisplayMember`, `ValueMember`, `SelectedIndex = -1`:

```sql
-- cmb_Phil (each dynamic row's bureau combo)
SELECT Id, Address FROM PhilitelicBuearu
-- DisplayMember = "Address", ValueMember = "Id"

-- cmb_DisType (header filter AND each dynamic row's dispatch combo)
SELECT ID, DispatchType FROM DispatchType
-- DisplayMember = "DispatchType", ValueMember = "ID"

-- cmb_FileNo (Cmb_IssueNo)
SELECT Id, FileNo FROM FileIndex
-- DisplayMember = "FileNo", ValueMember = "Id"
```

- All three queries have no `ORDER BY`.
- The bureau combo displays the free-text **`Address`** column, not `PhilitelicBuearuName` (the report prints `BureauName` from the join, so the user picks by address text and the report shows the bureau name).
- Any exception → `MessageBox.Show("Database Load Error: " + ex.Message)` (raw). Because the Load call passes all three, a failure on any one aborts the rest of that Load call.

#### `btn_ADDRow_Click` - "Add"

```csharp
if (this.flowLayoutPanel1 == null) { MessageBox.Show("Error: FlowLayoutPanel1 control nahi mila!"); return; }
int numberOfLines = 1;
MessageBox.Show("Total Rows to process: " + (rowCounter - 1).ToString());
for (int i = 0; i < numberOfLines; i++)
{
    Label lbl = new Label(); lbl.Text = rowCounter.ToString() + "."; lbl.AutoSize = true; lbl.Margin = new Padding(0, 8, 0, 0);
    ComboBox dropPhil = new ComboBox(); dropPhil.Name = "drop_" + rowCounter + "_Phil"; dropPhil.Width = 400; dropPhil.Tag = "Phil"; dropPhil.DropDownStyle = ComboBoxStyle.DropDownList;
    NumericUpDown numK = new NumericUpDown(); numK.Name = "num_" + rowCounter + "_K"; numK.Width = 60;
    NumericUpDown numG = new NumericUpDown(); numG.Name = "num_" + rowCounter + "_G"; numG.Width = 60;
    ComboBox dropDis = new ComboBox(); dropDis.Name = "drop_" + rowCounter + "_DisType"; dropDis.Width = 150; dropDis.DropDownStyle = ComboBoxStyle.DropDownList;

    ComboLoad(dropPhil, dropDis, null);          // two SQL round-trips per Add

    this.flowLayoutPanel1.Controls.Add(lbl);
    this.flowLayoutPanel1.Controls.Add(dropPhil);
    this.flowLayoutPanel1.Controls.Add(numK);
    this.flowLayoutPanel1.Controls.Add(numG);
    this.flowLayoutPanel1.Controls.Add(dropDis);
    this.flowLayoutPanel1.SetFlowBreak(dropDis, true);
    rowCounter++;
}
```

- `rowCounter` starts at `1`; `Add` shows the count of rows that exist **before** adding (`0` on first click), then adds row `n = rowCounter` and increments.
- New rows start with **all combos unselected** (`SelectedIndex = -1`), `K = 0`, `G = 0`. There is no row removal, no select-all, no prefill.
- `numK`/`numG` are default NumericUpDowns: **Maximum 100** (not 100000 as in `IssueMaillist`), Minimum 0, 0 decimals. `K`/`G` are cast to `(int)` at save.
- `ComboLoad(dropPhil, dropDis, null)` reloads both lookup tables for every row added (no shared DataTable); a DB error raises one MessageBox per failed call inside the Add click and leaves that row's combo empty.
- Rows live only in the `flowLayoutPanel1` control tree; nothing is persisted until `Print`.

### 4.4 Print/save workflow (`btn_Print_Click`)

1. **Dead guard**: `if (rowCounter < 1)` → `"Please add at least one row before saving!"`, `btn_ADDRow.BackColor = Color.Red; btn_ADDRow.Focus(); return;`. `rowCounter` starts at 1 and only increases, so this can never fire.
2. Guard: `if (Cmb_IssueNo.SelectedIndex == -1 || drop_DisType.SelectedIndex == -1)` → `"Please select Issue No and Dispatch Type first!"`, return.
3. Opens one connection (no transaction, no `using` around commands beyond the individual commands):

```sql
TRUNCATE TABLE SinglMaleList
```

4. `for (int i = 1; i < rowCounter; i++)`: resolves `num_{i}_K`, `num_{i}_G`, `drop_{i}_Phil`, `drop_{i}_DisType` via `this.Controls.Find(name, true).FirstOrDefault()`; if `dropPhil != null && dropPhil.SelectedValue != null`:

```sql
INSERT INTO SinglMaleList (MaleListFileId, Address, K, G, DispatchType)
VALUES (@fid, @ad, @k, @g, @DT)
```

| Param | Value / source |
|---|---|
| `@fid` | `Cmb_IssueNo.SelectedValue` (`FileIndex.Id` - the file) |
| `@ad` | `dropPhil.SelectedValue` (`PhilitelicBuearu.Id` chosen in the row's bureau dropdown) |
| `@k` | `(int)comK.Value` (0..100) |
| `@g` | `(int)comG.Value` (0..100) |
| `@DT` | `dropDT?.SelectedValue ?? DBNull.Value` (row's `DispatchType.ID`, or **NULL** if the row's dispatch combo is unselected) |

- Rows whose bureau combo is still unselected are skipped silently (but the controls exist).
- `catch (Exception ex)` → `MessageBox.Show("Error during saving: " + ex.Message); return;` - **no rollback** (no transaction): the `TRUNCATE` and any inserts already executed remain committed/autocommitted. In SupplyDB `DispatchType` is `NOT NULL`, so an unselected row dispatch (`NULL`) raises a SQL error after the truncate and prior inserts have been applied; the report is then not opened.
- After the connection closes, calls `LoadReportData()`.

#### `LoadReportData` (called after the insert loop)

```csharp
int DistypId = Convert.ToInt32(drop_DisType.SelectedValue);   // header filter dispatch type
```

```sql
SELECT
            M.Id AS M_Id,
            M.MaleListFileId,
            M.Address,
            M.K,
            M.G,
            M.DispatchType AS M_DispatchType,
            P.PhilitelicBuearuName AS BureauName,
            D.DispatchType,
            F.FileNo
        FROM SinglMaleList M
        LEFT JOIN PhilitelicBuearu P ON M.Address = P.Id
        LEFT JOIN DispatchType D ON M.DispatchType = D.ID
        LEFT JOIN FileIndex F ON M.MaleListFileId = F.Id
        WHERE M.DispatchType = @dtId
```

| Param | Source |
|---|---|
| `@dtId` | `DistypId` = `drop_DisType.SelectedValue` (`DispatchType.ID`) |

- `dt.Rows.Count > 0` → `reportForm.LoadReport(dt, "dtISinglMaleList", "Report/rptSingleMailList.rdlc"); reportForm.Show();` (§6.13).
- else → `MessageBox.Show("No data found for report.")`.
- The query has **no `FileIndex`/`MaleListFileId` filter and no `ORDER BY`**: every `SinglMaleList` row with the filter dispatch type is printed. Rows inserted in this click with a different row-level dispatch type remain in the table (until the next Print) but are not in the report; the selected `Cmb_IssueNo` file is not used by the report query at all.

### 4.5 Validations and messages

| Trigger | Message (exact) | Notes |
|---|---|---|
| Load or per-row lookup failure | `Database Load Error: {ex.Message}` | raw; per failed combo fill |
| `Add`, `flowLayoutPanel1` null | `Error: FlowLayoutPanel1 control nahi mila!` | Designer control always exists |
| `Add`, informational | `Total Rows to process: {rowCounter - 1}` | shown before adding; first click `Total Rows to process: 0` |
| `Print`, no rows | `Please add at least one row before saving!` | unreachable (`rowCounter >= 1` always) |
| `Print`, issue/file or filter dispatch not selected | `Please select Issue No and Dispatch Type first!` | |
| `Print`, SQL/insert error | `Error during saving: {ex.Message}` | raw; **truncate not rolled back**; report not opened |
| `Print`, no report rows | `No data found for report.` | |

No validation of `K`/`G` ranges (NumericUpDown enforces 0..100), no requirement that every added row has a bureau or dispatch type, no check that row-level dispatch equals the header filter, no From/To date guard (delivery dates may be past).

### 4.6 Tables / columns touched

| Table | Operation | Columns |
|---|---|---|
| `PhilitelicBuearu` | read (lookups, print join) | `Id, Address, PhilitelicBuearuName` |
| `DispatchType` | read (lookups, print join) | `ID, DispatchType` |
| `FileIndex` | read (file combo, print join) | `Id, FileNo` |
| `SinglMaleList` | **TRUNCATE**, **INSERT**, read (report) | insert: `MaleListFileId, Address, K, G, DispatchType` (identity `Id` skipped); read: all of the above + `Id` |

No triggers (03 §6). `SinglMaleList` has no `Remarks`/date columns.

### 4.7 Suggested MVC for Single Mail List (summary; full details in §8)

- `GET /PSIssue/SingleMail`: `Can("POSTALSTAMP")`; load file options (`SELECT Id, FileNo FROM FileIndex ORDER BY Id` for deterministic order), dispatch options (`DispatchType ORDER BY ID`), bureau address options (`SELECT Id, Address FROM PhilitelicBuearu ORDER BY Id`) once (the legacy `ComboLoad` per Add is just an implementation detail).
- Dynamic rows: server-rendered with JS "Add row" client-side template (no round-trip needed), or POST-back `AddRow`; the model is a `List<PSSingleMailRowInput>` with `BureauId`, `K`, `G`, `DispatchTypeId`; remove-row buttons recommended (legacy has none). Defaults: no row preselected; K/G 0..100 decimal places 0 per legacy NumericUpDown (server validate `0..100`, integer; `K` tinyint, `G` smallint).
- `POST /PSIssue/SingleMail` (`[ValidateAntiForgeryToken]`, the legacy Print click): validate `FileId` selected and `FilterDispatchTypeId` selected (`Please select Issue No and Dispatch Type first!`); validate at least one row exists (friendly; legacy's row guard was dead code) and each kept row has `BureauId` selected (legacy skips rows with no bureau) and, for SupplyDB, a `DispatchTypeId` selected (`NOT NULL`, §7) - or keep legacy NULL insert and surface the DB error (not recommended); run TRUNCATE + inserts in **one transaction** (`DBHelper.ExecuteTransaction`; recommended deliberate fix - legacy truncates without transaction, §8.6); then query report rows for the filter dispatch type and either render the print view directly or redirect to `GET /PSIssue/SingleMailPrint?dispatchTypeId=...` (PRG). No success toast is needed unless Save is split from Print.
- Print query: same SQL as `LoadReportData`, optionally add `ORDER BY M.Id` (legacy has no order). If no rows: `TempData["Warning"] = "No data found for report."` and redirect back. Recommended scope fix: filter by `MaleListFileId = @fileId` too (legacy ignores the selected file in the report and destroys all files' rows) - decide per §8.6 #4.

---

## 5. WNS02 Form - `WNS02.cs`

### 5.1 Purpose and navigation

Input form for the **WADP Numbering System (WNS 02)** notification: user picks a signature-authority officer (display `SignatureAuthority`, value `Name`), a title radio (Mr./Mrs./Ms.), and a From/To date range. `Open Form` queries commemorative stamp issues (FileType 1, 2, 3) with `DateOfIssue` within the range and opens `rptWNS02.rdlc` - one WNS 02 form per issue row. Read-only (no table writes).

WinForms tab: `tab_6` `[??] WNS02 Form` (`Main.cs` line 592). Target: `GET/POST /PSIssue/Wns02` (`PSIssue / Wns02` in NavCatalog, "WNS02 Form").

### 5.2 UI fields (`WNS02.Designer.cs`)

Form `ClientSize 800 x 450`, `AutoScaleDimensions = 9F, 21F`, `AutoScaleMode = Font`, `Text = "WNS02"`. No title label in the Designer.

| Control | Type | Text / label | Location | Size | Notes |
|---|---|---|---|---|---|
| `label3` | Label | `Signature` | 94, 46 | 77 x 21 | caption for `cmb_Signature` |
| `cmb_Signature` | ComboBox (Designer default style = `DropDown`; **not** set to `DropDownList`) | - | 189, 38 | 227 x 29 | Data-bound at Load: `DisplayMember = "SignatureAuthority"`, `ValueMember = "Name"` from `SELECT SignatureAuthority, Name FROM SignatureAuthority` (no `ORDER BY`). **No explicit `SelectedIndex = -1`** - DataSource binding auto-selects the first row when rows exist |
| `groupBox1` | GroupBox | `Title` | 518, 38 | 270 x 127 | contains 3 RadioButtons (mutually exclusive) |
| `ch_Mr` | RadioButton | `Mr.` | 43, 50 | 51 x 25 | within groupBox1; set `Checked = true` at Load |
| `ch_Mrs` | RadioButton | `Mrs.` | 106, 50 | 58 x 25 | within groupBox1 |
| `ch_Ms` | RadioButton | `Ms.` | 176, 50 | 52 x 25 | within groupBox1; `CheckedChanged` wired to empty handler `ch_Ms1_CheckedChanged` |
| `label1` | Label | `From` | 30, 156 | 47 x 21 | |
| `dt_From` | DateTimePicker `Short` | - | 94, 148 | 114 x 29 | Designer does not set `Value` -> default `DateTime.Now` at creation; used in validation |
| `label2` | Label | `To` | 238, 156 | 25 x 21 | |
| `dt_To` | DateTimePicker `Short` | - | 302, 148 | 114 x 29 | default `DateTime.Now` |
| `btn_Open` | Button | `Open Form` | 193, 289 | 243 x 68 | `Click += btn_Open_Click` |

### 5.3 Load behaviour (`WNS02_Load`)

```csharp
ThemeManager.ApplyTheme(this);
ch_Mr.Checked = true;
using (SqlConnection con = new(Db.ConString))
{
    string query = @"SELECT SignatureAuthority, Name FROM SignatureAuthority";
    // fill dt
    cmb_Signature.DisplayMember = "SignatureAuthority";
    cmb_Signature.ValueMember = "Name";
    cmb_Signature.DataSource = dt;
}
```

- `SignatureAuthority` and `Name` are `nchar(100)` in PSDB / `nchar(200)` in SupplyDB → values are blank-padded; trims needed in display/parameters.
- With rows present the combo shows row 1 selected (the first row returned by an unordered `SELECT`); if SupplyDB has zero rows it is unselected and the Print guard triggers. No `try/catch`: a DB failure is an unhandled WinForms exception.
- `ch_Mr` is always checked initially; radio buttons cannot normally be cleared, so `title` is always one of `"Mr."`, `"Mrs."`, `"Ms."` unless no radio is checked (then `""`).

### 5.4 Print workflow (`btn_Open_Click`)

Exact order:

1. Determine title before any validation:
   ```csharp
   string title = "";
   if (ch_Mr.Checked) title = "Mr.";
   else if (ch_Mrs.Checked) title = "Mrs.";
   else if (ch_Ms.Checked) title = "Ms.";
   ```
2. `if (cmb_Signature.SelectedIndex == -1)` → `cmb_Signature.Focus(); cmb_Signature.DroppedDown = true; return;` (**no message**).
3. `if (dt_From.Value.Date >= DateTime.Today)` → `MessageBox.Show("Select date first"); return;` - From must be **strictly before today**. There is **no check** that `dt_From <= dt_To` and no check on `dt_To` (future allowed). With default values (today), this guard always fires until the user changes From to a past date.
4. Query (all parameters typed by `AddWithValue`):

```sql
SELECT
            C.DateOfIssue,
            F.FileSubject,
            P.StampPrice,
            @Signature AS Signature,
            @Name AS Name,
            @title AS Title
            FROM CommStamp C
            INNER JOIN FileIndex F on C.FileNo=F.Id
            LEFT JOIN StockPrice P ON F.Id= P.FileNo
            WHERE CAST(C.DateOfIssue AS DATE) >= @fd
            AND CAST(C.DateOfIssue AS DATE) <= @td
            AND F.FileType IN(1,2,3)
            ORDER BY C.DateOfIssue ASC
```

| Param | Source |
|---|---|
| `@fd` | `dt_From.Value.Date` |
| `@td` | `dt_To.Value.Date` |
| `@Signature` | `cmb_Signature.Text` - the **displayed `SignatureAuthority` text** (not `ValueMember`) |
| `@Name` | `cmb_Signature.SelectedValue` - the selected row's `SignatureAuthority.Name` column (nullable; `DBNull` → NULL parameter) |
| `@title` | `title` (`"Mr."` / `"Mrs."` / `"Ms."` / `""`) |

5. `dt.Rows.Count > 0` → `reportForm.LoadReport(dt, "dtWNS02", "Report/rptWNS02.rdlc"); reportForm.Show();` (§6.14).
6. Else → `MessageBox.Show("No any Commemorative Stamp Issue found in selected Dates.")`.
7. No `try/catch` around the connection/query: SQL errors are unhandled (WinForms thread exception dialog). No state is cleared after printing.

Notes:
- `FileType` 4 (souvenir sheet only) is excluded; 1, 2, 3 included. `LEFT JOIN StockPrice` means issues without a price row still appear (`StampPrice` NULL).
- Date comparison is inclusive on both ends and uses the date part only.
- Each issue row in the range produces its own row in the dataset; the RDLC is designed per-issue (not a list report) - see §6.14.

### 5.5 Validations and messages

| Trigger | Message (exact) | Notes |
|---|---|---|
| `Open Form`, signature not selected | (none) | focuses and opens the dropdown, returns |
| `Open Form`, `dt_From.Value.Date >= DateTime.Today` | `Select date first` | checked after the signature guard, before the query |
| `Open Form`, no rows | `No any Commemorative Stamp Issue found in selected Dates.` | |
| Load/query SQL exception | unhandled WinForms exception (no message box) | not a friendly message |

### 5.6 Tables / columns touched (read-only)

| Table | Columns |
|---|---|
| `SignatureAuthority` | `SignatureAuthority, Name` |
| `CommStamp` | `DateOfIssue, FileNo` |
| `FileIndex` | `Id, FileSubject, FileType` |
| `StockPrice` | `FileNo, StampPrice` |

### 5.7 Suggested MVC for WNS02 (summary; full details in §8)

- `GET /PSIssue/Wns02`: `Can("POSTALSTAMP")`; options = `SELECT Id, SignatureAuthority, Name FROM SignatureAuthority ORDER BY Id` (trim `nchar` for display; keep `Name` raw/trimmed for the report); defaults: Title = Mr., From = today (or yesterday? keep today default and server guard per legacy), To = today. Signature default: legacy first row selected; on the web either preselect the first row or leave unselected and show the legacy focus hint (recommended: unselected + warning if missing, or select index 0 for parity - decide and document). Note: if using `SignatureAuthority.Id` as the posted value, load `Name` and `SignatureAuthority` from the DB by Id (never trust posted display text/value).
- `POST /PSIssue/Wns02` (`[ValidateAntiForgeryToken]`): validate signature selected; validate `From.Date < DateTime.Today` → `Select date first`; query with the same SQL (typed params `SqlDbType.Date` for `@fd`/`@td`, `NVarChar` for signature/name/title); if no rows → `TempData["Warning"]` / model error `No any Commemorative Stamp Issue found in selected Dates.` and re-render; else render the print view (one WNS 02 per row, each starting on a new page) directly.
- Report view: `Views/PSIssue/PrintWns02.cshtml` (table of fields below, checkboxes), `Layout = null`, `window.print()`.

### 5.8 `distribution2.cs` - empty shell, do not port

`FileIndex\distribution2.cs` (+ `distribution2.Designer.cs`) is a second, unreferenced `Form` (ClientSize 800 x 450) with only Designer labels/controls and no business logic; nothing in `Main.cs` or other forms instantiates it. NavCatalog's `PSIssue/Distribution` points to `Distribution` (the `DistributionList` conversion) only. **Do not port `distribution2`.**

---
---

## 6. Reports (12 RDLC files)

### 6.1 How printing works in WinForms

- Every print button builds a `DataTable` with a `SqlDataAdapter` (some with literal parameters) and calls:

```csharp
frmReportView reportForm = new frmReportView();
reportForm.LoadReport(dt, dataSetName, reportPath);          // parameters optional (only rptOfficerAddress)
reportForm.Show();                                           // non-modal, modeless report window
```

- `frmReportView.LoadReport` (see §0.2): `reportViewer1.Reset()`; sets `ReportPath`; clears `DataSources`; adds one `ReportDataSource(dataSetName, dt)`; `SetParameters(parameters)` when supplied; `RefreshReport()`. Errors → `MessageBox.Show("Error: " + ex.Message)`. Printing/saving/exporting is done from the ReportViewer toolbar; there is no server-side print.
- Report files live in `FileIndex\Report\*.rdlc`. Only the 12 below belong to this group. (`rptCommSearch`, `rptfileregistor`, `rptFileSearch`, `rptInvoiceRegister`, `rptPhildetail`, `rptPInvoiceReminder`, `rptStationery`, `SingleInvoice` in the same folder belong to other modules.)
- **All 12 reports have `Filter=0`** - no RDLC filters, no subreports; every filter is in the SQL that fills the `DataTable`. None of the 12 declares a report parameter except `rptOfficerAddress` (`p_PrintType`).
- Dates/dynamic labels: `Globals!ExecutionTime` (render time), `Now()`, `RowNumber(Nothing)`, `CountRows("dataset")`, `First(field, "dataset")`, `Sum(IIF(...), "dataset")`.
- The 12 backends never writes to DB. `IssuePrinting` buttons are pure read+render; `SingleMaillist` Print writes before reading.
- **Dataset-vs-query mismatches** exist (declared dataset fields not supplied by SQL are harmless unless referenced; supplied columns not declared are ignored by the RDLC). Each subsection lists both.

**Embedded VB code in 5 reports** (must be ported to C# helpers for web):

| RDLC | Function(s) | Behaviour |
|---|---|---|
| `rptPromtPPO` | none | - |
| `rptFoundtionPO`, `rptIssueInvoice` | `IntegerToWords(amount As Decimal)` + `NumberToWords(Integer)` | `floor(amount)`, paisa = `CInt((amount − floor)*100)`, words = `NumberToWords(intPart)`; if paisa > 0 appends `" and " + NumberToWords(paisa) + " Paisa"`. `rptIssueInvoice` appends `" Only"`; `rptFoundtionPO` does **not** (returns words only). `NumberToWords`: units 0-19, tens 20-90 with `-unit`; `<1000` → `"X Hundred Y"`; `<1,000,000` → `"N Thousand M"`; **else** returns the raw number string (`num.ToString()`). |
| `rptNSPCPrintOrder` | `AmountToWords(n As Double)` | Lakh-scale: `Lac` (>=100000), `Thousand`, `Hundred`, then units/tens, `"and"` before final remainder, `""` for n <= 0. Used with `& " Only"` in expressions. Not the same algorithm as `Helpers.AmountToWords` (which says "Thousand/Million" and handles full rupee/paisa). |
| `rptIssueMailList`, `rptSingleMailList` | `IntegerToWords(num As Integer)` | units <20, tens with hyphen <100, **else** raw number string; always appends `" Only"`. Used for `CountRows(...)`. |

Web port note: `Helpers.AmountToWords.Convert(object?)` returns "Number … Paisa Only" with a million/thousand algorithm (and "Zero Only"); `Helpers.DocumentPrintFormat` has `Int`, `Decimal`, `Number`, etc. For the 4 letters/mail lists, verify whether exact legacy wording is required (e.g. "Lac" vs "Lakh", raw number >99/1,000,000, "Only" suffix) before reusing `AmountToWords.Convert` - some outputs differ from the embedded VB, so consider small dedicated helpers for exact parity (see §8.3).

### 6.2 `rptSupply.rdlc` - Distribution List (from `btn_Distribution`)

- **Path/dataset:** `Report/rptSupply.rdlc`; dataset **`dtSupply`**; no parameters; no embedded code.
- **Called from:** `IssuePrinting.btn_Distribution` (§2.4.1) after `WHERE PS.FileNo = @id AND S.Id IN(1,2)`; `@id = FileIndex.Id`.
- **Page:** margins L/T/R/B 0.25in; BodyH 2.51389in; no PageBreak.
- **Dataset declared (14):** `F_Id, FileNo, FileSubject, P_Id, BureauName, Address, StampsQty, FDCQty, LeafletQty, PostmarkQty, S_Id, SupplyType, IssueNo, FDCCQty`.
- **SQL supplies (13):** `F_Id, FileNo, FileSubject, BureauName, IssueNo, StampsQty, FDCQty, LeafletQty, FDCCQty, PostmarkQty, S_Id, SupplyType, OrderNo`. Not supplied: `P_Id, Address` (declared but unused by layout). Layout uses: `BureauName, SupplyType, StampsQty, FDCQty, LeafletQty, FDCCQty, PostmarkQty` (detail); `FileNo, IssueNo, FileSubject, S_Id` (header/totals).
- **Header textboxes:**
  - `PAKISTAN POST` / `OFFICE OF THE CHIEF CONTROLLER OF STAMPS` / `St-3, Secor-26 Korangi Industrial Area, Karachi` (typo "Secor" as in file).
  - `=First(Fields!FileNo.Value, "dtSupply")` top-left; `=Format(Globals!ExecutionTime, "dd-MMM-yyyy")` top-right.
  - `IssueNo` label + `=First(Fields!IssueNo.Value, "dtSupply")`; `Subject` label + `=UCase(First(Fields!FileSubject.Value, "dtSupply"))`.
- **Tablix `Tablix1` (dataset `dtSupply`), 9 columns** (widths: 0.2326, 3.90956, 0.7883, 0.52781 ×4, 0.52781, 0.38362 in):

| # | Header (verbatim) | Row expression |
|---|---|---|
| 1 | `Sr#` | `=RowNumber(Nothing)` |
| 2 | `Philitelic Bureau Name` | `=Fields!BureauName.Value` |
| 3 | `Supply Type` | `=Fields!SupplyType.Value` |
| 4 | `Stamps` | `=Fields!StampsQty.Value` |
| 5 | `FDC` | `=Fields!FDCQty.Value` |
| 6 | `Leaflet` | `=Fields!LeafletQty.Value` |
| 7 | `FDC(Cancelld)` | `=Fields!FDCCQty.Value` |
| 8 | `Postmark Qty` | `=Fields!PostmarkQty.Value` |
| 9 | `Remark` | blank (`Textbox20` empty) |

- **Totals/Balance (below tablix):** `Total:-` row and `Balance:-` row.
  - Total cells = `Sum(IIF(Fields!S_Id.Value = 2, Fields!<qty>.Value, 0), "dtSupply")` for Stamps, FDC, Leaflet, FDCC, Postmark (i.e. total **Supply** qty where `S_Id = 2`).
  - Balance cells = `Sum(IIF(Fields!S_Id.Value = 1, VAL(Fields!<qty>.Value), 0), "dtSupply") - Sum(IIF(Fields!S_Id.Value = 2, VAL(Fields!<qty>.Value), 0), "dtSupply")` for the five columns (Receive minus Supply; the `VAL(...)` wrapper is in the file exactly). Note balance is computed over `S_Id` 1 vs 2 even though the SQL filter is `S.Id IN (1,2)`, so the total row treats `S_Id = 2` as Supply and the balance subtracts it.
- **Data order:** `ORDER BY SortTable.OrderNo ASC` (SQL). Bureaus not matching any `SortTable` entry have `OrderNo NULL` and sort **first** (SQL Server ASC), though the SQL comment says `"wo aakhir mein (99)"` ("at the end"); also rows only survive when matched by `S.Id IN (1,2)` AND `SortTable.SID IS NULL OR S.Id = SortTable.SID`.
- **SupplyDB compatibility:** see §2.4.1/§0.3 - the join `LEFT JOIN SupplyType S ON S.Id = PS.SupplyType` and filter `S.Id IN(1,2)` must be rewritten (`PS.SupplyType IN (1,2)`, `S_Id = PS.SupplyType`, `SupplyType` text via `PostalStampLegacy.SupplyTypeSql`). Header total/balance then still work off `S_Id` (= `PhilatelicSupply.SupplyType`). Recommend `ORDER BY ISNULL(SortTable.OrderNo, 99)` if "unmatched last" was the real intent (§8.6 #9).
- **Web print view content:** A4 portrait/landscape table with the same 9 headers, `Sr#`, formatted date `dd-MMM-yyyy`, FileNo, IssueNo, Subject (upper-case), totals row "Total:-" and "Balance:-" with 5 numeric columns, Remark blank. No page break.

### 6.3 `rptPromtPPO.rdlc` - Prompt Printers Print Order (from `btn_Promtprinter`)

- **Path/dataset:** `Report/rptPromtPPO.rdlc`; dataset **`dtPrintOrder`**; no params; no code.
- **Called from:** `IssuePrinting.btn_Promtprinter` (§2.4.2).
- **Page:** margins L0.5 T0.2 R0.5 B2in; BodyH 6.21528in; page width/height not set in RDLC.
- **Dataset declared/supplied (19, exact match):** `F_Id, FileNo, FileSubject, DateOfIssue, SignatureAuthority, StampQty, SouvenirQty, StampPrice, SouvenirPrice, FDCQty, LeafletQty, PostMarkQty, DGReference, StampOption, JoborderNo, SouvenirOption, FileType, SouvenirJoborderNo, DeliveryDate`.
- **Layout (two textboxes, letter-style page):**
  - Main letter `Textbox1`: `PAKISTAN POST` / `OFFICE OF THE CHIEF CONTROLLER OF STAMPS` / `St-3, Sector-26 Korangi Industrial Area, Karachi` / `Ps.13-9/2003(Part)/2023-24 Dated the` + `=Format(Globals!ExecutionTime, "dd-MMM-yyyy")` / `SUB: -` / `PRINTING AND SUPPLY OF FDC'S AND LEAFLETS REGARDING` / `=UCase(Fields!FileSubject.Value)` / `THE DATE OF ISSUE IS (` + `=Format(Fields!DateOfIssue.Value, "dd-MM-yy")` + `).` / `Ref: -` + `=Fields!DGReference.Value` / paragraph "Please print and supply FDCs and Leaflets of the above-mentioned Commemorative Postage Stamp, on the approved rates and design in the quantity as mentioned below against each: -" / `1. FDCs` + `=Format(Fields!FDCQty.Value,"#,##0")` / `100 GSM imported paper.` / `2. Leaflets` + `=Format(Fields!LeafletQty.Value, "#,##0")` + `(Three Fold) -do-` / `=Fields!DeliveryDate.Value` + penalty paragraph ("…risk and penalty of 2% of the face value of the order will be deducted from your other routine bills.") / material return paragraph / `=Fields!SignatureAuthority.Value` / `M/s. Prompt Printers / 1st Floor, Imam Manzil, / Campbell Road, / Karachi` / `Copy to: -` 1. `The Junior Accountant % C.C.S Karachi for information and necessary action.` 2. `Commemorative Issue File No. Ps.3-44/2024for record.` (spacing as in file).
  - `Textbox2` (top-right stamp): `"CONFIDENTIAL"` / `Most Immediate` / `MOST IMMEDIATE TASK`.
- **Note:** SQL fetch parameters `StampOption`, `JoborderNo`, `SouvenirOption`, `SouvenirJoborderNo`, `StampQty`, `SouvenirQty`, `StampPrice`, `SouvenirPrice`, `FileType`, `FileNo`, `F_Id` are present in the dataset but **not referenced by the layout** (except those listed above). Only `FileSubject, DateOfIssue, DGReference, FDCQty, LeafletQty, DeliveryDate, SignatureAuthority` affect the printout (and `DeliveryDate` is the prebuilt phrase from §2.4.2).

### 6.4 `rptFoundtionPO.rdlc` - Pakistan Post Foundation Print Order (from `btn_Foundation`)

- **Path/dataset:** `Report/rptFoundtionPO.rdlc` (file name spelled "Foundtion"); dataset **`dtPrintOrder`**; no params; embedded `IntegerToWords` (§6.1).
- **Called from:** `IssuePrinting.btn_Foundation` (§2.4.3), same 19-field dataset as §6.3.
- **Page:** 8in wide; margins L0.5 T0.2 R0.5 B2in; BodyH 6.21528in.
- **Layout (single textbox):**
  - `MOST IMMEDIATE TASK` / `PAKISTAN POST` / `OFFICE OF THE CHIEF CONTROLLER OF STAMPS` / `St-3, Sector-26 Korangi Industrial Area, Karachi`.
  - `=First(Fields!FileNo.Value, "dtPrintOrder")` + `Dated the` + `=Format(Globals!ExecutionTime, "dd-MMM-yyyy")`.
  - `SUB: -` + `=UCase(Fields!FileSubject.Value)`; `Ref: -` + `=Fields!DGReference.Value`.
  - Body: `The competent authority has been pleased to order the manufacturing of (` + `=Int(Fields!PostMarkQty.Value)` + `)` + `=Code.IntegerToWords(CDec(Fields!PostMarkQty.Value))` + `Special Postmarks/Cancellers for all Pakistan Philatelic Bureaus i.e., Lahore, Multan, Quetta, Faisalabad, Khairpur, Peshawar, Mardan, Rawalpindi, Bahawalpur, Hyderabad, Sargodha, Gujranwala, Gujrat, Sialkot, Sukkur, Murree, National Philatelic Bureau Islamabad, two for Karachi GPO's (one without handle and other with handle) and Post Mall Gulberg Lahore.`
  - `2. Kindly provide a specimen of the negatives for proof-reading before manufacturing of Special Postmarks/Cancellers, by and all physical cancellers by immediate.`
  - `3. It is, therefore, requested the Special Postmarks/Cancellers after approval may be completed and supplied to this office` + `=Fields!DeliveryDate.Value` + `.` / `Date of issue is` + `=Format(Fields!DateOfIssue.Value, "dd-MM-yyyy")`.
  - `=Fields!SignatureAuthority.Value` / `To, The General Manager, Pakistan Post Foundation (P.D), Karachi.` / `Copy to; - The Junior Accountant o/o the Chief Controller of Stamps Karachi.`
- **Quirk:** `Code.IntegerToWords` here returns words **without** "Only" and repeats the qty count; uses `PostMarkQty` and `DeliveryDate` (passed by `btn_Foundation` as `"by the first half of dd-MM-yyyy"` / `"Immediately"`). `FDCQty, LeafletQty, prices, options` are not printed. Not a tabular report.

### 6.5 `rptNSPCPrintOrder.rdlc` - NSPC Print Order (from `btn_Printorder`)

- **Path/dataset:** `Report/rptNSPCPrintOrder.rdlc`; dataset **`dtPrintOrder`** (19 fields, same as §6.3); no params; embedded `AmountToWords` (§6.1).
- **Called from:** `IssuePrinting.btn_Printorder` (§2.4.4).
- **Page:** 8in wide, BodyH 11in; three full-page letter textboxes `Textbox1`, `Textbox2`, `Textbox3` with `Hidden` expressions on `FileType` (so exactly one letter is visible per dataset row):

| Textbox | Foreign `Hidden` expression (verbatim) | Shown when `FileType` | Content |
|---|---|---|---|
| `Textbox1` | `=IIF(Fields!FileType.Value = 1 OR Fields!FileType.Value = 3 , False, True)` | 1 or 3 | Stamp-only letter: `Most Immediate` / `Time Sensitive Task` header, FileNo, date, `SUB: -` + subject, `Ref: -` + `DGReference`, design option `StampOption`, Commemorative Postage Stamp job order `JoborderNo`, stamp denomination `Rs.` + `=Int(Fields!StampPrice.Value)` + `/-` printed qty `=Format(Fields!StampQty.Value, "#,##0")` + `=Code.AmountToWords(Fields!StampQty.Value) & " Only"`, issue date `Format(DateOfIssue,"dd-MM-yy")`, supply completion `DeliveryDate`, CD request paragraph, complimentary 1%/5000 stamps paragraph, `SignatureAuthority`, addressee `Mr. Naveed Ahmed Khawaja / Director (Supply Chain) / Pakistan Security Printing Corporation, / Jinnah Avenue, Malir Halt, / Karachi.`, `Copy forwarded to:` list (Director International Postal Services; Junior Accountant; Store Keeper; Asstt Supdt (Stamps) General Branch; Asstt Supdt (Stamps) CCS deputed at PSPC), `Encl: (One approved color folder)`. |
| `Textbox2` | `=IIF(Fields!FileType.Value = 2, False, True)` | 2 | Combined Stamp + Souvenir Sheet letter: both `StampOption`/`JoborderNo` and `SouvenirOption`/`SouvenirJoborderNo`, `StampPrice`/`StampQty`/`AmountToWords`, `SouvenirPrice`/`SouvenirQty`/`AmountToWords`, `DateOfIssue` `dd-MM-yy`, `DeliveryDate`, CD request for both designs, complimentary paragraph, `SignatureAuthority`, same addressee, copy list, `Encl: (Two approved color folder)`. |
| `Textbox3` | `=IIF(Fields!FileType.Value = 4, False, True)` | 4 | Souvenir-sheet-only letter: `SouvenirOption` + `SouvenirJoborderNo`, `SouvenirPrice` `/-` and `SouvenirQty` + `AmountToWords(...) & " Only"`, `DateOfIssue` raw (`=Fields!DateOfIssue.Value`, not formatted), `DeliveryDate`, CD request, `SignatureAuthority`, same addressee/copy list. |

- Common header on all three: `Most Immediate` / `Time Sensitive Task` / `PAKISTAN POST` / `OFFICE OF THE CHIEF CONTROLLER OF STAMPS` / `St-3, Sector-26 Korangi Industrial Area, Karachi` / `=First(Fields!FileNo.Value, "dtPrintOrder")` + `Dated the` + `=Format(Globals!ExecutionTime, "dd-MMM-yyyy")`.
- **Quirk:** if `FileType` were outside 1-4 all three letters would be hidden (query restricts `F.FileType IN (1,2,3,4)` so not reachable). The `AmountToWords` letter formatting differs from `rptIssueInvoice`; `Textbox3` leaves `DateOfIssue` unformatted.

### 6.6 `rptDGCircular.rdlc` - Director General Circular (from `btn_DGCircular`)

- **Path/dataset:** `Report/rptDGCircular.rdlc`; dataset **`dtDGCircular`**; no params; no code.
- **Called from:** `IssuePrinting.btn_DGCircular` (§2.4.5). Note `txt_salient` is only used for the length guard, **not** passed to this report.
- **Page:** 8.27in × 11.69in (A4 portrait), margins 0.25in all; page body holds **three stacked page-length textboxes** (`Textbox4`, `Textbox6`, `Textbox2`), each ~10.8in tall, so ReportViewer paginates them one after another.
- **Dataset declared (11):** `F_Id, FileNo, FileSubject, DateOfIssue, IssueYear, StampPrice, SouvenirPrice, FDCPrice, LeafletPrice, SignatureAuthority, Address`.
- **SQL supplies (9):** `F_Id, FileNo, FileSubject, DateOfIssue, SignatureAuthority, StampPrice, SouvenirPrice, FDCPrice, LeafletPrice` (`IssueYear`, `Address` declared but not supplied or used in layout).
- **Common expression** (used in all three letters for the "subject" after removing the legacy prefix): `Trim(Replace(Replace(Replace(Replace(Replace(Fields!FileSubject.Value, "Issuance the Commemorative Postage Stamp with Souvenir Sheet", ""), "Issuance the Commemorative Postage Stamp", ""), "Issuance of the Commemorative Postage Stamp and Souvenir Sheet",""), "Issuance the Special Postage Stamp", ""), "Issuance the Commemorative Souvenir Sheet", ""))` - if `FileSubject` has none of these exact prefixes, the full subject is printed.
- **`Textbox4` - DG Circular (page 1):**
  - `PAKISTAN POST` / `Director General Circular No.____________________` / `Islamabad Dated. ______________________.` / `=Format(Now(), "yyyy")` / dotted line.
  - `Pakistan Post is issuing a Commemorative Postage Stamp of Rs.` + `=Int(Fields!StampPrice.Value)` + `/- denomination` + `“` + **common expression** + `”`.
  - `Salient Features and a description of the Commemorative Postage Stamp are included in the POSTAL NOTICE. The Commemorative Postage Stamp will be available for sale from` + `=Format(Fields!DateOfIssue.Value,"dd/MM/yyyy")` + `at all the important Post Offices in Pakistan...` (not before date paragraph).
  - First day cover/leaflet paragraph with `=Int(Fields!FDCPrice.Value)` `/-` and `=Int(Fields!LeafletPrice.Value)` `/-`, cash recovery paragraph, special postmark bureau list (Karachi, Lahore, Multan, Bahawalpur, Khairpur, Faisalabad, Hyderabad, Rawalpindi, Gujrat, Gujranwala, Sialkot, Sargodha, Peshawar, Mardan, Sukkur, Murree, Quetta GPOs, Post Mall Gulbarg Lahore, National Philatelic Bureau Islamabad).
  - `=Fields!SignatureAuthority.Value`, `=Fields!FileNo.Value` + `Karachi dated` + `=Format(Globals!ExecutionTime, "dd-MMMM-yyyy")`.
  - Addressee/advance-copy list (DG Pakistan Post Islamabad; Postmasters General; Director Postal Staff College; Principals Postal Training Centres; Director Inland Mail; Chief/Senior Postmasters; Managers Philatelic Bureaus; Deputy Controller of Stamps; Store Keeper; Supdt. Procurement Branch; A.S.S General Branch).
- **`Textbox6` - Press Note (page 2):**
  - `PAKISTAN POST` / `PRESS NOTE` / `SUB:` + `=UCase(Fields!FileSubject.Value)`; `Pakistan Post is issuing a Commemorative Postage Stamp of Rs.` + `=Int(Fields!StampPrice.Value)` + `/- denomination` + `“` + common expression + `”`; available for sale from "the above-mentioned date" paragraph; special postmark list; `=Fields!SignatureAuthority.Value`; `=Fields!FileNo.Value` + `Karachi dated` + `=Format(Globals!ExecutionTime, "dd-MMMM-yyyy")`; long `Copy forwarded to the:` list (UPU Berne, Group Officers, Postmasters General, Store Keeper, Managers Philatelic Bureaus, DG External Publicity, DG (Information) PID, Provincial Press Information Departments, Regional DPMG, Office Copy).
- **`Textbox2` - Office of the Chief Controller letter (page 3):**
  - `PAKISTAN POST` / `OFFICE OF THE CHIEF CONTROLLER OF STAMPS` / `St-3, Sector-26 Korangi Industrial Area, Karachi` / `=Fields!FileNo.Value` + `Karachi dated` + `=Format(Globals!ExecutionTime, "dd-MMMM-yyyy")` / `SUB:` + `=UCase(Fields!FileSubject.Value)`.
  - Stamp price paragraph with common expression; numbered list 1-19 of Philatelic Bureaus/offices using the special postmark (Karachi 2 "One without bundle", Lahore 1, Rawalpindi 1, Peshawar 1, Quetta 1, Mardan 1, Multan 1, Bahawalpur 1, Murree 1, Faisalabad 1, Gujrat 1, Gujranwala 1, Sialkot 1, Sargodha 1, Hyderabad 1, Sukkur 1, Khairpur 1, Post Mall Gulberg Lahore 1, National Philatelic Bureau Islamabad GPO 1); return instruction; `=Fields!SignatureAuthority.Value`; `The Manager, Philatelic Bureau, Karachi, Lahore, Quetta, ... Islamabad.`; copy to list.
- **Quirks:** `Format(Now(), "yyyy")` uses the render-time year, unrelated to `DateOfIssue`; the three letters are static boilerplate + the fields above (`SouvenirPrice`, `FDCPrice`, `LeafletPrice`, `StampPrice`, `FileSubject`, `DateOfIssue`, `FileNo`, `SignatureAuthority`); `IssueYear`/`Address` unused.

### 6.7 `rptDGQty.rdlc` - DG Quantity Circular / Postal Notice (from `btn_DGQty`)

- **Path/dataset:** `Report/rptDGQty.rdlc`; dataset **`dtDGQty`**; no params (but the query passes `@sl` = `txt_salient.Text`, mapped to `SalientFeatures`); no code.
- **Called from:** `IssuePrinting.btn_DGQty` (§2.4.6) - rows per `PhilatelicSupply` row with `SupplyType = 2` and `Address NOT IN (24,25)` for the issue.
- **Page:** 8in wide, BodyH 20.41236in; one tablix `Tablix1` (Details group, **PageBreak Between**) containing four textboxes: `Textbox2` (Postal Notice head), `Textbox3` (`SalientFeatures`), `Textbox4` (Postal Notice continuation/signature), `Textbox1` (covering letter to bureau). PageBreak Between means **each detail row starts on a new page** (one form set per Supply row, although the letter text is the same except `BureauName`).
- **Dataset declared (16):** `F_Id, FileNo, FileSubject, DateOfIssue, IssueYear, SignatureAuthority, BureauName, StampsQty, FDCQty, LeafletQty, FDCCQty, StampPrice, SouvenirPrice, FDCPrice, LeafletPrice, SalientFeatures`.
- **SQL supplies (15, no `IssueYear`):** `F_Id, FileNo, FileSubject, DateOfIssue, SignatureAuthority, SalientFeatures, BureauName, StampsQty, FDCQty, LeafletQty, FDCCQty, StampPrice, SouvenirPrice, FDCPrice, LeafletPrice`. Layout uses: `FileSubject, DateOfIssue, SignatureAuthority, BureauName, FDCQty, LeafletQty, FDCPrice, LeafletPrice, StampPrice, SalientFeatures` (`FDCQty`/`LeafletQty` in the covering letter; `StampsQty`/`FDCCQty`/`SouvenirPrice` not referenced).
- **`Textbox2` (Postal Notice):**
  - `PAKISTAN POST` / `OFFICE OF THE CHIEF CONTROLLER OF STAMPS` / `St-3, Sector-26 Korangi Industrial Area, Karachi` / ` Postal Notice_______________________` / `Islamabad dated_____________________` / `=Format(Now(), "yyyy")` + `.` / `SUB:` + `=UCase(Fields!FileSubject.Value)` + `.`
  - `Pakistan Post is issuing a Commemorative Postage Stamp of Rs.` + `=Int(Fields!StampPrice.Value)` + `/- denomination “` + **prefix-trimmed FileSubject** (same 5-Replace chain as §6.6) + `.”` / `The Salient Features and description of the Commemorative Postage Stamp are as under.` / `SALIENT FEATURES`.
- **`Textbox3`:** `=Fields!SalientFeatures.Value` (the full posted salient-features multiline text, Courier New per RDLC style - verify font; prints in place).
- **`Textbox4` (continuation):**
  - `This Commemorative Postage Stamp will be available for sale on` + `=Format(Fields!DateOfIssue.Value,"dd-MM-yyyy")` + `at all important Post Offices in Pakistan. The first day issue covers and Leaflets @ Rs.` + `=Int(Fields!FDCPrice.Value)` + `/- and Rs.` + `=Int(Fields!LeafletPrice.Value)` + `/- respectively are also being brought out.`
  - Special postmark paragraph (same office list as §6.6); `=Fields!SignatureAuthority.Value`; `=Fields!FileNo.Value`; `Karachi dated` + `=Format(Globals!ExecutionTime, "dd-MMMM-yyyy")`.
- **`Textbox1` (covering letter, next page):**
  - Header, `=Fields!FileNo.Value`, `Karachi dated` + `=Format(Globals!ExecutionTime, "dd-MMMM-yyyy")`, `SUB:` + `=UCase(Fields!FileSubject.Value)` + `.`
  - `____` + `=Fields!FDCQty.Value` + `______First day issue cover and ____` + `=Fields!LeafletQty.Value` + `___ Leaflets on the above subject are sent herewith. The price of the First day of issue covers and Leaflets is Rs.` + `=Int(Fields!FDCPrice.Value)` + `/- and Rs.` + `=Int(Fields!LeafletPrice.Value)` + `/- respectively. ...` sale procedure paragraphs; fortnightly statement paragraph; `Receipt of the material may kindly be acknowledged.`
  - `=Fields!SignatureAuthority.Value`; `To,`; addressee = `IIF(InStr(Fields!BureauName.Value, ",") > 0, Split(Fields!BureauName.Value, ",").GetValue(0), Fields!BureauName.Value )& ","` and next line `IIF(InStr(Fields!BureauName.Value, ",") > 0, Split(Fields!BureauName.Value, ",").GetValue(1), Fields!BureauName.Value)` (BureauName split at the first comma into two lines; falls back to the whole name if no comma).
  - `Copy along with distribution list of the first-day covers and leaflets forwarded to the:` list.
- **Quirks:** `SalientFeatures` is repeated in the dataset for every Supply row and printed in the Postal Notice; PageBreak between rows prints the whole 4-textbox set for each row (multiple Supply rows -> repeated identical notices). `Format(Now(), "yyyy")` uses render-time year. The report's SQL excludes Address 24, 25 (bureaus) and `SupplyType` other than 2.

### 6.8 `rptTag.rdlc` - Tags (from `btn_Tags`)

- **Path/dataset:** `Report/rptTag.rdlc`; dataset **`dtTag`**; no params; no code.
- **Called from:** `IssuePrinting.btn_Tags` (§2.4.7) - rows per `PhilatelicSupply` row with `SupplyType IN (1,2)`, `Address <= 20`, for the issue, joined to `IssueMaleList` by file only (`M.MaleListFileId = PS.FileNo`) and `DispatchType`.
- **Page:** 8in wide; BodyH 3.94041in; single-cell tablix `Tablix1` (dataset `dtTag`).
- **Dataset declared (7):** `F_Id, FileNo, InvoiceFileNo, D_Id, D_DispatchType, InvoiceNo, BureauName`.
- **SQL supplies (10):** `F_Id, FileNo, InvoiceFileNo, InvoiceNo, Address, SignatureAuthority, BureauName, D_Id, D_DispatchType, M_DispatchType` (the extra `Address`, `SignatureAuthority`, `M_DispatchType` are undeclared in the dataset and ignored; layout references only `FileNo`, `D_DispatchType`, `BureauName`).
- **Layout (per row = one tag):**
  - `One Special ` + `=Fields!D_DispatchType.Value` (e.g. "One Special By Air").
  - `To,`.
  - `=Split(CStr(Fields!BureauName.Value), ",")(0) & ","` and `=Split(CStr(Fields!BureauName.Value), ",").GetValue(1)` (bureau name split at first comma: two lines).
  - `Weight K.G Gram` + blank space for writing.
  - `=First(Fields!FileNo.Value)` in a tall, narrow textbox (0.333in × 2.535in) with `WritingMode = Vertical` (vertical text on the right side), font 14pt underlined centered.
- **Data multiplication risk:** because `IssueMaleList` is joined only on `MaleListFileId = PS.FileNo` (no Address match), each Supply row is duplicated once per mail-list row of that file (19 rows from DistributionList); each copy prints a tag with whatever `D_DispatchType` that mail-list row has. If dispatch is NULL for all rows, `One Special ` prints with blank dispatch type. `Split(...).GetValue(1)` requires a comma in `BureauName` (else report expression error / blank - check against SupplyDB data; legacy assumes "Name, Address" style names).

### 6.9 `rptIssueInvoice.rdlc` - Issue Invoices (from `btn_Invoices`)

- **Path/dataset:** `Report/rptIssueInvoice.rdlc`; dataset **`dtIssueInvoice`**; no params; embedded `IntegerToWords` (Decimal, appends `" Only"`) + `NumberToWords` (§6.1).
- **Called from:** `IssuePrinting.btn_Invoices` (§2.4.8); rows from `InvoiceRegister` joined to `PhilatelicSupply`/`FileIndex`/`StockPrice`/`IssueMaleList`/`DispatchType`.
- **Page:** margins 0.5in all; BodyH 9.88542in; tablix `Tablix1` (dataset `dtIssueInvoice`) with **PageBreak Between** detail rows -> one invoice per page.
- **Dataset declared (18):** `F_Id, FileNo, BureauName, InvoiceNo, IssueDate, Totalamount, Remarks, FDCPrice, LeafletPrice, PostMarkPrice, FDCQty, LeafletQty, FDCCQty, PostmarkQty, D_Id, D_DispatchType, FileSubject, SignatureAuthority`.
- **SQL supplies (20):** the 18 above plus `StampsQty`, `DispatchType` (M.DispatchType) (both undeclared in dataset; ignored by layout). Layout uses all declared fields except `F_Id` and `FDCCQty`-not referenced? (check: layout uses FDCPrice, LeafletPrice, PostMarkPrice, FDCQty, LeafletQty, PostmarkQty, FileSubject, Remarks, BureauName, InvoiceNo, IssueDate, Totalamount, D_DispatchType, FileNo, SignatureAuthority).
- **Layout (single invoice form, page 1; `PageBreak` Between duplicates the form per dataset row):**
  - Top-left `InvoiceNo:-` + `=Fields!InvoiceNo.Value`; top-right `=Format(Fields!IssueDate.Value,"dd-MMMM-yyyy")` (textbox named `InvoiceNo2`).
  - `To,` + `=Fields!BureauName.Value`; `Reference :` + `-` + `=Fields!FileNo.Value`; `Advices dispatch of` + `=Fields!D_DispatchType.Value`; `Containing the following Philatelic Material by…. Air / Surface/Local Delivery`; right side `=First(Fields!SignatureAuthority.Value, "dtIssueInvoice")`; `Enclouser:- As Noted Below:-`.
  - Table headers: `Sr#`, `Discription`, `Rate`, `Quantity`, `Value` (with `Rs.` / `Ps.` sub-headers), `Remark`.
  - Rows:
    - `i)` `=First(Fields!FileSubject.Value, "dtIssueInvoice")` (description only; no rate/qty/value).
    - `ii)` `FDC's` — Rate `=First(Fields!FDCPrice.Value, "dtIssueInvoice")`, Qty `=Fields!FDCQty.Value`, Value `=Int(Fields!FDCQty.Value * Fields!FDCPrice.Value)` + `00` (Ps. column literal).
    - `iii)` `Leaflets` — `=First(Fields!LeafletPrice.Value, "dtIssueInvoice")`, `=Fields!LeafletQty.Value`, `=Int(Fields!LeafletQty.Value * Fields!LeafletPrice.Value)` + `00`.
    - `iv)` `Secial Postmark` (typo as in file) — `=First(Fields!PostMarkPrice.Value, "dtIssueInvoice")`, `=Fields!PostmarkQty.Value`, `=Int(Fields!PostmarkQty.Value * Fields!PostMarkPrice.Value)` + `00`.
    - `Remark` column: `=Fields!Remarks.Value` in a tall merged textbox spanning rows i–iv (height 2.24653in).
    - `Total:-` — `=Int(Fields!Totalamount.Value)` + `00` (Ps. column).
  - Below table: `Name of Post Office -` + `=Split(CStr(Fields!BureauName.Value), ",").GetValue(1)`; `Date: -_______________________`; `Manager________________________`; `Chief Postmaster_________________`; `=First(Fields!SignatureAuthority.Value, "dtIssueInvoice")`; `Note: - The two copies of this invoice are to be disposed of as follows:`; textbox (7.08in wide) `The ORIGIONAL to be retained in the Philatelic Bureau` / `The Duplicate to be acknowledge and returned to the Chief Controller of Stamps Plot # St-3, Sector-26 Korangi Industrial Area, Karachi 74900 ordinarily not later than seven days and in special cases not later than fifteen after the receipt of the consignment of Philatelic Material.`; certification paragraph `I certify that the above invoiced philatelic material has been duly checked on receipt in accordance with the rules. I have satisfied myself as to their correctness, and I hereby acknowledge the receipt in full of the quantities of philatelic material entered in this invoice amounting in value to Rupees` + `=Code.IntegerToWords(CDec(Fields!Totalamount.Value))` + `.`; Urdu text `استعمال کے بعد واپس کر دیں شکریہ` / `برائے مہربانی خالی تھیلا اور` + `Canceller`.
- **Quirks:** `Int(...)` truncates values to whole rupees (paisa displayed as literal `00`); `Totalamount` from InvoiceRegister (stored rounded 2 decimals) is truncated by `Int` and spoken by `IntegerToWords(CDec(Totalamount))` (paisa included in words if any). The row value formulas are qty × unit price (not the same as stored `Totalamount` if the stored amount was manually different); `Split(BureauName,",").GetValue(1)` assumes a comma. The SQL's 19x multiplication (mail-list cross join) produces duplicate invoices (one per page) - §8.6 #7.

### 6.10 `rptOfficerAddress.rdlc` - Officer Address (from `btn_OffierAddres`)

- **Path/dataset:** `Report/rptOfficerAddress.rdlc`; dataset **`dtOfficerAddress`**; **parameter** `p_PrintType` (`String`, nullable, default empty) - set by `new ReportParameter("p_PrintType", printOption)` from `AddressOption.SelectedOption` (`"WithNameAddress"`, `"OnlyAddress"`, `"Tag"`, or `""`).
- **Called from:** `IssuePrinting.btn_OffierAddres` (§2.4.9); SQL `SELECT P.Name, P.Address, B.BPS FROM PhilitelicBuearu P LEFT JOIN BPS B ON P.BPS = B.BPSID WHERE BPSID=@id` with `@id = BPS.BPSID`.
- **Page:** margins 1in all; one single-cell wrapper tablix (`Tablix3`, Details group).
- **Dataset declared/supplied (3, exact):** `Name, Address, BPS`.
- **Layout:**
  - `Name` textbox: `=First(Fields!Name.Value, "dtOfficerAddress")`; **`Hidden = =IIF(Parameters!p_PrintType.Value = "OnlyAddress" OR Parameters!p_PrintType.Value = "Tag", True, False)`** (name shown only for `"WithNameAddress"` or empty/other option).
  - `Textbox2` (address): `=Fields!Address.Value.ToString().Replace(",", "," & "<br/>")` - the comma-separated `Address` is broken into `,` + HTML `<br/>` per comma (renders on separate lines in the viewer's HTML rendering).
  - `Textbox3`: literal `To,` with **`Hidden = true`** (always hidden).
  - `BPS` textbox: `=Fields!BPS.Value` (top-right).
- **Quirks:** the report expects exactly one row (uses `First(Name)` and a raw `Fields!Address.Value`/`Fields!BPS.Value`); with multiple `PhilitelicBuearu` rows for the same `BPS`, it renders one page per row in the Details tablix. `AddressOption`'s radio texts (`NameWithAddress`, `OnlyAddress`, `Tag`) vs the option string `WithNameAddress` - only `OnlyAddress`/`Tag` are checked by the report so `WithNameAddress` shows the name. The modal Cancel path prints nothing; no radio selected sends `p_PrintType = ""`, which shows the name.

### 6.11 `rptIssueMailList.rdlc` - Issue Mail List (from `IssueMaillist.button1` Print)

- **Path/dataset:** `Report/rptIssueMailList.rdlc`; dataset **`dtIssueMaleList`**; no params; embedded `IntegerToWords(Integer)` (§6.1).
- **Called from:** `IssueMaillist.button1_Click_1` (§3.4); query filtered **only** by `M.DispatchType = @dtId` (`@dtId = drop_DisType.SelectedValue`).
- **Page:** 8in wide; BodyH 4.88478in; tablix `Tablix2` (dataset `dtIssueMaleList`); no PageBreak.
- **Dataset declared/supplied (11, exact match):** `M_Id, MaleListFileId, Address, K, G, M_DispatchType, BureauName, ID, DispatchType, F_Id, FileNo`.
- **Layout / textboxes:**
  - Top-left `M.1.(a)`; centered `MAIL LIST`; right `Date:-` + `=Format(Globals!ExecutionTime, "dd-MMMM-yyyy")`.
  - `From:` + `Chief Controller of Stamp, Karachi`; `Due Mails Despatched___`; `Unusal Mails Despatched___`; a right brace `}` textbox; `Total:-` + `=CountRows("dtIssueMaleList")`.
  - `Mail Agency, RMS/IMO/DMO Karachi.`; `DETAILS OF UNUSUAL MAIL`.
  - **Lines `Line1`, `Line2`, `Line3`** (three diagonal line shapes, top area left 0.87/1.33/1.69in, 0.459in × 0.526in) with visibility:
    - `Line1 Hidden = =IIF(Fields!M_DispatchType.Value = 1 OR Fields!M_DispatchType.Value = 4, True, False)`
    - `Line2 Hidden = =IIF(Fields!M_DispatchType.Value = 2 , True, False)`
    - `Line3` no hidden expression.
    (The `Hidden` expressions sit on `Line1`/`Line2`, not on `Textbox20` - note this differs from a quick guess; the layout evaluation is per dataset row, so the first/current row's `M_DispatchType` decides.)
- **Tablix `Tablix2`, 7 columns** (widths 0.59313, 1.16952, 3.59437, 0.34896, 0.56833, 0.60417, 0.65104in):

| # | Header | Detail expression |
|---|---|---|
| 1 | `Sr#` | `=RowNumber(Nothing)` |
| 2 | `File No` | `=Fields!FileNo.Value` |
| 3 | `Bureau Name` | `=Fields!BureauName.Value` |
| 4 | `K` | `=Fields!K.Value` |
| 5 | `G` | `=Fields!G.Value` |
| 6 | `No. of Bags` | literal `1/1` |
| 7 | `Special Bag No.` | literal `1/1` |

- **Below table:** `Total Sealed Bags: -` + `=CountRows("dtIssueMaleList")`; `In Words` + `=Code.IntegerToWords(CountRows("dtIssueMaleList"))` (e.g. `Nineteen Only`; >99 prints `125 Only`); `Asstt. Supdt. Stamps / (P.S Branch) / Chief Controller of Stamps / Karachi`; `D.O Date Stamp`.
- **Quirks:** `DispatchType`, `ID` unused in layout; no filter on file/issue so other files' rows with the same dispatch type are printed (§3.5); `CountRows` counts the displayed dataset rows; the `Hidden` lines depend on the row-level `M_DispatchType` (if mixed rows, ReportViewer scope effects apply).

### 6.12 `rptSingleMailList.rdlc` - Single Mail List (from `SingleMaillist.btn_Print`)

- **Path/dataset:** `Report/rptSingleMailList.rdlc`; dataset **`dtISinglMaleList`** (spelling `ISingl`); no params; embedded `IntegerToWords(Integer)`.
- **Called from:** `SingleMaillist.LoadReportData` (§4.4); SQL `SELECT M.Id AS M_Id, M.MaleListFileId, M.Address, M.K, M.G, M.DispatchType AS M_DispatchType, P.PhilitelicBuearuName AS BureauName, D.DispatchType, F.FileNo FROM SinglMaleList M LEFT JOIN ... WHERE M.DispatchType = @dtId`.
- **Page:** 8in wide; BodyH 4.88478in; tablix (dataset `dtISinglMaleList`); no PageBreak.
- **Dataset declared (11):** `M_Id, MaleListFileId, Address, K, G, M_DispatchType, BureauName, ID, DispatchType, F_Id, FileNo`.
- **SQL supplies (10):** all except `ID`, `F_Id` (no `D.ID`, no `F.Id`); layout uses `FileNo`, `BureauName`, `K`, `G`, `M_DispatchType`; `ID`/`F_Id` unused.
- **Layout:** identical copy of the Issue Mail List layout (§6.11): `M.1.(a)`, `MAIL LIST`, `Date:- dd-MMMM-yyyy`, `From: Chief Controller of Stamp, Karachi`, `Due Mails Despatched___`, `Unusal Mails Despatched___`, brace, `Total:- CountRows("dtISinglMaleList")`, `Mail Agency, RMS/IMO/DMO Karachi.`, `DETAILS OF UNUSUAL MAIL`, same three lines with the same `Hidden` expressions (`Line1`: `M_DispatchType = 1 OR 4`; `Line2`: `= 2`), table headers `Sr# / File No / Bureau Name / K / G / No. of Bags / Special Bag No.` with `1/1`, `1/1`, RowNumber, `Fields!FileNo.Value`, `Fields!BureauName.Value`, `Fields!K.Value`, `Fields!G.Value`.
- **Differences from Issue Mail List:** dataset name `dtISinglMaleList`; textbox names suffixed `1`/`44`...; an **extra row** in the tablix containing `Total Sealed Bags: -` (`Textbox38`), blank cells and the CountRows (`Textbox43` = `=CountRows("dtISinglMaleList")`) inside the tablix; the `In Words` line (`Textbox5`) and signature/D.O blocks remain as body text. `Total:-` appears both above the table (`Textbox18`) and as the extra tablix row's total bags count.
- **Quirks:** see §4.4 - the report query filters only by dispatch type; the table stores rows from all previous Single Mail List sessions only if not truncated (it is always truncated before each Print).

### 6.13 `rptWNS02.rdlc` - WNS 02 Form (from `WNS02.btn_Open`)

- **Path/dataset:** `Report/rptWNS02.rdlc`; dataset **`dtWNS02`**; no params; no embedded code.
- **Called from:** `WNS02.btn_Open_Click` (§5.4); query returns rows for `FileType IN (1,2,3)` with `DateOfIssue` between From and To (inclusive dates), ordered `DateOfIssue ASC`.
- **Page:** BodyH 10.61459in; outer wrapper tablix `Tablix3` (PageBreak Between details) + inner `Tablix1` (dataset `dtWNS02`, 6 rows × 1 cell) - **one WNS 02 page per dataset row**.
- **Dataset declared/supplied (6, exact):** `DateOfIssue, FileSubject, StampPrice, Signature, Name, Title`.
- **Layout:**
  - Top-right `WNS 02`; centered `WADP Numbering System (WNS)`; underlined `Official notification of stamp issues to the international Bureau of the Universal Postal Union`.
  - Form text: `Designated operator __________________________________________________` / `Country _______________________________` / `Pakistan` / `Hereby confirms the dispatch of the following official postage stamp issue`.
  - Inner table (`Tablix1`), 6 rows:
    | Row | Label (outside/left) | Value cell |
    |---|---|---|
    | 1 | `Date of Issue` | `=Format(Fields!DateOfIssue.Value,"dd-MM-yyyy")` |
    | 2 | `Subject` | `=UCase(Left(Trim(Replace×5...),1)) & Mid(Trim(Replace×5...),2)` - removes the same 5 subject prefixes as §6.6, trims, upper-cases **only the first letter**, appends the rest unchanged (if trimmed subject empty? edge) |
    | 3 | `Value` | `Rs.` + `=Int(Fields!StampPrice.Value)` + `/-` |
    | 4 | `Number of stamps in set` | `Stamps` (literal row value) |
    | 5 | `Presentation` | `FDC's & Leaflets` (literal row value) |
    | 6 | `Printer` | `Pakistan Security Printing Corporation, Karachi` (literal row value) |
    (The left-hand labels `Date of Issue`, `Subject`, `Value`, `Number of stamps in set`, `Presentation`, `Printer` appear in the RDLC as textboxes; only the value cells are dataset-driven.)
  - Declaration block (`Textbox10`): `And declares that` / `This stamp issue complies with copyright and intellectual properly obligations.` (typo "properly" as in file) / `This stamp issue is on sale to the general public in the issuing country/territory.` / `This stamp satisfies the obligations laid down in article 8 of the UPU Convention.` / `Three copies of the original stamp and related philatelic products and information are attached.` / `Date` + `=Format(Globals!ExecutionTime, "dd-MMMM-yyyy")` / `Signature of the authorized person:`.
  - Title checkboxes via expressions:
    - `Mr.` + `=IIF(Trim(Fields!Title.Value) = "Mr.", "☑", "☐")`
    - `Mrs.` + `=IIF(Fields!Title.Value = "Mrs.", "☑", "☐")`
    - `Ms.` + `=IIF(Fields!Title.Value = "Ms.", "☑", "☐")`
  - `Surname, first name of authorized person:` + `=Fields!Name.Value`; `Position/title:` + `=Fields!Signature.Value`.
  - Fixed postal address: `Pakistan Post O/o the Chief Controller of Stamps` / `St-3, Sector-26 Korangi Industrial Area, Karachi_`; `Tel: +92 99 333 603 Fax:`; `E-mail: CCSK1956@yahoo.com`; WNS office address: `A copy of this form should be sent by fax/e-mail and the original with its attachments by registered mail to: WNS Project / Markets Development Directorate / International Bureau of the / Universal Postal Union / 3000 BERNE 15 / Tel: +41 31 350 31 62 Fax + 41 31 351 02 66 Email: thivetif@upu.int` (line breaks as in file); numbered notes `1. Complete one form for each official postage stamp.` `2. Sheet of x Stamps, booklet, miniature sheet, self-adhesive stamp, booklet pane, etc. 09.02.201`.
- **Quirks:** `Title` comparison for `Mrs.`/`Ms.` is not trimmed while `Mr.` is trimmed; if `Title` is `""` all three unchecked. `Name` comes from `cmb_Signature.SelectedValue` (`SignatureAuthority.Name` column, nullable nchar(200) → blank-padded), `Signature` from the combo text (`cmb_Signature.Text` = displayed `SignatureAuthority` text, also padded). `StampPrice` NULL (LEFT JOIN without StockPrice row) → `Int(NULL)` behavior in ReportViewer (likely 0/blank - test; web should render "Rs. 0/-" or suppress). Date of issue range uses only dates; multiple rows -> multiple pages each with the whole WNS 02 form.

### 6.14 Report-to-view matrix (summary)

| # | RDLC | Dataset | Called by | Key fields used | Params / code | PageBreak |
|---|---|---|---|---|---|---|
| 1 | `rptSupply.rdlc` | `dtSupply` | `IssuePrinting.btn_Distribution` | BureauName, SupplyType, StampsQty, FDCQty, LeafletQty, FDCCQty, PostmarkQty, FileNo, IssueNo, FileSubject, S_Id | - | none |
| 2 | `rptPromtPPO.rdlc` | `dtPrintOrder` | `IssuePrinting.btn_Promtprinter` | FileSubject, DateOfIssue, DGReference, FDCQty, LeafletQty, DeliveryDate, SignatureAuthority (+static) | - | none |
| 3 | `rptFoundtionPO.rdlc` | `dtPrintOrder` | `IssuePrinting.btn_Foundation` | FileNo, FileSubject, DGReference, PostMarkQty, DeliveryDate, DateOfIssue, SignatureAuthority (+static) | `IntegerToWords` (no "Only") | none |
| 4 | `rptNSPCPrintOrder.rdlc` | `dtPrintOrder` | `IssuePrinting.btn_Printorder` | FileType (Hidden), FileNo, FileSubject, DGReference, StampOption, JoborderNo, SouvenirOption, SouvenirJoborderNo, StampPrice, StampQty, SouvenirPrice, SouvenirQty, DateOfIssue, DeliveryDate, SignatureAuthority | `AmountToWords`; 3 Hidden on FileType | none |
| 5 | `rptDGCircular.rdlc` | `dtDGCircular` | `IssuePrinting.btn_DGCircular` | FileNo, FileSubject (trim chain), DateOfIssue, StampPrice, FDCPrice, LeafletPrice, SignatureAuthority | - | 3 stacked pages (no tablix PageBreak) |
| 6 | `rptDGQty.rdlc` | `dtDGQty` | `IssuePrinting.btn_DGQty` | FileNo, FileSubject, DateOfIssue, SignatureAuthority, BureauName, FDCQty, LeafletQty, FDCPrice, LeafletPrice, StampPrice, SalientFeatures | - | Between (per detail row) |
| 7 | `rptTag.rdlc` | `dtTag` | `IssuePrinting.btn_Tags` | D_DispatchType, BureauName, FileNo | - | none |
| 8 | `rptIssueInvoice.rdlc` | `dtIssueInvoice` | `IssuePrinting.btn_Invoices` | InvoiceNo, IssueDate, BureauName, FileNo, D_DispatchType, SignatureAuthority, FileSubject, FDCPrice/FDCQty, LeafletPrice/LeafletQty, PostMarkPrice/PostmarkQty, Remarks, Totalamount | `IntegerToWords` (with "Only") | Between (per row) |
| 9 | `rptOfficerAddress.rdlc` | `dtOfficerAddress` | `IssuePrinting.btn_OffierAddres` | Name, Address, BPS | param `p_PrintType`; Hidden rules | Details (wrapper) |
| 10 | `rptIssueMailList.rdlc` | `dtIssueMaleList` | `IssueMaillist.button1` | FileNo, BureauName, K, G, M_DispatchType (lines), CountRows | `IntegerToWords` (int) | none |
| 11 | `rptSingleMailList.rdlc` | `dtISinglMaleList` | `SingleMaillist.btn_Print` | FileNo, BureauName, K, G, M_DispatchType (lines), CountRows | `IntegerToWords` (int) | none |
| 12 | `rptWNS02.rdlc` | `dtWNS02` | `WNS02.btn_Open` | DateOfIssue, FileSubject, StampPrice, Signature, Name, Title | - | Between (per row) |

### 6.15 Web rendering (recommended)

No ReportViewer/RDLC package exists in `SupplyBranchWeb`; sibling modules render reports as Razor print views (`Layout = null`, inline CSS, `.print-toolbar no-print`, `window.print()`; e.g. `Views/PSComm/SearchReport.cshtml`, `Views/PSPhilatelic/PrintSupplyDetail.cshtml`). Implement this group's 12 reports the same way and keep the dataset/field contract identical so a future RDLC renderer can be dropped in.

**Print-view files (suggested `Views/PSIssue/`):**

| Action (GET unless noted) | View | Model | Legacy equivalent |
|---|---|---|---|
| `Printing` buttons POST to `PrintDistribution`, `PrintPromptOrder`, `PrintFoundationOrder`, `PrintNspcOrder`, `PrintDgCircular`, `PrintDgQty`, `PrintTags`, `PrintInvoices`, `PrintOfficerAddress` (all `[HttpPost][ValidateAntiForgeryToken]`) and return the view directly | `PrintSupply.cshtml`, `PrintPromptOrder.cshtml`, `PrintFoundationOrder.cshtml`, `PrintNspcOrder.cshtml`, `PrintDgCircular.cshtml`, `PrintDgQty.cshtml`, `PrintTags.cshtml`, `PrintIssueInvoice.cshtml`, `PrintOfficerAddress.cshtml` | each a `PS<Report>ViewModel` with the same properties as the DataTable columns + static header data | §6.2-§6.10 |
| `POST /PSIssue/MailListPrint` (or render from MailList POST) | `PrintMailList.cshtml` | `PSMailListReportViewModel` (rows + filter + generated date) | §6.11 |
| `POST /PSIssue/SingleMail` Print (same POST) or `POST /PSIssue/SingleMailPrint` | `PrintSingleMail.cshtml` | `PSSingleMailReportViewModel` | §6.12 |
| `POST /PSIssue/Wns02` (valid) | `PrintWns02.cshtml` | `PSWns02ReportViewModel` (rows) | §6.13 |

**Page CSS:** use `@page { size: A4 portrait; margin: 12mm; }` (or `A4 landscape` for `rptSupply` if preferred - the RDLC body is 7in wide so portrait fits; follow RDLC body widths approximate). For hidden rules:
- NSPC: render only the letter block matching `FileType` (`1/3`, `2`, `4`) - no need to replicate hidden textboxes.
- Officer Address: show `Name` only when option is `WithNameAddress` or blank/other; break `Address` on commas into lines; always omit the legacy `To,` line (Hidden=true).
- Mail lists: show/hide the diagonal marks or, more usefully, mirror the intent: when `M_DispatchType` is 1 or 4 or 2 the corresponding line is suppressed; document if ignored.
- Invoice: repeat the invoice block per row with `page-break-after: always` (PageBreak Between); mail-list `Total Sealed Bags` row only in Single; DG Qty: each dataset row prints the two letters (Postal Notice + covering letter), repeat per Supply row with page break (legacy PageBreak Between).
- WNS02: each row = one full page (`page-break-after: always`), checkboxes as `☑`/`☐` using the same comparisons (trim `Mr.`), trims for display.

**Expressions → C# mapping (keep exact wording):**
- `Format(x, "dd-MMM-yyyy")` → `ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture)`; `dd-MMMM-yyyy`, `dd-MM-yyyy`, `dd/MM/yyyy`, `dd-MM-yy` similarly. Use `DateTime.Now` for `Globals!ExecutionTime`/`Now()` (inject `TimeProvider` or pass `GeneratedAt` from the controller for testability).
- `UCase(...)` → `.ToUpperInvariant()`; `Int(decimal)` → truncation (`(int)decimal.Truncate(...)` / `(long)`); `Format(x, "#,##0")` → `x.ToString("#,##0", CultureInfo.InvariantCulture)`.
- `Sum(IIF(S_Id=2,...))` etc. → LINQ on the view model rows; keep the same `total` / `balance` formulas (`balance = Sum(S_Id=1) - Sum(S_Id=2)`).
- Words: `rptIssueInvoice` → `AmountToWords.Convert(total)` (same "… and … Paisa Only" wording); `rptFoundtionPO` → `AmountToWords.Convert(amount)` minus the trailing `" Only"` (legacy has no "Only") or a dedicated helper; `rptNSPCPrintOrder` → dedicated `LakhAmountToWords` helper matching the embedded `AmountToWords` (Lac/Thousand/Hundred + " Only" at call site); mail lists → `IntegerToWords(count)` matching the embedded behaviour (raw digits for >= 100; " Only" suffix), not `AmountToWords.Convert` (which would say "One Hundred Twenty-Five Only" vs legacy "125 Only").
- `Split(BureauName, ",").GetValue(0/1)` → C# split: part0 = before first comma, part1 = after first comma (rest); replicate no-comma fallback where the RDLC has IIF (DG Qty letter); for Tag/Invoice/DG Qty header assume comma and handle missing gracefully.
- Subject trim chain (DG Circular, DG Qty, WNS02) → helper `TrimSubjectPrefixes(string)` removing the same 5 strings in the same order with `Replace` (case-sensitive). For WNS02: `UCase(Left(trimmed,1)) + rest`.
- `RowNumber(Nothing)` → `i + 1` over the printed rows; `CountRows` → rows count.

**Razor pitfalls:** `@` inside CSS (`@@media`, `@@page`), escape user text with `@Model...` (Razor HTML-encodes), and Urdu string literals are UTF-8 in the `.cshtml` (save with UTF-8 BOM/signature). For NSPC letters, a raw string literal or a dedicated loop is simpler than a single mega expression.

**Empty-result behaviour:** legacy blocks printing with a MessageBox when rows = 0 (§2.5, §3.6, §4.5, §5.5, §3.4); in MVC print POSTs, redirect back to the form with `TempData["Warning"]` = legacy no-data message (keep exact legacy text if client wants parity) rather than render an empty page.

---
<!-- PART5 -->

