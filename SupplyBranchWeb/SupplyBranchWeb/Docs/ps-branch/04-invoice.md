# 04 — Invoice Work (Postal Stamp Branch) — WinForms to ASP.NET Core MVC Spec

Source analyzed (read-only): `D:\C_Sharp_Project\PostalStampBranch\FileIndex`

Target: `D:\C_Sharp_Project\SupplyBranchWeb\SupplyBranchWeb` (ASP.NET Core MVC, .NET 10, ADO.NET via `DBHelper`, `SupplyDB`, existing cookie login/permissions)

Source files covered:
- `InvoiceEntrycs.cs` + `.Designer.cs` (Generate Invoice)
- `InvoiceCorection.cs` + `.Designer.cs` (Invoice Correction)
- `InvoiceAcknowlodge.cs` + `.Designer.cs` (Acknowledge Invoice)
- `InvoicePrint.cs` + `.Designer.cs` (Print Invoice / Invoice Register / Single Invoice)
- `PendingInvoicePrint.cs` + `.Designer.cs` (Pending Invoice Reminder Print)
- `PendingInvoice.cs` + `.Designer.cs` (legacy, orphaned, broken — see §6)
- Helpers actually used: `StockManager.cs`, `ValidationHelper.cs`, `ClearForm.cs`, `frmReportView.cs`, `Db.cs`
- Reports: `Report/SingleInvoice.rdlc`, `Report/rptInvoiceRegister.rdlc`, `Report/rptPInvoiceReminder.rdlc`

Schema dump read: `C:\Users\Shauk\AppData\Local\Temp\opencode\ps_merge\supplydb_schema.txt`.

---

## 0. How Invoice Work is reached in WinForms

`Main.cs`, `btn_InvoiceWork_Click` (line 640) clears the tab control and binds five forms into tabs:

| Tab | Form | Tab caption | Existing web `NavCatalog` entry |
|---|---|---|---|
| `tab_1` | `InvoiceEntrycs` | `[+] Generate Invoice` | `PSInvoice / Entry / "Generate Invoice"` |
| `tab_2` | `InvoiceCorection` | `[🖨] Invoice Correction` | `PSInvoice / Correction / "Invoice Correction"` |
| `tab_3` | `InvoiceAcknowlodge` | `[🔍] Acknowledge Invoice` | `PSInvoice / Acknowledge / "Acknowledge Invoice"` |
| `tab_4` | `InvoicePrint` | `[🖨] Print Invoice` | `PSInvoice / Print / "Print Invoice"` |
| `tab_6` | `PendingInvoicePrint` | `Pending Invoice` | `PSInvoice / Pending / "Pending Invoice"` |

Sidebar label: `Invoice Work` (`btn_InvoiceWork` on `pnl_Sidebar`). The target navigation already contains all five entries under controller `PSInvoice`, module code `POSTALSTAMP` (`Services/NavCatalog.cs` lines 102–106).

`PendingInvoice` (the old class in `PendingInvoice.cs`) is **not instantiated anywhere** in the source and is not reachable from `Main`; do not port it as-is (§6).

Every form starts with `ThemeManager.ApplyTheme(this)`; this is desktop-only and should be dropped. Not one of these forms uses a WinForms MessageBox for permission; all module access in the web app must be gated with `BaseController.Can("POSTALSTAMP")` (or a finer module code if added to `SystemModules`/`UserModuleAccess`).

---

## 1. Shared database / conventions

### 1.1 DB access pattern in target
Use injected `DBHelper` (or a new scoped `PSInvoiceDAL` that wraps `DBHelper`):
- Reads: `_db.ExecuteQuery(sql, SqlParameter[])` / `ExecuteScalar`.
- Writes: `_db.ExecuteNonQuery(...)`.
- Multi-table writes (Generate Invoice, Correction): use `SqlConnection` with `BeginTransaction()` or `_db.ExecuteTransaction((con, tran) => { ... })`.
- Never concatenate user input. All values go through `SqlParameter` (name, type, value). Explicitly set `SqlDbType.TinyInt`/`SmallInt`/`Date` where SQL Server would otherwise guess `nvarchar` incorrectly.
- Return user messages via `TempData`/`ModelState`; log exceptions and never expose raw SQL error text.

### 1.2 Target schema for invoice tables (from `supplydb_schema.txt`)

| Table | Columns (identity marked `*`) |
|---|---|
| `InvoiceRegister` | `Id*` int, `FileNo` int, `InvoiceNo` nvarchar(100) NULL, `SupplyType` tinyint, `PhiliticBureauName` tinyint, `IssueDate` date, `Totalamount` decimal(9), `Remarks` varchar(500) NULL |
| `PendingInvoice` | `Id*` int, `InvoiceRegisterId` int, `ReceivingDate` date NULL, `PageNoInFile` tinyint NULL, `AcknowledgeStatus` tinyint NULL, `Remarks` nvarchar(200) NULL |
| `PhilatelicSupply` | `Id*` int, `Address` tinyint, `FileNo` int, `InvoiceNo` int NULL, `SupplyType` tinyint, `Supply_Date` date, `StampsQty` smallint, `FDCQty` smallint, `LeafletQty` smallint, `FDCCQty` smallint, `PostmarkQty` smallint, `Remark` nvarchar(1000) NULL |
| `StockPrice` | `FileNo` int, `StampPrice` decimal(9), `SouvenirPrice` decimal(9), `FDCPrice` decimal(9), `LeafletPrice` decimal(9), `PostmarkPrice` decimal(9), `Remark` nvarchar(400) NULL |
| `StockPhilQuantity` | `FileNo` int, `StampQty` int, `SouvenirQty` int, `FDCQty` int, `StampFCQty` int, `LeafletQty` int, `PostMarkQty` int |
| `AcknowldeType` | `ID` tinyint, `AcknowledgeType` nvarchar(100), `Remarks` nvarchar(1000) NULL (lookup; no identity) |
| `DispatchType` | `ID` tinyint, `DispatchType` nvarchar(100), `Remarks` nvarchar(1000) NULL (lookup; no identity) |
| `PhilitelicBuearu` | `Id*` int, `Name` nvarchar(1000), `PhilitelicBuearuName` nvarchar(2000) NULL, `Address` nvarchar(max), `City` nvarchar(510) NULL, `BPS` tinyint, `Remark` nvarchar(2000) NULL |
| `SignatureAuthority` | `Id*` tinyint, `SignatureAuthority` nchar(200), `Name` nchar(200) NULL, `Remark` nchar(200) NULL |
| `FileIndex` | `Id*` int, `FileNo` nvarchar(300), `FileType` tinyint, `FileSubject` nvarchar(3000), `DateOfCreation` datetime2 NULL, `Status` tinyint, `Remark` nvarchar(3000) NULL |
| `CommStamp` | `IssueId*` int, `IssueNo` nvarchar(100), `FileNo` int, `DateOfIssue` date, `Remarks` nvarchar(1000) NULL |

FKs relevant to these forms (target):
- `InvoiceRegister.FileNo -> FileIndex.Id`
- `PendingInvoice.InvoiceRegisterId -> InvoiceRegister.Id`
- `PendingInvoice.AcknowledgeStatus -> AcknowldeType.ID`
- `PhilatelicSupply.FileNo -> FileIndex.Id`
- `PhilitelicBuearu.BPS -> BPS.BPSID`
- `StockPrice.FileNo`/`StockPhilQuantity.FileNo` -> `FileIndex.Id` and `CommStamp.FileNo` (existing odd double FKs; data uses `FileIndex.Id`)

**Do not insert** these identity columns: `InvoiceRegister.Id`, `PendingInvoice.Id`, `PhilatelicSupply.Id`, `PhilitelicBuearu.Id`, `SignatureAuthority.Id`, `FileIndex.Id`, `CommStamp.IssueId`. `AcknowldeType.ID` and `DispatchType.ID` are not identities; they are fixed lookup IDs.

### 1.3 Critical naming distinctions
- `InvoiceRegister.InvoiceNo` is the **string invoice number** (`Ps.021/2026`).
- `PhilatelicSupply.InvoiceNo` is an **int FK holding `InvoiceRegister.Id`** (e.g. `3021`), not the string invoice number.
- `InvoiceRegister.PhiliticBureauName` and `PhilatelicSupply.Address` are both **`PhilitelicBuearu.Id`** (tinyint), despite the names. In reports/prints they are joined to `PhilitelicBuearu`:
  - `PhilitelicBuearu.Address` is the printable multi-line address (used in `InvoiceEntrycs` dropdown, `InvoicePrint` `BureauName`, `PendingInvoicePrint` `Address`).
  - `PhilitelicBuearu.PhilitelicBuearuName` is the short bureau display name (used in `InvoiceCorection` dropdown and `InvoiceAcknowlodge` grid).
- `InvoiceRegister.SupplyType` is set to `4` (Supply) by `InvoiceEntrycs`; `PhilatelicSupply.SupplyType` also `4`. Queries for invoice correction/single print only accept `PhilatelicSupply.SupplyType IN (2,4)` (2 = Issued-Supply, 4 = Supply).

### 1.4 Lookup data confirmed in source PSDB (seed/verify in SupplyDB)
`schema` only; data was read from `(localdb)\MSSQLLocalDB` `PSDB` read-only:

`AcknowldeType`:
| ID | AcknowledgeType |
|---|---|
| 1 | `Accepted` |
| 2 | `Pending` |
| 3 | `All` |

`DispatchType`:
| ID | DispatchType |
|---|---|
| 1 | `By Surface` |
| 2 | `By Air` |
| 3 | `By Hand` |
| 4 | `By Dispatch` |
| 5 | `ByAir/Surface` |
| 6 | `Others` |

`SupplyType`: 1 `Issued-receive`, 2 `Issued-Supply`, 3 `Receive`, 4 `Supply`.

`PhilitelicBuearu`: 134 rows in PSDB; `InvoiceEntrycs` shows all rows, `PendingInvoicePrint` limits to `Id <= 19`. IDs 1–19 are the C.P.M. bureaus; 1 Islamabad, 2 Karachi, 3 Lahore, 4 Rawalpindi, 5 Peshawar, 6 Quetta, 7 Khairpur, 8 Faisalabad, 9 Sialkot, 10 Sargodha, 11 Multan, 12 Hyderabad, 13 Gujranwala, 14 Gujrat, 15 Bahawalpur, 16 Murree, 17 Mardan, 18 Sukkur, 19 Gulberg Lahore. IDs 20+ are officers/other addresses (e.g. 24 A.S.S PSBranch, 25 "Officer 17 and obove").

`SignatureAuthority` (PSDB 4 rows): 1 `Chief Controller of Stamps`, 2 `Deputy Controller of Stamps`, 3 `Accounts Officer`, 4 `A.S.S (Phil)` (nchar padding; trim for display).

If SupplyDB is missing any of these lookup rows the combos/reports silently lose options; verify during migration. Never change lookup IDs.

### 1.5 Invoice number generation algorithm (`InvoiceEntrycs.cs` lines 19–43)
Verbatim SQL:
```sql
SELECT TOP 1 InvoiceNo FROM InvoiceRegister WITH (UPDLOCK, HOLDLOCK) WHERE InvoiceNo LIKE '%/2026' ORDER BY InvoiceNo DESC
```
(`currentYear` = `DateTime.Now.Year`; concatenated in source — parameterize as `LIKE @Pattern` with `"%" + "/" + year`.)

Algorithm:
1. `prefix = "Ps."`, `currentYear = DateTime.Now.Year` (4 digits).
2. Take latest `InvoiceNo` ending with `"/" + currentYear`, ordered descending string.
3. If found: find first `.` and first `/`; parse the text between them as int; `next = number + 1`. Otherwise `next = 1`.
4. Return `"Ps." + next.ToString("D3") + "/" + currentYear` (e.g. `Ps.001/2026`, `Ps.021/2026`; above 999 `D3` naturally yields 4 digits).
5. This runs inside the save transaction with `UPDLOCK, HOLDLOCK` so concurrent saves serialize. Existing PSDB data confirms pattern, max `Ps.021/2026`.

Web implementation: keep the same format and transaction/serializable lock semantics; ideally parse with a regex `^Ps\.(\d+)/(\d{4})$` and compute max numeric suffix instead of string TOP 1 (same result for normal data, safer if a malformed row exists). Lock inside the same transaction that inserts `InvoiceRegister`, `PhilatelicSupply`, `PendingInvoice`; commit all or roll back all. Return the generated `InvoiceNo` to the UI and show "last invoice no" = newly generated value (same as legacy).

### 1.6 Common legacy helper behaviors to reproduce / fix
- `ClearForm.ClearAllControls(this)` recursively: `TextBox.Clear()`, `ComboBox.SelectedIndex = -1`, `NumericUpDown.Value = 0`, `CheckBox.Checked = false`, `DateTimePicker.Value = DateTime.Now`. It does not reset data sources, radio buttons, or ordinary labels.
- `ValidationHelper.IsFormValid(this)` recursively walks every control (including disabled/read-only ones), skipping only controls whose `Tag == "Skip"`; empty `TextBox` → `"Please fill the {Name.Replace("txt_","")} field."`; ComboBox with `SelectedIndex == -1` → `"Please select an option in {Name.Replace("com_","")}"`. Only used by `InvoiceEntrycs`; its behavior causes quirks noted in §2.

---

## 2. Form: InvoiceEntrycs — "Generate Invoice"

Reached by `Main` → Invoice Work → tab `[+] Generate Invoice`. Form title caption `InvoiceEntrycs`.

### 2.1 UI fields (`InvoiceEntrycs.Designer.cs`)

Header: label `label7` = "Invoice Entry"; `label14` = "Last Invoice No"; `lastInvoice_No` (Label, bold/underline) shows last invoice or newly saved invoice.

