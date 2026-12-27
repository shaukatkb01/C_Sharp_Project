# 01 — Commemorative Issue Details (Add / Edit / Search)

Implementation spec for converting the WinForms **Comm Details** module (source project `D:\C_Sharp_Project\PostalStampBranch\FileIndex`) to the existing ASP.NET Core MVC .NET 10 application `SupplyBranchWeb` using `SupplyDB` through `DBHelper`.

## Source files covered

| WinForms artifact | Role |
|---|---|
| `Form1.cs` + `Form1.Designer.cs` | Add New Comm Details (insert into 6 tables) |
| `IssueCorrection.cs` + `IssueCorrection.Designer.cs` | Edit / Update existing Comm / Issue detail |
| `SearchComm.cs` + `SearchComm.Designer.cs` | Search + Print Comm issues |
| `Report\rptCommSearch.rdlc` | RDLC report used by `SearchComm` Print button |
| `frmReportView.cs` | WinForms report host (`LoadReport(dt, dataSetName, rdlcPath)`) |
| `Db.cs` | Reads `ConnectionStrings["DBCon"]` from `App.config` (PSDB LocalDB). Web uses `DBHelper` (`ConnectionStrings:DefaultConnection` → SupplyDB). |

Shared helpers `ClearForm.cs`, `ComboBoxHelper.cs`, `ValidationHelper.cs`:

- `ClearForm.ClearAllControls` is **not called** by these three forms. `Form1` has its own private `ClearForm`/`RecursiveClear`; `IssueCorrection` has its own `RefreshForm`/`ClearAllControls`; `SearchComm` has none.
- `ComboBoxHelper.SetLeftDropdown` is **not called** by these forms (pure WinForms drop-down positioning).
- `ValidationHelper.IsFormValid` is **not called** by these forms; `Form1` has its own `IsFormValid`; `IssueCorrection` has no field validation beyond two combo checks; `SearchComm` has none.
- `ThemeManager.ApplyTheme` / `UIHelper.SetGlobalBehavior` are cosmetic only (dark theme back color `#2C3E50`, accent `#00A5FF`, white labels). Reuse existing web layout/CSS.
- `GlobalData.CurrentUser` / user claims are **not** used by these forms. No audit/user columns are written.

---

## 0. Module navigation and business flow

### WinForms navigation

- `Main.btn_Com_Click` (sidebar button text **"Add Comm Details"**): clears `tabControl1`, adds 3 tabs and binds:
  - `tab_1` → `new Form1()` heading `[+] Add New Comm Details`
  - `tab_2` → `new IssueCorrection()` heading `[✎] Edit / Update`
  - `tab_3` → `new SearchComm()` heading `[🔍] Search Records`
- MDI menu: `addIssueDetailToolStripMenuItem_Click` opens `Form1`; `editIssueDetailToolStripMenuItem_Click` opens `IssueCorrection` (`ShowOrActivateForm<T>`).
- `SearchComm` opens only via the Comm Details tab strip.
- Legacy bug (do not reproduce): `Main.btn_Items_Click` also binds `IssueCorrection` and `SearchComm` into the Items tabs.

### Target web routes

`Services/NavCatalog.cs` **already contains** the intended Postal Stamp entries (module code `POSTALSTAMP`):

| Nav text | Controller | Action | Code |
|---|---|---|---|
| Add New Comm Details | `PSComm` | `Add` | `POSTALSTAMP` |
| Edit / Update Comm | `PSComm` | `Correction` | `POSTALSTAMP` |
| Search Comm Records | `PSComm` | `Search` | `POSTALSTAMP` |

Implement `PSCommController : BaseController` + `PSCommDAL`, views under `Views/PSComm/`. Every action starts with `if (!Can("POSTALSTAMP")) return AccessDenied();`. `PSCommDAL` is registered in `Program.cs` as scoped (same style as `PSFileDAL` / `PostalStampDAL`).

### Business flow

1. A File Index record is created in `FileIndex` with `FileType` 1–4 and `Status = 2` (Pending). Lookup meaning in PSDB: `1 = Commemorative`, `2 = Commemorative with Souvenir`, `3 = Special`, `4 = Souvenir`, `5 = General`, `6 = Other`.
2. **Add New Comm Details** (`Form1`) picks one pending file of type 1–4 (`Status = 2`), enters issue date, prices, designs, quantities and remarks. Save creates one `CommStamp` row (identity `IssueId`), one `Design` row, one `StockPrice` row, one `StockPhilQuantity` row (all keyed by the same `FileNo = FileIndex.Id`), sets `FileIndex.Status = 1` (Issued), and inserts a placeholder `StampImage` row keyed by the issue number text. Issue number (`n-YYYY`) is generated from the issue-date year.
3. **Edit / Update** (`IssueCorrection`) selects an existing `CommStamp` issue from a combo, loads the joined CommStamp + Design + StockPrice + StockPhilQuantity + StampImage + FileIndex data, then updates all of those rows (date, remarks, design numbers, prices, quantities, images, file subject). It does **not** change `IssueNo`, `FileNo` or `FileIndex.Status`.
4. **Search** (`SearchComm`) searches by free text (FileNo / FileSubject / IssueNo) and date range, shows a grid with a stamp-image thumbnail popup, and prints the filtered list via `rptCommSearch.rdlc`.

---

## 1. Form1 — Add New Comm Details

### 1.1 Purpose

Creates a new commemorative issue for an existing pending `FileIndex` row and sets that file's status to Issued (1).

### 1.2 UI fields (from `Form1.Designer.cs`)

Form: client 866×791, borderless, dark background; title label `label5` = "Add Commemorative Stamps Issue Details"; form `Text` = "Add Commemorative Issue". Save button `button1` text "Save".

| Control | Label / placeholder | Type | Initial / default | Constraints | Data source / enabled rule |
|---|---|---|---|---|---|
| `fileNoCmb` | label `label2` "File No:-" | ComboBox, `DropDownList` | `SelectedIndex = -1` | `DropDownWidth = 1000` (set on load) | `SELECT Id, (FileNo + ' - ' + FileSubject) AS FileDetail FROM FileIndex WHERE FileType IN (1,2,3,4) AND Status = 2 ORDER BY Id DESC`; DisplayMember `FileDetail`, ValueMember `Id`; enabled |
| `dateOfIssuePicker` | label `label3` "Date of Issue:- " | DateTimePicker, Short format, `RightToLeft = Yes` | Designer value `2026-01-12 18:48:00` (static design-time value); set to `DateTime.Now` by `ClearForm()` | date only in DB | enabled; `ValueChanged` regenerates `issueNo` |
| `issueNo` | label `label1` "issueNo" | TextBox, centered, `ReadOnly = true` | empty on first open (until date changes) | Tooltip: "Select the issue date. The issue number will be generated automatically." | generated `"{count+1}-{year}"`; not user editable |
| `stampPrice` | label `label9` "Stamp Price:-" | NumericUpDown | 0 | Min 0, Max 10000, DecimalPlaces 0 | Tag `stampcontroll`; enabled; mandatory > 0 |
| `souvenirPrice` | label `label10` "Souvenir Price:-" | NumericUpDown | 0 | Min 0, Max 10000 | `Enabled=false`; Tag `souveControll`; enabled only when selected FileType is 2 or 4; mandatory > 0 only when FileType = 2 |
| `FDCPrice` | label `label11` "FDC Price:-" | NumericUpDown | 0 | Min 0, Max 10000 | enabled; mandatory > 0 |
| `leafletPrice` | label `label12` "Leaflet Price:-" | NumericUpDown | 0 | Min 0, Max 10000 | enabled; mandatory > 0 |
| `postmarkPrice` | label `label17` "Postmark Price:-" | NumericUpDown | **1850** | Min 0, Max 10000 | Tooltip: "Change carefully because this value is the same in every issue."; enabled; **not** checked by validation |
| `stampDesignNUM` | label `label4` "Stamp Design No:-" | NumericUpDown | 0 | Min 0, Max default **100** (no Maximum set in designer), DB column `tinyint` (0–255) | enabled; mandatory > 0 |
| `souvenirDesignNUM` | label `label6` "Souvenir Design No:-" | NumericUpDown | 0 | Min 0, Max default 100 | `Enabled=false`; Tag `souveControll`; enabled only FileType 2/4; mandatory > 0 only FileType 2 |
| `stampQtyFC` | label `label8` "Stamp FreeofCost Qty:-" | NumericUpDown | 0 | Min 0, Max 1000000 | enabled; mandatory > 0 |
| `stampQty` | label `label18` "Stamp Qty:-" | NumericUpDown | 0 | Min 0, Max 1000000 | enabled; mandatory > 0 |
| `souvenirQty` | label `label16` "Souvenir Qty:-" | NumericUpDown | 0 | Min 0, Max 1000000 | `Enabled=false`; Tag `souveControll`; enabled only FileType 2/4; **not** checked by validation |
| `FDCQty` | label `label15` "FDC Qty:-" | NumericUpDown | 0 | Min 0, Max 1000000 | enabled; mandatory > 0 |
| `leafletQty` | label `label14` "Leaflet Qty:-" | NumericUpDown | 0 | Min 0, Max 1000000 | enabled; mandatory > 0 |
| `postmarkQty` | label `label13` "Postmark Qty:-" | NumericUpDown | 0 | Min 0, Max 1000000 | enabled; **not** checked by validation |
| `remarkTxt` | label `label7` "Remarks:-"; placeholder "Insert Remark if any" | multiline TextBox | empty | No `MaxLength` on control. DB limits: `CommStamp.Remarks` target nvarchar(1000) / source 500; `StockPrice.Remark` target 400 / source 200; `Design.DesignRemark` **nchar(20) target / nchar(10) source** | enabled; optional |
| `button1` | "Save" | Button | — | — | `Click += button1_Click` |
| `IssueMaxNo`, `nextIssueNolbl` | — | Label | empty, Size 0 | unused (never assigned) | — |
| `timer1` (1000 ms), `sqlCommand1`, `colorDialog1` | — | non-UI / unused | — | no handlers | dead code |

All NumericUpDown controls use WinForms defaults: `Minimum = 0`, `DecimalPlaces = 0`, increment 1. (Legacy UI therefore edits prices as whole numbers even though the DB stores decimal(10,2); see §6.5 recommendation.)

### 1.3 Load and event workflow

#### Form Load (`Form1_Load`)

1. `LoadData()` — fill `fileNoCmb` (SQL in §1.2), then `SelectedIndex = -1`, `DropDownWidth = 1000`.
2. `ThemeManager.ApplyTheme(this)` and `UIHelper.SetGlobalBehavior(this)` — cosmetic.
3. Exception during load: `MessageBox.Show("Load Error: " + ex.Message)`.
4. Note: `issueNo` is **not** generated on load; it stays empty until `dateOfIssuePicker` changes.

#### File selection changed (`fileNoCmb_SelectedIndexChanged`)

- Ignore if `SelectedValue == null` or `SelectedIndex == -1`.
- Read current file type:

