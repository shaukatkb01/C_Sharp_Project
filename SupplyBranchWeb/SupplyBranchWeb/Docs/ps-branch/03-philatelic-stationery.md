# 03 — Philatelic Supply & Stationery (PS Branch)

Implementation spec for converting the WinForms **Philatelic Supply** group to ASP.NET Core MVC (.NET 10, ADO.NET `DBHelper`, cookie auth, existing permissions, target DB `SupplyDB`).

| WinForms form | File | NavCatalog entry (already wired) |
|---|---|---|
| Stamp Phil Supply | `PhilatelicSupply.cs` + `.Designer.cs` | `PSPhilatelic` / `Supply` — "Stamp Phil Supply" |
| Change Phil Supply | `PhilatelicSupplyDetail.cs` + `.Designer.cs` | `PSPhilatelic` / `SupplyDetail` — "Change Phil Supply" |
| Add Stationery Items | `AddStationeryItems.cs` + `.Designer.cs` | `PSPhilatelic` / `StationeryItems` — "Add Stationery Items" |
| Stationery Issue | `StationeryTransactionscs.cs` + `.Designer.cs` | `PSPhilatelic` / `StationeryIssue` — "Stationery Issue" |

- Module code for all four: **`POSTALSTAMP`** (`Services/NavCatalog.cs` lines 97–100, same code as `PostalStampController`).
- Helper used by forms 1 & 2: `StockManager.cs`.
- Reports: `Report/rptPhildetail.rdlc`, `Report/rptStationery.rdlc` via `frmReportView.LoadReport`.
- Source schema was verified live on `(localdb)\MSSQLLocalDB` databases `PSDB` and `SupplyDB` (read-only queries).

---

## 0. Shared context

### 0.1 Navigation in WinForms

`Main.cs` → sidebar button **"Philatelic Supply"** (`btn_PhiletalicSupply_Click`, lines 618–638) opens four forms as tabs inside the main `TabControl`:

| Tab caption | Form |
|---|---|
| `[+] Stamp Phil Supply` | `PhilatelicSupply` |
| `[🖨] Change Phil Supply` | `PhilatelicSupplyDetail` |
| `[🖨] Add Stationery Items` | `AddStationeryItems` |
| `[🖨] Stationery Issue` | `StationeryTransactionscs` |

Each form is long-lived inside its tab (Load fires once when the tab group is opened). There is no modal dialog and no cross-form event; the forms only communicate through the database (`Stationery Issue` re-reads the item list on combo click so newly added items appear).

### 0.2 Shared helpers

#### `StockManager.CalculateAndDisplayStock(int fileId, TextBox txtStamp, TextBox txtFdc, TextBox txtLeaf, TextBox txtFdcc, TextBox txtPost)`

Used by **Stamp Phil Supply** (on `com_FileNo` change) and **Change Phil Supply** (on `com_FileNo` change). It computes a derived stock position and writes it to five read-only text boxes. It does **not** read `SupplyType` from the `SupplyType` table; it uses numeric `PhilatelicSupply.SupplyType` codes.

Query 1 (verbatim):

```sql
SELECT StampsQty, FDCQty, LeafletQty, FDCCQty, PostmarkQty, SupplyType 
FROM PhilatelicSupply 
WHERE FileNo = @fid AND SupplyType IN (1, 2, 3, 4)
```

Logic per row (`@fid` = selected `FileIndex.Id`):

| `SupplyType` | Meaning (legacy) | Effect |
|---|---|---|
| 1 | Issued-receive | **add** all five quantities |
| 2 | Issued-Supply | **subtract** all five quantities |
| 3 | Receive | **add** all five quantities |
| 4 | Supply | **subtract** all five quantities |

NULL quantities count as 0.

Fallback query — **only if query 1 returned zero rows** for the file (i.e. `hasData == false`):

```sql
SELECT StampFCQty, FDCQty, LeafletQty, PostmarkQty 
FROM StockPhilQuantity 
WHERE FileNo = @fid
```

In the fallback every row is **added** (treated as opening balance) and mapped as:

| Output box | Query 1 source | Query 2 (fallback) source |
|---|---|---|
| `txtStamp` (`text_Stamp_B`) | `StampsQty` | `StampFCQty` |
| `txtFdc` (`text_FDC_B`) | `FDCQty` | `FDCQty` |
| `txtLeaf` (`text_Leaflet_B`) | `LeafletQty` | `LeafletQty` |
| `txtFdcc` (`text_FDCC_B`) | `FDCCQty` | *(no column — stays 0)* |
| `txtPost` (`text_PM_B`) | `PostmarkQty` | `PostmarkQty` |

Output is `int.ToString()` for each box (so "0" when nothing found). Any exception → `MessageBox.Show("Stock Error: " + ex.Message)`.

> **Quirks to preserve (documented deviations if changed):**
> 1. The fallback uses `StampFCQty` (which in `StockPhilQuantity` is actually "FDC cancelled") as the **Stamp** balance. This is legacy behaviour — keep it for data parity.
> 2. The fallback only runs when `PhilatelicSupply` has **no** rows for the file. If any rows exist, `StockPhilQuantity` opening quantities are ignored.
> 3. `StockPhilQuantity` is only read, never written by these forms. Stock is **not** materialised anywhere; balances are always computed on the fly.

#### `ValidationHelper.IsFormValid(Control parent)` (only used by Stamp Phil Supply)

Recursively walks `parent.Controls`:
- skips any control whose `Tag == "Skip"`;
- `TextBox` with null/whitespace text → `MessageBox.Show("Please fill the " + c.Name.Replace("txt_", "") + " field.")`; focus; return false;
- `ComboBox` with `SelectedIndex == -1` → `MessageBox.Show("Please select an option in " + c.Name.Replace("com_", ""))`; focus; return false;
- recurses into children (GroupBox/Panel).

Practical effect on `PhilatelicSupply`: required = `com_Address`, `com_ST`, `com_FileNo`; the five read-only balance text boxes (`text_Stamp_B`, `text_FDC_B`, `text_Leaflet_B`, `text_FDCC_B`, `text_PM_B`) are also `TextBox`es and must be non-empty (they are filled by `StockManager` as soon as a file is chosen, so they contain at least "0"); `text_remark` is optional because `Tag = "Skip"`. Example messages: `Please select an option in Address`, `Please select an option in ST`, `Please select an option in FileNo`, `Please fill the Stamp_B field.` (the last only if the balance boxes are empty). Numbers and dates are never validated (NumericUpDown always has a value).

#### `ClearForm.ClearAllControls(Control parent)` (used by Stamp Phil Supply and Change Phil Supply)

Recursively: clears every `TextBox` (including read-only balance boxes), sets every `ComboBox.SelectedIndex = -1`, every `NumericUpDown.Value = 0`, every `CheckBox.Checked = false`, every `DateTimePicker.Value = DateTime.Now`. Does not touch grids or labels.

#### `ThemeManager.ApplyTheme(this)`

Cosmetic only. Ignore in MVC (use the web layout).

### 0.3 CRITICAL: legacy `SupplyType` lookup vs `SupplyDB.SupplyType`

The WinForms forms read the lookup table `SupplyType` with columns `ID, SupplyType` and rely on legacy meanings:

Source `PSDB.dbo.SupplyType` (verified):

| ID | SupplyType | Remark |
|---|---|---|
| 1 | Issued-receive | NULL |
| 2 | Issued-Supply | *this values change* |
| 3 | Receive | NULL |
| 4 | Supply | NULL |

Target `SupplyDB.dbo.SupplyType` (verified live) is a **different table that belongs to the Supply Branch module**:

| SupplyTypeID | SupplyTypeCode | SupplyTypeName | IsActive |
|---|---|---|---|
| 1 | PHL | Philatelic | 1 |
| 2 | SPS | Service | 1 |
| 3 | PPS | Public Postage Stamps | 1 |
| 4 | ST | Stationery | 1 |
| 5 | COM | Commemorative Stamps | 1 |
| 1003 | PPS&ST | Public Postage Stamps & Stationery | 1 |

Consequences if the WinForms SQL is ported unchanged:
1. `SELECT ID, SupplyType FROM SupplyType ...` → **"Invalid column name 'ID'"** (columns are `SupplyTypeID`, `SupplyTypeName`). `com_ST` fails to load and `Change Phil Supply`'s grid query (`LEFT JOIN SupplyType S ON P.SupplyType = S.ID`) fails completely.
2. Even after renaming columns, the labels would be wrong (3 → "Public Postage Stamps" instead of "Receive"; 4 → "Stationery" instead of "Supply"). Numeric IDs 3 and 4 happen to coincide, so writes would store the same numbers, but the UI text and any join are wrong.

**Decision:** never join or select from `SupplyDB.dbo.SupplyType` for these forms. Define the legacy lookup in code, mirroring the existing `Helpers/PostalStampLegacy.cs` pattern (which already does the same for `Status`/`FileType`):

```csharp
public sealed record SupplyTypeOption(int Id, string Name);

public static readonly IReadOnlyList<SupplyTypeOption> SupplyTypes = new[]
{
    new SupplyTypeOption(1, "Issued-receive"),
    new SupplyTypeOption(2, "Issued-Supply"),
    new SupplyTypeOption(3, "Receive"),
    new SupplyTypeOption(4, "Supply")
};

// SQL expression: pass the column name, e.g. string.Format(PostalStampLegacy.SupplyTypeSql, "P.SupplyType")
public const string SupplyTypeSql =
    "CASE {0} WHEN 1 THEN 'Issued-receive' WHEN 2 THEN 'Issued-Supply' WHEN 3 THEN 'Receive' WHEN 4 THEN 'Supply' ELSE CONVERT(varchar(20), {0}) END";

public static string SupplyTypeName(int? type) =>
    SupplyTypes.FirstOrDefault(t => t.Id == type)?.Name ?? (type?.ToString() ?? string.Empty);

public static IReadOnlyList<SupplyTypeOption> SupplyTypeChoices(params int[] ids) =>
    ids.Select(id => SupplyTypes.First(t => t.Id == id)).ToList();
```

Form-specific lookup restrictions (preserve exactly):

| Form / control | Choices |
|---|---|
| Stamp Phil Supply `com_ST` | IDs **3, 4** → "Receive", "Supply" |
| Change Phil Supply `com_ST` | IDs **1, 2, 3, 4** ordered by legacy `SupplyType` name ASC → "Issued-receive", "Issued-Supply", "Receive", "Supply" |
| Stationery Issue `cmb_ST` | IDs **3, 4** → "Receive", "Supply" |

Existing target data uses the legacy codes: `PhilatelicSupply.SupplyType` counts 1:124, 2:118, 3:2, 4:4; `StationeryTransactions.SupplyTypeId` counts 3:3, 4:1.

### 0.4 Target infrastructure to reuse

- `Helpers/DBHelper.cs` — `ExecuteQuery` (DataTable), `ExecuteNonQuery`, `ExecuteScalar`, `ExecuteTransaction`; registered scoped in `Program.cs`. Register the new DAL next to `PostalStampDAL`: `builder.Services.AddScoped<PSPhilatelicDAL>();`.
- `Controllers/BaseController.cs` — `Can(moduleCode)` / `AccessDenied()`. Pattern: `if (!Can(ModuleCode)) return AccessDenied();` in every GET and POST.
- `Views/Shared/_Layout.cshtml` renders `TempData["Success"]`, `TempData["Warning"]`, `TempData["Error"]` as toasts. Use these instead of `MessageBox`.
- POST actions: `[HttpPost]`, `[ValidateAntiForgeryToken]`, PRG redirect (see `StockController` for the house style).
- No RDLC/ReportViewer package exists in `SupplyBranchWeb.csproj` (only `Microsoft.Data.SqlClient`); reports are HTML print views in the existing app. See §5.4.

---

## 1. Stamp Phil Supply — `PhilatelicSupply.cs`

### 1.1 Purpose and navigation

Create a new **Philatelic Supply** record for a commemorative-stamp file: which philatelic bureau supplied the file, the supply type (only *Receive* or *Supply*), the supply date, quantities of Stamps / FDC / Leaflet / FDC(Cancelled) / Postmark, an optional remark. While entering, the user sees the current derived stock balance for the selected file (five read-only boxes). Reached via sidebar **Philatelic Supply → tab "[+] Stamp Phil Supply"** (or `NavCatalog` item `PSPhilatelic/Supply`).

### 1.2 UI fields

Title label: **"Philatelic Supply "** (Segoe UI 20.25 bold, blue).