GroupBox `groupBox1` ("Price"):
| Control | Label | Type | Default | Data source / notes |
|---|---|---|---|---|
| `com_FileNo` | `label10` "FileNo:-" | ComboBox DropDownList | SelectedIndex -1 | File list SQL below; DisplayMember `Filedetail`, ValueMember `Id`; DropDownWidth 1500; `SelectedIndexChanged` → `com_FileNo_SelectedIndexChanged_1` |
| `com_PhilName` | `label16` "Address To:-" | ComboBox DropDownList | SelectedIndex -1 | `SELECT Id, Address FROM PhilitelicBuearu`; DisplayMember `Address`, ValueMember `Id`; DropDownWidth 500 |
| `text_FDCPrice` | `label11` "FDC Price" | TextBox (ReadOnly, Enabled=false) | empty | populated on FileNo selection; text like `"Rs." + value` |
| `text_LeafletPrice` | `label13` "Leaflet Price" | TextBox (ReadOnly, Enabled=false) | empty | same |
| `text_PMPrice` | `label12` "Postmark Price" | TextBox (ReadOnly, Enabled=false) | empty | same |

GroupBox `groupBox4` ("Price") contains the three price textboxes; GroupBox `groupBox3` ("Balance") has ReadOnly textboxes (not enclosed in extra formatting group) updated by `StockManager`: `text_Stamp_B` (label `label20` "Stamp:-"), `text_FDC_B` (label `label21` "FDC:-"), `text_Leaflet_B` (label `label17` "Leaflet-"), `text_FDCC_B` (label `label18` "FDC(Cancelled):-"), `text_PM_B` (label `label19` "Postmark:-").

GroupBox `groupBox2` ("Philatelic Quantity"):
| Control | Label | Type | Default | Constraints / notes |
|---|---|---|---|---|
| `date_Picker` | `label6` "Date" | DateTimePicker Short | designer `2025-12-27` (no handler) | posted as `.Value.Date` |
| `num_Stamp` | `label1` "Stamp Qty" | NumericUpDown | 0 | Designer did not raise Maximum → WinForms default Maximum=100, Minimum=0, 0 decimals; ValueChanged → CalculateTotal |
| `num_FDC` | `label2` "FDCQty" | NumericUpDown | 0 | default max 100; ValueChanged → CalculateTotal |
| `num_Leaflet` | `label3` "Leaflet Qty" | NumericUpDown | 0 | default max 100; ValueChanged → CalculateTotal |
| `num_FDCC` | `label5` "FDC Cancelled Qty" | NumericUpDown | 0 | default max 100; ValueChanged → CalculateTotal |
| `num_Postmark` | `label4` "Postmark Qty" | NumericUpDown | 0 | default max 100; ValueChanged → CalculateTotal |
| `text_TA` | `label9` "Total Amount" | TextBox ReadOnly, Enabled=false | empty | auto-calculated display `Rs. {total:N2}` |
| `Remark_txt` | `label15` "Remarks" | Multiline TextBox, `Tag="Skip"` | empty | optional |

Button `btn_save` (text "Save") → `btn_save_Click`. Form `Load` → `InvoiceEntrycs_Load`.

### 2.2 Load behavior
1. `ThemeManager.ApplyTheme(this)` (desktop only).
2. Last invoice number:
```sql
SELECT TOP 1 InvoiceNo 
FROM InvoiceRegister 
ORDER BY Id DESC
```
`lastInvoice_No.Text` = result or `"No Record"` if none; on exception MessageBox `"Asal Error ye hai: " + ex.Message` and label `"Error"`.
3. File dropdown:
```sql
SELECT F.Id, (F.FileNo + ' - ' + F.FileSubject) AS Filedetail 
FROM FileIndex F
INNER JOIN CommStamp C ON F.Id = C.FileNo
WHERE F.FileType IN (1, 2, 3, 4) 
GROUP BY F.Id, F.FileNo, F.FileSubject
ORDER BY F.Id DESC
```
Display `Filedetail`, value `Id`.
4. Bureau dropdown:
```sql
SELECT Id, Address 
FROM PhilitelicBuearu
```
Display `Address`, value `Id`. Both combos get `SelectedIndex = -1`. On exception: `"Error: " + ex.Message`.

### 2.3 Selection / change events
`com_FileNo_SelectedIndexChanged_1`:
- If `SelectedValue` is an `int`, calls `StockManager.CalculateAndDisplayStock(id, text_Stamp_B, text_FDC_B, text_Leaflet_B, text_FDCC_B, text_PM_B)` (below).
- **Only if `com_FileNo.Focused` and `SelectedValue != null`**: sets module field `selectedFileId = Convert.ToInt32(SelectedValue)` and runs:
```sql
SELECT FDCPrice, LeafletPrice, PostmarkPrice 
FROM StockPrice 
WHERE FileNo = @FileID
```
  - If row exists: `text_FDCPrice.Text = "Rs." + FDCPrice`, `text_LeafletPrice.Text = "Rs." + LeafletPrice`, `text_PMPrice.Text = "Rs." + PostmarkPrice`.
  - If no row: all three = `"0"`.
  - Error: `"Data Load Error: " + ex.Message`.
- Note: programmatic selection (`SelectedValue = ...`, reset) does not set `selectedFileId` because `Focused` is false; on save `selectedFileId` could be `0` if no real UI selection occurred → FK violation. In web bind posted `FileId` explicitly and validate > 0.

`StockManager.CalculateAndDisplayStock(fileId, …)` (stock balance display only; **does not write stock**):
```sql
SELECT StampsQty, FDCQty, LeafletQty, FDCCQty, PostmarkQty, SupplyType 
FROM PhilatelicSupply 
WHERE FileNo = @fid AND SupplyType IN (1, 2, 3, 4)
```
For each row: `SupplyType` 1 or 3 → **add** (`sQty += StampsQty`, `fdcQty += FDCQty`, `leafQty += LeafletQty`, `fdccQty += FDCCQty`, `postQty += PostmarkQty`); SupplyType 2 or 4 → **subtract**. If no rows at all for that file, fallback (reader closed first):
```sql
SELECT StampFCQty, FDCQty, LeafletQty, PostmarkQty 
FROM StockPhilQuantity 
WHERE FileNo = @fid
```
and **add** those values (`StampFCQty` is mapped to the Stamp balance; `StampQty` is not used; `SouvenirQty` ignored). Displays raw integers in the five Balance textboxes. On exception: `"Stock Error: " + ex.Message`.

`CalculateTotal` (called by `num_Stamp`, `num_FDC`, `num_Leaflet`, `num_Postmark`, `num_FDCC` ValueChanged):
- Strips literal `"Rs."` from `text_FDCPrice.Text`, `text_LeafletPrice.Text`, `text_PMPrice.Text`; `decimal.TryParse` (current culture) → 0 if invalid.
- Total = `num_FDC.Value * fdcPrice + num_Leaflet.Value * leafletPrice + num_Postmark.Value * pmPrice`.
- **`num_Stamp` (StampsQty) and `num_FDCC` (FDCCQty) do not contribute to Total Amount**, but changing them still triggers recalculation. `date_Picker` and bureau change do not recalc.
- Display: `text_TA.Text = $"Rs. {total:N2}"`; on exception `"Rs. 0.00"`.
- Consequence: `text_TA` is initially empty (so `ValidationHelper` fails with `"Please fill the text_TA field."` unless the user changed a quantity first, triggering CalculateTotal).

### 2.4 Save workflow (`btn_save_Click`)
1. `ValidationHelper.IsFormValid(this)`: because it validates every TextBox/ComboBox recursively except `Remark_txt`, it requires non-empty `text_FDCPrice`, `text_LeafletPrice`, `text_PMPrice`, `text_TA` and selected `com_FileNo`, `com_PhilName`. Messages:
   - `"Please fill the {control.Name} field."` (e.g. `text_TA`, `text_FDCPrice`)
   - `"Please select an option in {control.Name}"` (e.g. `com_FileNo`, `com_PhilName`)
   - returns without saving.
   In web replace this with server-side validation on posted `FileId`, `BureauId`, date, quantities, remarks (and compute prices/total server-side from DB; never trust hidden price fields).
2. Open `SqlConnection`, `BeginTransaction()`.
3. Generate new invoice number using §1.5 (`GetNextInvoiceNoWithConnection(con, trans)`).
4. Insert InvoiceRegister (verbatim):
```sql
INSERT INTO InvoiceRegister 
(FileNo, InvoiceNo, SupplyType, PhiliticBureauName, IssueDate, Totalamount, Remarks) 
VALUES (@fno, @inv, @st, @pbn, @dt, @ta, @remarks );
SELECT SCOPE_IDENTITY();
```
Parameters:
| Param | Value |
|---|---|
| `@fno` | `selectedFileId` (int; from FileNo combo selection) |
| `@inv` | generated `newInvoiceNo` e.g. `Ps.022/2026` |
| `@st` | hard-coded `4` |
| `@pbn` | `com_PhilName.SelectedValue` (bureau Id) |
| `@dt` | `date_Picker.Value.Date` |
| `@ta` | `decimal.Parse(text_TA.Text.Replace("Rs. ", ""))` (current culture; replaces only `"Rs. "` with trailing space) |
| `@remarks` | `DBNull.Value` if `Remark_txt.Text` is whitespace, else `Remark_txt.Text` |

`ExecuteScalar()` → `newInvoiceNoId` = `InvoiceRegister.Id` (identity; source variable misleadingly called invoice number).

5. Insert PhilatelicSupply (verbatim):
```sql
INSERT INTO PhilatelicSupply
(Address, FileNo, SupplyType, Supply_Date, StampsQty, FDCQty, LeafletQty, FDCCQty, PostmarkQty, Remark, InvoiceNo)
VALUES (@ad, @fn, @st, @sd, @sq, @fq, @lq, @fcq, @pmq, @remark, @in)
```
Parameters:
| Param | Value |
|---|---|
| `@ad` | `com_PhilName.SelectedValue` (bureau Id) |
| `@fn` | `selectedFileId` |
| `@st` | `4` |
| `@sd` | `date_Picker.Value` (SQL `date` truncates time) |
| `@sq` | `num_Stamp.Value` (StampsQty) |
| `@fq` | `num_FDC.Value` |
| `@lq` | `num_Leaflet.Value` |
| `@fcq` | `num_FDCC.Value` |
| `@pmq` | `num_Postmark.Value` |
| `@remark` | `Remark_txt.Text` raw string (empty string `""` is stored, not NULL) |
| `@in` | `newInvoiceNoId` (**int InvoiceRegister.Id**) |

6. Insert PendingInvoice (verbatim):
```sql
INSERT INTO PendingInvoice 
(InvoiceRegisterId, AcknowledgeStatus, Remarks) 
VALUES (@invId, @ac, @rem)
```
Parameters: `@invId = newInvoiceNoId`; `@ac = 2` (Pending); `@rem = Remark_txt.Text` (raw string; ReceivingDate and PageNoInFile omitted → NULL).

7. `trans.Commit()`; `ClearForm.ClearAllControls(this)`; MessageBox `"Invoice " + newInvoiceNo + " Saved Successfully!"`; `lastInvoice_No.Text = newInvoiceNo`. (Bug: `selectedFileId` field is not reset by ClearForm; reset it in web.)
8. On any exception: `trans.Rollback()`, MessageBox `"Save Error: " + ex.Message`.

No stock movement is written here (no `StockMaster`/`StockTransaction` update); only Price/Balance display reads. No duplicate invoice check; each Save inserts a new invoice and a new PendingInvoice row. Because `PendingInvoice.Remarks` is nvarchar(200) and `Remark_txt` is unlimited, enforce max lengths (200 for pending remarks, 500 for InvoiceRegister.Remarks, 1000 for PhilatelicSupply.Remark) in web validation and/or truncate consistently.

### 2.5 Grid / reports
No grid and no report on this form.

### 2.6 Tables touched
Read: `InvoiceRegister`, `FileIndex`, `CommStamp`, `PhilitelicBuearu`, `StockPrice`, `PhilatelicSupply`, `StockPhilQuantity`.
Write: `InvoiceRegister` (+identity Id returned), `PhilatelicSupply` (+identity ignored), `PendingInvoice` (+identity ignored). All three inserts in one transaction.

### 2.7 Suggested MVC for Generate Invoice
- Controller/action: `PSInvoiceController.Entry` `[HttpGet]` / `[HttpPost] [ValidateAntiForgeryToken]` (or `Entry` GET + `SaveEntry` POST). Guard `if (!Can("POSTALSTAMP")) return AccessDenied();`.
- Suggested view: `Views/PSInvoice/Entry.cshtml` (same layout sections: Price, Balance, Philatelic Quantity, Save).
- Suggested ViewModel `InvoiceEntryViewModel`:
  - `DateTime Date` (default today; legacy default 2025-12-27 is designer artifact)
  - `int? FileId`, `int? BureauId`, `IEnumerable<SelectListItem> Files`, `Bureaus`
  - `decimal FdcPrice, LeafletPrice, PostmarkPrice` (read-only display/loaded via lookup)
  - `string Address`/bureau address display (optional)
  - `int StampsQty, FdcQty, LeafletQty, FdccQty, PostmarkQty` (default 0; validate 0..32767)
  - `decimal TotalAmount` (computed server-side; display `Rs. N2`)
  - `string? Remarks` (optional)
  - `string? LastInvoiceNo`
  - stock balance display fields: `int StampBalance, FdcBalance, LeafletBalance, FdccBalance, PostmarkBalance` (computed by same aggregation as StockManager)