```sql
SELECT FileType FROM FileIndex WHERE Id = @Id
```

  `@Id` = `fileNoCmb.SelectedValue` (int `FileIndex.Id`). Result assigned to `currentFileType` (int). Exceptions swallowed (`catch { }`).
- `bool shouldEnable = (currentFileType == 2 || currentFileType == 4);`
- Recursively enable/disable every control whose `Tag == "souveControll"` → `souvenirPrice`, `souvenirDesignNUM`, `souvenirQty`.
  - FileType 1 or 3: these three controls are disabled (they retain any value previously typed, default 0).
  - FileType 2 or 4: enabled.

#### Issue date changed (`dateOfIssuePicker_ValueChanged`)

```sql
SELECT COUNT(*) + 1 FROM CommStamp WHERE YEAR(DateOfIssue) = @SelectedYear
```

- `@SelectedYear` = `dateOfIssuePicker.Value.Year`.
- Result `nextCount`; `issueNo.Text = $"{nextCount}-{selectedYear}"` (e.g. `3-2026`).
- On error: `MessageBox.Show("Error: " + ex.Message)`.
- Notes/quirks:
  - Generation is `COUNT(*) + 1`, **not** `MAX(suffix) + 1`; it assumes issue numbers per year are contiguous 1..N.
  - Year is taken from `DateOfIssue` (the picker), not from the issue-number text.
  - Changing the File after the date does not regenerate the number; only changing the date does.
  - No unique constraint on `CommStamp.IssueNo` in source; two concurrent adds for the same year can compute the same number.
  - After a successful save, `ClearForm()` sets `dateOfIssuePicker.Value = DateTime.Now`; if that changes the date value, `ValueChanged` fires and `issueNo` shows the next number again even with no file selected.
  - In the web app initialise to **today** and always compute/recompute server-side (see §6).

### 1.4 Save workflow (`button1_Click`)

1. Run `IsFormValid()` (§1.5); return if false.
2. Open connection, `BeginTransaction()`.
3. Execute 6 steps in this exact order on the same connection/transaction:

**Step 1 — insert CommStamp and capture identity**

```sql
INSERT INTO CommStamp (IssueNo, FileNo, DateOfIssue, Remarks) 
VALUES (@IssueNo, @FileNo, @DateOfIssue, @Remarks);
SELECT SCOPE_IDENTITY();
```

| Parameter | Value |
|---|---|
| `@IssueNo` | `fullIssueNo = issueNo.Text.Trim()` (nvarchar) |
| `@FileNo` | `selectedFileId = (int)fileNoCmb.SelectedValue` (`FileIndex.Id`) |
| `@DateOfIssue` | `dateOfIssuePicker.Value` (DateTime → `date` column) |
| `@Remarks` | `remarkTxt.Text` |

`ExecuteScalar()` returns `newIssueId` (`CommStamp.IssueId`). Do not insert `IssueId` (identity).

**Step 2 — insert Design (only when step 1 returned a value)**

```sql
INSERT INTO Design (IssueNo, StampDesignNo, SouvenirDesignNo, DesignRemark) 
VALUES (@ino, @sd, @svd, @dremark)
```

| Parameter | Value |
|---|---|
| `@ino` | `newIssueId` (`CommStamp.IssueId`; despite the name, `Design.IssueNo` stores the integer `IssueId`) |
| `@sd` | `stampDesignNUM.Value` (decimal → tinyint) |
| `@svd` | `souvenirDesignNUM.Value` (0 for non-souvenir types) |
| `@dremark` | `remarkTxt.Text` (written to `nchar(10)` source / `nchar(20)` target → truncation risk, see §5) |

`Design.DesignId` is identity; do not insert it.

**Step 3 — insert StockPrice**

```sql
INSERT INTO StockPrice (FileNo, StampPrice, SouvenirPrice, FDCPrice, LeafletPrice, PostmarkPrice, Remark) 
VALUES (@FileID, @SP, @SvP, @FP, @LP, @PP, @Rem)
```

| Parameter | Value |
|---|---|
| `@FileID` | `selectedFileId` |
| `@SP` | `stampPrice.Value` |
| `@SvP` | `souvenirPrice.Value` |
| `@FP` | `FDCPrice.Value` |
| `@LP` | `leafletPrice.Value` |
| `@PP` | `postmarkPrice.Value` |
| `@Rem` | `remarkTxt.Text` |

**Step 4 — insert StockPhilQuantity**

```sql
INSERT INTO StockPhilQuantity 
                  (FileNo, StampQty, SouvenirQty, FDCQty, StampFCQty, LeafletQty, PostMarkQty) 
           VALUES (@FileID, @SQ, @SvQ, @FQ, @SFCQ, @LQ, @PQ)
```

| Parameter | Value |
|---|---|
| `@FileID` | `selectedFileId` |
| `@SQ` | `(int)stampQty.Value` → `StampQty` |
| `@SvQ` | `(int)souvenirQty.Value` → `SouvenirQty` |
| `@FQ` | `(int)FDCQty.Value` → `FDCQty` |
| `@SFCQ` | `(int)stampQtyFC.Value` → `StampFCQty` (free-of-cost qty) |
| `@LQ` | `(int)leafletQty.Value` → `LeafletQty` |
| `@PQ` | `(int)postmarkQty.Value` → `PostMarkQty` |

**Step 5 — mark FileIndex as issued**

```sql
UPDATE FileIndex SET Status = 1 WHERE Id = @Id
```

`@Id` = `selectedFileId`.

**Step 6 — create StampImage placeholder (keyed by the issue-number text)**

```sql
INSERT INTO StampImage (IssueNo) VALUES (@IssueNo)
```

`@IssueNo` = `fullIssueNo` (e.g. `3-2026`). **Critical: table `StampImage` is missing from both PSDB LocalDB and the target SupplyDB schema dump — see §5.**

4. `trans.Commit()`; `MessageBox.Show("All data is saved in tables..")`.
5. Refresh the pending-file combo: `LoadData()`.
6. `ClearForm()`:
   - `issueNo.Clear(); remarkTxt.Clear(); dateOfIssuePicker.Value = DateTime.Now; fileNoCmb.SelectedIndex = -1; currentFileType = 0;`
   - `RecursiveClear(this)`: every TextBox → `Text = ""`, every NumericUpDown → `Value = 0`.
   - Consequences: **all** numeric fields reset to 0 including `postmarkPrice` (loses its 1850 default after a save until page reload); souvenir controls stay in whatever Enabled state recursion leaves (the form reloads pending files, so selecting a file again re-evaluates).
7. Any exception: `trans.Rollback()`; `MessageBox.Show("Save Error (Data Rollbacked): " + ex.Message)`.
   - A missing `StampImage` table, duplicate `CommStamp.FileNo` (source has `UQ_CommStamp_FileNo`), or truncated remark column rolls back the whole save.

### 1.5 Validations and messages (exact order)

| # | Condition (`IsFormValid`) | MessageBox text |
|---|---|---|
| 1 | `fileNoCmb.SelectedValue == null` | `Please select a File Number.` |
| 2 | `string.IsNullOrEmpty(issueNo.Text) || !issueNo.Text.Contains("-")` | `Please enter Issue Number correctly (e.g., 20-25).` |
| 3 | `stampPrice.Value == 0 || stampDesignNUM.Value == 0` | `Stamp Price and Design Number are mandatory.` |
| 4 | `stampQtyFC.Value == 0 || stampQty.Value == 0` | `Free of Cast Stamp and Stamp Printing Qty are mandatory!` |
| 5 | `FDCPrice.Value == 0 || leafletPrice.Value == 0 || FDCQty.Value == 0 || leafletQty.Value == 0` | `FDC and Leaflet details are mandatory!` |
| 6 | `currentFileType == 2 && (souvenirPrice.Value == 0 || souvenirDesignNUM.Value == 0)` | `Souvenir Price and Design NO are mandatory for this File Type!` |

Not validated: `postmarkPrice` (can be 0), `postmarkQty`, `souvenirQty`, `remarkTxt`, design/quantity maximums (enforced only by the NumericUpDown ranges).

Other messages:

| Context | Message |
|---|---|
| Add success | `All data is saved in tables..` |
| Save exception | `Save Error (Data Rollbacked): ` + `ex.Message` |
| File combo load exception | `Load Error: ` + `ex.Message` |
| Issue-number generation exception | `Error: ` + `ex.Message` |

### 1.6 Tables / columns touched (Form1)

| Table | Operation | Columns written | Identity (never insert) |
|---|---|---|---|
| `CommStamp` | INSERT | `IssueNo`, `FileNo`, `DateOfIssue`, `Remarks` | `IssueId` |
| `Design` | INSERT | `IssueNo` (= new `IssueId`), `StampDesignNo`, `SouvenirDesignNo`, `DesignRemark` | `DesignId` |
| `StockPrice` | INSERT | `FileNo`, `StampPrice`, `SouvenirPrice`, `FDCPrice`, `LeafletPrice`, `PostmarkPrice`, `Remark` | none (`FileNo` is PK in PSDB) |
| `StockPhilQuantity` | INSERT | `FileNo`, `StampQty`, `SouvenirQty`, `FDCQty`, `StampFCQty`, `LeafletQty`, `PostMarkQty` | none (`FileNo` is PK/UQ in PSDB) |
| `FileIndex` | UPDATE | `Status = 1` where `Id = FileNo` | `Id` (read only) |
| `StampImage` | INSERT | `IssueNo` (text) | none known (table missing — see §5) |
| `FileIndex`, `FileType` | lookup only | — | — |

No timestamp/audit columns exist on these tables; no stored procedures/triggers are used.

---

## 2. IssueCorrection — Edit / Update Comm / Issue detail

### 2.1 Purpose

Select an existing `CommStamp` issue, view its linked Design, StockPrice, StockPhilQuantity, StampImage and FileIndex data, and update them in one transaction. There is no create or delete on this form.

### 2.2 UI fields (from `IssueCorrection.Designer.cs`)

Form: 750×961 borderless, `panel1` `AutoScroll = true`, dark background; title `label5` = **"Corection in Issue Details"** (sic).