| Control | Label / caption | Type | Default | Data source / rules |
|---|---|---|---|---|
| `com_FileNo` | `Select File:-` | ComboBox, `DropDownList` | `SelectedIndex = -1` | `SELECT fi.Id, fi.FileNo FROM FileIndex fi INNER JOIN CommStamp cs ON fi.Id = cs.FileNo ORDER BY fi.Id DESC` — Display `FileNo`, Value `Id`. Enabled. Tab index 0. |
| `com_ST` | `SupplyType:-` | ComboBox, `DropDownList` | `SelectedIndex = -1` | `SELECT ID, SupplyType FROM SupplyType WHERE ID IN (3,4)` → **in SupplyDB use legacy lookup "Receive"(3), "Supply"(4)**. Display name, Value ID. Tab 1. |
| `date_Supply` | `Date-` | DateTimePicker, short format | Designer value `2026-01-01` (no code sets today at startup; `ClearAllControls` sets `DateTime.Now` after a successful save) | Free date, never validated. Tab 2. In web default to today. |
| `com_Address` | `Address:-` | ComboBox, `DropDownList` | `SelectedIndex = -1` | `SELECT Id,Address FROM PhilitelicBuearu ORDER BY Id ASC` — Display **`Address`** (full bureau address), Value `Id`. (`PhilitelicBuearuName` is *not* used on this form.) Tab 3. `SelectedIndexChanged` is wired to `com_IssueNo_SelectedIndexChanged`, which is **dead code** (opens a connection and builds, but never executes, a query selecting `... FROM PhilatelicSupply WHERE FileNo=@fid AND FileType IN(1,3)` — `FileType` doesn't even exist there). |
| `num_Stamp` | `Stamp:-` | NumericUpDown, min 0, max 100000, 0 decimals | 0 | Tab 4. |
| `num_FDC` | `FDC:-` | NumericUpDown, 0..100000 | 0 | Tab 5. |
| `num_Leaflet` | `Leaflet:-` | NumericUpDown, 0..100000 | 0 | Tab 6. |
| `num_FDCC` | `FDC(Caned):-` | NumericUpDown, 0..100000 | 0 | Tab 7. (Caption spelled "Caned" in the designer; the balance box uses "FDC(Cancelled):-".) |
| `num_PM` | `Postmark:-` | NumericUpDown, 0..100000 | 0 | Tab 8. |
| `text_remark` | `Remark:-` | TextBox, multiline, 540×120, **`Tag = "Skip"`** (optional), no MaxLength | empty | Tab 9. DB limit 500 chars (`nvarchar(500)`). |
| `button1` | `Save` | Button | — | Tab 10. |
| `text_Stamp_B` | `Stamp:-` (inside GroupBox `Balance`) | TextBox, `ReadOnly` | empty | Filled by `StockManager` on file change. |
| `text_FDC_B` | `FDC:-` (Balance) | TextBox, `ReadOnly` | empty | 〃 |
| `text_Leaflet_B` | `Leaflet-` (Balance) | TextBox, `ReadOnly` | empty | 〃 |
| `text_FDCC_B` | `FDC(Cancelled):-` (Balance) | TextBox, `ReadOnly` | empty | 〃 |
| `text_PM_B` | `Postmark:-` (Balance) | TextBox, `ReadOnly` | empty | 〃 |

No grid on this form. No print button on this form.

### 1.3 Workflow / events

**Load (`PhilatelicSupply_Load`)**
1. `ThemeManager.ApplyTheme(this)`.
2. Open one `SqlConnection(Db.ConString)`, two try/catch blocks (each catch → `MessageBox.Show(ex.Message)`):
   - `com_Address` ← `SELECT Id,Address FROM PhilitelicBuearu ORDER BY Id ASC` (Display `Address`, Value `Id`), then `SelectedIndex = -1`.
   - `com_ST` ← `SELECT ID, SupplyType FROM SupplyType WHERE ID IN (3,4)` (Display `SupplyType`, Value `ID`), then `SelectedIndex = -1`.
   - `com_FileNo` ← `SELECT fi.Id, fi.FileNo FROM FileIndex fi INNER JOIN CommStamp cs ON fi.Id = cs.FileNo ORDER BY fi.Id DESC` (Display `FileNo`, Value `Id`), then `SelectedIndex = -1`. (A commented-out `WHERE EXISTS (SELECT 1 FROM PhilatelicSupply SP WHERE SP.FileNo = fi.Id)` was intentionally disabled — files that already have supply rows **are** listed, so multiple rows per file can be added.)

Form is not cleared on load (already default).

**`com_FileNo` selection change (`com_FileNo_SelectedIndexChanged`)**
- If `SelectedValue` is an `int` (note: WinForms data binding yields `int`, not `long`/`byte`): call `StockManager.CalculateAndDisplayStock(id, text_Stamp_B, text_FDC_B, text_Leaflet_B, text_FDCC_B, text_PM_B)` (see §0.2). In MVC: `GET /PSPhilatelic/FileBalance?fileId=` JSON.

**Save (`button1_Click`)**
1. `if (!ValidationHelper.IsFormValid(this)) return;` (see §0.2).
2. Verbatim SQL, no transaction, no generated number, no timestamps, no status column:

```sql
INSERT INTO PhilatelicSupply
(Address, FileNo, SupplyType, Supply_Date, StampsQty, FDCQty, LeafletQty, FDCCQty, PostmarkQty, Remark)
VALUES(@ad, @fn,@st,@sd,@sq,@fq,@lq,@fcq,@pm,@remark)
```

| Parameter | Source |
|---|---|
| `@ad` | `com_Address.SelectedValue` (bureau `Id`) |
| `@fn` | `com_FileNo.SelectedValue` (`FileIndex.Id`) |
| `@st` | `com_ST.SelectedValue` (3 or 4) |
| `@sd` | `date_Supply.Value.Date` |
| `@sq` | `num_Stamp.Value` |
| `@fq` | `num_FDC.Value` |
| `@lq` | `num_Leaflet.Value` |
| `@fcq` | `num_FDCC.Value` |
| `@pm` | `num_PM.Value` |
| `@remark` | `text_remark.Text`, or `DBNull.Value` when null/whitespace (not trimmed) |

3. `Id` (identity) and `InvoiceNo` (nullable) are not supplied → `Id` auto-generated, `InvoiceNo` stays `NULL`.
4. If `ExecuteNonQuery() > 0`: `MessageBox.Show("Record saved successfully")`, then `ClearForm.ClearAllControls(this)` (all combos → no selection, all text boxes incl. balances cleared, numerics → 0, `date_Supply` → `DateTime.Now`). No grid refresh needed.
5. Any exception → `MessageBox.Show(ex.Message)`.

Note: quantities > 32767 pass the NumericUpDown max (100000) but fail in SQL Server (`smallint` overflow, error 220, "Arithmetic overflow error for data type smallint") and the raw SQL message is shown. In MVC validate 0..32767 per quantity and remark ≤ 500 chars.

### 1.4 Validations and messages

| Condition | Message | Title |
|---|---|---|
| Any TextBox (not tagged Skip) empty, incl. read-only balance boxes | `Please fill the {Name without "txt_"} field.` | (none) |
| Any ComboBox with `SelectedIndex == -1` | `Please select an option in {Name without "com_"}` e.g. `... in Address`, `... in ST`, `... in FileNo` | (none) |
| Save succeeded | `Record saved successfully` | (none) |
| Any exception (incl. SQL errors) | `ex.Message` (raw) | (none) |
| Stock calculation error | `Stock Error: {ex.Message}` | (none) |
| Combo load error | `ex.Message` | (none) |

No numeric, date, duplicate or business-rule validation exists (duplicate supply rows for the same file/date/type are allowed).

### 1.5 Grid columns / search / filters

None. The only "filter" is the `com_FileNo` list (all `FileIndex` rows joined to `CommStamp`).

### 1.6 Reports

None on this form.

### 1.7 Tables / columns touched

| Table | Access | Columns |
|---|---|---|
| `PhilitelicBuearu` | read | `Id`, `Address` |
| `FileIndex` + `CommStamp` | read | `FileIndex.Id`, `FileIndex.FileNo`, `CommStamp.FileNo` |
| `SupplyType` | **legacy lookup only — do not query SupplyDB.SupplyType** | legacy IDs 3, 4 |
| `PhilatelicSupply` | read (balance) + **INSERT** | insert: `Address, FileNo, SupplyType, Supply_Date, StampsQty, FDCQty, LeafletQty, FDCCQty, PostmarkQty, Remark`; identity **`Id` ignored**; `InvoiceNo` left NULL |
| `StockPhilQuantity` | read (fallback balance) | `FileNo`, `StampFCQty`, `FDCQty`, `LeafletQty`, `PostmarkQty` |

Mismatch: only `SupplyType` (§0.3). All column names/types of the other tables match between PSDB and SupplyDB (`SupplyDB` columns were verified: `PhilatelicSupply` has `Id int identity, Address tinyint, FileNo int, InvoiceNo int NULL, SupplyType tinyint, Supply_Date date, StampsQty/FDCQty/LeafletQty/FDCCQty/PostmarkQty smallint, Remark nvarchar(500) NULL`). FK in SupplyDB: `PhilatelicSupply.FileNo → FileIndex.Id` only.

### 1.8 Suggested MVC

- **Route:** `GET /PSPhilatelic/Supply`, `POST /PSPhilatelic/Supply`.
- **Controller:** `PSPhilatelicController` (`sealed`, `: BaseController`), `ModuleCode = "POSTALSTAMP"`, injected `PSPhilatelicDAL`.
- **DAL (`DataAccess/PSPhilatelicDAL.cs`):**
  - `DataTable GetBureauAddresses()` → `SELECT Id, Address FROM PhilitelicBuearu ORDER BY Id ASC`
  - `DataTable GetCommFiles()` → `SELECT fi.Id, fi.FileNo FROM FileIndex fi INNER JOIN CommStamp cs ON fi.Id = cs.FileNo ORDER BY fi.Id DESC`
  - `PhilatelicBalance GetPhilatelicBalance(int fileId)` (StockManager port, uses `GetBureauAddresses`-independent queries of §0.2)
  - `int InsertPhilatelicSupply(byte addressId, int fileNo, byte supplyType, DateTime supplyDate, short stampsQty, short fdcQty, short leafletQty, short fdccQty, short postmarkQty, string? remark)` with `SqlDbType.TinyInt/SmallInt/Date/NVarChar(500)`.
- **ViewModel `PSPhilatelicSupplyViewModel`:**
  `int? AddressId`, `int? FileNo`, `int? SupplyType`, `DateTime SupplyDate` (default `DateTime.Today`), `short StampsQty`, `short FDCQty`, `short LeafletQty`, `short FDCCQty`, `short PostmarkQty` (0..32767; 0..100000 accepted range in legacy UI), `string? Remark` (`maxlength=500`), `List<SelectListItem> Addresses`, `List<SelectListItem> SupplyTypes` (legacy 3,4), `List<SelectListItem> Files`, plus read-only `PhilatelicBalance? Balance` (for re-display).
- **View `Views/PSPhilatelic/Supply.cshtml`** (layout `_Layout`): two-column form — left: File select, SupplyType, Date, Address, five quantity inputs, Remark, Save; right: "Balance" card with five readonly inputs (`Stamp`, `FDC`, `Leaflet`, `FDC (Cancelled)`, `Postmark`). Client JS: on File change `fetch('@Url.Action("FileBalance")?fileId=' + id)` → fill balance boxes; if no file, blank them.
- **POST:** validate Address/File/SupplyType present and in allowed lists (SupplyType ∈ {3,4}); SupplyDate required; quantities 0..32767; Remark ≤ 500. On success `TempData["Success"] = "Record saved successfully"`, redirect to `Supply` (form resets, date = today). On failure redisplay with `ModelState` error or `TempData["Error"]`.

---

## 2. Change Phil Supply — `PhilatelicSupplyDetail.cs`

### 2.1 Purpose and navigation

Search/correct existing `PhilatelicSupply` rows for one file and print the "Stock Position of <file subject>" statement. The user picks a file → grid lists every `PhilatelicSupply` row for that file and the balance boxes show the derived stock position → clicking a grid row enables and fills the edit panel → Save updates that row (`UPDATE ... WHERE Id = @id`). Reached via **Philatelic Supply → tab "[🖨] Change Phil Supply"** (`PSPhilatelic/SupplyDetail`).

Title label: **"Correction in Philatelic Supply"**.

### 2.2 UI fields

| Control | Label / caption | Type | Default | Data source / enabled rules |
|---|---|---|---|---|
| `com_FileNo` | `Select File:-` | ComboBox `DropDownList` | `SelectedIndex = -1` | `SELECT FI.Id, FI.FileNo AS IndexFileNo, CS.FileNo AS StampFileNo FROM FileIndex FI INNER JOIN CommStamp CS ON CS.FileNo=FI.Id ORDER BY Id DESC` — Display `IndexFileNo`, Value `Id`. **Always enabled.** |
| `groupBox1` "Balance": `text_Stamp_B` (`Stamp:-`), `text_FDC_B` (`FDC:-`), `text_Leaflet_B` (`Leaflet-`), `text_FDCC_B` (`FDC(Cancelled):-`), `text_PM_B` (`Postmark:-`) | read-only | empty | Filled by `StockManager` on file change. Not tagged, never disabled. |
| `com_Address` | `Address:-` | ComboBox `DropDownList` | no selection | `SELECT Id, Address FROM PhilitelicBuearu ORDER BY Id ASC` — Display `Address`, Value `Id`. **`Tag="PhilControll"` → disabled until a grid row is clicked.** |
| `com_ST` | `SupplyType:-` | ComboBox `DropDownList` | **no `SelectedIndex = -1` applied on load** (bound to first row, but disabled so invisible until edit) | `SELECT ID, SupplyType FROM SupplyType ORDER BY SupplyType ASC` → **SupplyDB: legacy lookup, all four (1..4) sorted by name**. `Tag="PhilControll"`. |
| `date_Supply` | `Date-` | DateTimePicker short | Designer `2026-01-01`. **Not filled when a grid row is clicked (legacy bug)** | `Tag="PhilControll"` → disabled until row click. |
| `num_Stamp` | `Stamp:-` | NumericUpDown 0..100000 | 0 | `Tag="PhilControll"` |
| `num_FDC` | `FDC:-` | NumericUpDown 0..100000 | 0 | `Tag="PhilControll"` |
| `num_Leaflet` | `Leaflet:-` | NumericUpDown 0..100000 | 0 | `Tag="PhilControll"` |
| `num_FDCC` | `FDC(Caned):-` | NumericUpDown 0..100000 | 0 | `Tag="PhilControll"` |
| `num_PM` | `Postmark:-` | NumericUpDown 0..100000 | 0 | `Tag="PhilControll"` |
| `text_remark` | `Remark:-` | TextBox multiline, Placeholder `Insert Remark if any`, `Tag="PhilControll"` | empty | DB limit 500 chars |
| `button1` | `Save` | Button, `Tag="PhilControll"` (disabled until row click) | — | performs UPDATE |
| `cmb_Print` | `Print` | Button, `Tag=""`, always enabled | — | prints `rptPhildetail.rdlc` |
| `lbl_SelectedID` | *(hidden label, `Visible=false`)* | Label | empty | Holds `PhilatelicSupply.Id` of the clicked row (`"0"` if null) |
| `dataGridView1` | — | DataGridView, `EditMode = EditProgrammatically`, read-only display, Fill columns, autosize rows; located at `(-320, 462)` / width 1374 (legacy offset glitch, cosmetic) | no rows at load | Query on file change, see §2.3 |

`SetControlsByTag(this, "PhilControll", status)` recursively sets `Enabled = status` for every control whose `Tag == "PhilControll"` (all controls listed above). On Load it is called with `false`; on grid row click with `true`.

### 2.3 Workflow / events

**Load (`PhilatelicSupplyDetail_Load`)**
1. `ThemeManager.ApplyTheme(this)`; `SetControlsByTag(this, "PhilControll", false)` (edit panel disabled, Print enabled, File combo enabled).
2. Load `com_FileNo` (query above, `SelectedIndex = -1`), `com_Address` (query above, `SelectedIndex = -1`), `com_ST` (legacy all 4, ordered by name; **no** `-1`). Any exception → `MessageBox.Show(ex.Message)`.
3. Grid is empty until a file is selected. Values typed in the form are not cleared after render.

**`com_FileNo` selection change (`com_FileNo_SelectedIndexChanged`)** — only if `SelectedValue is int id`:
1. `StockManager.CalculateAndDisplayStock(id, text_Stamp_B, text_FDC_B, text_Leaflet_B, text_FDCC_B, text_PM_B)`.
2. Grid query (verbatim; the `--` comments were in the source):

```sql
SELECT 
    F.FileNo AS [FileNumber],
    F.FileSubject AS [FileSubject],
    A.PhilitelicBuearuName AS [BureauName],
    S.SupplyType AS [Type],
    P.Id,
    P.Address,
    P.SupplyType AS [ST_ID],
    P.Supply_Date,
    P.StampsQty,
    P.FDCQty,
    P.LeafletQty,
    P.FDCCQty,
    P.PostmarkQty,
    P.Remark
 FROM PhilatelicSupply P
 LEFT JOIN FileIndex F ON P.FileNo = F.Id
 LEFT JOIN PhilitelicBuearu A ON P.Address = A.Id
 LEFT JOIN SupplyType S ON P.SupplyType = S.ID
 WHERE P.FileNo = @fn
```

   `@fn` = selected `FileIndex.Id`. No `ORDER BY` (rows come in natural/Id order). No filter on `SupplyType`, `FileType` or `InvoiceNo` — all rows for the file are listed, including rows created by Invoice Entry / Distribution List.

   **SupplyDB rewrite (required because `SupplyType` differs and the join is impossible):**

```sql
SELECT 
    F.FileNo AS [FileNumber],
    F.FileSubject AS [FileSubject],
    A.PhilitelicBuearuName AS [BureauName],
    CASE P.SupplyType WHEN 1 THEN 'Issued-receive' WHEN 2 THEN 'Issued-Supply'
                      WHEN 3 THEN 'Receive' WHEN 4 THEN 'Supply'
                      ELSE CONVERT(varchar(20), P.SupplyType) END AS [Type],
    P.Id,
    P.Address,
    P.SupplyType AS [ST_ID],
    P.Supply_Date,
    P.StampsQty,
    P.FDCQty,
    P.LeafletQty,
    P.FDCCQty,
    P.PostmarkQty,
    P.Remark
FROM PhilatelicSupply P
LEFT JOIN FileIndex F ON P.FileNo = F.Id
LEFT JOIN PhilitelicBuearu A ON P.Address = A.Id
WHERE P.FileNo = @fn
ORDER BY P.Id;
```

3. `dataGridView1.DataSource = dt; FormatGrid();`
4. Exception → `MessageBox.Show(ex.Message)`.

**`FormatGrid()`**: hides `Id`, `FileSubject`, `Address`, `ST_ID`; `BureauName` header → `"BureauAddress"`; `Type` header → `"Supply Type"`; `Supply_Date` cell format `dd-MM-yyyy`; `AutoSizeRowsMode = AllCells`, `AutoSizeColumnsMode = Fill`. (`if (cols.Contains("BureauAddress")) cols["BureauAddress"].Width = 1500;` is a harmless no-op.)

**Grid row click** — Designer wires `dataGridView1.CellContentClick += dataGridView1_CellClick` (the method is named `_CellClick`; Designer also wires `AllowUserToAddRowsChanged` to `com_FileNo_SelectedIndexChanged`, harmless). Handler:
1. `SetControlsByTag(this, "PhilControll", true)` — enable edit panel (also when the user clicks the header, because this happens before the row-index check).
2. Reset all five numerics to 0.
3. If `RowIndex >= 0`, from the clicked row:
   - `num_Stamp/num_FDC/num_Leaflet/num_FDCC/num_PM` ← `StampsQty/FDCQty/LeafletQty/FDCCQty/PostmarkQty` (`DBNull` → 0);
   - `com_Address.SelectedValue` ← `Address` (bureau Id);
   - `com_ST.SelectedValue` ← `ST_ID` (legacy code 1..4);
   - `text_remark.Text` ← `Remark` (null → "");
   - `lbl_SelectedID.Text` ← `Id` (null → "0").
4. **`date_Supply` is not assigned from the row.** It keeps its previous value (normally the designer default `2026-01-01`), so saving overwrites `Supply_Date` unless the user manually changes the date. Reproduce as a bug fix in MVC: populate the date from `Supply_Date` (documented deviation; see §2.6 acceptance notes).

**Save (`button1_Click`)** — no validation of any kind:

```sql
UPDATE PhilatelicSupply
SET Address = @address,
    SupplyType = @stype,
    Supply_Date = @sdate,
    StampsQty = @stamps,
    FDCQty = @fdc,
    LeafletQty = @leaflet,
    FDCCQty = @fdcc,
    PostmarkQty = @pm,
    Remark = @remark
WHERE Id = @id
```

| Parameter | Source |
|---|---|
| `@id` | `Convert.ToInt32(lbl_SelectedID.Text)` (empty when no row was ever clicked → `FormatException` → caught and shown) |
| `@address` | `com_Address.SelectedValue` |
| `@stype` | `com_ST.SelectedValue` |
| `@sdate` | `date_Supply.Value.Date` |
| `@stamps` | `num_Stamp.Value` |
| `@fdc` | `num_FDC.Value` |
| `@leaflet` | `num_Leaflet.Value` |
| `@fdcc` | `num_FDCC.Value` |
| `@pm` | `num_PM.Value` |
| `@remark` | `text_remark.Text` or `DBNull.Value` when null/whitespace (not trimmed) |

(`@sdate`, `@leaflet` etc. are matched case-insensitively by ADO.NET; the SQL text uses `@address, @stype, @sdate, @stamps, @fdc, @leaflet, @fdcc, @pm, @remark`.)

On success (no row-count check — a 0-row update still "succeeds"):
- `ClearForm.ClearAllControls(this)` → combos (incl. `com_FileNo`) deselected, all text boxes cleared (incl. balances), numerics 0, date → `DateTime.Now`; grid stays as-is; `lbl_SelectedID` keeps the old Id; the `PhilControll` controls stay **enabled**;
- `MessageBox.Show("Philatelic Supply update suecessfully", "Successfull", MessageBoxButtons.OK)`.
- No grid reload, no balance recalculation. Clicking Save again without selecting a row re-sends the previous `Id` with blank combos → SQL error.
- Exception → `MessageBox.Show(ex.Message)`.

**Print (`cmb_Print_Click`)** — see §5.2:
1. If `com_FileNo.SelectedIndex == -1 || SelectedValue == null` → `MessageBox.Show("Select File no first!")`, drop down & focus, return.
2. `SELECT FileSubject FROM FileIndex WHERE Id = @fn` (ExecuteScalar); error → `MessageBox.Show("Database Error: " + ex.Message)` and return.
3. If `dataGridView1.DataSource != null`: copy DataTable, build parameters (`prmStampBal`=`text_Stamp_B.Text`, `prmFDCBal`=`text_FDC_B.Text`, `prmLefBal`=`text_Leaflet_B.Text`, `prmFDCCBal`=`text_FDCC_B.Text`, `prmPMBal`=`text_PM_B.Text`, each `?? "0"`; `prmSubject`=`fileSubject`).
   - `dt.Rows.Count > 0` → `frmReportView.LoadReport(dt, "dtPhildetail", Path.Combine(Application.StartupPath, "Report", "rptPhildetail.rdlc"), reportParams)`; `reportForm.Show()`.
   - else → `MessageBox.Show("Grid mein koi data mojud nahi hai.")`.
4. else → `MessageBox.Show("Pehle search karein taake data grid mein aa jaye.")` (unreachable in practice because the grid gets a DataTable, even empty, as soon as a file is chosen).

### 2.4 Validations and messages

| Condition | Message | Title |
|---|---|---|
| Print without file | `Select File no first!` | (none) |
| FileSubject lookup error | `Database Error: {ex.Message}` | (none) |
| Print with 0 grid rows | `Grid mein koi data mojud nahi hai.` | (none) |
| Print with null grid source | `Pehle search karein taake data grid mein aa jaye.` | (none) |
| Update success | `Philatelic Supply update suecessfully` | `Successfull` |
| Save with no row selected | `Convert.ToInt32("")` FormatException message (`Input string was not in a correct format.`) | (none) |
| SQL/connection error | `ex.Message` | (none) |
| Grid / combo load error | `ex.Message` | (none) |
| Report viewer error | `Error: {ex.Message}` (inside `frmReportView.LoadReport`) | (none) |

The Save button performs **no** validation: empty Address/SupplyType selection, `Supply_Date`, or quantities out of `smallint` range are only caught by SQL (or, for `@address = NULL`, SQL error 515) and shown raw. In MVC validate: `Id > 0`, Address selected, SupplyType ∈ {1..4}, date valid, quantities 0..32767, Remark ≤ 500, and check `rowsAffected > 0`.

### 2.5 Grid columns / search / filters

`dataGridView1`, bound to the query in §2.3. Column order = SELECT order:

| Column (alias) | Visible | Header | Notes |
|---|---|---|---|
| `FileNumber` | yes | `FileNumber` | `FileIndex.FileNo` (e.g. `Ps.3-3/2026`) — same for all rows |
| `FileSubject` | **no** | — | hidden |
| `BureauName` | yes | `BureauAddress` | `PhilitelicBuearu.PhilitelicBuearuName` (e.g. "Manager National Philatelic Bureau, Islamabad G.P.O.") — this is the column printed as "Address" in the report |
| `Type` | yes | `Supply Type` | legacy supply type name ("Issued-receive", "Issued-Supply", "Receive", "Supply") |
| `Id` | **no** | — | `PhilatelicSupply.Id` (selected-row key) |
| `Address` | **no** | — | bureau Id, used to set `com_Address` |
| `ST_ID` | **no** | — | `PhilatelicSupply.SupplyType`, used to set `com_ST` |
| `Supply_Date` | yes | `Supply_Date` | formatted `dd-MM-yyyy` |
| `StampsQty` | yes | `StampsQty` | |
| `FDCQty` | yes | `FDCQty` | |
| `LeafletQty` | yes | `LeafletQty` | |
| `FDCCQty` | yes | `FDCCQty` | |
| `PostmarkQty` | yes | `PostmarkQty` | |
| `Remark` | yes | `Remark` | |

Filter: `P.FileNo = @fn` only (single file chosen in `com_FileNo`). No text search, no date filter, no paging.

### 2.6 Reports

`Report/rptPhildetail.rdlc`, dataset `dtPhildetail`, parameters `prmStampBal`, `prmFDCBal`, `prmLefBal`, `prmFDCCBal`, `prmPMBal`, `prmSubject`; data source = copy of the grid DataTable. Full contract in §5.2.

### 2.7 Tables / columns touched

Read: `FileIndex` (`Id`, `FileNo`, `FileSubject`), `CommStamp` (`FileNo`), `PhilitelicBuearu` (`Id`, `Address`, `PhilitelicBuearuName`), `SupplyType` (**legacy lookup only**), `PhilatelicSupply` (all columns listed in the grid query), `StockPhilQuantity` (fallback balance). Write: `UPDATE PhilatelicSupply` on `Address, SupplyType, Supply_Date, StampsQty, FDCQty, LeafletQty, FDCCQty, PostmarkQty, Remark WHERE Id = @id`. `Id` never written; `FileNo`, `InvoiceNo` never changed by this form. No transaction needed (single statement).

### 2.8 Suggested MVC

- **Routes:** `GET /PSPhilatelic/SupplyDetail?fileId={id}`; `POST /PSPhilatelic/SupplyDetail/Update` (or `POST /PSPhilatelic/SupplyDetail` with `Id > 0`); `GET /PSPhilatelic/PrintSupplyDetail?fileId={id}`; `GET /PSPhilatelic/FileBalance?fileId={id}`.
- **GET `SupplyDetail(int? fileId)`** builds `PSPhilatelicSupplyDetailViewModel`:
  - `List<SelectListItem> Files` (from `GetCommFiles()`), `int? FileId`;
  - `List<SelectListItem> Addresses` (`GetBureauAddresses()`), `List<SelectListItem> SupplyTypes` (legacy all 4, ordered by name);
  - when `FileId.HasValue` (and file exists): `PhilatelicBalance Balance` (`GetPhilatelicBalance(fileId)`), `List<PSPhilatelicSupplyRow> Rows = GetPhilatelicSupplyRows(fileId)`.
  - Selection of a file: `<select name="fileId">` with `onchange` → `location = '@Url.Action("SupplyDetail")?fileId=' + value` (server round trip recomputes balance + rows). Simpler and more robust than AJAX; AJAX (`FileBalance` + `Rows` JSON) is optional.
- **Row click (client JS):** each `<tr>` carries `data-*` attributes (Id, AddressId, SupplyTypeId, SupplyDate `yyyy-MM-dd`, quantities, Remark). Clicking fills the edit panel inputs, sets hidden `Id`, enables the edit card, scrolls to it. Edit card is rendered disabled/empty until a row is selected (mirrors `PhilControll`). **Also fill `SupplyDate` from the row** (fixes the legacy bug).
- **POST update** binds `PSPhilatelicSupplyRow` (`Id`, `FileId`, `AddressId`, `SupplyTypeId`, `SupplyDate`, `StampsQty`, `FDCQty`, `LeafletQty`, `FDCCQty`, `PostmarkQty`, `Remark`) and:
  - validates `Id > 0` ("Please select a record from the grid."), `FileId > 0`, `AddressId > 0` & exists, `SupplyTypeId` ∈ {1,2,3,4}, `SupplyDate` not default, quantities 0..32767, `Remark?.Trim().Length <= 500`;
  - calls `int UpdatePhilatelicSupply(row)` → `UPDATE ... WHERE Id = @id` (parameters typed `Int, TinyInt, Date, SmallInt, NVarChar(500)`);
  - `rows == 0` → `TempData["Error"] = "Record no longer exists. Reload the file."`;
  - success → `TempData["Success"] = "Philatelic Supply update suecessfully"` (keep legacy text for acceptance, or correct to "updated successfully" if the client agrees — do not change silently), redirect `SupplyDetail(fileId)`.
- **Row model `PSPhilatelicSupplyRow`:** `int Id`, `int FileId`, `string FileNumber`, `string FileSubject`, `string BureauName`, `int AddressId`, `int SupplyTypeId`, `string SupplyTypeName`, `DateTime SupplyDate`, `short StampsQty`, `short FDCQty`, `short LeafletQty`, `short FDCCQty`, `short PostmarkQty`, `string? Remark`.
- **View `Views/PSPhilatelic/SupplyDetail.cshtml`:** top row: `Select File` dropdown (auto-submit GET on change) + "Balance" card (Stamp, FDC, Leaflet, FDC (Cancelled), Postmark; read-only, recomputed server-side for the chosen file) + **Print** button (link to `PrintSupplyDetail(fileId)`, `target="_blank"`, disabled until a file is chosen). Middle: edit card (Address, SupplyType, Date, five quantities, Remark, Save and Cancel) rendered disabled/empty until a grid row is clicked (the `PhilControll` behaviour). Bottom: grid table with the visible columns of §2.5; clicking a row fills the edit card from `data-*` attributes. After successful update the page reloads via GET with the same `fileId`, edit card disabled again. If file has no rows: show an empty-state row; Print shows the "no data" warning.

---

## 3. Add Stationery Items — `AddStationeryItems.cs`

### 3.1 Purpose and navigation

Master-data screen for the `StationeryItems` table: list all stationery items, add a new item (name + optional remark), or rename/update an existing item. Reached via **Philatelic Supply → tab "[🖨] Add Stationery Items"** (`PSPhilatelic/StationeryItems`). Window is a fixed dialog (`FormBorderStyle.FixedDialog`, non-maximizable) with title label **"Add Edit Stationery"**.

### 3.2 UI fields

| Control | Label / placeholder | Type | Default | Rules |
|---|---|---|---|---|
| `txt_Item` | Placeholder `Item` | TextBox (single line), no MaxLength | empty | DB `nvarchar(100)`; trimmed on save |
| `txt_Remark` | Placeholder `Remark` | TextBox multiline 593×57 | empty | DB `nvarchar(255)` nullable; trimmed on save |
| `btn_Add` | `Add` | Button | enabled | On grid row click it becomes disabled (while editing a selected item); re-enabled after Update |
| `btn_Assign` | `Update` | Button | enabled (never disabled in code) | Updates the row whose `ItemId` is in `selectedRecordId` |
| `dataGridView1` | — | DataGridView, Dock Fill, read-only | loaded on Load | Columns from `StationeryLoadgrid` (see §3.5) |

No combos, no dates, no print button, no search box.

### 3.3 Workflow / events

State: `int selectedRecordId = 0`.

**Load (`AddStationeryItems_Load`)**: `ThemeManager.ApplyTheme(this)`; `StationeryLoadgrid(dataGridView1)`:

```sql
SELECT ItemId, ItemName,Remarks
FROM StationeryItems
ORDER BY ItemId ASC
```

Headers: `ItemId` → `"ID"` (width 50), `ItemName` → `"Item Name"` (300), `Remarks` → `"Remarks"` (200). `SqlException` → `MessageBox.Show("Proble in Database!" + ex.Message, "Error", OK, Error)`.

**Add (`btn_Add_Click` → `addStationeryItems()` then `StationeryLoadgrid(dataGridView1)`)**

```sql
SELECT COUNT(*) FROM StationeryItems WHERE ItemName = @itemname
```
(`@itemname = txt_Item.Text.Trim()`)

- `count > 0` → `MessageBox.Show("Ye Item pehle se mojud hai!", "Duplicate Error", OK, Warning)`; return (no insert, but the grid is still reloaded by the click handler).
- Else:

```sql
INSERT INTO StationeryItems (ItemName, Remarks) VALUES (@itemname, @remarks)
```
  (`@itemname = txt_Item.Text.Trim()`, `@remarks = txt_Remark.Text.Trim()` — **never NULL**, empty string is stored; **no check for empty `txt_Item`**, an empty name is inserted if the user clicks Add with blank text).

- `MessageBox.Show("Stationery Item Added Successfully")`; `ClearFields()` (`txt_Item.Clear(); txt_Remark.Clear(); dataGridView1.Refresh();`).
- Exception → `MessageBox.Show("Error: " + ex.Message)`.
- No identity column supplied (`ItemId` identity, current value 2 in SupplyDB; ignore on insert).

**Grid row click (`dataGridView1_CellClick`)**
1. `btn_Add.Enabled = false`.
2. If `RowIndex >= 0`: `selectedRecordId = Convert.ToInt32(row.Cells["ItemId"].Value)`; `txt_Item.Text = row.Cells["ItemName"].Value.ToString()`; `txt_Remark.Text = Remarks` (`DBNull` → `""`).

There is no cancel path back to Add mode other than clicking Update (which runs the UPDATE) or adding requires the Add button (disabled while a row is "selected"). Note: if the user clicks Add first (no row selected), both buttons are enabled and `selectedRecordId = 0`.

**Update (`btn_Assign_Click` → `updateStationeryItems(selectedRecordId)`, then reload grid, `btn_Add.Enabled = true`, `selectedRecordId = 0`)**
1. If `string.IsNullOrWhiteSpace(txt_Item.Text)` → `MessageBox.Show("Item Name is required!")`; return (grid still reloaded, Add re-enabled, `selectedRecordId` reset).
2. SQL:

```sql
UPDATE StationeryItems
SET ItemName=@itemname,Remarks=@remarks
WHERE ItemId=@itemid
```
   `@itemid = selectedID` (0 if no row was selected → 0 rows updated, still reports success), `@itemname = txt_Item.Text.Trim()`, `@remarks = txt_Remark.Text.Trim()` or `DBNull.Value` when blank (unlike Add, which stores `""`). No duplicate-name check on update.
3. `MessageBox.Show("Stationery Item Updated Successfully", "Record", OK, Information)`; `ClearFields()`.
4. `SqlException` → `MessageBox.Show("Proble in Database!" + ex.Message, "Error", OK, Error)`.
5. `selectedRecordId` reset to 0, grid refreshed, Add re-enabled.

### 3.4 Validations and messages

| Condition | Message | Title |
|---|---|---|
| Add: `ItemName` already exists (exact, trimmed; DB collation is case-insensitive) | `Ye Item pehle se mojud hai!` | `Duplicate Error` |
| Add success | `Stationery Item Added Successfully` | (none) |
| Add exception | `Error: {ex.Message}` | (none) |
| Update: blank `ItemName` | `Item Name is required!` | (none) |
| Update success | `Stationery Item Updated Successfully` | `Record` |
| Update `SqlException` | `Proble in Database!{ex.Message}` | `Error` |
| Grid load `SqlException` | `Proble in Database!{ex.Message}` | `Error` |

Recommended web validation (legacy gaps to close): `ItemName` required + ≤100 chars on both Add and Update; `Remarks` ≤255 chars; on Update ignore empty `ItemId`; on Update reject a duplicate name excluding the current `ItemId` (optional improvement; legacy only checks on Add).

### 3.5 Grid columns / search / filters

`dataGridView1` bound to `SELECT ItemId, ItemName, Remarks FROM StationeryItems ORDER BY ItemId ASC`:

| Column | Header | Width | Visible |
|---|---|---|---|
| `ItemId` | `ID` | 50 | yes |
| `ItemName` | `Item Name` | 300 | yes |
| `Remarks` | `Remarks` | 200 | yes |

No filter/search/paging. `ItemId` is needed as row key for Update.

### 3.6 Reports

None.

### 3.7 Tables / columns touched

`StationeryItems`: read `ItemId, ItemName, Remarks`; insert `ItemName, Remarks` (`ItemId` identity ignored); update `ItemName, Remarks WHERE ItemId = @itemid`. No other tables touched. No timestamps/status columns exist. `StationeryItems` has no FK dependants other than `StationeryTransactions.ItemId`.

### 3.8 Suggested MVC

- **Routes:** `GET /PSPhilatelic/StationeryItems`; `POST /PSPhilatelic/StationeryItems/Add`; `POST /PSPhilatelic/StationeryItems/Update`.
- **DAL:** `DataTable GetStationeryItems()` (`SELECT ItemId, ItemName, Remarks FROM StationeryItems ORDER BY ItemId ASC`); `bool StationeryItemNameExists(string name, int? excludeItemId = null)` (`SELECT COUNT(*) FROM StationeryItems WHERE ItemName = @name AND (@exclude IS NULL OR ItemId <> @exclude)`); `int InsertStationeryItem(string name, string remarks)`; `int UpdateStationeryItem(int itemId, string name, string? remarks)`.
- **ViewModel `PSStationeryItemsViewModel`:** `DataTable`/`List<PSStationeryItemRow>` `Items` (`int ItemId`, `string ItemName`, `string? Remarks`), `int? EditItemId`, `string? ItemName`, `string? Remarks`, `bool IsEditMode`.
- **View `Views/PSPhilatelic/StationeryItems.cshtml`:** Add/Edit card (text input "Item", textarea "Remark", buttons **Add** and **Update** where Update is disabled until a row is clicked, plus optional **Cancel**) above the items table. Row click fills inputs, sets hidden `ItemId`, disables Add, enables Update (mirrors WinForms). Submit Add → `AddStationeryItem(itemName, remarks)`; Submit Update → `UpdateStationeryItem(itemId, itemName, remarks)`.
- **Add POST:** trim name/remarks; name required, ≤100; remarks ≤255; duplicate → `TempData["Warning"] = "Ye Item pehle se mojud hai!"`; insert; `TempData["Success"] = "Stationery Item Added Successfully"`; redirect GET (form cleared).
- **Update POST:** `itemId > 0` required; name required/≤100; remarks blank → NULL, trimmed; remarks ≤255; success `TempData["Success"] = "Stationery Item Updated Successfully"`; failure `TempData["Error"]` friendly message (log the SQL exception; do not show raw DB text in production). Redirect GET with form cleared.

---

## 4. Stationery Issue — `StationeryTransactionscs.cs`

### 4.1 Purpose and navigation

Single-screen register of stationery stock movements (`StationeryTransactions`): add a movement (item, date, bureau address, supply type 3 = Receive / 4 = Supply, qty, remark), correct an existing movement, see the running derived balance per item, browse movements, and print a "Stationery Movement Report" for one item. Reached via **Philatelic Supply → tab "[🖨] Stationery Issue"** (`PSPhilatelic/StationeryIssue`). Form title label **"Add Edit Stationery"**.

Balance rule (derived, never stored by this form):

```sql
SELECT 
    SUM(CASE WHEN SupplyTypeId = 3 THEN Qty ELSE 0 END) AS StockIn,
    SUM(CASE WHEN SupplyTypeId = 4 THEN Qty ELSE 0 END) AS StockOut
FROM StationeryTransactions 
WHERE ItemId = @itemId
```
`balance = StockIn - StockOut` (NULL sums → 0). Only types 3 and 4 are counted (types 1/2 are ignored). The balance is displayed but **not** used to block issues (a Supply can drive the balance negative).

### 4.2 UI fields

| Control | Label / placeholder / text | Type | Default | Data source / rules |
|---|---|---|---|---|
| `cmb_item` | `Select Item` (label2) | ComboBox (not DropDownList; editable style, but always data-bound, display/value members set) | `SelectedIndex = -1` | `SELECT ItemID, ItemName FROM StationeryItems` — Display `ItemName`, Value `ItemID` (ItemId, case-insensitive alias works). `DropDownWidth = 300`. On `SelectedIndexChanged` → reload grid + balance; on `MouseClick` → re-run the item query (to pick up items added on the Add Stationery Items tab). Refreshed on every web GET instead. |
| `cmb_Address` | `Address` (label4) | ComboBox | `SelectedIndex = -1` | `SELECT Id, (ISNULL(Name, 'No Name') + ' - ' + ISNULL(Address, 'No Address')) AS Addressdetail FROM PhilitelicBuearu;` — Display `Addressdetail` (e.g. `C.P.M Islamabad - Manager National Philatelic Bureau, Islamabad G.P.O.`), Value `Id`. `DropDownWidth = 300`. |
| `dt_Supply` | `Date` (label3) | DateTimePicker short | today (`DateTime.Now` at construction; designer adds no custom value) | Date part saved as `TransDate`. Not reset by `ClearFields`. |
| `cmb_ST` | `SuppyType` (label5) | ComboBox | `SelectedIndex = -1` | `SELECT ID, SupplyType FROM SupplyType WHERE ID IN (3,4)` → **SupplyDB: legacy lookup IDs 3 "Receive", 4 "Supply"**. Display name, Value ID. `DropDownWidth = 100`. |
| `num_out` | `Qty. Out` (label6) | NumericUpDown, min 0, max 10000, integers | 0 | Saved as `Qty` (int). Add requires ≠ 0; Update no validation. |
| `txt_Remarks` | Placeholder `Remark` | TextBox multiline 601×57 | empty | Optional; trimmed; DB `nvarchar(255)`; Add validates ≤255. |
| `btn_Add` | `Add` | Button | enabled | Insert. Disabled while a grid row is being edited. |
| `btn_Assign` | `Update` | Button | **disabled** | Enabled on grid row click. Runs UPDATE for `selectedTransId`. |
| `button1` | `Print` | Button | enabled | Prints `rptStationery.rdlc` for the currently selected item. |
| `lbl_totalQty` | `Balance` (static label) | Label | — | Caption for the balance. |
| `txt_Balance` | *(value next to "Balance")* | **Label** (despite name) | empty | Balance of selected item; text green if balance > 0 and ≥ 10, **Orange** if 0 < balance < 10, **Red** if ≤ 0 (shows `"0"` when balance ≤ 0); `"Loading..."` white when item deselects; `"Error"` if calculation throws. |
| `dataGridView1` | — | DataGridView, Dock Fill, read-only | loaded with all rows on Load | See §4.5. |

Dead code left in the file (not wired to any event, do not port): `Form_Load`, `ClearFields1`, `LoadItems1` (`SELECT ItemId, ItemName FROM StationeryItems ORDER BY ItemName`), `LoadAddresses` (`SELECT Id, Name FROM PhilitelicBuearu ORDER BY Name`), `LoadSupplyTypes` (`SELECT ID, TypeName FROM SupplyType ORDER BY TypeName` — invalid even in PSDB), and fields `txt_Item`, `textBox1`, `domainUpDown1`, `sqlCommand1`. The designer wires only `StationeryTransactionscs_Load`, `cmb_item.SelectedIndexChanged`, `cmb_item.MouseClick`, `btn_Add.Click`, `btn_Assign.Click`, `button1.Click`, `dataGridView1.CellClick`.

Private state: `int id = 0;` (last selected item id, used as grid filter after Add), `int selectedTransId = 0;` (row being edited), `bool isSelectionProcess = false;` (suppresses item-combo filtering while a row is loaded into the form).

### 4.3 Workflow / events

**Load (`StationeryTransactionscs_Load`)**
1. `ThemeManager.ApplyTheme(this)`.
2. `AddressComboLoad()` → `cmb_Address` query above, `SelectedIndex = -1`.
3. `StationItemComboLoad()` → `cmb_item` from `SELECT ItemID, ItemName FROM StationeryItems` (`SelectedIndex = -1`), `cmb_ST` from legacy types 3, 4 (`SelectedIndex = -1`).
4. `StationeryGridLoad(null)` → all transactions (see grid query in §4.5, `@id = DBNull.Value`).
5. Each load helper catches exceptions → `MessageBox.Show("Error: " + ex.Message)`.

**Item selection change (`cmb_item_SelectedIndexChanged`)**
- If `isSelectionProcess` → return.
- If `SelectedIndex == -1 || SelectedValue == null` → `txt_Balance.Text = "Loading..."`, foreground White, return (does **not** change the grid).
- `int itemId = Convert.ToInt32(cmb_item.SelectedValue); id = itemId;`
- `StationeryGridLoad(itemId)` — grid shows only this item's transactions.
- `LoadItemBalance(itemId)`: `balanceQty = CalculateBalance(itemId)` (§4.1); `txt_Balance.Text = balanceQty > 0 ? balanceQty.ToString() : "0"`; colour Red if ≤ 0, Orange if < 10, else Green; exception → `"Error"` + `MessageBox.Show("Balance Error: " + ex.Message, "Error", OK, Error)`; `finally` re-enables `cmb_item`.

**`cmb_item` MouseClick** → `StationItemComboLoad()` again (fresh list of items).

**Grid row click (`dataGridView1_CellClick`)** — if `RowIndex >= 0`:
1. `btn_Add.Enabled = false; cmb_item.Enabled = false; btn_Assign.Enabled = true;` (edit mode: the item filter is locked; Add is disabled; **no Cancel button** — the only way out is Update).
2. `isSelectionProcess = true` (so assigning `cmb_item.SelectedValue` below does not reload the grid/balance).
3. `selectedTransId = Convert.ToInt32(row.Cells["TransId"].Value)`.
4. `dt_Supply.Value = Convert.ToDateTime(row.Cells["TransDate"].Value)`; `num_out.Value = Convert.ToDecimal(row.Cells["Qty"].Value)`.
5. `cmb_item.SelectedValue = row["ItemID"]`; `cmb_ST.SelectedValue = row["STID"]`; `cmb_Address.SelectedValue = row["AddressID"]` or `SelectedIndex = -1` if DBNull.
6. `txt_Remarks.Text = row["Remarks"]` (DBNull → "").
7. `finally { isSelectionProcess = false; }`. Exception → `MessageBox.Show("Selection Error: " + ex.Message)`.

**Add (`btn_Add_Click` → `AddStationery()`; then `StationeryGridLoad(id)`)**

Validation order (exact messages):
1. `num_out.Value == 0` → `MessageBox.Show("⚠️ Please enter Quantity!\n\nQuantity cannot be zero.", "Validation Error", OK, Warning)`; focus qty; return.
2. `cmb_item.SelectedIndex == -1 || SelectedValue == null` → `MessageBox.Show("⚠️ Please select an Item!", "Validation Error", OK, Warning)`; focus + drop down; return.
3. `cmb_Address.SelectedIndex == -1 || SelectedValue == null` → `MessageBox.Show("⚠️ Please select an Address!", "Validation Error", OK, Warning)`; focus + drop down; return.
4. `cmb_ST.SelectedIndex == -1 || SelectedValue == null` → `MessageBox.Show("⚠️ Please select a Supply Type!", "Validation Error", OK, Warning)`; focus + drop down; return.
5. `!string.IsNullOrWhiteSpace(txt_Remarks.Text) && txt_Remarks.Text.Trim().Length > 255` → `MessageBox.Show("⚠️ Remarks is too long!\n\nMaximum 255 characters allowed.\nCurrent length: {len}", "Validation Error", OK, Warning)`; focus remarks; return.

Insert (parameterised with explicit types, single statement, no transaction, `TransId` identity ignored):

```sql
INSERT INTO StationeryTransactions 
(ItemId, TransDate, AddressId, SupplyTypeId, Qty, Remarks)
VALUES(@itemId, @dt, @ad, @stid, @qty, @remark)
```

| Parameter | SqlDbType | Value |
|---|---|---|
| `@itemId` | `Int` | `Convert.ToInt32(cmb_item.SelectedValue)` |
| `@dt` | `DateTime` | `dt_Supply.Value.Date` (midnight) |
| `@ad` | `Int` | `Convert.ToInt32(cmb_Address.SelectedValue)` |
| `@stid` | `TinyInt` | `Convert.ToByte(cmb_ST.SelectedValue)` (3 or 4) |
| `@qty` | `Int` | `Convert.ToInt32(num_out.Value)` (1..10000) |
| `@remark` | `NVarChar(255)` | `txt_Remarks.Text.Trim()` or `DBNull.Value` when whitespace |

On success: `MessageBox.Show("✅ Stationery supply added successfully!", "Success", OK, Information)`; `ClearFields()` → `cmb_item.SelectedIndex = -1` (fires selection-changed → balance label becomes `"Loading..."`), `cmb_Address.SelectedIndex = -1`, `cmb_ST.SelectedIndex = -1`, `num_out.Value = 0`, `txt_Remarks.Clear()` — **`dt_Supply` keeps its value**, `selectedTransId` unchanged (0). Then the click handler runs `StationeryGridLoad(id)` with the just-added item id (or 0 = all rows if item was never changed). No balance refresh after add (balance stays `"Loading..."` until the item is selected again). No stock table is updated.

Error handling (`SqlException` switch on `sqlEx.Number`, title `"Database Error"`):

| Number | Message |
|---|---|
| 547 (FK violation) | `❌ Invalid Reference!\n\nOne of the selected values does not exist in the database:\n• Check if the selected Item exists\n• Check if the selected Address exists\n• Check if the selected Supply Type exists\n\nPlease refresh the form and try again.` |
| 2627 / 2601 (PK / unique) | `❌ Duplicate Entry!\n\nThis transaction already exists in the database.` |
| 8152 / 2628 (truncation) | `❌ Data Too Long!\n\nRemarks text exceeds the maximum length (255 characters).\nCurrent length: {len}` |
| 245 (conversion) | `❌ Data Type Mismatch!\n\nThe selected values contain invalid data types.\nPlease check ComboBox bindings.` |
| 220 (arithmetic overflow) | `❌ Value Out of Range!\n\nSupply Type ID must be between 0 and 255.\nSelected value: {cmb_ST.SelectedValue}` |
| -1 / -2 (timeout) | `❌ Connection Timeout!\n\nUnable to connect to database.\nPlease check your network connection.` |
| default | `❌ Database Error!\n\nError Code: {sqlEx.Number}\nMessage: {sqlEx.Message}\n\nPlease contact system administrator.` |

Other catches: `FormatException` → `❌ Invalid Data Format!\n\nComboBox values must be numeric.\n\nDetails: {fex.Message}\n\nPlease check ComboBox bindings:\n• ValueMember should be set to ID column\n• DisplayMember should be set to Name column` (title `Format Error`); `OverflowException` → `❌ Value Overflow!\n\nSupply Type ID is out of valid range (0-255).\n\nCurrent value: {value}\n\nPlease check your SupplyType table.` (title `Overflow Error`); `InvalidOperationException` → `❌ Connection Error!\n\nUnable to establish database connection.\n\nDetails: {ioEx.Message}\n\nPlease check:\n• Database server is running\n• Connection string is correct\n• Network connectivity` (title `Connection Error`); `Exception` → `❌ Unexpected Error!\n\nType: {type}\nMessage: {message}\n\nPlease contact system administrator.` (title `Error`).

**Update (`btn_Assign_Click` → `updateStationery()`)**

```sql
UPDATE StationeryTransactions
SET ItemId = @itid, TransDate = @sd, AddressId = @aid,
SupplyTypeId = @sid, Qty=@q, Remarks = @remark
WHERE TransId=@tid
```

| Parameter | Value |
|---|---|
| `@tid` | `selectedTransId` (row clicked in grid) |
| `@itid` | `cmb_item.SelectedValue` |
| `@sd` | `dt_Supply.Value.Date` |
| `@aid` | `cmb_Address.SelectedValue` |
| `@sid` | `cmb_ST.SelectedValue` |
| `@q` | `Convert.ToInt32(num_out.Value)` |
| `@remark` | `txt_Remarks.Text.Trim()` or `DBNull.Value` when whitespace |

- **No validation at all** (qty may be 0, combos may be empty → SQL error 515/245, caught and shown as `"error in update" + ex.Message`). No row-count check.
- Success: `selectedTransId = 0`; `MessageBox.Show("Update Seccesfully")`; `ClearFields()` (item combo → -1 → balance becomes `"Loading..."`, grid is **not** reloaded and still shows the old row values; `dt_Supply` unchanged).
- Back in `btn_Assign_Click`: if `btn_Add.Enabled == false && cmb_item.Enabled == false && btn_Assign.Enabled == true` → re-enable `btn_Assign`, `btn_Add`, `cmb_item`; `cmb_item.SelectedIndex = -1` (leaves filter cleared, grid still showing the previously selected item's rows until an item is chosen again).
- Exception → `MessageBox.Show("error in update" + ex.Message)`.

**Print (`button1_Click`)** — see §5.3:
1. If `cmb_item.SelectedIndex == -1 || cmb_item.SelectedValue == null` → `MessageBox.Show("Select File no first!")` (legacy copy-paste text; it means "select an item"), drop down, focus, return.
2. If `dataGridView1.DataSource != null`: `dt = ((DataTable)dataGridView1.DataSource).Copy()`; parameters: `itemBal = txt_Balance.Text ?? "0"`.
   - `dt.Rows.Count > 0` → `frmReportView.LoadReport(dt, "dtStationery", Path.Combine(Application.StartupPath, "Report", "rptStationery.rdlc"), reportParams)`; show.
   - else → `MessageBox.Show("Grid mein koi data mojud nahi hai.")`.
3. else → `MessageBox.Show("Pehle search karein taake data grid mein aa jaye.")`.

Note: `dataGridView1.DataSource` is never null after Load, so the last message is effectively unreachable; an item with no transactions gives the "Grid mein koi data mojud nahi hai." message.

### 4.4 Validations and messages (summary)

| Where | Condition | Message (title) |
|---|---|---|
| Add | Qty = 0 | `⚠️ Please enter Quantity!\n\nQuantity cannot be zero.` (`Validation Error`) |
| Add | No item | `⚠️ Please select an Item!` (`Validation Error`) |
| Add | No address | `⚠️ Please select an Address!` (`Validation Error`) |
| Add | No supply type | `⚠️ Please select a Supply Type!` (`Validation Error`) |
| Add | Remarks trimmed length > 255 | `⚠️ Remarks is too long!\n\nMaximum 255 characters allowed.\nCurrent length: {n}` (`Validation Error`) |
| Add | Success | `✅ Stationery supply added successfully!` (`Success`) |
| Add | SQL / format / overflow / connection / other | table in §4.3 (`Database Error` / `Format Error` / `Overflow Error` / `Connection Error` / `Error`) |
| Update | Success | `Update Seccesfully` (no title) |
| Update | Any exception | `error in update{ex.Message}` |
| Update | No row selected | Not possible in UI (`btn_Assign` disabled until row click); in web enforce `TransId > 0` |
| Select row | Conversion error | `Selection Error: {ex.Message}` |
| Balance | Calculation error | `Balance Error: {ex.Message}` (`Error`), label shows `Error` |
| Print | No item selected | `Select File no first!` |
| Print | No rows | `Grid mein koi data mojud nahi hai.` |
| Print | No grid data source | `Pehle search karein taake data grid mein aa jaye.` |
| Load combos / grid | Exception | `Error: {ex.Message}` |

Legacy gaps to close in MVC: validate Update with the same rules as Add (item/address/type required, qty 1..10000, remarks ≤255, `TransId > 0`, rows affected = 1); enforce `SupplyTypeId ∈ {3,4}` server-side; validate address and item exist before insert (or map FK error 547 to the friendly message). Do **not** block negative balance (legacy allows it).

### 4.5 Grid columns / search / filters

`StationeryGridLoad(int? SelectedId)` — verbatim SQL (trailing source comment removed):

```sql
SELECT  
    S.TransId,
    ISNULL(I.ItemName, 'N/A') AS ItemName,
    ISNULL(A.Address, 'No Address') AS Address,
    S.TransDate,
    S.ItemId AS ItemID,       
    ISNULL(S.Qty, 0) AS Qty,
    S.AddressId AS AddressID, 
    S.SupplyTypeID AS STID,   
    ISNULL(T.SupplyType, 'Standard') AS SupplyType,
    ISNULL(S.Remarks, '') AS Remarks
FROM StationeryTransactions S
LEFT JOIN StationeryItems I ON S.ItemId = I.ItemID
LEFT JOIN PhilitelicBuearu A ON S.AddressId = A.Id
LEFT JOIN SupplyType T ON S.SupplyTypeID = T.ID
WHERE (@id IS NULL OR @id = 0 OR S.ItemId = @id)
```

Parameter: `@id` = `SelectedId` (null → `DBNull.Value`).

**SupplyDB rewrite (required):**

```sql
SELECT  
    S.TransId,
    ISNULL(I.ItemName, 'N/A') AS ItemName,
    ISNULL(A.Address, 'No Address') AS Address,
    S.TransDate,
    S.ItemId AS ItemID,       
    ISNULL(S.Qty, 0) AS Qty,
    S.AddressId AS AddressID, 
    S.SupplyTypeID AS STID,   
    CASE S.SupplyTypeID WHEN 3 THEN 'Receive' WHEN 4 THEN 'Supply'
                        WHEN 1 THEN 'Issued-receive' WHEN 2 THEN 'Issued-Supply'
                        ELSE 'Standard' END AS SupplyType,
    ISNULL(S.Remarks, '') AS Remarks
FROM StationeryTransactions S
LEFT JOIN StationeryItems I ON S.ItemId = I.ItemID
LEFT JOIN PhilitelicBuearu A ON S.AddressId = A.Id
WHERE (@id IS NULL OR @id = 0 OR S.ItemId = @id)
ORDER BY S.TransDate, S.TransId;
```

Recommendation: bind `@id` as `int` (`itemId ?? 0`) instead of `DBNull.Value` — the `@id = 0` branch already means "all rows" and avoids nullable type inference issues. The legacy query has no `ORDER BY`; add one for deterministic display. Note `Address` in the grid is `PhilitelicBuearu.Address` (the long address text), not the `Name - Address` combined display of the combo.

Column settings applied when rows > 0: hide `TransId`, `ItemID`, `AddressID`, `STID`; `TransDate` header → `"Supply Date"`; `ItemName` header → `"Item Name"` (width 250); `Address` header → `"Address"` (width 350). Other headers keep column names (`Qty`, `SupplyType`, `Remarks`).

Visible column order: **Item Name, Address, Supply Date, Qty, Supply Type, Remarks** (hidden keys: TransId first, ItemID after TransDate, AddressID before STID, STID before SupplyType).

Filter: single item (`S.ItemId = @id`) chosen in `cmb_item`; no item selected → all rows. No date/address/type/text filters, no paging.

### 4.6 Reports

`Report/rptStationery.rdlc`, dataset `dtStationery`, parameter `itemBal`; data = copy of grid DataTable. Full contract in §5.3.

### 4.7 Tables / columns touched

| Table | Access | Columns |
|---|---|---|
| `StationeryItems` | read | `ItemId`, `ItemName` (combos, grid, print header) |
| `PhilitelicBuearu` | read | `Id`, `Name`, `Address` |
| `SupplyType` | **legacy lookup only — do not query SupplyDB.SupplyType** | legacy IDs 3, 4 |
| `StationeryTransactions` | read + INSERT + UPDATE | insert: `ItemId, TransDate, AddressId, SupplyTypeId, Qty, Remarks` (identity **`TransId` ignored**, current identity 1002); update same columns `WHERE TransId = @tid` |
| `StockStationeryQuantity` | **not touched** | — |

No timestamps, status, or generated numbers exist for this table. FKs in SupplyDB: `StationeryTransactions.ItemId → StationeryItems.ItemId`, `StationeryTransactions.AddressId → PhilitelicBuearu.Id` (FK error 547 on bad ids). `SupplyTypeId` has no FK.

### 4.8 Suggested MVC

- **Routes:** `GET /PSPhilatelic/StationeryIssue?itemId={id}`; `GET /PSPhilatelic/StationeryBalance?itemId={id}` (JSON); `POST /PSPhilatelic/StationeryIssue/Add`; `POST /PSPhilatelic/StationeryIssue/Update`; `GET /PSPhilatelic/PrintStationery?itemId={id}`.
- **GET `StationeryIssue(int? itemId)`** → `PSStationeryIssueViewModel`:
  - `List<SelectListItem> Items` (`GetStationeryItems()` — fresh every request, replaces the MouseClick refresh), `int? SelectedItemId`, `int? Balance` (`_dal.GetStationeryBalance(itemId)` when item selected, else null);
  - `List<SelectListItem> SupplyTypes` (legacy 3 Receive, 4 Supply), `List<SelectListItem> Addresses` (value `Id`, text `ISNULL(Name,'No Name') + ' - ' + ISNULL(Address,'No Address')`);
  - `List<PSStationeryTransactionRow> Rows = GetStationeryTransactions(itemId)`;
  - form defaults: `TransDate = DateTime.Today`, `Qty = 0`, others empty; `IsEditMode = false`.
- **Item select:** `<select name="itemId" onchange="location='@Url.Action("StationeryIssue")?itemId='+this.value">` (server recomputes grid + balance). Optional AJAX via `StationeryBalance` + rows JSON. Balance badge colours via CSS classes (`balance-zero` red, `balance-low` orange, `balance-ok` green), shows `0` when ≤ 0; blank/`–` when no item selected (legacy shows "Loading...").
- **Row click (client JS):** fills form inputs from `data-*` attributes, sets hidden `TransId`, locks item select (`disabled`, and submit the filter item id in a hidden field `FilterItemId`), hides/disables Add, shows/enables Update + an added **Cancel** button that restores Add mode and reloads the page for the selected item. (Legacy has no Cancel; adding one is a UX fix, not a logic change.)
- **POST Add (`PSStationeryTransactionInputModel`):** `ItemId`, `TransDate`, `AddressId`, `SupplyTypeId`, `Qty`, `Remarks`, `FilterItemId`. Validate in legacy order and map to `TempData["Warning"]`/`TempData["Error"]` with the legacy texts (or plain equivalents approved by the client): Qty must be 1..10000; ItemId > 0 & exists; AddressId > 0 & exists; SupplyTypeId ∈ {3,4}; Remarks trimmed ≤255. Insert via `InsertStationeryTransaction(...)` (`SqlDbType.TinyInt` for supply type, `DateTime` date-only, `NVarChar(255)` remark or DBNull). Success → `TempData["Success"] = "✅ Stationery supply added successfully!"`; redirect `StationeryIssue(itemId: FilterItemId)` (keeps the item filter + balance fresh; equivalent to legacy reload by last item id, minus the "Loading..." stale balance). Map `SqlException` 547 / 8152 / 245 / 220 / timeout to the legacy friendly messages and log the details.
- **POST Update:** same model + `TransId`; run the same validation as Add; reject `TransId <= 0`; `int rows = UpdateStationeryTransaction(model)`; `rows == 0` → error "Record no longer exists. Reload."; success → `TempData["Success"] = "Update Seccesfully"`; redirect `StationeryIssue(itemId: model.ItemId)` (re-filtered so the corrected row is visible and the balance refreshes; legacy left the grid stale).
- **Balance port:** `int GetStationeryBalance(int itemId)` using the SQL in §4.1 (`ExecuteScalar` or DataTable).
- **Row model `PSStationeryTransactionRow`:** `int TransId`, `int ItemId`, `string ItemName`, `int AddressId`, `string Address`, `DateTime? TransDate`, `int Qty`, `int SupplyTypeId`, `string SupplyType`, `string Remarks`.
- **View `Views/PSPhilatelic/StationeryIssue.cshtml`:** top card "Add Edit Stationery": Select Item (+ Balance badge), Address, Date, SupplyType, Qty. Out, Remark, buttons Add / Update (Update disabled until row click) / Cancel / Print; bottom card: movements table (Item Name, Address, Supply Date, Qty, Supply Type, Remarks) with hidden keys in `data-*`. Print opens `PrintStationery(itemId)` in a new tab.

---

## 5. Reports

### 5.1 How printing works in WinForms

Both forms call:

```csharp
reportForm.LoadReport(DataTable dataSource, string dataSetName, string reportPath, List<ReportParameter>? parameters)
```

`frmReportView.LoadReport` (`frmReportView.cs` lines 52–77): `reportViewer1.Reset()`; `LocalReport.ReportPath = reportPath`; clears DataSources; adds one `ReportDataSource(dataSetName, dataSource)`; `LocalReport.SetParameters(parameters)` if any; `RefreshReport()`. The report opens in a separate non-modal `frmReportView` window (Microsoft ReportViewer in `PrintLayout` mode); the actual printing is done by the user from the ReportViewer toolbar. Errors → `MessageBox.Show("Error: " + ex.Message)`.

The report files live in `Application.StartupPath\Report\*.rdlc`. `Path` is built from `frmReportView.cs` + the two report names. There are **no** RDLC filters, groups, or subreports in either file (checked: no `<Filter>` elements); all filtering is done by the data query that fills the grid.

### 5.2 `rptPhildetail.rdlc` ("Stock Position of …") — printed from Change Phil Supply

- **RDLC:** `Report/rptPhildetail.rdlc` (A4 landscape, PageWidth 11.69in × PageHeight 8.27in).
- **Design-time DataSource:** `dsPhilatelic` (irrelevant at runtime — data is supplied by name).
- **DataSet name:** `dtPhildetail`.
- **DataSet fields declared:** `BureauName`, `Type`, `Address`, `Supply_Date`, `StampsQty`, `FDCQty`, `LeafletQty`, `FDCCQty`, `PostmarkQty`, `Remark`, plus unused `prmStampBal`, `prmFDCBal`, `prmLefBal`, `prmFDCCBal`, `prmPMBal`.
- **Runtime DataTable:** exact copy of the grid DataTable from §2.3 (`FileNumber`, `FileSubject`, `BureauName`, `Type`, `Id`, `Address`, `ST_ID`, `Supply_Date`, `StampsQty`, `FDCQty`, `LeafletQty`, `FDCCQty`, `PostmarkQty`, `Remark`). Only the fields listed above minus `Address` are referenced by the layout (the `Address` field declared in the RDLC is not used in any textbox; the Address row prints `BureauName`).
- **Parameters (all `String`, nullable, allow blank):**

| Parameter | Value passed by form |
|---|---|
| `prmStampBal` | `text_Stamp_B.Text` (derived stamp balance, `?? "0"`) |
| `prmFDCBal` | `text_FDC_B.Text` |
| `prmLefBal` | `text_Leaflet_B.Text` |
| `prmFDCCBal` | `text_FDCC_B.Text` |
| `prmPMBal` | `text_PM_B.Text` |
| `prmSubject` | `SELECT FileSubject FROM FileIndex WHERE Id = @fn` |

- **Layout (extracted from the RDLC textboxes):**
  - Header: `"Stock Position of  "` + `Parameters!prmSubject.Value`.
  - Balance strip: `Stamp` → `prmStampBal`, `FDC` → `prmFDCBal`, `Leaflet` → `prmLefBal`, `FDC (Cancelle)` → `prmFDCCBal`, `Postmark` → `prmPMBal`.
  - Table header: `Sr#`, `Address`, `Supply Date`, `Type`, `Stamps Qty`, `FDC Qty` (two-line "FDC"/"Qty"), `Leaflet Qty`, `FDCC Qty`, `Postmark Qty`, `Remark`.
  - Table row: `=RowNumber(Nothing)`; `=Fields!BureauName.Value`; `=Format(Fields!Supply_Date.Value,"dd,MM,yy")`; `=Fields!Type.Value`; `=Fields!StampsQty.Value`; `=Fields!FDCQty.Value`; `=Fields!LeafletQty.Value`; `=Fields!FDCCQty.Value`; `=Fields!PostmarkQty.Value`; `=Fields!Remark.Value`. (There is also a textbox bound to `Fields!Supply_Date.Value` unformatted — an extra/hidden date column in the layout.)
- **Filter:** none inside the report; rows = all `PhilatelicSupply` rows of the selected file, in the order returned by the grid query.

### 5.3 `rptStationery.rdlc` ("Stationery Movement Report") — printed from Stationery Issue

- **RDLC:** `Report/rptStationery.rdlc` (A4 landscape 11.69in × 8.27in).
- **Design-time DataSource:** `dsPhilatelic`.
- **DataSet name:** `dtStationery`.
- **DataSet fields declared:** `ItemName`, `Address`, `TransDate`, `Qty`, `SupplyType`, `Remarks`.
- **Runtime DataTable:** copy of the grid DataTable from §4.5 (`TransId`, `ItemName`, `Address`, `TransDate`, `ItemID`, `Qty`, `AddressID`, `STID`, `SupplyType`, `Remarks`) — only the six declared fields are used.
- **Parameters:** `itemBal` (String) = `txt_Balance.Text` (derived balance for the selected item, `?? "0"`).
- **Layout (from RDLC textboxes):**
  - Title: `Stationery Movement Report`;
  - Sub-header: `"Item Stock Ledger: "` + `=First(Fields!ItemName.Value, "dtStationery")`;
  - Date: `=Format(Globals!ExecutionTime,"dd MMMM,yyyy")`;
  - `"Balance "` + `=Parameters!itemBal.Value`;
  - Table header: `Sr#`, `Address`, `Trans Date`, `Qty`, `Supply Type`, `Remarks`;
  - Table row: `=RowNumber(Nothing)`, `=Fields!Address.Value`, `=Format(Fields!TransDate.Value,"dd-MM-yy")`, `=Fields!Qty.Value`, `=Fields!SupplyType.Value`, `=Fields!Remarks.Value`.
- **Filter:** none inside the report; rows = the grid rows (all transactions of the selected item, or all transactions if the item combo was cleared before printing).

### 5.4 Web rendering (recommended)

`SupplyBranchWeb` has no ReportViewer/RDLC package and the existing modules render reports as Razor print views (see `Views/Supply/_Print*.cshtml`, `Views/Reports/*`). Implement the two reports as print-friendly Razor views with browser print (`window.print()`), keeping the exact dataset/parameter contract above so a future RDLC renderer could be dropped in:

| Action | View | Model |
|---|---|---|
| `GET /PSPhilatelic/PrintSupplyDetail?fileId={id}` | `Views/PSPhilatelic/PrintSupplyDetail.cshtml` (or `_PrintSupplyDetail.cshtml`, `Layout = null`) | `PSPhilDetailReportViewModel`: `string Subject` (=`prmSubject`), `PhilatelicBalance Balance`, `List<PSPhilatelicSupplyRow> Rows` (same query as `SupplyDetail`) |
| `GET /PSPhilatelic/PrintStationery?itemId={id}` | `Views/PSPhilatelic/PrintStationery.cshtml` | `PSStationeryReportViewModel`: `string ItemName`, `int Balance`, `List<PSStationeryTransactionRow> Rows`, `DateTime GeneratedAt` |

- Print buttons: SupplyDetail "Print" enabled once `FileId` is chosen → `target="_blank"` link/button to `PrintSupplyDetail(fileId)`; Stationery Issue "Print" requires `itemId` → link to `PrintStationery(itemId)`. If no rows: show `TempData["Warning"] = "Grid mein koi data mojud nahi hai."` or render an empty-state message (legacy blocks printing).
- Page: A4 landscape CSS (`@page { size: A4 landscape; margin: 10mm; }`), header/balance strip/table with the column captions and date formats above (`dd,MM,yy` for Supply_Date, `dd-MM-yy` for TransDate, `dd MMMM,yyyy` for the report date). Use the legacy labels as-is (including `FDC (Cancelle)` if exact parity is required; otherwise "FDC (Cancelled)").
- Permissions: same `POSTALSTAMP` check.
- Note: if the sibling `PSReports` module defines a shared print-layout convention (`_PrintLayout.cshtml`, `DocumentPrintFormat`), reuse it instead of a standalone layout; keep the routes above stable either way.

---

## 6. PSDB vs SupplyDB — schema comparison and mismatches

Verified with `INFORMATION_SCHEMA.COLUMNS` / `COLUMNPROPERTY` on both databases and by reading the schema dump (`supplydb_schema.txt`; note the dump's `max_length` is **bytes**, so `nvarchar` 510 = 255 chars, 1000 = 500 chars, 200 = 100 chars).

| Table | PSDB (source) | SupplyDB (target) | Status |
|---|---|---|---|
| `PhilatelicSupply` | `Id` int IDENTITY, `Address` tinyint, `FileNo` int, `InvoiceNo` int NULL, `SupplyType` tinyint, `Supply_Date` date, `StampsQty/FDCQty/LeafletQty/FDCCQty/PostmarkQty` smallint, `Remark` nvarchar(500) NULL | identical columns/types/identity | ✅ compatible |
| `StationeryTransactions` | `TransId` int IDENTITY, `ItemId` int, `TransDate` datetime NULL, `AddressId` int, `SupplyTypeId` tinyint, `Qty` int, `Remarks` nvarchar(255) NULL | identical | ✅ compatible |
| `StationeryItems` | `ItemId` int IDENTITY, `ItemName` nvarchar(100), `Remarks` nvarchar(255) NULL | identical | ✅ compatible |
| `PhilitelicBuearu` | `Id` int IDENTITY, `Name` nvarchar(500), `PhilitelicBuearuName` nvarchar(1000) NULL, `Address` nvarchar(max), `City` nvarchar(255) NULL, `BPS` tinyint, `Remark` nvarchar(1000) NULL | identical (134 rows, Id 1–244) | ✅ compatible |
| `FileIndex` | `Id, FileNo, FileType, FileSubject, DateOfCreation, Status, Remark` | identical (961 rows) | ✅ compatible |
| `CommStamp` | `IssueId, IssueNo, FileNo, DateOfIssue, Remarks` | identical (919 rows) | ✅ compatible |
| `StockPhilQuantity` | `FileNo, StampQty, SouvenirQty, FDCQty, StampFCQty, LeafletQty, PostMarkQty` | identical | ✅ compatible (read-only fallback) |
| `BPS` | `BPSID, BPS, Remark` | identical (BPSID identity) | ✅ (not used by these forms) |
| `SupplyType` | **`ID` tinyint, `SupplyType` nvarchar(50), `Remark` nvarchar(50)** — legacy rows 1..4 | **`SupplyTypeID` int IDENTITY, `SupplyTypeCode`, `SupplyTypeName`, `IsActive`** — Supply Branch rows 1,2,3,4,5,1003 with different meanings | ❌ **incompatible — do not query; use `PostalStampLegacy` code lookup** |

Identity columns to ignore on INSERT (current `IDENT_CURRENT` in SupplyDB): `PhilatelicSupply.Id` (15345, seed 1 incr 1), `StationeryTransactions.TransId` (1002, 1/1), `StationeryItems.ItemId` (2, 1/1). No triggers exist on any of these tables in either database. No generated numbers, status columns, or created/modified timestamps exist in these three tables, so none are set.

SupplyDB FKs relevant here: `PhilatelicSupply.FileNo → FileIndex.Id`; `StationeryTransactions.ItemId → StationeryItems.ItemId`; `StationeryTransactions.AddressId → PhilitelicBuearu.Id`; `StockPhilQuantity.FileNo → FileIndex.Id`/`CommStamp.FileNo`; `PhilitelicBuearu.BPS → BPS.BPSID`. There is **no** FK on `PhilatelicSupply.SupplyType`, `PhilatelicSupply.Address` or `StationeryTransactions.SupplyTypeId` (bad values are not rejected by the DB; validate in the app).

Other things to know:

- `PhilatelicSupply.InvoiceNo` (nullable) is populated only by Invoice Entry / Distribution List (`InvoiceEntrycs.cs` inserts `PhilatelicSupply` with `SupplyType = 4`, `InvoiceNo = new InvoiceRegister.Id`). The two forms in this spec neither read nor write `InvoiceNo`; rows inserted here have `InvoiceNo = NULL`. `Change Phil Supply` lists and can edit invoice-generated rows too (all `SupplyType` values 1..4 are shown and editable).
- `StockStationeryQuantity` and `StockPhilQuantity` are **not** maintained by these forms; stationery stock is derived from `StationeryTransactions` (`SUM(type 3) - SUM(type 4)`), philatelic stock is derived from `PhilatelicSupply` (types 1,3 minus 2,4) with `StockPhilQuantity` only as zero-row fallback.
- Target `SupplyType` IDs 3 and 4 numerically collide with legacy "Receive"/"Supply"; any accidental join produces wrong labels (e.g. "Public Postage Stamps", "Stationery"). Grep for `SupplyType` in the new DAL to ensure none of the four forms touch `dbo.SupplyType`.

---

## 7. Suggested MVC implementation (consolidated)

### 7.1 Files to add

| File | Contents |
|---|---|
| `Controllers/PSPhilatelicController.cs` | `sealed class PSPhilatelicController : BaseController`, `ModuleCode = "POSTALSTAMP"`, actions listed below |
| `DataAccess/PSPhilatelicDAL.cs` | All SQL for the four forms + `StockManager`/balance ports, using `DBHelper` and typed `SqlParameter`s |
| `Models/PSPhilatelicViewModels.cs` | View models and row records (below) |
| `Helpers/PostalStampLegacy.cs` (extend) | `SupplyTypeOption`, `SupplyTypes`, `SupplyTypeSql`, `SupplyTypeName()`, `SupplyTypeChoices(params int[])` (see §0.3) |
| `Views/PSPhilatelic/Supply.cshtml` | Stamp Phil Supply |
| `Views/PSPhilatelic/SupplyDetail.cshtml` | Change Phil Supply (grid + edit panel + Print link) |
| `Views/PSPhilatelic/StationeryItems.cshtml` | Add/Edit Stationery Items |
| `Views/PSPhilatelic/StationeryIssue.cshtml` | Stationery Issue (grid + add/edit panel + balance + Print link) |
| `Views/PSPhilatelic/PrintSupplyDetail.cshtml`, `PrintStationery.cshtml` | Print views (§5.4) |
| `Program.cs` | `builder.Services.AddScoped<PSPhilatelicDAL>();` next to `PostalStampDAL` |

### 7.2 Controller actions

| Verb | Action | Purpose | Notes |
|---|---|---|---|
| GET | `Supply()` | Stamp Phil Supply form | `Can("POSTALSTAMP")`; lists + defaults; optional `fileId` to prefill balance |
| GET | `FileBalance(int fileId)` | JSON `{ stamp, fdc, leaflet, fdcc, postmark }` | StockManager port used by both Philatelic forms |
| POST | `Supply(PSPhilatelicSupplyViewModel model)` | Insert `PhilatelicSupply` | validate → insert → `TempData["Success"] = "Record saved successfully"` → redirect `Supply` |
| GET | `SupplyDetail(int? fileId)` | Change Phil Supply form + grid + balance | recompute balance and rows server-side when `fileId` present |
| POST | `UpdateSupplyDetail(PSPhilatelicSupplyRow model)` | Update `PhilatelicSupply` by Id | validate (incl. `Id > 0`, `FileId > 0`) → update → rowcount check → `TempData["Success"] = "Philatelic Supply update suecessfully"` → redirect `SupplyDetail(fileId)` |
| GET | `PrintSupplyDetail(int fileId)` | Print view `rptPhildetail` equivalent | requires file with ≥1 row, else warning |
| GET | `StationeryItems()` | Add/Edit Stationery Items | list ordered by `ItemId` |
| POST | `AddStationeryItem(string itemName, string? remarks)` | Insert item | trim; duplicate check; name required ≤100; remarks ≤255 |
| POST | `UpdateStationeryItem(int itemId, string itemName, string? remarks)` | Update item | `itemId > 0`; name required ≤100; remarks blank → NULL; ≤255 |
| GET | `StationeryIssue(int? itemId)` | Stationery Issue form + grid + balance | lists (items, addresses, legacy types 3/4), rows filtered by `itemId`, balance when `itemId` present |
| GET | `StationeryBalance(int itemId)` | JSON `{ balance }` | optional (item select may simply do a GET round-trip) |
| POST | `AddStationeryTransaction(PSStationeryTransactionInputModel model)` | Insert `StationeryTransactions` | validation order per §4.3; success redirect `StationeryIssue(itemId: model.FilterItemId)` |
| POST | `UpdateStationeryTransaction(PSStationeryTransactionInputModel model)` | Update by `TransId` | same validation as Add + `TransId > 0`; success redirect `StationeryIssue(itemId: model.ItemId)` |
| GET | `PrintStationery(int itemId)` | Print view `rptStationery` equivalent | requires item + ≥1 transaction row |

Every action starts with `if (!Can(ModuleCode)) return AccessDenied();`; every POST has `[ValidateAntiForgeryToken]`. Use `TempData["Success" | "Warning" | "Error"]` (rendered by `_Layout`). Log exceptions; do not echo raw SQL messages in production (legacy shows them, but the merge plan's safeguard forbids exposing raw SQL errors).

### 7.3 DAL methods and SQL (SupplyDB-ready)

```csharp
// Lookups
DataTable GetBureauAddresses()          // SELECT Id, Address FROM PhilitelicBuearu ORDER BY Id ASC
DataTable GetCommFiles()                // SELECT fi.Id, fi.FileNo FROM FileIndex fi INNER JOIN CommStamp cs ON fi.Id = cs.FileNo ORDER BY fi.Id DESC
DataTable GetStationeryItems()          // SELECT ItemId, ItemName, Remarks FROM StationeryItems ORDER BY ItemId ASC
DataTable GetStationeryAddresses()      // SELECT Id, (ISNULL(Name,'No Name') + ' - ' + ISNULL(Address,'No Address')) AS Addressdetail FROM PhilitelicBuearu ORDER BY Id
// Philatelic
PhilatelicBalance GetPhilatelicBalance(int fileId)          // §0.2 (query 1 + zero-row fallback query 2)
DataTable GetPhilatelicSupplyRows(int fileId)               // §2.3 SupplyDB rewrite
string? GetFileSubject(int fileId)                          // SELECT FileSubject FROM FileIndex WHERE Id = @fn
int InsertPhilatelicSupply(...)                             // §1.3 INSERT
int UpdatePhilatelicSupply(PSPhilatelicSupplyRow row)       // §2.3 UPDATE ... WHERE Id = @id
// Stationery
bool StationeryItemNameExists(string name, int? excludeItemId = null)
int InsertStationeryItem(string name, string remarks)       // Remarks = trimmed text (never NULL, legacy)
int UpdateStationeryItem(int itemId, string name, string? remarks) // remarks null → DBNull.Value
int GetStationeryBalance(int itemId)                        // §4.1
DataTable GetStationeryTransactions(int? itemId)            // §4.5 SupplyDB rewrite, @id = itemId ?? 0
int InsertStationeryTransaction(int itemId, DateTime transDate, int addressId, byte supplyTypeId, int qty, string? remarks)
int UpdateStationeryTransaction(int transId, int itemId, DateTime transDate, int addressId, byte supplyTypeId, int qty, string? remarks)
```

Parameter typing notes: `Address`/`SupplyType`/`SupplyTypeId` → `SqlDbType.TinyInt` (values 1..4); philatelic quantities → `SqlDbType.SmallInt`; `Supply_Date`/`TransDate` → `SqlDbType.Date`/`DateTime` with `.Date`; remark/remarks → `SqlDbType.NVarChar` size 500 (philatelic) / 255 (stationery) with `DBNull.Value` when blank; `@id` filter in `GetStationeryTransactions` always an `int` (0 = all).

### 7.4 View models (minimum fields)

```csharp
public sealed record PhilatelicBalance(int Stamp, int Fdc, int Leaflet, int Fdcc, int Postmark);

public sealed class PSPhilatelicSupplyViewModel
{
    public int? AddressId { get; set; }
    public int? FileNo { get; set; }
    public int? SupplyType { get; set; }            // 3 or 4
    public DateTime SupplyDate { get; set; } = DateTime.Today;
    public short StampsQty { get; set; }
    public short FDCQty { get; set; }
    public short LeafletQty { get; set; }
    public short FDCCQty { get; set; }
    public short PostmarkQty { get; set; }
    public string? Remark { get; set; }             // max 500
    public List<SelectListItem> Addresses { get; set; } = new();
    public List<SelectListItem> SupplyTypes { get; set; } = new();   // legacy 3,4
    public List<SelectListItem> Files { get; set; } = new();
    public PhilatelicBalance? Balance { get; set; }
}

public sealed class PSPhilatelicSupplyDetailViewModel
{
    public int? FileId { get; set; }
    public List<SelectListItem> Files { get; set; } = new();
    public List<SelectListItem> Addresses { get; set; } = new();
    public List<SelectListItem> SupplyTypes { get; set; } = new();   // legacy 1..4 sorted by name
    public PhilatelicBalance? Balance { get; set; }
    public List<PSPhilatelicSupplyRow> Rows { get; set; } = new();
    public PSPhilatelicSupplyRow Editing { get; set; } = new();    // posted on update
}

public sealed class PSPhilatelicSupplyRow
{
    public int Id { get; set; }               // PhilatelicSupply.Id (hidden key)
    public int FileId { get; set; }           // FileIndex.Id (hidden, for redirect/filter)
    public string FileNumber { get; set; } = "";
    public string FileSubject { get; set; } = "";
    public string BureauName { get; set; } = "";
    public int AddressId { get; set; }
    public int SupplyTypeId { get; set; }
    public string SupplyTypeName { get; set; } = "";
    public DateTime SupplyDate { get; set; }
    public short StampsQty { get; set; }
    public short FDCQty { get; set; }
    public short LeafletQty { get; set; }
    public short FDCCQty { get; set; }
    public short PostmarkQty { get; set; }
    public string? Remark { get; set; }
}

public sealed class PSStationeryItemsViewModel
{
    public List<PSStationeryItemRow> Items { get; set; } = new();
    public int? EditItemId { get; set; }
    public string? ItemName { get; set; }
    public string? Remarks { get; set; }
    public bool IsEditMode => EditItemId.HasValue;
}
public sealed record PSStationeryItemRow(int ItemId, string ItemName, string? Remarks);

public sealed class PSStationeryIssueViewModel
{
    public int? SelectedItemId { get; set; }
    public int? Balance { get; set; }
    public List<SelectListItem> Items { get; set; } = new();
    public List<SelectListItem> Addresses { get; set; } = new();
    public List<SelectListItem> SupplyTypes { get; set; } = new();   // legacy 3,4
    public List<PSStationeryTransactionRow> Rows { get; set; } = new();
}

public sealed class PSStationeryTransactionInputModel
{
    public int TransId { get; set; }            // 0 = add, > 0 = update
    public int ItemId { get; set; }
    public DateTime TransDate { get; set; } = DateTime.Today;
    public int AddressId { get; set; }
    public int SupplyTypeId { get; set; }       // 3 or 4
    public int Qty { get; set; }                // 1..10000
    public string? Remarks { get; set; }        // max 255
    public int FilterItemId { get; set; }       // item currently selected in the filter (for redirect)
}
public sealed class PSStationeryTransactionRow
{
    public int TransId { get; set; }
    public int ItemId { get; set; }
    public string ItemName { get; set; } = "";
    public int AddressId { get; set; }
    public string Address { get; set; } = "";
    public DateTime? TransDate { get; set; }
    public int Qty { get; set; }
    public int SupplyTypeId { get; set; }
    public string SupplyType { get; set; } = "";
    public string Remarks { get; set; } = "";
}
```

### 7.5 Message mapping (WinForms → web)

| WinForms `MessageBox` | Web equivalent |
|---|---|
| `Record saved successfully` | `TempData["Success"]` on redirect to `Supply` |
| `Philatelic Supply update suecessfully` | `TempData["Success"]` on redirect to `SupplyDetail` |
| `Stationery Item Added Successfully` / `Stationery Item Updated Successfully` | `TempData["Success"]` on redirect to `StationeryItems` |
| `Ye Item pehle se mojud hai!` | `TempData["Warning"]` on redirect to `StationeryItems` |
| `Item Name is required!` | `TempData["Warning"]` (or ModelState error) on `StationeryItems` |
| `✅ Stationery supply added successfully!` | `TempData["Success"]` on redirect to `StationeryIssue` |
| `Update Seccesfully` | `TempData["Success"]` on redirect to `StationeryIssue` |
| `⚠️ Please enter Quantity! ...`, `⚠️ Please select an Item/Address/Supply Type!`, `⚠️ Remarks is too long! ...` | `TempData["Warning"]` (or ModelState) — legacy text or cleaned text as agreed with the client |
| `Select File no first!`, `Grid mein koi data mojud nahi hai.`, `Pehle search karein taake data grid mein aa jaye.` | `TempData["Warning"]` |
| `❌ ...` SQL/format/connection errors, `error in update...`, `Proble in Database!...`, `Stock Error: ...` | log exception; `TempData["Error"]` with the friendly legacy text (without raw `ex.Message` in production) |

### 7.6 Legacy bugs / gaps to decide explicitly (do not fix silently)

1. **`PhilatelicSupplyDetail` does not load `Supply_Date` into the date picker on row click** → update overwrites the date with `2026-01-01` (or whatever is in the picker). **Recommended: populate from the row in MVC**; note it in the acceptance notes.
2. `PhilatelicSupplyDetail` Save is unvalidated, does not check rows affected, and keeps `lbl_SelectedID` after `ClearAllControls` (second Save without selecting a row fails). MVC: validate + clear selection + rowcount check.
3. Quantity `NumericUpDown.Maximum = 100000` exceeds `smallint` (32767) for all five philatelic quantities → overflow error at save. MVC: limit to 32767.
4. `PhilatelicSupply` has no duplicate protection (same file/type/date multiple rows allowed); per-file balance may then count the same supply twice. Keep as-is.
5. `StationeryTransactionscs` Update has no validation, no rowcount check, and does not refresh the grid or the balance after saving; after Add the balance shows "Loading..." until the item is re-selected. MVC: validate update like add, redirect/refresh grid and balance.
6. `ClearFields` in Stationery Issue does not reset `dt_Supply` (the date persists between entries); `ClearFields1` (which resets it) is dead code. MVC: keep the posted date after Add (or default to today on fresh GET — pick one and document).
7. Stationery Issue has no Cancel/exit from edit mode (Add disabled, item combo locked until Update succeeds). MVC: add Cancel.
8. `AddStationeryItems` Add allows a blank item name and stores `""` remarks, while Update requires the name and stores NULL for blank remarks; duplicate check only on Add. MVC: require name on both, NULL for blank remarks on both, optional duplicate check on Update excluding self.
9. Philatelic balance fallback maps `StampFCQty` to Stamp and ignores `StockPhilQuantity` when any `PhilatelicSupply` rows exist (§0.2). Keep for parity.
10. `Print` on Stationery Issue uses the grid currently displayed; if the item filter is cleared the report contains all transactions while `itemBal` is "Loading...". MVC: require `itemId` and compute the balance server-side.
11. `Print` messages are copy-pasted ("Select File no first!" on Stationery Issue; "Pehle search karein…" unreachable). MVC: plain messages ("Select an item first.", "No transactions to print.").
12. Legacy error dialogs showed raw `ex.Message` / SQL error numbers; the merge plan forbids exposing raw SQL errors → log + friendly text.

### 7.7 Acceptance checklist

- [ ] `Supply`: `com_FileNo` list = `FileIndex INNER JOIN CommStamp ORDER BY Id DESC`; selecting a file shows the same five numbers as `StockManager` (verified against e.g. file 971 → both branches: with rows and fallback file with none); Save inserts with `Id` identity and `InvoiceNo NULL`; SupplyType options are exactly "Receive" and "Supply" (not SupplyDB's "Public Postage Stamps"/"Stationery").
- [ ] `SupplyDetail`: file → grid rows + balances; row click fills panel incl. date; Update changes only that row; Print view matches `rptPhildetail` header/columns/parameters (`prmSubject`, five balance values).
- [ ] `StationeryItems`: list ordered by `ItemId`; duplicate add blocked; update works; `Remarks` NULL handling.
- [ ] `StationeryIssue`: grid shows all rows without item; selecting item filters grid and shows balance = SUM(3) − SUM(4) with colour thresholds; Add validates in the legacy order; Update edits the clicked row; Print view matches `rptStationery` (`itemBal`, `First(ItemName)`, columns).
- [ ] No SQL in the four forms references `SupplyDB.dbo.SupplyType`; no writes to `StockStationeryQuantity`/`StockPhilQuantity`; no `Id`/`ItemId`/`TransId` supplied on insert.
- [ ] All actions enforce `Can("POSTALSTAMP")`, POSTs are anti-forgery protected, and only `SupplyDB` `DefaultConnection` is used.