- AJAX endpoint for FileNo selection (to mimic live update): `GET /PSInvoice/GetFileDetails?fileId=` returning JSON `{ fdcPrice, leafletPrice, postmarkPrice, stampBalance, fdcBalance, leafletBalance, fdccBalance, postmarkBalance, stockFound }`; query StockPrice and StockManager aggregation from §2.2/2.3. Require auth/permission; validate fileId exists in Files query.
- POST Save: reload price from `StockPrice` by `FileId`, recompute total as `FdcQty*FdcPrice + LeafletQty*LeafletPrice + PostmarkQty*PostmarkPrice`, validate allowed file (FileType 1–4 and CommStamp exists), valid bureau, date; transaction: generate invoice number, insert 3 rows, commit; set `TempData["Success"] = $"Invoice {newInvoiceNo} Saved Successfully!"`; redirect to Entry (PRG) showing new LastInvoiceNo. On error rollback, add ModelState error / TempData error ("Save Error: …" generic in UI, log details).
- Validations to enforce server-side: `FileId` in allowed list, `BureauId` exists, `Date` valid (not MinValue), quantities 0..32767 (smallint), `Totalamount` 0..9,999,999.99 (decimal(9,2)), remarks lengths (200 for pending insert; 500 InvoiceRegister varchar non-Unicode → consider truncating/validating 500 and stripping non-ASCII or changing column if approved), generated `InvoiceNo` length ≤100.

---

## 3. Form: InvoiceCorection — "Invoice Correction"

Reached by `Main` → Invoice Work → tab `[🖨] Invoice Correction`. Title label `label7` = "Invoice Corection" (spelling as source).

### 3.1 UI fields (`InvoiceCorection.Designer.cs`)

GroupBox `groupBox1` ("Price"):
| Control | Label | Type | Default | Data source / notes |
|---|---|---|---|---|
| `com_InvoiceNo` | `label17` "Select Invoice No:-" | ComboBox DropDownList | SelectedIndex -1 | `SELECT Id, InvoiceNo FROM InvoiceRegister ORDER BY Id DESC`; Display InvoiceNo, Value Id; SelectedIndexChanged → loads record |
| `com_FileNo` | `label10` "FileNo:-" | ComboBox DropDownList **Enabled=false** | SelectedIndex -1 | `SELECT Id, FileNo FROM FileIndex`; Display FileNo, Value Id; display only |
| `com_PhilName` | `label16` "Address To:-" | ComboBox DropDownList | SelectedIndex -1 | `SELECT Id, PhilitelicBuearuName FROM PhilitelicBuearu`; Display `PhilitelicBuearuName`, Value Id |
| `text_FDCPrice` | `label11` "FDC Price" | TextBox ReadOnly Enabled=false | empty | loaded from `StockPrice.FDCPrice` raw `.ToString()` (no `"Rs."` prefix in this form) |
| `text_LeafletPrice` | `label13` "Leaflet Price" | TextBox ReadOnly Enabled=false | empty | `LeafletPrice` raw |
| `text_PMPrice` | `label12` "Postmark Price" | TextBox ReadOnly Enabled=false | empty | `PostmarkPrice` raw |
| `combo_DT` | `label8` "DispatchType" | ComboBox (DropDown, editable) | SelectedIndex -1 | `SELECT ID, DispatchType FROM DispatchType`; Display DispatchType, Value ID; **dead control**: never loaded into UI and update line commented out; no DB column persists it |

GroupBox `groupBox2` ("Philatelic Quantity"):
| Control | Label | Type | Default/limits | Notes |
|---|---|---|---|---|
| `date_Picker` | `label6` "Date" | DateTimePicker Short | designer `2025-12-27` | loads `PhilatelicSupply.Supply_Date` |
| `num_Stamp` | `label1` "Stamp Qty" | NumericUpDown | 0, Maximum **100000**, Min 0 | no ValueChanged handler → **total not recalculated on quantity change** |
| `num_FDC` | `label2` "FDCQty" | NumericUpDown | 0, Maximum 100000 | same |
| `num_Leaflet` | `label3` "Leaflet Qty" | NumericUpDown | 0, Maximum 100000 | same |
| `num_FDCC` | `label5` "FDC Cancelled Qty" | NumericUpDown | 0, Maximum 100000 | same |
| `num_Postmark` | `label4` "Postmark Qty" | NumericUpDown | 0, Maximum 100000 | same |
| `text_TA` | `label9` "Total Amount" | TextBox ReadOnly Enabled=false | empty | loaded as `Totalamount.ToString("N2")` (e.g. `5,050.00`, no `Rs.`), right-aligned |
| `Remark_txt` | `label15` "Remarks" | Multiline TextBox (`Tag="Skip"`) | empty | loaded from `InvoiceRegister.Remarks` |

Button `btn_save` ("Save") → `btn_save_Click_1`. Form `Load` → `InvoiceCorection_Load`.

### 3.2 Load behavior
`InvoiceCorection_Load`: Theme; loads four lookups in one `using (SqlConnection)` (each via `SqlDataAdapter.Fill`; errors caught per-combo):
1. `SELECT Id, InvoiceNo FROM InvoiceRegister ORDER BY Id DESC` → `com_InvoiceNo`; Display `InvoiceNo`, Value `Id`; `SelectedIndex=-1`. Error `"Invoice No Data Load Error" + ex.Message`.
2. `SELECT Id, PhilitelicBuearuName FROM PhilitelicBuearu` → `com_PhilName`; Display `PhilitelicBuearuName`, Value `Id`. Error `"Philatelic Nameo Data Load Error" + ex.Message`.
3. `SELECT Id, FileNo FROM FileIndex` → `com_FileNo`; Display `FileNo`, Value `Id`. Error `"FileNO data load Error" + ex.Message`.
4. `SELECT ID, DispatchType FROM DispatchType` → `combo_DT`; Display `DispatchType`, Value `ID`. Error `"DispatchType data load error" + ex.Message`.

### 3.3 Selection change (`com_InvoiceNo_SelectedIndexChanged_1`)
Guard: if `SelectedValue == null` or `SelectedIndex == -1` return. Then `selectedInvoiceId = Convert.ToInt32(SelectedValue)`. Query (verbatim):
```sql
SELECT 
    IR.*,
    PS.*,
    P.FDCPrice, P.LeafletPrice, P.PostmarkPrice
FROM InvoiceRegister IR
LEFT JOIN PhilatelicSupply PS ON  IR.Id = PS.InvoiceNo  
LEFT JOIN StockPrice P ON IR.FileNo = P.FileNo
WHERE IR.Id = @id
AND PS.SupplyType IN (2,4)
```
Parameter `@id = selectedInvoiceId`. Notes:
- `IR.*` and `PS.*` both contain `Id` and `FileNo`; `SqlDataReader` resolves `reader["FileNo"]` and `reader["Remarks"]` to the **first** occurrence (IR columns). In web SQL always list columns explicitly.
- `AND PS.SupplyType IN (2,4)` turns the LEFT JOIN into effectively INNER for PS; if the invoice has no matching PS row, no row is read and MessageBox `"Invoice Register Record not found"` is shown even though the invoice exists.
- `Remarks` read is `IR.Remarks`; PS's column is singular `Remark`.

Mapping loaded into controls (when row read):
| Control | Source column | Fallback/format |
|---|---|---|
| `com_FileNo.SelectedValue` | `FileNo` | `-1` if DBNull (combo is disabled) |
| `text_TA.Text` | `Totalamount` | `Convert.ToDecimal(...).ToString("N2")` |
| `text_FDCPrice.Text` | `FDCPrice` | `.ToString()` (could be DBNull string empty) |
| `text_LeafletPrice.Text` | `LeafletPrice` | `.ToString()` |
| `com_PhilName.SelectedValue` | `PhiliticBureauName` | `-1` if DBNull |
| `text_PMPrice.Text` | `PostMarkPrice` (column is `PostmarkPrice`) | `.ToString()` |
| `Remark_txt.Text` | `Remarks` | `""` if DBNull |
| `date_Picker.Value` | `Supply_Date` | `DateTime.Now` if DBNull |
| `num_FDC.Value` | `FDCQty` | 0 if DBNull |
| `num_FDCC.Value` | `FDCCQty` | 0 if DBNull |
| `num_Leaflet.Value` | `LeafletQty` | 0 if DBNull |
| `num_Stamp.Value` | `StampsQty` | 0 if DBNull |
| `num_Postmark.Value` | `PostmarkQty` | 0 if DBNull |
`combo_DT.SelectedValue` line is commented out. Exceptions: `MessageBox.Show(ex.Message)`.

### 3.4 Save workflow (`btn_save_Click_1`)
There is **no validation and no explicit null check**; if `com_InvoiceNo` is unselected, `SelectedValue` is null/`DBNull` and updates affect 0 rows but success message still appears. No transaction; two independent try/catch blocks on one open connection.

1. Update PhilatelicSupply (verbatim):
```sql
UPDATE PhilatelicSupply 
SET Address = @ad, Supply_Date= @sd, 
StampsQty = @sq,FDCQty = @fq,LeafletQty = @lq,
FDCCQty = @fcq,
PostmarkQty = @pq, Remark = @remark
WHERE InvoiceNo=@in
```
Parameters:
| Param | Value |
|---|---|
| `@in` | `com_InvoiceNo.SelectedValue ?? DBNull.Value` (InvoiceRegister.Id) |
| `@ad` | `com_PhilName.SelectedValue ?? DBNull.Value` (bureau Id) |
| `@sd` | `date_Picker.Value.Date` |
| `@sq` | `num_Stamp.Value` |
| `@fq` | `num_FDC.Value` |
| `@lq` | `num_Leaflet.Value` |
| `@fcq` | `num_FDCC.Value` |
| `@pq` | `num_Postmark.Value` |
| `@remark` | `Remark_txt.Text` or `DBNull.Value` if null/empty |

(FileNo and SupplyType are not updated; every PS row with `InvoiceNo = invoiceId` is updated.) Error: `"Philatelicsupply data update error:" + ex.Message`.

2. Update InvoiceRegister (verbatim):
```sql
UPDATE InvoiceRegister
SET PhiliticBureauName=@pn, IssueDate=@id, 
Totalamount=@ta,Remarks=@remarks
WHERE Id=@in
```
Parameters:
| Param | Value |
|---|---|
| `@in` | `com_InvoiceNo.SelectedValue` |
| `@pn` (passed as `"pn"`) | `com_PhilName.SelectedValue ?? DBNull.Value` (bureau Id) |
| `@id` (passed as `"id"`) | `date_Picker.Value.Date` |
| `@ta` | `Convert.ToDecimal(text_TA.Text)` (current culture; text is formatted `"N2"`, e.g. `5,050.00`) |
| `@remarks` (passed `"remarks"`) | `Remark_txt.Text` or `DBNull.Value` if null/empty |

No recalculation of `text_TA` when quantities change; user cannot edit disabled total, so total stays the value loaded from the invoice (or whatever was loaded) even if quantities change. In web decide: for faithful behavior keep loaded total and send as hidden/posted; better fix: recalc on save from quantities × StockPrice like entry, or allow explicit edit — document choice. Also `combo_DT` is not persisted (no target column) — either omit or add a new column intentionally.

3. On IR update success: `ClearForm.ClearAllControls(this)`; MessageBox `"Invoice Data sucessfully update"` (spelling as source). Even if 0 rows affected, message still appears. Error `"InvoiceRegister data update error" + ex.Message`.

### 3.5 Grid / reports
No grid, no reports.

### 3.6 Tables touched
Read: `InvoiceRegister`, `PhilatelicSupply`, `StockPrice`, `FileIndex`, `PhilitelicBuearu`, `DispatchType` (combo only).
Write: `PhilatelicSupply` (UPDATE by `InvoiceNo = InvoiceRegister.Id`), `InvoiceRegister` (UPDATE by `Id`).

### 3.7 Suggested MVC for Invoice Correction
- Actions: `PSInvoiceController.Correction` GET (`int? invoiceId`) and POST `Correction` / `SaveCorrection` with anti-forgery.
- View `Views/PSInvoice/Correction.cshtml`; ViewModel `InvoiceCorrectionViewModel`:
  - `int? InvoiceId`, `List<SelectListItem> Invoices` (Id/InvoiceNo desc)
  - `int FileId`, `string FileNoDisplay`, `int? BureauId`, `List<SelectListItem> Bureaus` (display `PhilitelicBuearuName`)
  - `decimal FdcPrice, LeafletPrice, PostmarkPrice`
  - `DateTime IssueDate` / `SupplyDate`
  - `int StampsQty, FdcQty, LeafletQty, FdccQty, PostmarkQty` (validate 0..32767, even though legacy max 100000 would fail smallint above 32767)
  - `decimal TotalAmount` (display `N2`; recompute server-side or preserve loaded value — pick one and document)
  - `string? Remarks` (≤500 for IR, ≤1000 PS; ≤200 if mirrored into pending? Correction does not update PendingInvoice.Remarks — note that: PendingInvoice.Remarks is separate and not updated here)
  - optional `DispatchTypeId` only if schema extended; otherwise leave out of view (legacy `combo_DT` did nothing).
- Loading selection: explicit SQL:
```sql
SELECT IR.Id, IR.FileNo, IR.InvoiceNo, IR.PhiliticBureauName, IR.IssueDate,
       IR.Totalamount, IR.Remarks AS InvoiceRemarks,
       PS.Address, PS.Supply_Date, PS.StampsQty, PS.FDCQty, PS.LeafletQty,
       PS.FDCCQty, PS.PostmarkQty, PS.Remark AS SupplyRemark,
       P.FDCPrice, P.LeafletPrice, P.PostmarkPrice
FROM InvoiceRegister IR
LEFT JOIN PhilatelicSupply PS ON PS.InvoiceNo = IR.Id
LEFT JOIN StockPrice P ON P.FileNo = IR.FileNo
WHERE IR.Id = @id AND PS.SupplyType IN (2,4)
```
Use `InvoiceRegister.Remarks` for displayed remarks (legacy uses that one; PS.Remark is not displayed/saved back into the field—legacy updates PS.Remark with `Remark_txt` so both end up same after save).
- Save: validate invoice exists and belongs to selected; transaction:
  1. `UPDATE PhilatelicSupply SET Address=@ad, Supply_Date=@sd, StampsQty=@sq, FDCQty=@fq, LeafletQty=@lq, FDCCQty=@fcq, PostmarkQty=@pq, Remark=@remark WHERE InvoiceNo=@in`
  2. `UPDATE InvoiceRegister SET PhiliticBureauName=@pn, IssueDate=@id, Totalamount=@ta, Remarks=@remarks WHERE Id=@in`
  Check rows affected; commit; TempData success `"Invoice Data sucessfully update"` (or corrected spelling if product approves); redirect with `invoiceId` maybe clear form like legacy.