| Control | Label / caption | Type | Initial / default | Constraints | Data source / enabled rule |
|---|---|---|---|---|---|
| `issuNoCmb` | *(no label)* — issue selector at top right | ComboBox, default DropDown style | `SelectedIndex = -1` | — | `SELECT IssueId, IssueNo FROM CommStamp ORDER BY IssueId DESC`; DisplayMember `IssueNo`, ValueMember `IssueId`; enabled; `SelectedIndexChanged` loads the record |
| `fileNoCmb` | label `label2` "File No:-" | ComboBox | `SelectedIndex = -1` | width 597 | `SELECT Id, FileNo, FileSubject FROM FileIndex`; DisplayMember `FileNo`, ValueMember `Id`; **`Enabled = false`** (selection is set programmatically to the issue's `CommStamp.FileNo`). `fileNoCmb_SelectedIndexChanged` exists in code but is **not wired** in the designer. |
| `textFileSubject` | label `label8` "File Subject:-" | multiline TextBox (597×73) | empty | No `MaxLength`; target `FileIndex.FileSubject` nvarchar(510), source nvarchar(255) | enabled, editable; loaded from `FileIndex.FileSubject`, saved back to `FileIndex.FileSubject` |
| `dateOfIssuePicker` | label `label3` "Date of Issue:- " | DateTimePicker, Short, `RightToLeft = Yes` | Designer `2025-12-14`; set from DB / `DateTime.Now` | date | enabled |
| `issueNo` | label `label1` "issueNo" | TextBox | empty | — | **`Enabled = false`**; displays `CommStamp.IssueNo` text (read-only). Not posted on save (used only as `StampImage` lookup text). |
| `stampDesignNUM` | label `label4` "Stamp Design No:-" | NumericUpDown | 0 | Min 0, Max default 100 (no Maximum set) | enabled; **no** `souveControll` tag |
| `souvenirDesignNUM` | label `label6` "Souvenir Design No:-" | NumericUpDown | 0 | Min 0, Max default 100 | `Enabled=false`; Tag `souveControll`; enabled only if FileType 2/4 |
| `stampPrice` | label `label9` "Stamp Price:-" | NumericUpDown | 0 | Min 0, Max 10000 | enabled |
| `souvenirPrice` | label `label10` "Souvenir Price:-" | NumericUpDown | 0 | Min 0, Max 10000 | `Enabled=false`; Tag `souveControll`; enabled only if FileType 2/4 |
| `FDCPrice` | label `label11` "FDC Price:-" | NumericUpDown | 0 | Min 0, Max 10000 | enabled |
| `leafletPrice` | label `label12` "Leaflet Price:-" | NumericUpDown | 0 | Min 0, Max 10000 | enabled |
| `postmarkPrice` | label `label17` "Postmark Price:-" | NumericUpDown | 0 | Min 0, Max 10000 | enabled (no 1850 default here; loaded from DB) |
| `stampQtyFC` | label `label19` "Stamp FOC Qty:-" | NumericUpDown | 0 | Min 0, Max 1000000 | enabled; Tag `stampcontroll` (not used for toggling) |
| `stampQty` | label `label18` "Stamp Qty:-" | NumericUpDown | 0 | Min 0, Max 1000000 | enabled |
| `souvenirQty` | label `label16` "Souvenir Qty:-" | NumericUpDown | 0 | Min 0, Max 1000000 | `Enabled=false`; Tag `souveControll`; enabled only if FileType 2/4 |
| `FDCQty` | label `label15` "FDC Qty:-" | NumericUpDown | 0 | Min 0, Max 1000000 | enabled |
| `leafletQty` | label `label14` "Leaflet Qty:-" | NumericUpDown | 0 | Min 0, Max 1000000 | enabled |
| `postmarkQty` | label `label13` "Postmark Qty:-" | NumericUpDown | 0 | Min 0, Max 1000000 | enabled |
| `pictureBox1` | label `label20` "Stamp Iamge" (sic) | PictureBox 290×81, border Fixed3D, hand cursor | empty | — | shows `StampImage.StampImagePath` if the file exists on disk; `Click` handler is empty |
| `btn_StampImage` | "Add " (trailing space) | Button 190×52 | — | OpenFileDialog filter `Images (*.jpg;*.png)|*.jpg;*.png` | enabled; picks image, stores local path in `selectedStampFilePath`, previews in `pictureBox1` (`StretchImage`) |
| `pictureBox2` | label `label21` "Souvenir Iamge" (sic) | PictureBox 290×81, border Fixed3D, hand cursor | empty | — | shows `StampImage.SouvenirImagePath` if file exists; no click handler |
| `btn_SouvenirImage` | "Add" | Button 190×52 | — | same file filter | Tag `souveControll` → enabled only FileType 2/4 (initially enabled until an issue is loaded); stores path in `selectedSouvenirFilePath`, previews in `pictureBox2` |
| `remarkTxt` | label `label7` "Remarks:-" | multiline TextBox 688×110 | empty | No `MaxLength`; target `CommStamp.Remarks` nvarchar(1000), source 500 | enabled; loaded from / saved to `CommStamp.Remarks` |
| `button1` | "Save" | Button | — | — | `Click += button1_Click` |
| `IssueMaxNo`, `nextIssueNolbl`, `timer1`, `colorDialog1` | — | unused | — | no handlers | dead code |
| `dbBindingSource` | — | BindingSource | `typeof(Db)` artifact | — | not used at runtime (combos are rebound to DataTables) |

### 2.3 Load and selection events

#### Form Load (`IssueCorrection_Load`)

1. `ThemeManager.ApplyTheme(this)` — cosmetic.
2. `LoadAllFiles()`:

```sql
SELECT Id, FileNo, FileSubject FROM FileIndex
```

   `fileNoCmb.DisplayMember = "FileNo"`, `ValueMember = "Id"`, `DataSource = dt`, `SelectedIndex = -1`.
   Error: `MessageBox.Show("Files Load Error: " + ex.Message)`.

3. `LoadAllIssueNumbers()`:

```sql
SELECT IssueId, IssueNo FROM CommStamp ORDER BY IssueId DESC
```

   `issuNoCmb.DisplayMember = "IssueNo"`, `ValueMember = "IssueId"`, `DataSource = dt`, `SelectedIndex = -1`.
   Error: `MessageBox.Show("Issues Load Error: " + ex.Message)`.

Both combos start unselected. (`fileNoCmb` is disabled; it exists so the code can set its selected value to the issue's file.)

#### Issue selection changed (`issuNoCmb_SelectedIndexChanged`)

```csharp
int selectedIssue = Convert.ToInt32(issuNoCmb.SelectedValue);
if (issuNoCmb.SelectedIndex == -1) return;   // guard is after the conversion
```

(`Convert.ToInt32(null)` returns 0, so the guard still works when nothing is selected; `SelectedValue` is the integer `IssueId` from `ValueMember`.)

```sql
SELECT C.FileNo, C.DateOfIssue, C.IssueNo, C.Remarks AS CommRemarks, 
       P.StampPrice, P.SouvenirPrice, P.FDCPrice, P.LeafletPrice, P.PostmarkPrice,
       Q.StampQty, Q.SouvenirQty, Q.FDCQty, Q.StampFCQty, Q.LeafletQty, Q.PostMarkQty,
       D.StampDesignNo, D.SouvenirDesignNo, F.FileType,
       S.StampImagePath, SouvenirImagePath,
       F.FileSubject
FROM CommStamp C 
LEFT JOIN StockPrice P ON C.FileNo = P.FileNo 
LEFT JOIN StockPhilQuantity Q ON C.FileNo = Q.FileNo
LEFT JOIN Design D ON C.IssueId = D.IssueNo
LEFT JOIN FileIndex F ON C.FileNo = F.Id
LEFT JOIN StampImage S on C.IssueNo = S.IssueNo
WHERE C.IssueId = @IssueNo
```

`@IssueNo` = selected `IssueId` (int). Reads the first row (`if (dr.Read())`), then closes reader. Error: `MessageBox.Show("Display Error: " + ex.Message)`.

Mapping of columns to controls:

| Column | Target | Notes |
|---|---|---|
| `F.FileType` | `currentFileType` | default 0 when DBNull; then `EnableSouveControls(this, currentFileType == 2 || currentFileType == 4)` → toggles all controls with Tag `souveControll`: `souvenirDesignNUM`, `souvenirPrice`, `souvenirQty`, `btn_SouvenirImage` |
| `C.FileNo` | `fileNoCmb.SelectedValue` | disabled combo; selects matching `FileIndex.Id` |
| `C.DateOfIssue` | `dateOfIssuePicker.Value` | `Convert.ToDateTime`, else `DateTime.Now` |
| `C.IssueNo` | `issueNo.Text` | disabled textbox (string, e.g. `2-2026`) |
| `F.FileSubject` | `textFileSubject.Text` | `dr["FileSubject"].ToString()` |
| `C.Remarks` (`CommRemarks`) | `remarkTxt.Text` | DBNull → `""` |
| `S.StampImagePath` | `pictureBox1.Image` | if non-empty and `System.IO.File.Exists(path)`, load via `Image.FromStream`; else null; SizeMode `StretchImage` |
| `S.SouvenirImagePath` | `pictureBox2.Image` | same; else null |
| `D.StampDesignNo` | `stampDesignNUM.Value` | Convert.ToDecimal, DBNull → 0 |
| `D.SouvenirDesignNo` | `souvenirDesignNUM.Value` | Convert.ToDecimal, DBNull → 0 |
| `P.StampPrice` | `stampPrice.Text` | `dr[...]?.ToString() ?? "0"` |
| `P.SouvenirPrice` | `souvenirPrice.Text` | same |
| `P.FDCPrice` | `FDCPrice.Text` | same |
| `P.LeafletPrice` | `leafletPrice.Text` | same |
| `P.PostmarkPrice` | `postmarkPrice.Text` | same |
| `Q.StampQty` | `stampQty.Text` | same |
| `Q.SouvenirQty` | `souvenirQty.Text` | same |
| `Q.FDCQty` | `FDCQty.Text` | same |
| `Q.StampFCQty` | `stampQtyFC.Text` | same |
| `Q.LeafletQty` | `leafletQty.Text` | same |
| `Q.PostMarkQty` | `postmarkQty.Text` | same |

Important notes:

- `selectedStampFilePath` / `selectedSouvenirFilePath` are **not** populated when an issue is loaded; they only get a value when the user picks a file in the current form session (they start as `string.Empty`).
- Because all joins are LEFT JOINs, an issue with missing Design/StockPrice/StockPhilQuantity/StampImage/FileIndex rows still loads (values become 0 / empty). In PSDB: 44 of 919 `CommStamp` rows have no `Design` row; 1 has no `StockPrice` / `StockPhilQuantity` row.
- The UI uses NumericUpDown (DecimalPlaces=0) for prices/quantities, so fractional DB values (e.g. `SouvenirPrice = -1.00` exists in PSDB) are rounded/clamped by the control; the legacy edit form cannot faithfully represent negative or fractional prices.

#### Image pickers

- `btn_StampImage_Click`: `OpenFileDialog`, `Filter = "Images (*.jpg;*.png)|*.jpg;*.png"`; on OK: `selectedStampFilePath = ofd.FileName; pictureBox1.Image = Image.FromFile(path); pictureBox1.SizeMode = StretchImage;`
- `btn_SouvenirImage_Click`: same for `selectedSouvenirFilePath` / `pictureBox2`.
- Paths are stored as absolute local Windows paths in `StampImage`.

### 2.4 Save workflow (`button1_Click`)

1. Guards:

```csharp
if (!(issuNoCmb.SelectedValue is int selectedIssueId)) { MessageBox.Show("Please select an Issue."); return; }
if (!(fileNoCmb.SelectedValue is int selectedFileId)) { MessageBox.Show("Please select a File."); return; }
```

   (`SelectedValue` comes from `ValueMember` `IssueId` / `Id`; boxed `int`. Note: legacy only checks that values are ints, not that the issue/file still exists.)
2. Begin transaction. Execute 6 updates in this exact order:

**Step 1 — CommStamp (date + remarks only)**

```sql
UPDATE CommStamp SET DateOfIssue=@Dt, Remarks=@Rm WHERE IssueId=@IsID
```

| Parameter | Value |
|---|---|
| `@Dt` | `dateOfIssuePicker.Value` |
| `@Rm` | `remarkTxt.Text` |
| `@IsID` | `selectedIssueId` |

**Step 2 — Design (design numbers only)**

```sql
UPDATE Design SET StampDesignNo=@SD, SouvenirDesignNo=@SvD WHERE IssueNo=@IsID
```

| Parameter | Value |
|---|---|
| `@SD` | `stampDesignNUM.Value` |
| `@SvD` | `souvenirDesignNUM.Value` |
| `@IsID` | `selectedIssueId` (matches `Design.IssueNo` = `CommStamp.IssueId`) |

**Step 3 — StockPrice (prices only; `Remark` is not updated)**

```sql
UPDATE StockPrice SET StampPrice=@SP, SouvenirPrice=@SvP, FDCPrice=@FP, 
LeafletPrice=@LP, PostmarkPrice=@PP WHERE FileNo=@FID
```

| Parameter | Value |
|---|---|
| `@SP` | `SafeDecimal(stampPrice.Text)` |
| `@SvP` | `SafeDecimal(souvenirPrice.Text)` |
| `@FP` | `SafeDecimal(FDCPrice.Text)` |
| `@LP` | `SafeDecimal(leafletPrice.Text)` |
| `@PP` | `SafeDecimal(postmarkPrice.Text)` |
| `@FID` | `selectedFileId` |

`SafeDecimal(text) = decimal.TryParse(text, out res) ? res : 0`.

**Step 4 — StockPhilQuantity (quantities only)**

```sql
UPDATE StockPhilQuantity SET StampQty=@SQ, SouvenirQty=@SvQ, FDCQty=@FQ, StampFCQty=@SFQ, 
LeafletQty=@LQ, PostMarkQty=@PQ WHERE FileNo=@FID
```

| Parameter | Value |
|---|---|
| `@SQ` | `SafeDecimal(stampQty.Text)` |
| `@SvQ` | `SafeDecimal(souvenirQty.Text)` |
| `@FQ` | `SafeDecimal(FDCQty.Text)` |
| `@SFQ` | `SafeDecimal(stampQtyFC.Text)` |
| `@LQ` | `SafeDecimal(leafletQty.Text)` |
| `@PQ` | `SafeDecimal(postmarkQty.Text)` |
| `@FID` | `selectedFileId` |

(Note the source parameter is `@SFQ` here, unlike Form1's `@SFCQ`; keep parameters consistent in the new DAL.)

**Step 5 — StampImage (paths)**

```sql
UPDATE StampImage SET StampImagePath=@stamppath, SouvenirImagePath=@souvenirpath
WHERE IssueNo=@IsID
```

| Parameter | Value |
|---|---|
| `@stamppath` | `selectedStampFilePath` (empty string unless user picked an image this session) |
| `@souvenirpath` | `selectedSouvenirFilePath` (empty string unless user picked an image this session) |
| `@IsID` | `issueNo.Text` (the issue-number **text**, e.g. `2-2026`, not the integer id) |

**Step 6 — FileIndex (file subject only)**

```sql
UPDATE FileIndex SET FileSubject=@FS WHERE Id=@FID
```

| Parameter | Value |
|---|---|
| `@FID` | `selectedFileId` |
| `@FS` | `textFileSubject.Text` |

3. `trans.Commit()`; `MessageBox.Show("All Tables Updated Successfully!")`.
4. `RefreshForm()`:
   - `issuNoCmb.SelectedIndex = -1; fileNoCmb.SelectedIndex = -1; dateOfIssuePicker.Value = DateTime.Now;`
   - `ClearAllControls(this)`: picture boxes → `Image = null`; TextBoxes → `Clear()`; NumericUpDown → `Value = numeric.Minimum` (0); ComboBoxes → `SelectedIndex = -1; Text = ""`; CheckBoxes → unchecked.
   - `issuNoCmb.Focus()`.
   - Note: combos are **not** reloaded; `LoadAllIssueNumbers` call is commented out in the source. Pending changes to `CommStamp` are visible only after re-opening/reloading.
5. Any exception: `trans.Rollback()`; `MessageBox.Show("Update Error: " + ex.Message)`.

### 2.5 Validations and messages

No field-level validation (no required checks for date, remarks, design numbers, prices or quantities; values are whatever the controls contain). Only:

| Context | Message |
|---|---|
| `issuNoCmb.SelectedValue` is not `int` | `Please select an Issue.` |
| `fileNoCmb.SelectedValue` is not `int` | `Please select a File.` |
| Save success | `All Tables Updated Successfully!` |
| Save exception | `Update Error: ` + `ex.Message` |
| Files combo load failure | `Files Load Error: ` + `ex.Message` |
| Issues combo load failure | `Issues Load Error: ` + `ex.Message` |
| Selection load failure | `Display Error: ` + `ex.Message` |

Critical legacy behaviors to consciously handle in the web conversion:

- **Image paths are wiped on save** unless the user re-picks both images each time, because `selectedStampFilePath` / `selectedSouvenirFilePath` are empty strings after load. Web must preserve existing paths when no new file is uploaded (fix, not bug-compatible).
- **No-op updates are reported as success**: if Design/StockPrice/StockPhilQuantity/StampImage rows are missing for the issue, the corresponding `UPDATE` affects 0 rows but the transaction still commits and shows success. (44 PSDB issues have no Design row.) Recommended web behavior: either upsert missing dependent rows or surface a clear warning; at minimum document the chosen behavior.
- **Disabled souvenir fields are still saved**: controls keep their loaded values while disabled for FileType 1/3, and the Save handler updates them unconditionally. In HTML, disabled inputs are not submitted; keep values in hidden fields or retain existing DB values server-side.
- **StampImage table is missing** in PSDB LocalDB and SupplyDB (§5), so Step 5 throws "Invalid object name 'StampImage'" and rolls back the entire correction save in the current databases.
- `Design.IssueNo` stores the integer `CommStamp.IssueId`; do not confuse with `CommStamp.IssueNo` (text issue number).
- No delete, clear or cancel button exists on this form.

### 2.6 Tables / columns touched (IssueCorrection)

| Table | Operation | Columns written | Condition | Identity |
|---|---|---|---|---|
| `CommStamp` | UPDATE | `DateOfIssue`, `Remarks` | `IssueId = selectedIssueId` | `IssueId` (never update) |
| `Design` | UPDATE | `StampDesignNo`, `SouvenirDesignNo` | `IssueNo = selectedIssueId` (`Design.IssueNo` = CommStamp.IssueId) | `DesignId` (never update) |
| `StockPrice` | UPDATE | `StampPrice`, `SouvenirPrice`, `FDCPrice`, `LeafletPrice`, `PostmarkPrice` | `FileNo = selectedFileId` | none; `Remark` untouched |
| `StockPhilQuantity` | UPDATE | `StampQty`, `SouvenirQty`, `FDCQty`, `StampFCQty`, `LeafletQty`, `PostMarkQty` | `FileNo = selectedFileId` | none |
| `StampImage` | UPDATE | `StampImagePath`, `SouvenirImagePath` | `IssueNo = issueNo.Text` (text) | none known (missing table) |
| `FileIndex` | UPDATE | `FileSubject` | `Id = selectedFileId` | `Id` never changed |
| `CommStamp`, `StockPrice`, `StockPhilQuantity`, `Design`, `FileIndex`, `StampImage` | SELECT (join) | — | `IssueId = selectedIssueId` | — |
| `FileIndex` | LOOKUP SELECT | `Id`, `FileNo`, `FileSubject` | all rows | — |

No timestamp/audit columns are touched.

---

## 3. SearchComm — Search and Print Commemorative Issues

### 3.1 Purpose

Search existing `CommStamp` issues by free text and/or issue-date range, display results in a grid with a hover preview of the stamp image, and print the filtered list using `rptCommSearch.rdlc`.

### 3.2 UI fields (from `SearchComm.Designer.cs`)

Form: 968×720 borderless (maximized at runtime), dark background. `panel1` (top, 216 high) contains filters; `panel2` (fill) contains the grid.

| Control | Label / text | Type | Initial / default | Constraints | Notes |
|---|---|---|---|---|---|
| `label3` | "Search Commemorative Issue" | Label | — | title | — |
| `txtSearch` | label `label1` "Search" | TextBox (394×29) | empty | No MaxLength | `TextChanged`: live search on every keystroke; empty text clears grid |
| `exportBtn` | "Print" | Button (169×46) | enabled | — | `Click += exportBtn_Click` |
| `searchBtn` | "Search" | Button (169×46) | **`Enabled = false`** | — | `Click += searchBtn_Click`; only enabled after toggling `checkBox1` |
| `checkBox1` | "Search by Date" | CheckBox | unchecked | — | `CheckedChanged` toggles `dtpFrom`/`dtpTo` and `searchBtn` |
| `From` (label) + `dtpFrom` | "From" | DateTimePicker (114×29), `Format = Custom` (empty `CustomFormat`), `RightToLeft` default | Designer value `1947-01-14 09:52:00`, **`Enabled = false`** | date | from-date for between filter |
| `label2` + `dtpTo` | "To" | DateTimePicker (114×29), Short format | runtime `DateTime.Now` (designer no value), **`Enabled = false`** | date | to-date for between filter |
| `dgvResults` | — | DataGridView, `ReadOnly = true`, `AutoGenerateColumns = true`, Dock Fill, cell font Segoe UI 12 | no data source on load | — | event `CellMouseEnter` / `CellMouseLeave`; header style back color `#2C3E50`, white text |
| `picPopup` | — | PictureBox 690×357, `SizeMode = Zoom`, `Visible = false` | hidden | — | large hover preview of the stamp image; on hover is reassigned to the form (`picPopup.Parent = this`), `BringToFront()` |

### 3.3 Events and behavior

#### Form Load (`SearchComm_Load`)

- `ThemeManager.ApplyTheme(this)`; `dgvResults.AutoGenerateColumns = true`. No initial query is run; grid is empty.

#### `checkBox1_CheckedChanged`

- When **checked**:
  - `searchBtn.Enabled = true;`
  - `txtSearch.Text = "";` (triggers `txtSearch_TextChanged` → clears grid because text is empty)
  - `dtpFrom.Enabled = true; dtpTo.Enabled = true;`
  - `dtpFrom.Focus(); dtpFrom.Select();`
  - No search is executed automatically. `dtpFrom` keeps its current value (initially 1947-01-14, or reset to 1947-08-14 after an uncheck).
- When **unchecked**:
  - `dtpFrom.Value = new DateTime(1947, 8, 14);`
  - `dtpTo.Value = DateTime.Today;`
  - `dtpFrom.Enabled = false; dtpTo.Enabled = false;`
  - `searchBtn.Enabled = true;`
  - No search is executed and the grid is not cleared. From now on the Search button stays enabled (legacy quirk; initially disabled until the checkbox is toggled).

#### `searchBtn_Click`

- `SearchData(txtSearch.Text, dtpFrom.Value, dtpTo.Value);`

#### `txtSearch_TextChanged`

- If `string.IsNullOrEmpty(txtSearch.Text)`: `dgvResults.DataSource = null; return;` (grid cleared, no query).
- Otherwise: `SearchData(txtSearch.Text, dtpFrom.Value, dtpTo.Value);` on **every keystroke** (synchronous DB query + image file reads).

#### `SearchData(string searchTerm, DateTime fromDate, DateTime toDate)`

```sql
SELECT 
    c.IssueId, c.IssueNo, c.DateOfIssue, 
    f.FileNo AS [FileNumber], t.FileType AS [IssueType], 
    f.FileSubject, p.StampPrice, p.SouvenirPrice, c.Remarks,
    s.StampImagePath, SouvenirImagePath -- Path yahan se aayega
 FROM CommStamp c 
 INNER JOIN FileIndex f ON c.FileNo = f.Id 
 LEFT JOIN StockPrice p ON c.FileNo = p.FileNo 
 LEFT JOIN FileType t ON f.FileType = t.Id 
 LEFT JOIN StampImage s ON c.IssueNo = s.IssueNo -- Image table join kiya
 WHERE (c.DateOfIssue BETWEEN @fromDate AND @toDate) 
 AND (f.FileNo LIKE @search OR f.FileSubject LIKE @search OR c.IssueNo LIKE @search)
```

| Parameter | Value |
|---|---|
| `@search` | `"%" + searchTerm + "%"` |
| `@fromDate` | `fromDate.Date` (DateTime midnight) |
| `@toDate` | `toDate.Date.AddDays(1).AddTicks(-1)` (end of the To-date day, e.g. `2026-12-26 23:59:59.9999999`) |

Behavior details:

- **No `ORDER BY`** in the query (results come back in arbitrary/SQL-chosen order; add deterministic ordering in the web version, see §6.5).
- Filters always include **both** the date range and the text term. With the checkbox unchecked, dates stay at 1947-01-14 (initial) or 1947-08-14..today (after unchecking), so effectively all records pass the date filter.
- Text `LIKE` is applied to `FileIndex.FileNo`, `FileIndex.FileSubject` and `CommStamp.IssueNo`; wildcard characters typed by the user (`%`, `_`, `[`) are passed through literally to LIKE (SQL wildcards active). Case-insensitive under the DB default collation.
- `INNER JOIN FileIndex` excludes orphan CommStamps; `LEFT JOIN StockPrice` supplies `StampPrice` / `SouvenirPrice` (NULL if missing); `LEFT JOIN FileType` supplies the human text `IssueType` (e.g. "Commemorative", "Commemorative with Souvenir", "Special", "Souvenir"); `LEFT JOIN StampImage` supplies image paths (fails on current DBs because `StampImage` does not exist — whole search throws and shows `Search Error: Invalid object name 'StampImage'.`).
- After filling `DataTable dt`, code adds a `Picture` column of type `byte[]` and for each row: if `StampImagePath` is non-empty and `File.Exists(path)` → `row["Picture"] = File.ReadAllBytes(path)` (local server file read). Missing files leave DBNull (blank cell).
- Binds `dgvResults.DataSource = dt`.
- If `dt.Rows.Count > 0`:
  - hide `StampImagePath` and `IssueId` columns (`Visible = false`);
  - configure `Picture` column: `ImageLayout = Zoom`, `HeaderText = "Stamp"`, `Width = 60`;
  - `dgvResults.RowTemplate.Height = 60`;
  - `dgvResults.Columns["FileSubject"].Width = 400`.
- Exception: `MessageBox.Show("Search Error: " + ex.Message)`.
- Note `SouvenirImagePath` is selected but never used by `SearchData` (it remains a visible auto-generated text column in the grid; legacy quirk).

#### Result grid columns (auto-generated order from SELECT, then `Picture`)

| # | Column | Header (auto) | Visible | Notes |
|---|---|---|---|---|
| 1 | `IssueId` | `IssueId` | hidden | key |
| 2 | `IssueNo` | `IssueNo` | visible | e.g. `2-2026` |
| 3 | `DateOfIssue` | `DateOfIssue` | visible | DateTime from date column |
| 4 | `FileNumber` | `FileNumber` | visible | alias of `FileIndex.FileNo` (text, e.g. `Ps.3-4/2026`) |
| 5 | `IssueType` | `IssueType` | visible | `FileType.FileType` name |
| 6 | `FileSubject` | `FileSubject` | visible | width 400 |
| 7 | `StampPrice` | `StampPrice` | visible | decimal |
| 8 | `SouvenirPrice` | `SouvenirPrice` | visible | decimal |
| 9 | `Remarks` | `Remarks` | visible | `CommStamp.Remarks` |
| 10 | `StampImagePath` | `StampImagePath` | hidden | local disk path |
| 11 | `SouvenirImagePath` | `SouvenirImagePath` | visible (legacy quirk) | local disk path text |
| 12 | `Picture` | `Stamp` (width 60) | visible | byte[] image, Zoom, row height 60 |

#### Hover preview (`dgvResults_CellMouseEnter` / `CellMouseLeave`)

- On mouse enter over a cell whose column name is `Picture` with `RowIndex >= 0` and non-null / non-DBNull value:
  - load `byte[]` into `picPopup.Image` via `MemoryStream`;
  - set parent to form and bring to front;
  - position at `posX = mousePos.X - picPopup.Width - 20`, `posY = mousePos.Y - 100`; if `posX < 0` then `posX = mousePos.X + 20`;
  - `picPopup.Visible = true`.
- On `CellMouseLeave`: `picPopup.Visible = false` (hides for any cell leave).

### 3.4 Print / Report workflow (`exportBtn_Click`)

- If `dgvResults.DataSource == null`: `MessageBox.Show("Pehle search karein taake data grid mein aa jaye.")` and return. (Note: a search that returned 0 rows still binds a DataTable, so DataSource is non-null and printing proceeds with zero rows.)
- Otherwise:
  1. `DataTable dt = ((DataTable)dgvResults.DataSource).Copy();`
  2. Add three string columns: `SearchCriteria`, `FromDate`, `ToDate`.
  3. If `dt.Rows.Count > 0`, set on **row 0 only**:
     - `SearchCriteria = "Search Results for: " + txtSearch.Text`
     - `FromDate = dtpFrom.Value.ToString("dd-MMM-yyyy")`
     - `ToDate = dtpTo.Value.ToString("dd-MMM-yyyy")`
  4. Report path: `Path.Combine(Application.StartupPath, "Report", "rptCommSearch.rdlc")`.
  5. `frmReportView.LoadReport(dt, "dtCommSearch", rpath); reportForm.Show();`
     - `frmReportView.LoadReport(dataSource, dataSetName, reportPath, parameters = null)` resets viewer, sets `ReportPath`, clears DataSources, adds `new ReportDataSource(dataSetName, dataSource)`, sets optional parameters, refreshes. No parameters are passed here.

### 3.5 Messages (SearchComm)

| Context | Message |
|---|---|
| Query/file-read exception | `Search Error: ` + `ex.Message` |
| Print clicked with `dgvResults.DataSource == null` | `Pehle search karein taake data grid mein aa jaye.` (Urdu: "Search first so data comes into the grid.") |
| Report viewer load exception (in `frmReportView`) | `Error: ` + `ex.Message` |

### 3.6 Tables / columns touched (SearchComm)

Read-only SELECT only: `CommStamp` (`IssueId`, `IssueNo`, `DateOfIssue`, `FileNo`, `Remarks`), `FileIndex` (`Id`, `FileNo`, `FileSubject`, `FileType`), `StockPrice` (`FileNo`, `StampPrice`, `SouvenirPrice`), `FileType` (`Id`, `FileType`), `StampImage` (`IssueNo`, `StampImagePath`, `SouvenirImagePath`). No writes, no identities involved.

---

## 4. RDLC report — `Report\rptCommSearch.rdlc`

Used only by `SearchComm` Print button. Dataset name: **`dtCommSearch`**. No report parameters (`ReportParameters` empty).

Source path: `D:\C_Sharp_Project\PostalStampBranch\FileIndex\Report\rptCommSearch.rdlc`.

### Dataset fields declared in RDLC

| RDLC field | Data type | Supplied by `dt` column | Used in report |
|---|---|---|---|
| `Id` | String | **not present** — query/DataTable has `IssueId`, not `Id` | not used by any expression (harmless declaration; ignore or map `Id = IssueId` in web) |
| `IssueNo` | String | `IssueNo` | detail column |
| `DateOfIssue` | String | `DateOfIssue` | detail column, formatted `dd,MM,yy` |
| `FileNumber` | String | `FileNumber` | detail column |
| `FileSubject` | String | `FileSubject` | detail column |
| `StampPrice` | String | `StampPrice` | detail column |
| `SouvenirPrice` | String | `SouvenirPrice` | detail column |
| `Remarks` | String | `Remarks` | detail column |
| `SearchCriteria` | String | added by code | title line |
| `FromDate` | String | added by code | title line |
| `ToDate` | String | added by code | title line |

Extra DataTable columns (`IssueId`, `IssueType`, `StampImagePath`, `SouvenirImagePath`, `Picture`) are ignored by the report.

### Layout / content

- Page: Landscape, `11.69in × 8.27in` (A4 landscape); margins Left/Right `0.25in`, Top/Bottom `1in`.
- Single Tablix (`Tablix1`, dataset `dtCommSearch`), 2 header/detail rows, 8 columns with widths:

| # | Header text | Width | Detail expression |
|---|---|---|---|
| 1 | `Sr#` | 1 in | `=RowNumber(Nothing)` |
| 2 | `Issue No` | 1 in | `=Fields!IssueNo.Value` |
| 3 | `File Number` | 1 in | `=Fields!FileNumber.Value` |
| 4 | `Date Of Issue` | 1 in | `=Format(Fields!DateOfIssue.Value,"dd,MM,yy")` |
| 5 | `File Subject` | 4.10417 in | `=Fields!FileSubject.Value` |
| 6 | `Stamp Price` | 0.83333 in | `=Fields!StampPrice.Value` |
| 7 | `Souvenir Price` | 0.58333 in | `=Fields!SouvenirPrice.Value` |
| 8 | `Remarks` | 1.44792 in | `=Fields!Remarks.Value` |

- Title/header textbox (`Textbox8`):
  - line 1: `Report on Commemorative Stamp Issues`
  - line 2: `Filtered by " =First(Fields!SearchCriteria.Value, "dtCommSearch") " - Period: =Fields!FromDate.Value to =Fields!ToDate.Value`
  - With the code in §3.4 this renders as: `Filtered by "Search Results for: <q>" - Period: <dd-MMM-yyyy> to <dd-MMM-yyyy>`.

### Suggested web report

- `GET /PSComm/SearchReport` accepts the same search parameters (`q`, `from`, `to`, `searchByDate`) and re-runs the search query (do not rely on grid state).
- View `Views/PSComm/SearchReport.cshtml` (print-friendly, `window.print()` button and/or PDF) renders title with `SearchCriteria = "Search Results for: " + q`, `FromDate`/`ToDate` as `dd-MMM-yyyy` (InvariantCulture), 8 columns above, `Sr#` as 1-based row index, `DateOfIssue` formatted `dd,MM,yy`.
- If no search has been submitted, show message `Pehle search karein taake data grid mein aa jaye.` (or redirect to Search); zero-row searches may render an empty report with headers.
- `Rows` can be `IEnumerable<PSCommSearchRow>`; no images are printed.

---

## 5. Schema comparison, missing objects and risks

Target schema reference: `C:\Users\Shauk\AppData\Local\Temp\opencode\ps_merge\supplydb_schema.txt` (SupplyDB). Source schema inspected read-only on `(localdb)\MSSQLLocalDB`, database `PSDB`.

### 5.1 Tables used by this module

| Table | PSDB source (verified) | SupplyDB target (dump) | Action needed |
|---|---|---|---|
| `CommStamp` | `IssueId` int identity PK; `IssueNo` nvarchar(50) NOT NULL; `FileNo` int NOT NULL (UQ `UQ_CommStamp_FileNo`, FK→`FileIndex.Id`); `DateOfIssue` date NOT NULL; `Remarks` nvarchar(500) NULL | `IssueId` int identity; `IssueNo` nvarchar(100) NOT NULL; `FileNo` int NOT NULL; `DateOfIssue` date NOT NULL; `Remarks` nvarchar(1000) NULL; FK `FD_CommStamp_FileIndex` | Compatible. Insert omits `IssueId`. `IssueNo`/`Remarks` wider in target. Verify unique index on `FileNo` exists in target. |
| `Design` | `DesignId` int identity PK; `IssueNo` int NOT NULL (FK→`CommStamp.IssueId`); `StampDesignNo` tinyint NOT NULL; `SouvenirDesignNo` tinyint NOT NULL; `DesignRemark` **nchar(10)** NULL | `DesignId` int identity; `IssueNo` int NOT NULL; `StampDesignNo` tinyint NOT NULL; `SouvenirDesignNo` tinyint NOT NULL; `DesignRemark` **nchar(20)** NULL; FK `FK_Design_CommStamp` | Compatible. Insert omits `DesignId`. `DesignRemark` still far too narrow vs `remarkTxt` (see 5.3). |
| `StockPrice` | `FileNo` int PK (FK→`CommStamp.FileNo`, FK→`FileIndex.Id`); `StampPrice`/`SouvenirPrice`/`FDCPrice`/`LeafletPrice`/`PostmarkPrice` decimal(10,2) NOT NULL defaults 0; `Remark` nvarchar(200) NOT NULL default `''` | `FileNo` int; same 5 decimal price columns; `Remark` nvarchar(400) NULL; FKs `FK_StockPrice_CommStamp`, `FK_StockPrice_FileIndex` | Compatible. Insert/update order matters: `CommStamp` row must exist first (FK). Verify PK/UQ on `FileNo` in target. |
| `StockPhilQuantity` | `FileNo` int PK/UQ (FK→`CommStamp.FileNo`, FK→`FileIndex.Id`); `StampQty`, `SouvenirQty`, `FDCQty`, `StampFCQty`, `LeafletQty`, `PostMarkQty` int NOT NULL default 0 | `FileNo` int; same 6 int quantity columns; FKs `FK_Qty_CommStamp`, `FK_Qty_FileIndex` | Compatible. Verify PK/UQ on `FileNo` in target. |
| `StampImage` | **DOES NOT EXIST** in PSDB LocalDB (`Invalid object name 'StampImage'`; `sys.tables` has no such table). Referenced only by these three forms. | **NOT in SupplyDB schema dump.** | **BLOCKER — must be created before these scripts can work** (see 5.2). |
| `FileIndex` | `Id` int identity PK; `FileNo` nvarchar(150); `FileType` tinyint; `FileSubject` nvarchar(255); `DateOfCreation` datetime2 NULL; `Status` tinyint; `Remark` nvarchar(255) NULL | `Id` int identity; `FileNo` nvarchar(300); `FileType` tinyint; `FileSubject` nvarchar(510); `DateOfCreation` datetime2 NULL; `Status` tinyint; `Remark` nvarchar(510) NULL | Compatible. Writes: `Status` (Add → 1) and `FileSubject` (Correction). |
| `FileType` | `Id` tinyint identity; `FileType` nvarchar(200) NULL; `Remarks` nvarchar(1000) NULL. Values: 1 Commemorative, 2 Commemorative with Souvenir, 3 Special, 4 Souvenir, 5 General, 6 Other | `Id` tinyint identity; `FileType` nvarchar(400) NULL; `Remarks` nvarchar(2000) NULL | Lookup only (`SearchComm` returns `IssueType`). No writes. |
| `Status` | `Id` tinyint identity; `Status` nvarchar(50); `Remark` nvarchar(500). Values: 1 Issued, 2 Pendding, 3 not relating to CommFile | **Different shape:** `StatusID` int, `StatusName` nvarchar(100), `Description` nvarchar(400) | Not queried by these forms (they hard-code `FileIndex.Status = 2` for pending and `1` for issued), but note naming/column mismatch for other modules/migration. |

Other lookup tables not used here (`SupplyType`, `DispatchType`, `BPS`, etc. are unrelated to these three forms). `FileIndex2` is not used by these forms.

### 5.2 Missing `StampImage` table (critical)

Usage proves the expected shape (no identity, keyed by issue-number text):

- `Form1`: `INSERT INTO StampImage (IssueNo) VALUES (@IssueNo)` (`@IssueNo` = text `IssueNo`, e.g. `1-2026`).
- `IssueCorrection`: `SELECT S.StampImagePath, SouvenirImagePath ... LEFT JOIN StampImage S on C.IssueNo = S.IssueNo`; `UPDATE StampImage SET StampImagePath=@stamppath, SouvenirImagePath=@souvenirpath WHERE IssueNo=@IsID` (`@IsID` = `CommStamp.IssueNo` text).
- `SearchComm`: `LEFT JOIN StampImage s ON c.IssueNo = s.IssueNo`, selects `StampImagePath`, `SouvenirImagePath`.

Suggested target migration (confirm with DBA; no source DDL exists):

```sql
CREATE TABLE dbo.StampImage (
    IssueNo          nvarchar(100) NOT NULL,
    StampImagePath   nvarchar(500) NULL,
    SouvenirImagePath nvarchar(500) NULL,
    CONSTRAINT PK_StampImage PRIMARY KEY (IssueNo)
);
```

- `IssueNo` length should match target `CommStamp.IssueNo` nvarchar(100) (source was 50) so the join is type-compatible.
- No FK is defined in source (it could only reference `CommStamp.IssueNo`, which is not unique in source; PSDB has no duplicate `CommStamp.IssueNo` values at present, but add a unique index on `CommStamp.IssueNo` first if an FK is desired).
- Semantics of columns: absolute Windows file paths (`C:\...\stamp.jpg`) in legacy. For the web app store server-side relative paths / URLs instead (e.g. `uploads/postalstamp/issues/{issueNo}/stamp.jpg`), not client paths.
- Without this table: Add save rolls back (`Invalid object name 'StampImage'`), Correction save rolls back, and every Search throws `Search Error: Invalid object name 'StampImage'`.
- Defensive option if DBA refuses the table: make the DAL tolerate its absence (skip StampImage insert/update; conditionally join using `OBJECT_ID('dbo.StampImage') IS NOT NULL` / separate query). Not legacy-compatible with image features; note as a deliberate fallback.

### 5.3 Length / truncation mismatches

| Value written | Source column | Target column | Notes |
|---|---|---|---|
| `remarkTxt.Text` → `Design.DesignRemark` | nchar(10) | nchar(20) | Form1 writes the full `remarkTxt.Text` here. SQL Server (`ANSI_WARNINGS ON`, SqlClient default) raises error 2628 ("String or binary data would be truncated") when the text exceeds the column width, rolling back the whole Add save. In practice legacy users could not save remarks longer than 10 chars on PSDB. Target allows 20 only. Web should either widen `Design.DesignRemark` to `nvarchar(1000)` (recommended, matches `CommStamp.Remarks`) or intentionally truncate to 20 chars; validate length in the UI. |
| `remarkTxt.Text` → `StockPrice.Remark` | nvarchar(200) | nvarchar(400) | Form1 inserts full remark; same truncation error risk if longer. Validate/limit. |
| `remarkTxt.Text` → `CommStamp.Remarks` | nvarchar(500) | nvarchar(1000) | Form1 inserts / Correction updates. Validate max length (target 1000, legacy 500). |
| `issueNo` → `CommStamp.IssueNo` | nvarchar(50) | nvarchar(100) | Generated `n-YYYY` is tiny; generated from count, no issue. |
| `textFileSubject` → `FileIndex.FileSubject` | nvarchar(255) | nvarchar(510) | Correction updates; multiline TextBox has no MaxLength. Enforce e.g. 255 (legacy) or 510 (target). |
| Image paths → `StampImage.*` | unknown (table absent) | nvarchar(500) suggested | Legacy absolute paths may exceed practical web lengths; store relative URLs. |

No other column name/type mismatches were found between source and target for tables used by these forms. Table/column casing differences (`PostMarkQty`, `PostmarkPrice`) are consistent in both.

### 5.4 Identity columns (never insert explicitly)

| Table | Identity column |
|---|---|
| `CommStamp` | `IssueId` (retrieve via `SCOPE_IDENTITY()` / `OUTPUT INSERTED.IssueId`) |
| `Design` | `DesignId` |
| `FileIndex` | `Id` (not inserted by these forms; used as `FileNo` FK) |
| `FileType` | `Id` (lookup only) |

`StockPrice.FileNo`, `StockPhilQuantity.FileNo` and `StampImage.IssueNo` are **not** identities — they are supplied from the selected `FileIndex.Id` / generated issue text.

### 5.5 Data observations from PSDB (for verification / migration)

- Row counts: `CommStamp` 919, `Design` 875, `StockPrice` 918, `StockPhilQuantity` 918, `FileIndex` 961, `FileIndex2` 944, `FileType` 6.
- Max identities: `CommStamp.IssueId` 4090, `Design.DesignId` 4003, `FileIndex.Id` 987 (ensure SupplyDB identity seeds continue above migrated maxima).
- `FileIndex` pending (`Status = 2`, FileType 1–4): 17 rows of type 1 + 8 rows of type 2 = 25 pending files; types 3 and 4 have no pending rows currently. No pending file already has `CommStamp`/`StockPrice`/`StockPhilQuantity` rows.
- Issued (`Status = 1`): type 1 = 823, type 2 = 10, type 3 = 82, type 4 = 4. Type 5/6 have status 3.
- No duplicate `CommStamp.IssueNo` and no duplicate `CommStamp.FileNo` in PSDB. Issue numbers per year currently match `COUNT(*)` (2025: 28 records `1-2025`..`28-2025`; 2026: 2 records `1-2026`, `2-2026`; historical 1948 starts at `2-1948`).
- 44 `CommStamp` rows have no matching `Design` row; 1 row has no `StockPrice`/`StockPhilQuantity`; no orphan `Design` rows. `StockPrice.SouvenirPrice = -1.00` exists in PSDB (UI restricts to ≥ 0).
- Sample `FileIndex` pending records: `Id 987` `Ps.3-4/2026` type 2, `Id 986` `Ps.3-3/2026` type 1, etc. (latest first).

---

## 6. Suggested ASP.NET Core MVC implementation

### 6.1 Controller — `Controllers/PSCommController.cs`

Follow `PSFileController` conventions: sealed class, `: BaseController`, `ModuleCode = "POSTALSTAMP"`, `if (!Can(ModuleCode)) return AccessDenied();` on every action, TempData `Success`/`Error` for messages, PRG redirects, no raw SQL exception text shown to users (log details).

| HTTP | Route | Action | Purpose / get | Post / return |
|---|---|---|---|---|
| GET | `/PSComm/Add` | `Add()` | Load pending files (`FileType IN (1,2,3,4) AND Status = 2`), default `DateOfIssue = Today`, compute `IssueNo` for that year, view model with `PostmarkPrice = 1850` default and all other numbers 0 | `View(model)` → `Add.cshtml` |
| GET | `/PSComm/NextIssueNo?year=2026` (or `?date=yyyy-MM-dd`) | `NextIssueNo(int year)` | JSON `{ issueNo: "3-2026" }` for the date-picker `change` event (replaces `dateOfIssuePicker_ValueChanged` DB call); validate year 1900..2100 | `Json(new { issueNo })` |
| POST | `/PSComm/Add` | `Add(PSCommAddViewModel model)` | Server re-validates all legacy rules; server derives FileType/FileId from DB (never trust client FileType); recomputes IssueNo for `model.DateOfIssue.Year` inside transaction (or validates hidden one against DB); transaction of 6 statements (§1.4); map duplicate key/truncation errors to friendly ModelState/TempData messages | Success: `TempData["Success"] = "All data is saved in tables.."`; `RedirectToAction(nameof(Add))`. Failure: re-populate `PendingFiles`, `return View(model)` |
| GET | `/PSComm/Correction?issueId=` | `Correction(int? issueId)` | Load issue combo (`IssueId`, `IssueNo` ordered `IssueId DESC`). If `issueId` supplied (or from first selection) load joined detail (§2.3) and file info; optionally `IssueNo = issueNo` read-only. If no `issueId`, blank page with only combo populated. | `View(model)` → `Correction.cshtml` |
| GET | `/PSComm/IssueDetails?issueId=4090` | `IssueDetails(int issueId)` | Optional JSON or `_IssueDetail.cshtml` partial for combo `change` without full reload; returns detail fields, `isSouvenirType` (`FileType is 2 or 4`), image URLs, `issueNoText` | JSON / partial |
| POST | `/PSComm/Correction` | `Correction(PSCommEditViewModel model)` | `[ValidateAntiForgeryToken]`, `enctype="multipart/form-data"`. Validate `IssueId` exists (`"Please select an Issue."`), derive `FileId`, `IssueNo` text, `FileType`, old image paths from DB (not from hidden fields); validate lengths/ranges; save uploaded images (if any) else preserve existing paths; transaction of 6 updates (§2.4); handle 0-row updates explicitly | Success: `TempData["Success"] = "All Tables Updated Successfully!"`; `RedirectToAction(nameof(Correction))` (clears selection like `RefreshForm`) or redirect with `issueId` to keep loaded record |
| GET | `/PSComm/Search` | `Search(string? q, DateOnly? from, DateOnly? to, bool searchByDate = false, bool search = false)` | Render filters. Defaults: `FromDate = 1947-08-14` (legacy initial 1947-01-14; both predate first issue 1948), `ToDate = today`, `SearchByDate = searchByDate`, `q`. Run DAL search only when a search was requested (`search == true`, or non-empty `q` for live search, or explicit params); otherwise show empty grid like WinForms | `View(model)` → `Search.cshtml` |
| GET | `/PSComm/SearchReport?q=&from=&to=&searchByDate=` | `SearchReport(...)` | Re-run search for print; `SearchCriteria = "Search Results for: " + q`; FromDate/ToDate `dd-MMM-yyyy`; return print-friendly view (or PDF) | `View(model)` → `SearchReport.cshtml` |
| GET | `/PSComm/Image?issueId=4090&kind=stamp` | `Image(...)` | Optional: stream stored image for thumbnail/hover preview (auth + `Can(ModuleCode)`), 404 if missing | `File(...)` / `NotFound()` |

Notes:

- Keep the existing NavCatalog routes: `PSComm/Add`, `PSComm/Correction`, `PSComm/Search` with code `POSTALSTAMP`.
- Do **not** require a separate login; `BaseController`/cookie auth supplies identity (not needed by this module's logic).
- All POST actions need `[ValidateAntiForgeryToken]` and are multipart for Correction image uploads.

### 6.2 DAL — `DataAccess/PSCommDAL.cs`

Constructor takes `DBHelper` (scoped). Use parameterized `SqlParameter`s with explicit types/sizes; `ExecuteQuery`, `ExecuteScalar`, `ExecuteTransaction` from `DBHelper`. Suggested methods:

| Method | SQL / logic |
|---|---|
| `GetPendingFiles()` | `SELECT Id, (FileNo + ' - ' + FileSubject) AS FileDetail FROM FileIndex WHERE FileType IN (1,2,3,4) AND Status = 2 ORDER BY Id DESC` (also return `FileType` discretely for server-side checks: `SELECT Id, FileNo, FileSubject, FileType ...`) |
| `GetPendingFile(int fileId)` | `SELECT Id, FileNo, FileSubject, FileType FROM FileIndex WHERE Id = @Id AND FileType IN (1,2,3,4) AND Status = 2` |
| `GetNextIssueNumber(int year)` | `SELECT COUNT(*) + 1 FROM CommStamp WHERE YEAR(DateOfIssue) = @SelectedYear` → returns e.g. `"3-2026"` (recompute in POST; inside transaction prefer `WITH (UPDLOCK, HOLDLOCK)` or unique handling) |
| `CreateIssue(PSCommAddInput input)` | Transaction on one `SqlConnection`: steps 1–6 of §1.4 with verbatim SQL; returns `newIssueId`. Insert `StampImage` only if table exists (or after migration); handle `StampImage` gracefully |
| `GetIssueList()` | `SELECT IssueId, IssueNo FROM CommStamp ORDER BY IssueId DESC` |
| `GetIssueDetails(int issueId)` | Join query verbatim from §2.3; also return `F.FileNo` / `F.FileType` / `C.FileNo`; returns row or null |
| `GetIssueForUpdate(int issueId)` | `SELECT IssueId, IssueNo, FileNo FROM CommStamp WHERE IssueId = @IssueId` (to obtain trusted `IssueNo` text and `FileNo` for POST) |
| `UpdateIssue(PSCommEditInput input)` | Transaction steps 1–6 of §2.4 with verbatim SQL; `WHERE IssueNo=@IsID` on `StampImage` uses the DB `IssueNo` text; returns affected row counts per statement so controller can detect missing dependent rows |
| `SearchIssues(string q, DateTime fromDate, DateTime toDate)` | Search SQL verbatim from §3.3 with `@search`, `@fromDate`, `@toDate`; optionally add `ORDER BY c.DateOfIssue DESC, c.IssueId DESC` (see 6.5). Return DataTable or `List<PSCommSearchRow>` |
| `GetFileSubject(int fileId)` optional | For display if needed (`SELECT FileNo, FileSubject FROM FileIndex WHERE Id = @Id`) |

Image/file storage:

- Add migration for `StampImage` (§5.2) in the deployment/migration script.
- Store uploaded images under e.g. `wwwroot/uploads/postalstamp/issues/{issueNo}/stamp{ext}` and `.../souvenir{ext}`; store the relative path/URL in `StampImage.StampImagePath` / `SouvenirImagePath`.
- On POST Correction, only overwrite a path when a new file is uploaded; otherwise keep the existing DB value (fixes legacy wipe bug).
- Validate extension (`.jpg`, `.jpeg`, `.png` per legacy filter) and size/content type; generate safe filenames (never use client filename path).
- `Search` should not read file bytes for every result in the DAL; build an image URL from `StampImagePath` and let the browser fetch it via `Image` action/static file. Hover popup becomes JS modal/tooltip.

### 6.3 ViewModels — `Models/PSCommViewModels.cs`

```csharp
public sealed class PSCommAddViewModel
{
    public int? FileId { get; set; }                 // selected FileIndex.Id (pending type 1..4)
    public List<PSCommFileOption> PendingFiles { get; set; } = new(); // Id, DisplayText, FileType
    public DateOnly DateOfIssue { get; set; } = DateOnly.FromDateTime(DateTime.Today);
    public string IssueNo { get; set; } = string.Empty;     // display/readonly, computed server-side
    public int FileType { get; set; }                // display only; derived server-side on POST
    public bool IsSouvenirType => FileType is 2 or 4;       // enables souvenir controls
    public bool IsSouvenirRequired => FileType == 2;        // validation rule
    public decimal StampPrice { get; set; }
    public decimal SouvenirPrice { get; set; }
    public decimal FDCPrice { get; set; }
    public decimal LeafletPrice { get; set; }
    public decimal PostmarkPrice { get; set; } = 1850m;     // legacy designer default
    public int StampDesignNo { get; set; }
    public int SouvenirDesignNo { get; set; }
    public int StampFCQty { get; set; }
    public int StampQty { get; set; }
    public int SouvenirQty { get; set; }
    public int FDCQty { get; set; }
    public int LeafletQty { get; set; }
    public int PostmarkQty { get; set; }
    public string? Remarks { get; set; }
}

public sealed class PSCommEditViewModel
{
    public int? IssueId { get; set; }
    public List<PSCommIssueOption> IssueOptions { get; set; } = new(); // IssueId, IssueNo
    public int FileId { get; set; }                  // derived, hidden
    public string FileNo { get; set; } = string.Empty;      // read-only display (FileIndex.FileNo)
    public string IssueNo { get; set; } = string.Empty;     // read-only display (CommStamp.IssueNo text)
    public string FileSubject { get; set; } = string.Empty; // editable multiline; target max 510 (legacy 255)
    public DateOnly DateOfIssue { get; set; }
    public int FileType { get; set; }
    public bool IsSouvenirType => FileType is 2 or 4;
    public int StampDesignNo { get; set; }
    public int SouvenirDesignNo { get; set; }
    public decimal StampPrice { get; set; }
    public decimal SouvenirPrice { get; set; }
    public decimal FDCPrice { get; set; }
    public decimal LeafletPrice { get; set; }
    public decimal PostmarkPrice { get; set; }
    public int StampFCQty { get; set; }
    public int StampQty { get; set; }
    public int SouvenirQty { get; set; }
    public int FDCQty { get; set; }
    public int LeafletQty { get; set; }
    public int PostmarkQty { get; set; }
    public string? Remarks { get; set; }
    public string? StampImagePath { get; set; }
    public string? SouvenirImagePath { get; set; }
    public IFormFile? StampImageFile { get; set; }
    public IFormFile? SouvenirImageFile { get; set; }
}

public sealed class PSCommSearchViewModel
{
    public string? Q { get; set; }
    public DateOnly FromDate { get; set; } = new DateOnly(1947, 8, 14);
    public DateOnly ToDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);
    public bool SearchByDate { get; set; }
    public bool HasSearched { get; set; }
    public List<PSCommSearchRow> Rows { get; set; } = new();
}

public sealed class PSCommSearchRow
{
    public int IssueId { get; set; }
    public string IssueNo { get; set; } = "";
    public DateTime DateOfIssue { get; set; }
    public string FileNumber { get; set; } = "";
    public string? IssueType { get; set; }
    public string FileSubject { get; set; } = "";
    public decimal? StampPrice { get; set; }
    public decimal? SouvenirPrice { get; set; }
    public string? Remarks { get; set; }
    public string? StampImagePath { get; set; }
    public string? SouvenirImagePath { get; set; }
    public string? StampImageUrl { get; set; }
}

public sealed class PSCommSearchReportViewModel
{
    public string SearchCriteria { get; set; } = string.Empty; // "Search Results for: {Q}"
    public string FromDate { get; set; } = string.Empty;       // dd-MMM-yyyy
    public string ToDate { get; set; } = string.Empty;
    public List<PSCommSearchRow> Rows { get; set; } = new();
}
```

Validation attributes / server rules:

- Add view model: enforce legacy rules on POST with exact message keys (map to `ModelState.AddModelError("", ...)` or a validation summary so all/selected messages can be shown):
  - FileId required and must be pending type 1–4 → `Please select a File Number.`
  - `IssueNo` non-empty and contains `-` (server-generated) → `Please enter Issue Number correctly (e.g., 20-25).`
  - `StampPrice > 0 && StampDesignNo > 0` → `Stamp Price and Design Number are mandatory.`
  - `StampFCQty > 0 && StampQty > 0` → `Free of Cast Stamp and Stamp Printing Qty are mandatory!`
  - `FDCPrice > 0 && LeafletPrice > 0 && FDCQty > 0 && LeafletQty > 0` → `FDC and Leaflet details are mandatory!`
  - `FileType == 2 && (SouvenirPrice <= 0 || SouvenirDesignNo <= 0)` → `Souvenir Price and Design NO are mandatory for this File Type!`
  - Range limits (legacy UI): prices 0–10000 (allow decimals with step 0.01), quantities 0–1000000, design numbers 0–100 legacy UI max (DB tinyint allows 0–255; choose 255 if relaxing), `PostmarkPrice` optional (0 allowed), `SouvenirQty` optional, `Remarks` max length per target (see §5.3).
- Edit view model: only `IssueId` must be valid existing issue; derive FileId/FileNo/IssueNo/FileType server-side; validate numeric ranges and string max lengths; no mandatory > 0 rules (legacy).
- Do not use client-side hidden `FileType`/`IssueNo`/`FileId` as source of truth on POST; re-read from DB.

### 6.4 Views

- `Views/PSComm/Add.cshtml` (model `PSCommAddViewModel`): page title "Add Commemorative Stamps Issue Details"; form `asp-action="Add"` `method="post"` with anti-forgery; fields in the same top-to-bottom/left-to-right order as Form1: File No select (display `FileNo - FileSubject`), Date of Issue (`type=date`), Issue No (readonly), Stamp Design No, Souvenir Design No, Stamp Price, Souvenir Price, FDC Price, Leaflet Price, Postmark Price, Stamp FOC Qty, Stamp Qty, Souvenir Qty, FDC Qty, Leaflet Qty, Postmark Qty, Remarks textarea, Save button. Client JS:
  - on file select: read `data-filetype` from option; enable/disable souvenir fields (`souvenirPrice`, `souvenirDesignNUM`, `souvenirQty`) for FileType 2/4 (give them a shared CSS class `ps-souvenir`, server renders `disabled` attribute for non-souvenir types);
  - on date change: `fetch('/PSComm/NextIssueNo?year=' + year)` and set the read-only Issue No input;
  - server returns success/error banner from TempData; show validation summary; preserve values on error.
- `Views/PSComm/Correction.cshtml` (model `PSCommEditViewModel`): title "Corection in Issue Details" (or corrected wording, e.g. "Correction in Issue Details"); Issue selector combo at top; read-only File No and Issue No; File Subject textarea; Date of Issue; design/price/quantity grid identical to form; stamp & souvenir image previews with `<input type="file" accept=".jpg,.jpeg,.png">`; Remarks; Save. Combo `change` submits GET `Correction?issueId=` (or JS loads `IssueDetails` and fills fields, toggling souvenir fields for FileType 2/4; server still authoritative). Keep existing image path preview when no new upload. Do not clear existing paths on save unless a new file is uploaded.
- `Views/PSComm/Search.cshtml` (model `PSCommSearchViewModel`): title "Search Commemorative Issue"; filter bar with Search text input, "Search by Date" checkbox, From/To date inputs (disabled unless checkbox checked; when unchecked defaults 1947-08-14..today, enabled when checked), Search button (always enabled in web; legacy initially disabled), Print link/button (`asp-action="SearchReport"` with current query params). Live search: either submit form on search input (debounced ~300–500 ms) or keep Search button; empty query shows empty grid. Table columns: Sr#, Issue No, Date of Issue (`dd MMM yyyy` or legacy grid raw date), File No, Issue Type, File Subject, Stamp Price, Souvenir Price, Remarks, Stamp thumbnail. Clicking/hovering thumbnail shows modal preview (replaces `picPopup`). If no image, show placeholder/blank. Show empty state when searched with no rows.
- `Views/PSComm/SearchReport.cshtml` (model `PSCommSearchReportViewModel`): print layout replicating RDLC (§4) with title/period, 8-column table, print CSS and optional "Print" button.

### 6.5 Deliberate fixes / decisions to confirm

1. **`StampImage` migration** is mandatory (§5.2). Without it all three workflows fail. Prefer creating table over silently swallowing errors.
2. **Uploads**: replace local absolute paths with server-side uploaded files + relative URLs. Legacy `File.Exists`/`Image.FromFile` cannot work for browser paths.
3. **Image preservation**: keep existing `StampImage` paths when the user does not upload a new image (legacy wipes them due to uninitialized path variables).
4. **Issue number generation**: legacy `COUNT(*) + 1` per `YEAR(DateOfIssue)` is race-prone and breaks if the year's numbering has gaps (historical 1948 starts at `2-1948`). Minimum: recompute inside the save transaction with `UPDLOCK, HOLDLOCK`, or add unique index on `CommStamp.IssueNo` and handle duplicate-key retry. Optional improvement: compute max numeric suffix for the year (`MAX(TRY_CAST(LEFT(IssueNo, CHARINDEX('-', IssueNo)-1) AS int)) + 1`) — document if changed from legacy.
5. **Deterministic search order**: legacy SQL has no `ORDER BY`; add `ORDER BY c.DateOfIssue DESC, c.IssueId DESC` (or oldest-first per business preference) for stable paging/display.
6. **Decimal prices**: legacy NumericUpDown has DecimalPlaces 0 (integers only) and clamps to min 0 while DB stores `decimal(10,2)` and contains at least one `-1.00`. Use `<input type="number" step="0.01">` / `decimal` ViewModel; decide whether to allow negative values (legacy UI does not) but do not silently round loaded values; at minimum render/edit 2-decimal values correctly (30.00 should stay 30.00 when saved unchanged). Web validation for mandatory prices should treat `> 0` as required; optional fields 0 allowed.
7. **Validation UX**: legacy shows one MessageBox per failed check, stopping at the first failure. Web can show all applicable messages in a validation summary while keeping exact texts; ensure order matches §1.5.
8. **Length limits**: enforce max lengths on input/textarea and server-side (see §5.3). Either widen `Design.DesignRemark` to `nvarchar(1000)` (or 500) or explicitly truncate to 20 chars for the Design row; otherwise long remarks produce SQL truncation errors. Also enforce `Comments`/Remarks max 400 (StockPrice target) or 1000 if widened; legacy source limits were 10/200/500.
9. **Disabled controls on POST**: browsers omit disabled inputs. For Add non-souvenir types, write 0/keep defaults explicitly. For Correction non-souvenir types, preserve existing souvenir values (render hidden fields or load them server-side and don't overwrite when disabled), matching legacy which re-saves their loaded values.
10. **Correction missing dependent rows**: decide whether to upsert (`IF EXISTS UPDATE ELSE INSERT`) for issues lacking `Design` (44 records) / `StockPrice` / `StockPhilQuantity` / `StampImage`, and whether to warn when a row was not updated. Legacy silently succeeds with partial updates. At minimum, ensure newly created records always have all rows.
11. **`PostmarkPrice` default after save**: legacy Add resets it to 0 after first save; web should reset the Add form to default 1850 (or last-used) on a fresh GET rather than carrying 0 silently. At minimum, be aware validation does not require it.
12. **File combo in Correction**: legacy has disabled combo populated with every `FileIndex` row and sets selection to the issue's `FileNo`; web can simply display `FileNo` text from `FileIndex` lookup (read-only) — no editable file change.
13. **Delete**: no delete functionality exists in any of these three forms; do not add one unless requested.
14. **Messages**: use TempData/ModelState with legacy texts for familiarity; never concatenate raw `SqlException.Message` to the browser (log server-side, show generic failure + legacy prefix such as "Save Error (Data Rollbacked): ...").

### 6.6 Acceptance checklist

- Add: pending file dropdown shows only FileType 1–4 with Status 2, latest Id first, text `FileNo - FileSubject`; selecting FileType 2 or 4 enables souvenir fields; changing date generates `count+1-year`; validation reproduces the 6 rules/messages; successful save inserts all 6 rows in one transaction, sets `FileIndex.Status=1`, shows "All data is saved in tables..", file disappears from pending dropdown; failure rolls back everything; duplicate FileNo/IssueNo handled gracefully.
- Correction: combo lists all issues newest first; selecting shows all joined values and images; File No and Issue No read-only; souvenir controls enabled only for type 2/4; Save updates CommStamp(DateOfIssue, Remarks), Design(2 numbers), StockPrice(5 prices), StockPhilQuantity(6 quantities), StampImage(2 paths), FileIndex(FileSubject) by the exact keys; success message and cleared selection; images preserved unless re-uploaded; missing dependent rows handled/warned.
- Search: initial empty grid; typing searches live across FileNo/FileSubject/IssueNo with `%term%`; date filter applies inclusive of To-date end-of-day; "Search by Date" toggles date inputs (unchecked range 1947-08-14..today); results show correct columns with stamp thumbnail + large preview; missing StampImage table migrated; Print produces RDLC-equivalent layout with title/filters/8 columns and 1-based Sr#; empty-state message matches legacy when printing without results.
- Security: `Can("POSTALSTAMP")`, anti-forgery on POST, all SQL parameterized (search term via `LIKE @search`), upload validation, no raw SQL errors shown.