- Optional additional validation: `Remarks` length vs PS.Remark 1000; quantity smallint range; total decimal(9,2); page/other fields untouched.

---

## 4. Form: InvoiceAcknowlodge — "Acknowledge Invoice"

Reached by `Main` → Invoice Work → tab `[🔍] Acknowledge Invoice`. Title label `label38` = "Invoice Acknowlodge"; form maximized.

### 4.1 UI fields (`InvoiceAcknowlodge.Designer.cs`)
| Control | Label | Type | Default / notes |
|---|---|---|---|
| `groupBox1` "Select Invoice Type" | — | GroupBox | contains radio buttons |
| `radio_Pending` | "Pending" | RadioButton | Checked in Load (drives default list type 2) |
| `radio_Accepted` | "Accepted" | RadioButton | unchecked; CheckedChanged reloads type 1 |
| `cmb_InvoiceNo` | `label1` "Select Invoice No" | ComboBox (DropDown, editable style; populated programmatically) | SelectedIndex -1; SelectedIndexChanged loads details; disabled on grid click |
| `Picker_RDate` | `label3` "Receiving date" | DateTimePicker Short | default current date; ValueChanged → `isDateChanged = true` |
| `txt_PageNo` | `label2` "Page No" | TextBox | empty; in source bound to tinyint PageNoInFile (validate numeric 0–255 / likely 1–255) |
| `txt_Remark` | `label4` "Remark" | Multiline TextBox | empty; DB field PendingInvoice.Remarks nvarchar(200) |
| `button1` | text "Save" | Button | acknowledges selected pending invoice; enabled initially; disabled on grid click; re-enabled after update |
| `btn_update` | text "Update" | Button | enabled=false at load; becomes enabled on grid cell click |
| `dataGridView1` | — | DataGridView | columns auto-generated from query; `CellClick` handler; hidden `Id` column; widths set |

Module flags: `isSelectionProcess=false` (set true only during cell-click load and reset in finally; not used elsewhere), `isDateChanged=false` (set true when `Picker_RDate` raises ValueChanged, reset on Load/successful acknowledge/update).

### 4.2 Load behavior
`InvoiceAcknowlodge_Load`:
1. `radio_Pending.Checked = true` (may raise `radio_Pending_CheckedChanged` once handle exists; handler loads grid type 2 and combo status 2).
2. `ThemeManager.ApplyTheme(this)`.
3. `btn_update.Enabled = false`.
4. `LoadDataToGrid(dataGridView1, GetInvoiceType())` — `GetInvoiceType()` returns `1` if `radio_Accepted.Checked`, else `2` if `radio_Pending.Checked`, else 0. With Pending checked → type 2.
5. `InvoiceToComboBox(cmb_InvoiceNo, 2)`.

Grid load SQL (`LoadDataToGrid`, called with target grid + `acknowledgeType`):
```sql
SELECT 
    I.Id, 
    F.FileNo, 
    I.IssueDate,
    I.InvoiceNo, 
    PB.PhilitelicBuearuName,
    FORMAT(I.Totalamount, 'N0') AS Totalamount, 
    A.AcknowledgeType, 
    PI.ReceivingDate,
    PI.PageNoInFile,
    PI.Remarks
FROM InvoiceRegister I
LEFT JOIN FileIndex F ON I.FileNo = F.Id
LEFT JOIN PhilitelicBuearu PB ON I.PhiliticBureauName = PB.Id
LEFT JOIN PendingInvoice PI ON I.Id = PI.InvoiceRegisterId
LEFT JOIN AcknowldeType A ON PI.AcknowledgeStatus = A.ID
WHERE A.ID=@type
ORDER BY I.Id DESC
```
Parameter `@type` = acknowledgeType. Because `WHERE A.ID=@type` on a LEFT JOIN, invoices without PendingInvoice / null status are excluded. `@type`: 1 Accepted, 2 Pending, 3 All (form only uses 1/2 via GetInvoiceType).

Grid presentation:
- `dataGridView1.DataSource = dt`; `AutoSizeColumnsMode = None`.
- Column `Id` → `Visible = false`.
- Column `PhilitelicBuearuName` → `Width = 300`.
- Column `Totalamount` → `Width = 120`, alignment `MiddleRight`.
- Column `InvoiceNo` → `Width = 150`, alignment `MiddleCenter`.
- Error: `"Error loading grid: " + ex.Message`.

Invoice combo SQL (`InvoiceToComboBox(targitcombo, status)`):
```sql
SELECT 
 I.Id, 
 I.InvoiceNo,
 PI.InvoiceRegisterID,
 PI.AcknowledgeStatus
 FROM InvoiceRegister I
 INNER JOIN PendingInvoice PI ON PI.InvoiceRegisterID = I.Id
 WHERE PI.AcknowledgeStatus = @status
 ORDER BY I.Id DESC
```
If rows > 0: `DataSource=dt`, Display `InvoiceNo`, Value `Id`, `SelectedIndex=-1`; else `DataSource=null`. Error `"Error loading combo box: " + ex.Message`.
Note SQL references `PI.InvoiceRegisterID` (actual column `InvoiceRegisterId`; SQL Server case-insensitive). ValueMember `Id` is InvoiceRegister.Id.

### 4.3 Events and workflows
`cmb_InvoiceNo_SelectedIndexChanged`:
- Return if `SelectedValue == null` or is `DataRowView`.
- SQL:
```sql
SELECT ReceivingDate, PageNoInFile, Remarks FROM PendingInvoice WHERE InvoiceRegisterId = @id
```
  `@id = Convert.ToInt32(cmb_InvoiceNo.SelectedValue)` (InvoiceRegister.Id).
- If row:
  - `Picker_RDate.Value` = `ReceivingDate` if not null else `DateTime.Now`;
  - `txt_PageNo.Text` = `PageNoInFile` string or `""`;
  - `txt_Remark.Text` = `Remarks` string or `""`.
- Error `"Error loading details: " + ex.Message`.
- Note: assigning `Picker_RDate.Value` programmatically raises `ValueChanged` (WinForms), which sets `isDateChanged=true`; so `isDateChanged` check in button1 is generally satisfied after selecting a row with a date or falling back to today.

`dataGridView1_CellClick(e)`:
- If `radio_Accepted.Checked`: call `InvoiceToComboBox(cmb_InvoiceNo, 1)` and `groupBox1.Enabled = false` (radio selector locked).
- If `e.RowIndex >= 0`:
  - `isSelectionProcess = true`;
  - `button1.Enabled = false`; `cmb_InvoiceNo.Enabled = false`; `btn_update.Enabled = true`;
  - `selectedTransId = Convert.ToInt32(row.Cells["Id"].Value)`;
  - `cmb_InvoiceNo.SelectedValue = selectedTransId` (triggers detail load above);
  - `Picker_RDate.Value` = row `ReceivingDate` if not null else `DateTime.Now`;
  - `txt_PageNo.Text` = row `PageNoInFile` ?? `""`;
  - `txt_Remark.Text` = row `Remarks` if not DBNull else `""`;
  - finally `isSelectionProcess = false`. Error `"Selection Error: " + ex.Message`.
- After clicking a grid row, the form is effectively in "editing selected invoice" mode: combo disabled, Save disabled, Update enabled.

`Picker_RDate_ValueChanged`: sets `isDateChanged = true`.

`button1_Click` ("Save" — acknowledge pending invoice):
1. If `cmb_InvoiceNo.SelectedIndex == -1`: MessageBox `"Select Invoice No first  to update status"`, title `"InvoiceNo Missing"`, OK/Information; focus cmb and open dropdown; return.
2. If `!isDateChanged`: MessageBox `"Please select a receiving date first."`, title `"Date Required"`, OK/Warning; return. (WinForms may have set flag via programmatic date change; in web just require ReceivingDate.)
3. Confirm dialog: `"Are you sure you want to acknowledge this Invoice?"`, title `"Confirm Acknowledge"`, Yes/No, Question. If Yes:
```sql
UPDATE PendingInvoice
     SET ReceivingDate = @ackdate,
         PageNoInFile = @pageno,
         AcknowledgeStatus = @atype,
         Remarks = @remark
     WHERE InvoiceRegisterId = @id
```
Parameters: `@id = cmb_InvoiceNo.SelectedValue`; `@ackdate = Picker_RDate.Value.Date`; `@pageno = DBNull.Value` if `txt_PageNo` whitespace else `txt_PageNo.Text` (string → tinyint conversion; nonnumeric fails); `@atype = 1` (Accepted, **hard-coded**); `@remark = DBNull.Value` if `txt_Remark` whitespace else `txt_Remark.Text`.
- If rows affected > 0: MessageBox `"Invoice Acknowledged successfully!"`, title `"Successful"`, OK/Information; refresh `LoadDataToGrid(dataGridView1, 1)` (always Accepted list regardless of radio state!); `InvoiceToComboBox(cmb_InvoiceNo, 1)`; `isDateChanged=false`. Otherwise `"No record found to update."`.
- Error `"Error updating invoice: " + ex.Message`.

`btn_update_Click` ("Update"):
1. If `cmb_InvoiceNo.SelectedValue == null`: MessageBox `"First select a record from the list!"`; return.
2. If `radio_Pending.Checked && string.IsNullOrWhiteSpace(txt_PageNo.Text)`: MessageBox `"must insert Page number"`; return. (Accepted radio allows blank PageNo.)
3. SQL:
```sql
UPDATE PendingInvoice 
         SET ReceivingDate = @rd, 
             PageNoInFile = @pg, 
             AcknowledgeStatus=@as,
             Remarks = @rmk 
         WHERE InvoiceRegisterId = @id
```
Parameters added in order: `@pg` = `DBNull.Value` if PageNo whitespace else text; `@rmk` = `DBNull.Value` if Remark whitespace else text; `@id = cmb_InvoiceNo.SelectedValue`. Then branching (exact legacy logic!):
```csharp
if (radio_Accepted.Checked || string.IsNullOrWhiteSpace(txt_PageNo.Text))
{
    cmd.Parameters.AddWithValue("@rd", DBNull.Value);
    cmd.Parameters.AddWithValue("@as", 2);
    InvoiceToComboBox(cmb_InvoiceNo, 2);
}
else if (radio_Accepted.Checked || !string.IsNullOrWhiteSpace(txt_PageNo.Text))
{
    cmd.Parameters.AddWithValue("@rd", Picker_RDate.Value.Date);
    cmd.Parameters.AddWithValue("@as", 1);
    InvoiceToComboBox(cmb_InvoiceNo, 1);
}
else if (radio_Pending.Checked || !string.IsNullOrWhiteSpace(txt_PageNo.Text))
{
    cmd.Parameters.AddWithValue("@rd", Picker_RDate.Value.Date);
    cmd.Parameters.AddWithValue("@as", 1);
    InvoiceToComboBox(cmb_InvoiceNo, 1);
}
```
Effective behavior (because first two conditions dominate):
- **radio_Accepted selected** → sets `ReceivingDate = NULL`, `AcknowledgeStatus = 2` (back to Pending!), reloads combo with status 2.
- **radio_Pending selected and PageNo non-blank** → sets `ReceivingDate = Picker_RDate.Value.Date`, `AcknowledgeStatus = 1` (Accepted), reloads combo with status 1.
- third branch is unreachable.
This appears buggy/inverted (the header radio selects which grid/list you are viewing, not the target status; "Update" on the Accepted tab reopens the invoice as Pending, while Save on Pending tab acknowledges it). Note also validation blocks Pending + blank PageNo, but first branch's blank-PageNo condition can only be reached with Accepted radio. For web, replicate or fix only after product confirmation: recommended clean rule is "Update selected invoice's ReceivingDate/PageNoInFile/Remarks while keeping its current AcknowledgeStatus, and use separate Save/Acknowledge action to change Pending→Accepted". If strict legacy parity required, implement the two effective branches above (Accepted → status 2/null date; Pending+PageNo → status1/date).
4. After ExecuteNonQuery:
   - If `result > 0`: MessageBox `"Record Update ho gaya!"`; `groupBox1.Enabled = true`; `LoadDataToGrid(dataGridView1, 1)` (always status 1 list!); `txt_PageNo.Text=""`; `txt_Remark.Text=""`; `button1.Enabled=true`; `cmb_InvoiceNo.Enabled=true`; `isDateChanged=false`.
   - If `result == 0`: no message, but `groupBox1` stays as-is (true only inside if).
   - Error `"Update Error: " + ex.Message`.

Radio changes:
- `radio_Pending_CheckedChanged`: `LoadDataToGrid(dataGridView1, GetInvoiceType())`; `InvoiceToComboBox(cmb_InvoiceNo, 2)` (hard-coded status 2 even while `GetInvoiceType()` may be 1 transiently depending event order).
- `radio_Accepted_CheckedChanged`: `LoadDataToGrid(dataGridView1, GetInvoiceType())`; `InvoiceToComboBox(cmb_InvoiceNo, 1)`; clears `txt_PageNo`, `txt_Remark`.
Because switching radios fires both CheckedChanged handlers (uncheck/check), grids/combos are loaded multiple times; in web render based on a single posted/queried `status` (1 or 2) with links/tabs.

### 4.4 Tables touched
Read: `InvoiceRegister`, `FileIndex`, `PhilitelicBuearu`, `PendingInvoice`, `AcknowldeType`.
Write: `PendingInvoice` only (UPDATE by `InvoiceRegisterId`).
No transaction used in source (single UPDATE each).

### 4.5 Suggested MVC for Acknowledge Invoice
- Actions on `PSInvoiceController`:
  - `GET Acknowledge(int status = 2)` → shows Accepted (1) / Pending (2) tab, grid, invoice dropdown, detail panel.
  - `GET Acknowledge/Details(int invoiceId)` or server GET with `invoiceId` query → returns partial/detail fields from PendingInvoice (for AJAX row/invoice selection).
  - `POST Acknowledge/Save` (legacy `button1`): `invoiceId`, `ReceivingDate`, `PageNo`, `Remarks`; validates; `UPDATE PendingInvoice SET ReceivingDate=@ackdate, PageNoInFile=@pageno, AcknowledgeStatus=1, Remarks=@remark WHERE InvoiceRegisterId=@id`; redirect back `status=1` (or status radio? legacy refreshes Accepted list but radio may still Pending — web align to selected status; choose sensible: redirect to Accepted if you want to mirror message, but better preserve tab and reload with status 1).
  - `POST Acknowledge/Update` (legacy `btn_update`): `invoiceId`, `status` (current tab), `ReceivingDate`, `PageNo`, `Remarks`; implement confirmed transition logic (see §4.3). Use explicit transaction? single update; check rows affected and show error if 0.
- View `Views/PSInvoice/Acknowledge.cshtml`; partial for grid/detail.
- ViewModel `InvoiceAcknowledgeViewModel`:
  - `int Status` (1 Accepted, 2 Pending; default 2)
  - `List<InvoiceAcknowledgeRow> Rows`: `Id` (InvoiceRegister.Id), `FileNo` (string), `IssueDate` (DateTime), `InvoiceNo`, `PhilitelicBuearuName`, `Totalamount` (decimal), `AcknowledgeType`, `ReceivingDate?`, `PageNoInFile?` (byte/int), `Remarks?`
  - `int? SelectedInvoiceId`, `List<SelectListItem> InvoiceOptions` (status-filtered invoices)
  - `DateTime? ReceivingDate`, `int? PageNo`, `string? Remarks`
  - `bool IsAcceptedTab`
- Grid query parameter `@type` = 1 or 2; same SELECT as §4.2. Format `Totalamount` as `N0` for display (or raw decimal and format in view).
- Validation: invoice exists in PendingInvoice; `ReceivingDate` required; PageNo: if Pending workflow requires PageNo (`must insert Page number`), numeric integral 0–255 (column tinyint; legacy sends text and SQL errors on invalid; better validate 1–255 or 0–255), Remarks ≤200 chars (PendingInvoice.Remarks nvarchar(200)); for Accepted legacy Update clears date to NULL — if keeping legacy, handle nullable date; confirm with product before implementing.
- Messages (as TempData, titles can become banners):
  - Missing invoice: `"Select Invoice No first  to update status"` / title `"InvoiceNo Missing"` (OK Information)
  - Date: `"Please select a receiving date first."` / `"Date Required"` (Warning)
  - Confirm: `"Are you sure you want to acknowledge this Invoice?"` / `"Confirm Acknowledge"` (Yes/No) — in web use confirm dialog/button or confirmation page; POST still validates.
  - Success: `"Invoice Acknowledged successfully!"` (orig title `"Successful"`)
  - No rows: `"No record found to update."`
  - Update missing selection: `"First select a record from the list!"`
  - Missing PageNo: `"must insert Page number"`
  - Update success: `"Record Update ho gaya!"`

---

## 5. Form: InvoicePrint — "Print Invoice"/Report Launcher

Reached by `Main` → Invoice Work → tab `[🖨] Print Invoice`. Header label `label1` = "Print Invoice Register". This form does no DB writes; it runs two report queries and opens `frmReportView`.

### 5.1 UI fields (`InvoicePrint.Designer.cs`)
| Control | Label | Type | Default / data source |
|---|---|---|---|
| `com_FileNo` | `label13` "Select File:-" | ComboBox DropDownList | actually Invoice list: `SELECT Id, InvoiceNo FROM InvoiceRegister ORDER BY ID DESC`; Display `InvoiceNo`, Value `Id`, SelectedIndex -1 |
| `com_ST` | `label14` "SupplyType:-" | ComboBox DropDownList | actually AcknowledgeType list: `SELECT ID, AcknowledgeType FROM AcknowldeType`; Display `AcknowledgeType`, Value `ID`; SelectedIndex -1 |
| `cmb_DT` | `label3` "DispatchType" | ComboBox DropDownList | `Select ID, DispatchType FROM DispatchType`; Display `DispatchType`, Value `ID`; SelectedIndex -1 |
| `dtpFrom` | `From` | DateTimePicker (Format `Custom`, CustomFormat unset) | designer value `1947-01-14 09:52` (used only as report header `FromDate`, not filtering) |
| `dtpTo` | `To` | DateTimePicker Short | default now (header `ToDate` only) |
| `exportBtn` | text "Print Single" | Button | → `exportBtn_Click` (Single Invoice report) |
| `searchBtn` | text "Print Register" | Button | → `searchBtn_Click` (Invoice Register report) |

### 5.2 Load behavior
`InvoicePrint_Load`: Theme; `DispatchTypeLoad(cmb_DT)` runs:
```sql
Select ID, DispatchType FROM DispatchType
```
Display `DispatchType`, Value `ID`, SelectedIndex -1. Then loads invoice list and acknowledge type list (queries above). Errors → `"Error loading invoices: " + ex.Message`.

### 5.3 Print Single (`exportBtn_Click`)
Validation: if `com_FileNo.SelectedIndex == -1 || cmb_DT.SelectedIndex == -1` → MessageBox `"Please select Invoice and DispatchType Number."`; return. Note it does **not** validate `com_ST`.

`issueId = Convert.ToInt32(com_FileNo.SelectedValue)` (this is `InvoiceRegister.Id`). Query (verbatim):
```sql
SELECT 
F.Id AS F_Id, 
F.FileNo, 
F.FileSubject,
P.Address AS BureauName,
I.InvoiceNo, 
I.IssueDate, 
@dt AS DispatchType,
I.Totalamount, 
I.Remarks,

PR.FDCPrice, 
PR.LeafletPrice, 
PR.PostmarkPrice,
PS.StampsQty, 
PS.FDCQty, 
PS.LeafletQty, 
PS.FDCCQty, 
PS.PostMarkQty

FROM PhilatelicSupply PS
INNER JOIN FileIndex F ON F.Id = PS.FileNo
INNER JOIN StockPrice PR ON PR.FileNo = F.Id
LEFT JOIN PhilitelicBuearu P ON P.Id = PS.Address
-- Invoice ko join karte waqt FileNo ke sath sath Bureau (Address) ka bhi khayal rakhen
INNER JOIN InvoiceRegister I ON I.FileNo = F.Id AND I.PhiliticBureauName = P.Id
WHERE PS.SupplyType IN (2, 4) -- Sirf issue receive or issue supply ke liye
AND I.Id = @id
ORDER BY I.InvoiceNo ASC
```
Parameters as coded:
| Param | Value |
|---|---|
| `@id` | `issueId` (InvoiceRegister.Id) |
| `@dt` | `cmb_DT.ValueMember` — **bug**: this is the string `"ID"`, not `cmb_DT.SelectedValue` or selected text |

Consequences/notes:
- The query joins PS only on File and Bureau, not `PS.InvoiceNo = I.Id`; all matching PS rows (SupplyType 2 or 4) for that File+Bureau can be returned, not solely rows linked to the selected invoice. `ORDER BY I.InvoiceNo ASC` (string invoice no).
- `@dt AS DispatchType` returns the literal string `"ID"` in the result's `DispatchType` column. The RDLC `SingleInvoice.rdlc` dataset actually declares/uses `D_DispatchType` (for "Advices dispatch of"), not `DispatchType`, and `D_Id`; those columns are absent from this query. Legacy print therefore likely shows blank dispatch advice / mismatch. In web: accept a real `DispatchTypeId` (or use selected label) and populate `DispatchType`/`D_DispatchType` = `DispatchType.DispatchType` value; do not reproduce the `"ID"` bug.
- If rows > 0: `frmReportView reportForm = new frmReportView(); reportForm.LoadReport(dt, "dtSingleInvoice", "Report/SingleInvoice.rdlc"); reportForm.Show();`
- Else: MessageBox `"Is Issue ke liye koi  Invoice nahi mila."` (source has two spaces between `koi` and `Invoice`).

### 5.4 Print Register (`searchBtn_Click`)
Validation: if `com_ST.SelectedIndex == -1` → MessageBox `"Please slect type or Invoice"`, title `"Informaiton"`, OK; focus/dropdown `com_ST`; return.

`issueId = Convert.ToInt32(com_ST.SelectedValue)` (AcknowldeType.ID: 1 Accepted, 2 Pending, 3 All). Query (verbatim):
```sql
SELECT 
F.Id AS F_Id, 
F.FileNo, 
F.FileSubject,
P.Address,
I.InvoiceNo, 

I.IssueDate, 
I.Totalamount, 
I.Remarks,
PI.AcknowledgeStatus,
A.AcknowledgeType,
@From AS FromDate,
@To AS ToDate
FROM InvoiceRegister I
INNER JOIN FileIndex F ON F.Id = I.FileNo
LEFT JOIN PhilitelicBuearu P ON P.Id = I.PhiliticBureauName
LEFT JOIN PendingInvoice PI ON PI.InvoiceRegisterId = I.ID
LEFT JOIN AcknowldeType A ON PI.AcknowledgeStatus = A.ID
WHERE (@id = 3 AND PI.AcknowledgeStatus IN (1, 2)) 
   OR (PI.AcknowledgeStatus = @id)
ORDER BY I.InvoiceNo ASC
```
Parameters: `@id = issueId` (AcknowldeType ID; 3 means All → statuses 1 and 2), `@From = dtpFrom.Value.Date`, `@To = dtpTo.Value.Date`.
- No date filtering at all: `dtpFrom`/`dtpTo` are only emitted as `FromDate`/`ToDate` columns for the report header. Rows whose PendingInvoice missing/NULL are excluded (LEFT JOIN predicates reference PI).
- If rows > 0: `reportForm.LoadReport(dt, "dtInvoiceRegister", "Report/rptInvoiceRegister.rdlc"); reportForm.Show();`
- Else: same `"Is Issue ke liye koi  Invoice nahi mila."`.

### 5.5 Reports details (see §8 for consolidated report spec)
- `Report/SingleInvoice.rdlc`: dataset `dtSingleInvoice` (fields F_Id, FileNo, FileSubject, BureauName, InvoiceNo, IssueDate, DispatchType, Totalamount, Remarks, D_Id, D_DispatchType, FDCPrice, LeafletPrice, PostmarkPrice, StampsQty, FDCQty, LeafletQty, FDCCQty, PostMarkQty). No report parameters. Layout: Pakistan Post/Office of Chief Controller of Stamps invoice letter; table with Sr/Description/Rate/Quantity/Value rows for FDC (`FDCQty × FDCPrice`), Leaflets (`LeafletQty × LeafletPrice`), Special Postmark (`PostMarkQty × PostmarkPrice`), totals, remarks, FileSubject, bureau address line (`Split(BureauName,",").GetValue(1)`), reference `FileNo`, dispatch advice `D_DispatchType`, invoice date formatted `dd-MMMM-yyyy`, amount in words via custom code `Code.IntegerToWords(CDec(Totalamount))`. Two-copy disposal note text is static in report.
- `Report/rptInvoiceRegister.rdlc`: dataset `dtInvoiceRegister` (F_Id, FileNo, FileSubject, Address, InvoiceNo, IssueDate, Totalamount, Remarks, AcknowledgeType, FromDate, ToDate). No parameters. Tablix columns: `Sr#`, `Invoice No`, `File No`, `Bureau Name`, `Issue Date` (`dd-MM-yyyy`), `Amount` (`CInt(Totalamount)` formatted `#,##0`), `Status` (`AcknowledgeType`), `Remarks`. Header uses `FromDate`/`ToDate` formatted `dd-MMMM-yyyy` ("Inoive register report from ..."). 
- RDLC DataSource definition `dsPhilatelic` exists in each RDLC but `frmReportView.LoadReport` supplies the in-memory `DataTable` under the dataset name; no actual connection is used at runtime.

### 5.6 Suggested MVC for Invoice Print
- Actions on `PSInvoiceController`:
  - `GET Print` → form view `Views/PSInvoice/Print.cshtml`; load invoice options, acknowledge type options, dispatch type options; defaults maybe From = today/financial year start, To = today (legacy defaults 1947-01-14 are corruption; keep usable).
  - `POST PrintSingle` (or GET with parameters) → validate `InvoiceId`, `DispatchTypeId`; query single-invoice dataset (fix dispatch bug and join PS appropriately); render `Views/PSInvoice/ReportSingleInvoice.cshtml` (print layout with browser print button, optionally PDF) or return partial. If no data: TempData error `"Is Issue ke liye koi  Invoice nahi mila."`.
  - `POST PrintRegister` → validate `AcknowledgeTypeId` (1/2/3); query register dataset with `@id`, `@From`, `@To`; render `Views/PSInvoice/ReportInvoiceRegister.cshtml` (or use existing ReportDocument/ReportBuilder pattern) with print CSS; if no rows show same message.
  - Both report POSTs `[ValidateAntiForgeryToken]`, permission `POSTALSTAMP`.
- ViewModels:
  - `InvoicePrintViewModel { List<SelectListItem> Invoices, AcknowledgeTypes, DispatchTypes; int? InvoiceId; int? DispatchTypeId; int AcknowledgeTypeId; DateTime FromDate; DateTime ToDate; }`
  - `SingleInvoiceReportViewModel`/DataTable columns matching RDLC: F_Id, FileNo, FileSubject, BureauName, InvoiceNo, IssueDate, DispatchType (name), Totalamount, Remarks, FDCPrice, LeafletPrice, PostmarkPrice, StampsQty, FDCQty, LeafletQty, FDCCQty, PostMarkQty; compute row values; amount in words via existing `SupplyBranchWeb.Helpers.AmountToWords`.
  - `InvoiceRegisterReportViewModel`: rows with FileNo, Address/BureauName, InvoiceNo, IssueDate, Totalamount, AcknowledgeType, Remarks; FromDate, ToDate.
- Design decision: in web, fix `DispatchType` lookup bug; decide whether `PS.InvoiceNo = I.Id` should be added (recommended for "Single Invoice" semantics; if preserving legacy duplicate rows is demanded, document it). Also decide whether Register filters by date (recommended: implement real filtering on `I.IssueDate BETWEEN @From AND @To` in addition to status, but note legacy did not; flag as product decision).

---

## 6. Legacy `PendingInvoice.cs` — "Acknowledge Invoice" (BROKEN / ORPHANED — DO NOT PORT)

Source file exists but is not bound by `Main.cs` (`new PendingInvoice()` occurs nowhere) and is superseded by `InvoiceAcknowlodge` / `PendingInvoicePrint` using the `PendingInvoice` table. Keep for historical reference only.

UI (`PendingInvoice.Designer.cs`): title label `label7` "Acknowledge Invoice"; `com_InvoiceNo` ("Select Invoice No:-", DropDownList); `datePicker_receiving` ("Receiving Date:-", default `2025-12-31`); `text_PageNo` ("Insert PageNo No:-"); `text_remark` ("Remarks:-"); `btn_save` "Save".

Broken SQL/columns:
- `pendinginvoice(int status, ComboBox comp)`:
```sql
SELECT Id, InvoiceNo
FROM InvoiceRegister
WHERE Acknowledgetyp = @st
ORDER BY Id DESC
```
`InvoiceRegister.Acknowledgetyp` **does not exist** in PSDB or SupplyDB → SQL error 207 every call (called from Load with status 2 and after Save). Display `InvoiceNo`, value `Id`.
- `com_InvoiceNo_SelectedIndexChanged`:
```sql
SELECT Remarks
FROM InvoiceRegister
WHERE Id=@in
```
loads `text_remark` from InvoiceRegister.Remarks (this column does exist, but combo never populates).
- `btn_save_Click`: validation `text_PageNo` blank → `"Please insert PageNo first"`; `datePicker_receiving.Value == null` is dead code (DateTimePicker.Value is non-nullable struct). Then:
```sql
UPDATE InvoiceRegister 
SET Acknowledgetyp=@at, 
    AcknowldgeDate=@ad, 
    PageNo=@pn,
    Remarks=@remark
    WHERE Id=@in
```
Parameters `@in = com_InvoiceNo.SelectedValue`, `@at = 1`, `@ad = datePicker_receiving.Value.Date`, `@pn = text_PageNo.Text`, `@remark = Remarks or DBNull`. Columns `Acknowledgetyp`, `AcknowldgeDate`, `PageNo` **do not exist** on `InvoiceRegister` in PSDB or SupplyDB (target schema confirmed), so UPDATE always throws; catch displays raw `ex.Message`. Success path (never reached) would ClearForm, focus combo, show `"Pending Invoice Acknowldge successfully"`, reload with status 2.

Decision for web: do not implement this form or its SQL; all acknowledgement state lives in `PendingInvoice` (`AcknowledgeStatus`, `ReceivingDate`, `PageNoInFile`, `Remarks`). No schema columns need to be added unless explicit legacy compatibility is requested.

---

## 7. Form: PendingInvoicePrint — "Pending Invoice Print" (Reminder Letter)

Reached by `Main` → Invoice Work → tab `Pending Invoice`. Title label `label7` = "Pending Invoice Print". This form produces the reminder letter for a Philatelic Bureau's invoices whose `PendingInvoice.AcknowledgeStatus = 2`.

### 7.1 UI fields (`PendingInvoicePrint.Designer.cs`)
| Control | Label | Type | Default / notes |
|---|---|---|---|
| `cmb_Address` | `label17` "Select Address" | ComboBox DropDownList | `SELECT Id, Address FROM PhilitelicBuearu WHERE Id<=19 ORDER BY Id ASC`; Display `Address`, Value `Id`; SelectedIndexChanged computes PMG copy-to text |
| `num_reminderNo` | `label1` "Reminder No." | NumericUpDown | Load sets `Value = 1`; default min 0/max 100; ValueChanged clamps `<1` by increment, toggles `dtpRemidner.Enabled` when `>1` |
| `dtpRemidner` | `label2` "Last Reminder Date:-" | DateTimePicker Short | `Enabled=false` initially; no ValueChanged handler in Designer; used only for UI/validation, and **not** read when composing the letter text |
| `cmb_Signature` | `label3` "Select Signature" | ComboBox DropDownList | `SELECT Id, SignatureAuthority FROM SignatureAuthority ORDER BY Id ASC`; Display `SignatureAuthority`, Value `Id`; value passed to report is `cmb_Signature.Text` (selected display text) |
| `dtpFrom` | `From` | DateTimePicker Format Custom | designer `1947-01-14 09:52`; **never used anywhere in code** |
| `dtpTo` | `To` | DateTimePicker Short | **never used anywhere in code** |
| `btn_Print` | text "Print" | Button | → `btn_Print_Click` |

Module fields: `reminder_No` (int, from numeric), `PMGId`, `PMG_Referenc` (string), `recordcont`, `subFirst`, `subSecond` (last two unused), `lastReminderDate = DateTime.Now`.

### 7.2 Load and events
`PendingInvoicePrint_Load`:
1. Theme.
2. `dropLoad(cmb_Address, cmb_Signature, 600, 600)`:
```sql
SELECT Id, Address
FROM PhilitelicBuearu
WHERE Id<=19
ORDER BY Id ASC
```
and
```sql
SELECT Id, SignatureAuthority
FROM SignatureAuthority
ORDER BY Id ASC
```
Set Display/Value as above, SelectedIndex -1, DropDownWidth 600.
3. `num_reminderNo.Value = 1` (usually raises ValueChanged → `reminder_No=1`, `dtpRemidner.Enabled=false`).
4. `if (dtpRemidner.Value.Date >= DateTime.Now) lastReminderDate = dtpRemidner.Value.Date;` — `Date` is midnight and `Now` includes time, so normally false; field stays `DateTime.Now` from initializer. There is no handler updating `lastReminderDate` when the user changes `dtpRemidner`, so the second-reminder letter date is effectively the date/time the form was opened, not the chosen date. **Web fix:** use posted `LastReminderDate` for the date in the second-reminder paragraph.

`num_reminderNo_ValueChanged`: `reminder_No = Convert.ToInt32(num_reminderNo.Value)`; if `< 1` increments control; if `> 1` enables `dtpRemidner`, else disables it.

`cmb_Address_SelectedIndexChanged`: if `SelectedValue` parses as int `id` → `PMGId = id` and selects `PMG_Referenc` via switch:
| Bureau IDs | Region string in PMG_Referenc |
|---|---|
| 4, 14, 16 | `" Northern Punjab Circle, Rawalpindi,"` |
| 11, 15 | `" Southern Punjab Circle, Multan"` (no trailing comma in source) |
| 13, 19, 3, 8, 9, 10 | `" Central Punjab Circle, Lahore,"` |
| 2 | `" Metropolitan Circle, Karachi,"` |
| 12, 18, 7 | `" Northern Sindh Circle,"` |
| 6 | `" Balochistan Circle, Quetta,"` |
| 5, 17 | `" Khyber Pakhtunkhwa Circle,"` |
| 1 | `" Islamabad & GB Circle,"` |

`PMGName(pmg)` = `"The Postmaster General," + pmg + " for information and with request to issue direction to concerned for doing the needful attention."`.
IDs 1–19 are all covered by the switch; combo is restricted to Id<=19. If id is outside cases, `PMG_Referenc` stays previous/empty (avoid by restricting).

### 7.3 Print workflow (`btn_Print_Click`)
Validations:
1. `cmb_Address.SelectedIndex == -1` → MessageBox `"Select a Address first"`, title `"missing"`, OK/Stop; focus `cmb_Signature` (source quirk), open `cmb_Address` dropdown; return.
2. else if `cmb_Signature.SelectedIndex == -1` → MessageBox `"Select Signature first"`; focus/open `cmb_Signature`; return.
3. If `dtpRemidner.Enabled` (reminderNo > 1) and `dtpRemidner.Value.Date >= DateTime.Today`: MessageBox `"Select reminder Date"`; focus `dtpRemidner`; `SendKeys.Send("{F4}")`; return. Effectively for second+ reminders the "Last Reminder Date" must be strictly before today.

Main SQL (verbatim):
```sql
SELECT
I.FileNo,
I.InvoiceNo, 
I.PhiliticBureauName, 
I.IssueDate, 
I.Totalamount, 
I.Remarks,
PI.InvoiceRegisterId,
P.Address,
F.FileNo AS FileDisplayNo,
F.FileSubject,
@PMGr AS PMGRefer,
@subTop as SubTop,
@subBot as SubBot,
@sig AS Signature,
@rem AS ReminderNo
FROM InvoiceRegister I
LEFT JOIN PendingInvoice PI ON I.Id=PI.InvoiceRegisterId
LEFT JOIN PhilitelicBuearu P ON P.Id=I.PhiliticBureauName
LEFT JOIN FileIndex F ON F.Id=I.FileNo
WHERE I.PhiliticBureauName=@ad 
AND PI.AcknowledgeStatus=2
```
Parameters first pass:
| Param | Value |
|---|---|
| `@ad` | `cmb_Address.SelectedValue` (bureau Id) |
| `@PMGr` | `PMG_Referenc` (computed from bureau Id) |
| `@subTop` | `""` initially |
| `@subBot` | `""` initially |
| `@sig` | `cmb_Signature.Text` (selected SignatureAuthority display text) |
| `@rem` | `GetOrdinal(reminder_No)` (string with `<sup>` tags) |

`GetOrdinal(long num)`:
- if `num % 100` is 11–13 → `num + "<sup>th</sup>"`;
- else suffix 1→`st`, 2→`nd`, 3→`rd`, other→`th`; return `num + "<sup>" + suffix + "</sup>"` (e.g. `1<sup>st</sup>`, `2<sup>nd</sup>`, `3<sup>rd</sup>`).

Flow:
1. Fill `DataTable dt` (first pass executes query with blank paragraphs) to count rows.
2. If `dt.Rows.Count > 0`:
   - `recordcont = (dt.Rows.Count > 1) ? 2 : 1` (1 = single invoice wording, 2 = multiple invoices wording).
   - If `reminder_No == 1`: `topParagraph = subTopFirstReminder(recordcont)`, `bottomParagraph = subButtom(recordcont)`.
   - Else: `topParagraph = subToSecondReminder(recordcont)`, `bottomParagraph = subButtom(recordcont)`.
   - Set `@subTop`, `@subBot` values; `dt.Clear()`; re-fill `dt` (exact same query re-executed with paragraphs).
   - `reportForm = new frmReportView(); reportForm.LoadReport(dt, "dtPInvoiceReminder", "Report/rptPInvoiceReminder.rdlc"); reportForm.Show();`
3. Else: MessageBox `"There are no pending invoices for this address!"`, title `"Not found"`, OK/Information.

Paragraph texts (copy verbatim; exact leading spaces are part of strings):
```
subTopFirstReminder(1):
"  It is hereby pointed out that the invoice pertaining to philatelic material, including FDCs, leaflets, and postmark (canceller) for Commemorative Postage Stamp, is still outstanding at your end owing to the persistent non-receipt of acknowledgment. Despite lapse of considerable time, no acknowledgment has been received by this office. The details of the pending invoice are given below."

subTopFirstReminder(id != 1):
"      It is hereby pointed out that the invoices pertaining to philatelic material, including FDCs, leaflets, and postmarks (canceller) for Commemorative Postage Stamps, are still outstanding at your end owing to the persistent non-receipt of acknowledgments. Despite lapse of considerable time, no acknowledgments have been received by this office. The details of the pending invoices are given below."

subToSecondReminder(1):
$"     Kindly refer to this office letter of even No. dated {lastReminderDate:dd-MM-yyyy}, through which this office pointed out that the invoice pertaining to philatelic material, including FDCs, leaflets, and postmark (cancellers) for Commemorative Postage Stamp, is still outstanding at your end owing to non-receipt of acknowledgment. The details of the pending invoice are given below."

subToSecondReminder(id != 1):
$"     Kindly refer to this office letter of even No. dated {lastReminderDate:dd-MM-yyyy}, through which this office pointed out that the invoices pertaining to philatelic material, including FDCs, leaflets, and postmark (cancellers) for Commemorative Postage Stamp, is still outstanding at your end owing to non-receipt of acknowledgment. The details of the pending invoices are given below."

subButtom(1):
"      In view of the above, you are requested to furnish the acknowledgment of the aforementioned invoice without any further delay, positively, for completion of office record."

subButtom(id != 1):
"      In view of the above, you are requested to furnish the acknowledgments of the aforementioned invoices without any further delay, positively, for completion of office record."
```
Note `id` passed is `recordcont` (1 or 2), not `reminder_No`.

Query result used by `rptPInvoiceReminder.rdlc` (dataset `dtPInvoiceReminder`):
Fields: `FileNo` (int IR.FileNo), `InvoiceNo`, `PhiliticBureauName` (int bureau Id), `IssueDate`, `Totalamount`, `Remarks`, `InvoiceRegisterId`, `Address` (bureau address), `FileDisplayNo` (F.FileNo string), `FileSubject`, `PMGRefer`, `SubTop`, `SubBot`, `Signature`, `ReminderNo`. Layout/tablix columns: `Sr#`, `Invoice No`, `Reference NO` (= `FileDisplayNo`), `Issue Date` (`dd-MM-yy`), `Subject` (`FileSubject`), `Totalamount`; grand total sum of Totalamount; letterhead Pakistan Post / Office of the Chief Controller of Stamps, St3 Sector-26 Korangi Industrial Area Karachi; "Reminder-<ReminderNo>"; "No.Ps.16-3/2023-24"; subject "ACKNOWLEDGEMENT OF INVOICES"; recipient from `Split(Address, ",")` first/second part; signature; "Copy to:- <PMGRefer>"; "Office Copy."; "Date:-" + reminder date etc.; paragraphs via `SubTop`/`SubBot` with `StrDup(10, Chr(160))` spacing.

### 7.4 Tables touched
Read only: `InvoiceRegister`, `PendingInvoice`, `PhilitelicBuearu`, `FileIndex`, `SignatureAuthority`, `DispatchType` not used. No writes.

### 7.5 Suggested MVC for Pending Invoice / Reminder
- Actions on `PSInvoiceController`:
  - `GET Pending` → form; populate Address options (Id<=19, Address) and Signature options; default ReminderNo=1, LastReminderDate=null/today (disabled client-side when reminder=1; server validates only when reminder>1).
  - `POST Pending` / `PrintPending` (anti-forgery) → validate AddressId in 1..19, SignatureId valid, ReminderNo >= 1, LastReminderDate required and `< DateTime.Today` when ReminderNo > 1; query same SQL with parameters (use `DateTime?` and cast for @subTop/@subBot nvarchar(max) if needed; SQL Server will infer nvarchar from C# string); if no rows → TempData error `"There are no pending invoices for this address!"`; else compute recordcont/paragraphs in C# after fetching rows (avoid double query), return report view `Views/PSInvoice/ReportPendingInvoiceReminder.cshtml` (printable letter; use existing print CSS / optional PDF).
  - `GET Pending/Preview` or JS AJAX JSON endpoint for PMG mapping not required; compute server-side in POST using bureau Id mapping table (store mapping in code/service).
- ViewModel `PendingInvoicePrintViewModel`:
  - `int? AddressId`; `List<SelectListItem> Addresses` (Id<=19, text Address)
  - `int? SignatureId`; `List<SelectListItem> Signatures` (text trimmed `SignatureAuthority`)
  - `int ReminderNo = 1`; `DateTime? LastReminderDate`
  - displayed `ReminderLabel` = GetOrdinal(ReminderNo)
  - `string? Error` (TempData)
- Report ViewModel `PendingReminderReportViewModel`: `string BureauAddress` (full Address), `string Signature`; `string PmgsRefer`; `string SubTop`, `SubBot`; `string ReminderOrdinal`; `List<PendingReminderRow>` (`InvoiceNo`, `FileDisplayNo`, `IssueDate`, `FileSubject`, `Totalamount`); `decimal GrandTotal`; plus letter date / reminder date.
- PMG mapping table (bureau Id → region string) as in §7.2; assemble `"The Postmaster General," + region + " for information and with request to issue direction to concerned for doing the needful attention."`.
- Web correctness fixes: use posted `LastReminderDate` in second-reminder paragraph instead of form-open date; trim nchar SignatureAuthority; do not include dead `dtpFrom`/`dtpTo` controls from legacy (or wire them if product adds date filtering; legacy doesn't filter).

---

## 8. Reports consolidated

All three reports use `frmReportView.LoadReport(DataTable dataSource, string dataSetName, string reportPath, List<ReportParameter>? parameters = null)`:
1. `reportViewer1.Reset()`; `LocalReport.ReportPath = reportPath` (`"Report/<file>.rdlc"`).
2. `ReportDataSource(dataSetName, dataSource)`; `DataSources.Clear()` then `Add(rds)`.
3. If parameters supplied → `LocalReport.SetParameters(parameters)`; **none of the three invoice workflows pass parameters** (`parameters` is null).
4. `reportViewer1.RefreshReport()`, then caller `reportForm.Show()` (modeless desktop window).

| Report file | Dataset name | Trigger | Data source query | Report parameters |
|---|---|---|---|---|
| `Report/SingleInvoice.rdlc` | `dtSingleInvoice` | `InvoicePrint` → `exportBtn` "Print Single" | §5.3 InvoicePrint query by `@id = InvoiceRegister.Id`, `@dt = cmb_DT.ValueMember` (bug) | none |
| `Report/rptInvoiceRegister.rdlc` | `dtInvoiceRegister` | `InvoicePrint` → `searchBtn` "Print Register" | §5.4 query by `@id = AcknowldeType.ID` (1/2/3), `@From`, `@To` (no filtering) | none |
| `Report/rptPInvoiceReminder.rdlc` | `dtPInvoiceReminder` | `PendingInvoicePrint` → `btn_Print` "Print" | §7.3 query by `@ad = bureau Id` with pending status 2 + computed `@PMGr`, `@subTop`, `@subBot`, `@sig`, `@rem` | none |

### 8.1 Dataset fields per RDLC (from XML)
- `dtSingleInvoice`: `F_Id`, `FileNo`, `FileSubject`, `BureauName`, `InvoiceNo`, `IssueDate`, `DispatchType`, `Totalamount`, `Remarks`, `D_Id`, `D_DispatchType`, `FDCPrice`, `LeafletPrice`, `PostmarkPrice`, `StampsQty`, `FDCQty`, `LeafletQty`, `FDCCQty`, `PostMarkQty`.
  - Query §5.3 output columns: `F_Id`, `FileNo`, `FileSubject`, `BureauName`, `InvoiceNo`, `IssueDate`, `DispatchType`, `Totalamount`, `Remarks`, `FDCPrice`, `LeafletPrice`, `PostmarkPrice`, `StampsQty`, `FDCQty`, `LeafletQty`, `FDCCQty`, `PostMarkQty`.
  - **Mismatch:** RDLC declares/uses `D_Id` and `D_DispatchType` (used in layout for "Advices dispatch of") but query returns neither; query returns `DispatchType` which RDLC doesn't declare. Legacy print likely shows blank/incorrect dispatch type; web must map selected `DispatchType.DispatchType` name to the report's dispatch field.
- `dtInvoiceRegister`: `F_Id`, `FileNo`, `FileSubject`, `Address`, `InvoiceNo`, `IssueDate`, `Totalamount`, `Remarks`, `AcknowledgeType`, `FromDate`, `ToDate`. Query §5.4 returns exactly these columns (`P.Address` as Address; `@From`/`@To` as FromDate/ToDate). Layout: tablix columns Sr#, Invoice No, File No, Bureau Name, Issue Date, Amount, Status, Remarks; header from `FromDate`/`ToDate`.
- `dtPInvoiceReminder`: `FileNo`, `InvoiceNo`, `PhiliticBureauName`, `IssueDate`, `Totalamount`, `Remarks`, `InvoiceRegisterId`, `Address`, `FileDisplayNo`, `FileSubject`, `PMGRefer`, `SubTop`, `SubBot`, `Signature`, `ReminderNo`. Query §7.3 returns exactly these columns. Layout: tablix Sr#, Invoice No, Reference NO, Issue Date, Subject, Totalamount + Grand Total; letterhead/date/recipient/body paragraphs/signature/copy-to from fields.

### 8.2 Web report rendering suggestion
The target has existing report patterns (`ReportDocument`/`ReportBuilder`/`ReportDAL`, printable views under `Views/Reports`). Recreate RDLC layout with Razor print views (HTML + CSS `@media print`) or RDLC→PDF if a library is later approved; no WinForms ReportViewer dependency. Suggested:
- `Views/PSInvoice/ReportSingleInvoice.cshtml` (or shared `Views/PSInvoice/_ReportLayout.cshtml`) with route/action return from POST; include a "Print / Save PDF" browser button, hidden print header/footer, amount-in-words using existing `SupplyBranchWeb.Helpers.AmountToWords`.
- `Views/PSInvoice/ReportInvoiceRegister.cshtml`.
- `Views/PSInvoice/ReportPendingInvoiceReminder.cshtml`.
Each report action must re-check `Can("POSTALSTAMP")` and anti-forgery; no report runs unauthenticated. Dates formatted with invariant/English culture to preserve `dd-MM-yyyy` / `dd-MMMM-yyyy` / `dd-MM-yy`. Preserve report field names/labels where practical to ease verification.

---

## 9. Schema / legacy mismatch summary & risks

### 9.1 Target `SupplyDB` vs source `PSDB`
- All tables used by these five active forms exist in target `SupplyDB` with the same column definitions as PSDB (`InvoiceRegister`, `PendingInvoice`, `PhilatelicSupply`, `StockPrice`, `StockPhilQuantity`, `AcknowldeType`, `DispatchType`, `PhilitelicBuearu`, `SignatureAuthority`, `FileIndex`, `CommStamp`; plus lookup `BPS`, `SupplyType`, etc.). No missing column/renamed column was found for the active forms.
- Target `SupplyDB` additionally contains newer merged tables (`SupplyMaster`, `SupplyDetail`, `StockMaster`, `StockTransaction`, `StockAdjustment`, `SaleReturnMaster`, `SaleReturnDetail`, `SaleReturnStock`, `UnitConversionMaster`, `StampCategory`, `Denomination`, `IndentMaster`, `IndentDetail`, `DemandMaster`, `DemandDetail`, `Office`, `OfficeZone`, `Roles`, `Status`, `Type`, `StationeryItems`, `StationeryTransactions`, `UsersInfo`, `UserRoles`, `UserModuleAccess`, `SystemModules`, `ToDoList`, etc.) not present in older PSDB snapshot. They do not affect these forms; do not accidentally read/write them for invoice workflows.
- Target identity columns to ignore on INSERT: `InvoiceRegister.Id`, `PendingInvoice.Id`, `PhilatelicSupply.Id` (also `FileIndex.Id`, `PhilitelicBuearu.Id`, `SignatureAuthority.Id`, `CommStamp.IssueId` if ever creating those elsewhere). `AcknowldeType.ID` and `DispatchType.ID` are **not** identity; they are lookup PKs.
- `PhilatelicSupply.InvoiceNo` is `int NULL` storing `InvoiceRegister.Id`; `InvoiceRegister.InvoiceNo` is `nvarchar(100)` storing `Ps.nnn/yyyy`. Do not mix them.
- `PhilitelicBuearu.Id` is identity in target (fixed seed data must preserve IDs 1..19 used by `PendingInvoicePrint` and `InvoiceEntrycs`/`InvoicePrint` joins). `AcknowldeType.ID` tinyint values 1/2/3 and `DispatchType.ID` 1..6 must match source seed.
- Target schema column sizes that affect validation: `PendingInvoice.PageNoInFile tinyint` (0–255), `PendingInvoice.AcknowledgeStatus tinyint` nullable, `PendingInvoice.Remarks nvarchar(200)`, `PendingInvoice.ReceivingDate date`, `PhilatelicSupply` quantities `smallint` (0–32767), `PhilatelicSupply.Remark nvarchar(1000)`, `InvoiceRegister.Totalamount decimal(9,2)` max 9,999,999.99, `InvoiceRegister.Remarks varchar(500)` (non-Unicode), `InvoiceRegister.InvoiceNo nvarchar(100)`, `PhilatelicSupply.Supply_Date date`, `PhilatelicSupply.Address tinyint` (bureau Id), `InvoiceRegister.PhiliticBureauName tinyint`.
- `StockPhilQuantity` has `StampQty` (50,000 in sample) and `StampFCQty` (5,000 in sample); `StockManager` fallback balances use `StampFCQty` for the "Stamp" balance and ignore `StampQty`. If porting balance display, keep exact column mapping or intentionally correct it after business confirmation.
- Legacy/PendingInvoice.cs references nonexistent columns `InvoiceRegister.Acknowledgetyp`, `InvoiceRegister.AcknowldgeDate`, `InvoiceRegister.PageNo`. They are absent in both PSDB and SupplyDB; no migration is needed to support active forms; do not add unless product explicitly asks to restore that dead form.
- No `DispatchType` column exists on `InvoiceRegister` or `PhilatelicSupply`; `InvoiceCorection.combo_DT` and comment in `InvoiceEntrycs` are dead. `InvoicePrint` accepts dispatch type but does not persist it; report dataset expects `D_DispatchType` absent in query.
- `StockTransaction`, `SupplyMaster`, `StockMaster` do not exist in PSDB snapshot but exist in target; `InvoiceEntrycs` does not write stock transactions at all. If target stock model expects invoice supply to post `StockTransaction`/`StockMaster`, that is a business enhancement not in source; flag for decision.

### 9.2 Legacy bugs/quirks to consciously fix or preserve
1. `InvoiceEntrycs`:
   - `selectedFileId` set only during focused combo event (programmatic selection can save `FileNo=0`).
   - `ValidationHelper` validates disabled/read-only `text_TA` and price textboxes, causing misleading validation order/messages until quantities changed.
   - NumericUpDown max defaults to 100 for quantities in Entry (Designer omits Maximum), while DB smallint supports 32767 and Correction allows 100000. Choose proper max (likely 32767) in web.
   - Total uses only FDC, Leaflet, Postmark (not Stamps/FDCC); keep as business rule unless told otherwise.
   - `PendingInvoice.Remarks` is nvarchar(200) but user remarks can be longer → SQL truncation error; validate.
   - `InvoiceEntrycs` uses `PhilatelicSupply.InvoiceNo = new InvoiceRegister.Id`; do not put string invoice number there.
2. `InvoiceCorection`:
   - Load query `LEFT JOIN ... WHERE PS.SupplyType IN (2,4)` hides invoices without matching PS row; legacy shows "Invoice Register Record not found".
   - Duplicate column names `IR.*, PS.*`; resolve explicitly.
   - No validation/no transaction; success message even with 0 rows; quantity changes do not recalc total; currency culture parse of `"N2"`; `combo_DT` not saved.
3. `InvoiceAcknowlodge`:
   - `btn_update` branch logic is inverted and third branch unreachable: Accepted tab → sets status 2 (Pending) and ReceivingDate NULL; Pending tab (with PageNo) → status 1 (Accepted) with date. `button1` Save hard-codes status 1.
   - After Save/Update, always refreshes grid with status 1 regardless of radio selection.
   - `PageNoInFile` bound from textbox without numeric validation; nonnumeric/out-of-range causes SQL conversion error.
   - `isDateChanged` flag depends on WinForms ValueChanged firing on programmatic date assignment; web should validate date value directly.
   - Grid cell click disables combo/Save, enables Update; Accepted cell click disables radio `groupBox1` until an update succeeds.
4. `InvoicePrint`:
   - `@dt = cmb_DT.ValueMember` passes literal `"ID"` (bug); use real selected DispatchType.
   - Single report query joins PS only by FileNo+Address, not by `PS.InvoiceNo = I.Id`; may duplicate rows for multiple supply rows.
   - Register query does not date-filter (From/To only header fields); statuses exclude null; AcknowldeType 3 selects statuses 1 and 2.
   - RDLC SingleInvoice expects `D_Id`/`D_DispatchType` not returned by query.
5. `PendingInvoicePrint`:
   - `lastReminderDate` not updated from `dtpRemidner` (no event), so second reminder letter date is form-open date, not chosen date.
   - `dtpFrom`/`dtpTo` controls are dead (never read).
   - `@sig` uses display `Text` (nchar may carry trailing blanks; trim).
   - Query counts rows first with dummy empty paragraphs then re-runs; web can count returned rows and compose once.
   - GetOrdinal emits `<sup>` tags; report must render as superscript/HTML or preserve literal text as agreed.
6. `PendingInvoice.cs`: completely broken/nonexistent columns, unreachable; do not port.

---

## 10. Suggested MVC implementation blueprint

### 10.1 Controller
New `Controllers/PSInvoiceController.cs` inheriting `BaseController` (existing permission service). Guard every GET/POST with `if (!Can("POSTALSTAMP")) return AccessDenied();` (or granular new module codes if you add them to `SystemModules`/`NavCatalog`).

Suggested actions / routes:

| HTTP | Action | Purpose | View / result |
|---|---|---|---|
| GET | `Entry` | Show Generate Invoice form + last invoice no + lookups | `Views/PSInvoice/Entry.cshtml` |
| GET | `EntryDetails(int fileId)` | JSON for FileNo selection: prices + stock balances (StockPrice + StockManager aggregation) | JSON |
| POST | `Entry` or `SaveEntry` | Validate & transactional insert (3 tables), redirect Entry | PRG to Entry; TempData success/error |
| GET | `Correction(int? invoiceId)` | Show correction form; if invoiceId supplied load invoice/PS/prices | `Views/PSInvoice/Correction.cshtml` |
| GET | `CorrectionDetails(int invoiceId)` | JSON/partial for invoice selection | JSON or partial |
| POST | `Correction` or `SaveCorrection` | Validate & transaction update PS + IR, redirect | PRG |
| GET | `Acknowledge(int status = 2, int? invoiceId = null)` | Grid list for type 1/2, invoice combo, selected details | `Views/PSInvoice/Acknowledge.cshtml` |
| GET | `AcknowledgeDetails(int invoiceId)` | PendingInvoice ReceivingDate/PageNo/Remarks | JSON/partial |
| POST | `AcknowledgeSave` | Legacy button1 Save: mark PendingInvoice status 1 with date/page/remarks | PRG |
| POST | `AcknowledgeUpdate` | Legacy Update: explicit status transition / update fields (see §4.3 decision) | PRG |
| GET | `Print` | Print Invoice / Register launcher form + lookups | `Views/PSInvoice/Print.cshtml` |
| POST | `PrintSingle` | Query single invoice report data, render print view | `Views/PSInvoice/ReportSingleInvoice.cshtml` |
| POST | `PrintRegister` | Query invoice register report data, render print view | `Views/PSInvoice/ReportInvoiceRegister.cshtml` |
| GET | `Pending` | Pending reminder form + Address (Id<=19) / Signature options | `Views/PSInvoice/Pending.cshtml` |
| POST | `Pending` or `PrintPending` | Validate reminder form, query pending invoices, compose paragraphs, render letter | `Views/PSInvoice/ReportPendingInvoiceReminder.cshtml` |

(Alternatively split reports into `PSReportController`; `NavCatalog` already points report/tabs to `PSInvoice` actions above. Keep action names aligned with NavCatalog: `Entry`, `Correction`, `Acknowledge`, `Print`, `Pending`.)

### 10.2 Views
- `Views/PSInvoice/Entry.cshtml`: form with Invoice number info, FileNo select, Address To select, date, read-only price fields, balance fields, 5 quantity number inputs, read-only Total, Remarks textarea, Save button. Client-side JS: on FileNo change fetch `EntryDetails` and fill prices/balances; on quantity input compute preview total `FDCQty*FDCPrice + LeafletQty*LeafletPrice + PostmarkQty*PostmarkPrice` (server recomputes on save); anti-forgery token.
- `Views/PSInvoice/Correction.cshtml`: InvoiceNo select (change → load details via GET/JSON or form submit), disabled FileNo display, Address To select from `PhilitelicBuearuName`, prices read-only, quantity inputs, date, total field (decide recalc/edit), remarks, `combo_DT` optional/removed, Save.
- `Views/PSInvoice/Acknowledge.cshtml`: Type selector (Accepted/Pending links or radio posting `status`), InvoiceNo select, ReceivingDate, PageNo, Remark, Save (acknowledge) and Update buttons, grid table with columns FileNo, IssueDate, InvoiceNo, PhilitelicBuearuName, Totalamount (N0), AcknowledgeType, ReceivingDate, PageNoInFile, Remarks; row click selects/details (POST/GET or JS). Disable/enable controls per mode like legacy or simplify with clear modes.
- `Views/PSInvoice/Print.cshtml`: InvoiceNo select, `SupplyType:-` select (AcknowledgeType 1/2/3), DispatchType select, From/To date pickers, buttons "Print Single" (POST PrintSingle) and "Print Register" (POST PrintRegister).
- `Views/PSInvoice/Pending.cshtml`: Address select (Id<=19, Address), Reminder No (min 1), Last Reminder Date (disabled/hidden until reminder >1; validate < today), Signature select, Print button.
- Report partials/views: use existing site layout or bare print layout with `window.print()` button; format money `N2`/`#,##0` as in RDLC; dates as specified; static letterhead text for reminder and single invoice.

### 10.3 ViewModel classes (suggested in `Models/PSInvoiceViewModels.cs`)
```csharp
public sealed class InvoiceEntryViewModel {
    public string? LastInvoiceNo { get; set; }
    public DateTime Date { get; set; } = DateTime.Today;
    public int? FileId { get; set; }
    public int? BureauId { get; set; }
    public List<SelectListItem> Files { get; set; } = new();
    public List<SelectListItem> Bureaus { get; set; } = new();
    public decimal FdcPrice { get; set; }
    public decimal LeafletPrice { get; set; }
    public decimal PostmarkPrice { get; set; }
    public int StampsQty { get; set; }
    public int FdcQty { get; set; }
    public int LeafletQty { get; set; }
    public int FdccQty { get; set; }
    public int PostmarkQty { get; set; }
    public decimal TotalAmount { get; set; }
    public string? Remarks { get; set; }
    public int StampBalance { get; set; }
    public int FdcBalance { get; set; }
    public int LeafletBalance { get; set; }
    public int FdccBalance { get; set; }
    public int PostmarkBalance { get; set; }
}
public sealed class InvoiceCorrectionViewModel {
    public int? InvoiceId { get; set; }
    public List<SelectListItem> Invoices { get; set; } = new();
    public int FileId { get; set; }
    public string? FileNoDisplay { get; set; }
    public int? BureauId { get; set; }
    public List<SelectListItem> Bureaus { get; set; } = new();
    public DateTime IssueDate { get; set; }
    public DateTime SupplyDate { get; set; }
    public decimal FdcPrice { get; set; }
    public decimal LeafletPrice { get; set; }
    public decimal PostmarkPrice { get; set; }
    public int StampsQty { get; set; }
    public int FdcQty { get; set; }
    public int LeafletQty { get; set; }
    public int FdccQty { get; set; }
    public int PostmarkQty { get; set; }
    public decimal TotalAmount { get; set; }
    public string? Remarks { get; set; }
    public int? DispatchTypeId { get; set; } // optional/dead
}
public sealed class InvoiceAcknowledgeViewModel {
    public int Status { get; set; } = 2; // 1 Accepted, 2 Pending
    public int? InvoiceId { get; set; }
    public List<SelectListItem> InvoiceOptions { get; set; } = new();
    public List<InvoiceAcknowledgeRow> Rows { get; set; } = new();
    public DateTime? ReceivingDate { get; set; }
    public int? PageNo { get; set; }
    public string? Remarks { get; set; }
    public bool IsAcceptedTab => Status == 1;
}
public sealed class InvoiceAcknowledgeRow {
    public int Id { get; set; } public string? FileNo { get; set; }
    public DateTime IssueDate { get; set; } public string? InvoiceNo { get; set; }
    public string? PhilitelicBuearuName { get; set; } public decimal Totalamount { get; set; }
    public string? AcknowledgeType { get; set; } public DateTime? ReceivingDate { get; set; }
    public byte? PageNoInFile { get; set; } public string? Remarks { get; set; }
}
public sealed class InvoicePrintViewModel {
    public int? InvoiceId { get; set; }
    public int? AcknowledgeTypeId { get; set; }
    public int? DispatchTypeId { get; set; }
    public DateTime FromDate { get; set; } public DateTime ToDate { get; set; }
    public List<SelectListItem> Invoices { get; set; } = new();
    public List<SelectListItem> AcknowledgeTypes { get; set; } = new();
    public List<SelectListItem> DispatchTypes { get; set; } = new();
}
public sealed class PendingInvoicePrintViewModel {
    public int? AddressId { get; set; }
    public int? SignatureId { get; set; }
    public int ReminderNo { get; set; } = 1;
    public DateTime? LastReminderDate { get; set; }
    public List<SelectListItem> Addresses { get; set; } = new();   // Id <= 19, text Address
    public List<SelectListItem> Signatures { get; set; } = new();  // text trimmed SignatureAuthority
}
```
Add report row models or reuse `DataTable`/`ReportDocument` per existing project style.

### 10.4 Implementation checklist / acceptance tests
- [ ] `Entry`: FileNo list only files with `CommStamp` and `FileType IN (1,2,3,4)`, ordered Id desc; bureau list all `PhilitelicBuearu`, display Address, value Id.
- [ ] `Entry`: selecting file fills `StockPrice` FDC/Leaflet/Postmark prices and stock balances (add SupplyType 1/3, subtract 2/4; fallback StockPhilQuantity using StampFCQty/FDCQty/LeafletQty/PostMarkQty if no PS rows).
- [ ] `Entry`: total formula matches `FDCQty*FDCPrice + LeafletQty*LeafletPrice + PostmarkQty*PostmarkPrice`; changing Stamps/FDCC does not change total; server recomputes.
- [ ] `Entry`: Save creates exactly one row in `InvoiceRegister` (`SupplyType=4`, bureau Id, date, total, remarks nullable), one row in `PhilatelicSupply` (`Address` bureau Id, `FileNo`, `SupplyType=4`, `Supply_Date`, all 5 quantities, `Remark` remark, `InvoiceNo = new InvoiceRegister.Id`), one row `PendingInvoice` (`InvoiceRegisterId`, `AcknowledgeStatus=2`, `Remarks` remark; date/page NULL); invoice number `Ps.NNN/<current year>` next after max; all in one transaction; failure rolls back all.
- [ ] `Entry`: success message text `"Invoice Ps.NNN/YYYY Saved Successfully!"`, form reset, Last Invoice No updated; validation messages / server-side invalid cases.
- [ ] `Correction`: selecting invoice loads bureau, prices from StockPrice, quantities, supply date, total, remarks; save updates all `PhilatelicSupply` rows where `InvoiceNo = InvoiceRegister.Id` (Address, date, 5 quantities, Remark) and `InvoiceRegister` (bureau, IssueDate, Totalamount, Remarks); no change to InvoiceNo/FileNo/SupplyType; transaction and row-count checks.
- [ ] `Acknowledge`: Pending tab (status 2) lists only pending invoices; Accepted tab (status 1) lists only accepted; combo options match tab; selecting grid row loads ReceivingDate/PageNo/Remarks and enables Update; Save marks PendingInvoice status 1 with date/page/remarks; Update transitions per approved rule; messages match; grid refresh consistent.
- [ ] `Print Single`: requires Invoice + DispatchType; output uses selected invoice; prices/quantities from StockPrice/PhilatelicSupply; dispatch type shown correctly (fix legacy "ID" bug); amount in words.
- [ ] `Print Register`: requires AcknowledgeType (1/2/3=All); output columns and status filter match; From/To shown (decide whether to also filter dates).
- [ ] `Pending`: Address restricted Id<=19; ReminderNo >=1; Last Reminder Date required and < today only for reminder >1; signature trimmed; query pending invoices for bureau; single vs plural paragraph selected by row count (1 vs >1); second reminder includes chosen last reminder date `dd-MM-yyyy`; grand total; PMG copy-to mapping per bureau ID; no rows message.
- [ ] All POST actions validate anti-forgery token and permission; all SQL parameterized; no raw SQL errors shown; transactions used where multiple writes.

---

*End of invoice module spec. All source code was read-only; no source or database changes were made.*
