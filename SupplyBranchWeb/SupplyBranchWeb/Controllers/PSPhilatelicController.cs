using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Data.SqlClient;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Helpers;
using SupplyBranchWeb.Models;
using SupplyBranchWeb.Services;
using System.Data;

namespace SupplyBranchWeb.Controllers
{
    /// <summary>
    /// PS Branch > Philatelic Supply. Converted from the WinForms forms:
    /// PhilatelicSupply.cs (Stamp Phil Supply), PhilatelicSupplyDetail.cs (Change Phil Supply),
    /// AddStationeryItems.cs (Add Stationery Items), StationeryTransactionscs.cs (Stationery Issue)
    /// and StockManager.cs (derived stock balance).
    /// </summary>
    public sealed class PSPhilatelicController : BaseController
    {
        private const string ModuleCode = "POSTALSTAMP";
        private const int MaxQty = 32767;          // smallint (PhilatelicSupply columns)
        private const int MaxRemarkLength = 500;   // nvarchar(1000 bytes)
        private const int MaxStationeryQty = 10000;
        private const int MaxStationeryRemarks = 255; // nvarchar(510 bytes)
        private const int MaxItemName = 100;       // nvarchar(200 bytes)

        private readonly PSPhilatelicDAL _dal;
        private readonly ILogger<PSPhilatelicController> _logger;

        public PSPhilatelicController(PermissionService permissions, PSPhilatelicDAL dal, ILogger<PSPhilatelicController> logger)
            : base(permissions)
        {
            _dal = dal;
            _logger = logger;
        }

        // ---------------------------------------------------------------------
        // Stamp Phil Supply (PhilatelicSupply.cs)
        // ---------------------------------------------------------------------

        [HttpGet]
        public IActionResult Supply(int? fileId)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            var model = new PSPhilatelicSupplyViewModel
            {
                SupplyDate = DateTime.Today,
                Addresses = ToSelectList(_dal.GetBureauAddresses(), "Id", "Address"),
                Files = ToSelectList(_dal.GetCommFiles(), "Id", "FileNo"),
                SupplyTypes = PostalStampLegacy.SupplyTypeChoices(3, 4)
            };

            if (fileId.HasValue && _dal.IsCommFile(fileId.Value))
            {
                model.FileNo = fileId.Value;
                model.Balance = _dal.GetPhilatelicBalance(fileId.Value);
            }

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Supply(PSPhilatelicSupplyViewModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            model.Addresses = ToSelectList(_dal.GetBureauAddresses(), "Id", "Address");
            model.Files = ToSelectList(_dal.GetCommFiles(), "Id", "FileNo");
            model.SupplyTypes = PostalStampLegacy.SupplyTypeChoices(3, 4);

            var errors = new List<string>();

            if (!model.AddressId.HasValue || !_dal.BureauExists(model.AddressId.Value))
                errors.Add("Please select an option in Address");

            if (!model.FileNo.HasValue || !_dal.IsCommFile(model.FileNo.Value))
                errors.Add("Please select an option in FileNo");

            if (!model.SupplyType.HasValue || model.SupplyType.Value is not (3 or 4))
                errors.Add("Please select an option in ST");

            if (model.SupplyDate == default)
                errors.Add("Please select a valid supply date.");

            if (!InQtyRange(model.StampsQty) || !InQtyRange(model.FDCQty) || !InQtyRange(model.LeafletQty)
                || !InQtyRange(model.FDCCQty) || !InQtyRange(model.PostmarkQty))
                errors.Add($"Quantities must be between 0 and {MaxQty}.");

            if ((model.Remark?.Length ?? 0) > MaxRemarkLength)
                errors.Add($"Remark cannot exceed {MaxRemarkLength} characters.");

            if (errors.Count > 0)
            {
                foreach (string error in errors) ModelState.AddModelError(string.Empty, error);
                if (model.FileNo.HasValue && _dal.IsCommFile(model.FileNo.Value))
                    model.Balance = _dal.GetPhilatelicBalance(model.FileNo.Value);
                return View(model);
            }

            try
            {
                int rows = _dal.InsertPhilatelicSupply(
                    (byte)model.AddressId!.Value,
                    model.FileNo!.Value,
                    (byte)model.SupplyType!.Value,
                    model.SupplyDate.Date,
                    (short)model.StampsQty,
                    (short)model.FDCQty,
                    (short)model.LeafletQty,
                    (short)model.FDCCQty,
                    (short)model.PostmarkQty,
                    model.Remark);

                if (rows > 0)
                {
                    TempData["Success"] = "Record saved successfully";
                    return RedirectToAction(nameof(Supply));
                }

                ModelState.AddModelError(string.Empty, "Record could not be saved.");
                return View(model);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PSPhilatelic Supply save failed.");
                ModelState.AddModelError(string.Empty, "Record could not be saved. Please check the entered values and try again.");
                return View(model);
            }
        }

        /// <summary>StockManager port used by Stamp Phil Supply and Change Phil Supply (JSON).</summary>
        [HttpGet]
        public IActionResult FileBalance(int fileId)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            try
            {
                PhilatelicBalance balance = _dal.GetPhilatelicBalance(fileId);
                return Json(new
                {
                    stamp = balance.Stamp,
                    fdc = balance.Fdc,
                    leaflet = balance.Leaflet,
                    fdcc = balance.Fdcc,
                    postmark = balance.Postmark
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PSPhilatelic balance calculation failed for file {FileId}.", fileId);
                return Json(new { error = "Stock Error" });
            }
        }

        // ---------------------------------------------------------------------
        // Change Phil Supply (PhilatelicSupplyDetail.cs)
        // ---------------------------------------------------------------------

        [HttpGet]
        public IActionResult SupplyDetail(int? fileId)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            var model = new PSPhilatelicSupplyDetailViewModel
            {
                Files = ToSelectList(_dal.GetCommFiles(), "Id", "FileNo"),
                Addresses = ToSelectList(_dal.GetBureauAddresses(), "Id", "Address"),
                SupplyTypes = PostalStampLegacy.SupplyTypeOptions
            };

            if (fileId.HasValue && _dal.IsCommFile(fileId.Value))
            {
                model.FileId = fileId.Value;
                model.FileSubject = _dal.GetFileSubject(fileId.Value) ?? string.Empty;
                model.Balance = _dal.GetPhilatelicBalance(fileId.Value);
                model.Rows = _dal.GetPhilatelicSupplyRows(fileId.Value);
            }

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult UpdateSupplyDetail(PSPhilatelicSupplyRow model)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            int? redirectFileId = model.FileId > 0 ? model.FileId : null;
            string? error = null;

            if (model.Id <= 0)
                error = "Please select a record from the grid.";
            else if (model.FileId <= 0 || !_dal.IsCommFile(model.FileId))
                error = "Please select a file first.";
            else if (model.AddressId <= 0 || !_dal.BureauExists(model.AddressId))
                error = "Please select a valid Address.";
            else if (model.SupplyTypeId is < 1 or > 4)
                error = "Please select a valid Supply Type.";
            else if (model.SupplyDate == default)
                error = "Please select a valid supply date.";
            else if (!InQtyRange(model.StampsQty) || !InQtyRange(model.FDCQty) || !InQtyRange(model.LeafletQty)
                     || !InQtyRange(model.FDCCQty) || !InQtyRange(model.PostmarkQty))
                error = $"Quantities must be between 0 and {MaxQty}.";
            else if ((model.Remark?.Length ?? 0) > MaxRemarkLength)
                error = $"Remark cannot exceed {MaxRemarkLength} characters.";

            if (error != null)
            {
                TempData["Error"] = error;
                return RedirectToAction(nameof(SupplyDetail), new { fileId = redirectFileId });
            }

            try
            {
                int rows = _dal.UpdatePhilatelicSupply(model);
                if (rows == 0)
                {
                    TempData["Error"] = "Record no longer exists. Reload the file.";
                }
                else
                {
                    TempData["Success"] = "Philatelic Supply update suecessfully";
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PSPhilatelic SupplyDetail update failed for Id {Id}.", model.Id);
                TempData["Error"] = "Record could not be updated. Please check the entered values and try again.";
            }

            return RedirectToAction(nameof(SupplyDetail), new { fileId = redirectFileId });
        }

        /// <summary>Print view equivalent of rptPhildetail.rdlc.</summary>
        [HttpGet]
        public IActionResult PrintSupplyDetail(int? fileId)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            if (!fileId.HasValue || fileId.Value <= 0 || !_dal.IsCommFile(fileId.Value))
            {
                TempData["Warning"] = "Select File no first!";
                return RedirectToAction(nameof(SupplyDetail));
            }

            string subject = _dal.GetFileSubject(fileId.Value) ?? string.Empty;
            List<PSPhilatelicSupplyRow> rows = _dal.GetPhilatelicSupplyRows(fileId.Value);
            if (rows.Count == 0)
            {
                TempData["Warning"] = "Grid mein koi data mojud nahi hai.";
                return RedirectToAction(nameof(SupplyDetail), new { fileId = fileId.Value });
            }

            return View(new PSPhilDetailReportViewModel
            {
                Subject = subject,
                Balance = _dal.GetPhilatelicBalance(fileId.Value),
                Rows = rows
            });
        }

        // ---------------------------------------------------------------------
        // Add Stationery Items (AddStationeryItems.cs)
        // ---------------------------------------------------------------------

        [HttpGet]
        public IActionResult StationeryItems()
        {
            if (!Can(ModuleCode)) return AccessDenied();
            return View(BuildStationeryItemsModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult AddStationeryItem(string? itemName, string? remarks)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            string name = (itemName ?? string.Empty).Trim();
            string? remark = string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim();

            if (string.IsNullOrWhiteSpace(name))
            {
                TempData["Warning"] = "Item Name is required!";
                return RedirectToAction(nameof(StationeryItems));
            }

            if (name.Length > MaxItemName)
            {
                TempData["Warning"] = $"Item Name cannot exceed {MaxItemName} characters.";
                return RedirectToAction(nameof(StationeryItems));
            }

            if ((remark?.Length ?? 0) > MaxStationeryRemarks)
            {
                TempData["Warning"] = $"Remarks cannot exceed {MaxStationeryRemarks} characters.";
                return RedirectToAction(nameof(StationeryItems));
            }

            try
            {
                if (_dal.StationeryItemNameExists(name))
                {
                    TempData["Warning"] = "Ye Item pehle se mojud hai!";
                    return RedirectToAction(nameof(StationeryItems));
                }

                int rows = _dal.InsertStationeryItem(name, remark);
                TempData[rows > 0 ? "Success" : "Error"] = rows > 0
                    ? "Stationery Item Added Successfully"
                    : "Stationery Item could not be added.";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PSPhilatelic AddStationeryItem failed.");
                TempData["Error"] = "Stationery Item could not be added. Please try again.";
            }

            return RedirectToAction(nameof(StationeryItems));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult UpdateStationeryItem(int itemId, string? itemName, string? remarks)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            string name = (itemName ?? string.Empty).Trim();
            string? remark = string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim();

            if (itemId <= 0)
            {
                TempData["Warning"] = "Please select an item from the grid.";
                return RedirectToAction(nameof(StationeryItems));
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                TempData["Warning"] = "Item Name is required!";
                return RedirectToAction(nameof(StationeryItems));
            }

            if (name.Length > MaxItemName)
            {
                TempData["Warning"] = $"Item Name cannot exceed {MaxItemName} characters.";
                return RedirectToAction(nameof(StationeryItems));
            }

            if ((remark?.Length ?? 0) > MaxStationeryRemarks)
            {
                TempData["Warning"] = $"Remarks cannot exceed {MaxStationeryRemarks} characters.";
                return RedirectToAction(nameof(StationeryItems));
            }

            try
            {
                if (_dal.StationeryItemNameExists(name, itemId))
                {
                    TempData["Warning"] = "Ye Item pehle se mojud hai!";
                    return RedirectToAction(nameof(StationeryItems));
                }

                int rows = _dal.UpdateStationeryItem(itemId, name, remark);
                if (rows == 0)
                {
                    TempData["Error"] = "Record no longer exists. Reload the page.";
                }
                else
                {
                    TempData["Success"] = "Stationery Item Updated Successfully";
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PSPhilatelic UpdateStationeryItem failed for ItemId {ItemId}.", itemId);
                TempData["Error"] = "Stationery Item could not be updated. Please try again.";
            }

            return RedirectToAction(nameof(StationeryItems));
        }

        // ---------------------------------------------------------------------
        // Stationery Issue (StationeryTransactionscs.cs)
        // ---------------------------------------------------------------------

        [HttpGet]
        public IActionResult StationeryIssue(int? itemId)
        {
            if (!Can(ModuleCode)) return AccessDenied();
            return View(BuildStationeryIssueModel(itemId));
        }

        [HttpGet]
        public IActionResult StationeryBalance(int itemId)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            try
            {
                return Json(new { balance = _dal.GetStationeryBalance(itemId) });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PSPhilatelic stationery balance failed for item {ItemId}.", itemId);
                return Json(new { error = "Error" });
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult AddStationeryTransaction(PSStationeryTransactionInputModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            string? error = ValidateStationeryTransaction(model);
            if (error != null)
            {
                TempData["Warning"] = error;
                return RedirectToAction(nameof(StationeryIssue), new { itemId = PositiveOrNull(model.FilterItemId) });
            }

            try
            {
                _dal.InsertStationeryTransaction(
                    model.ItemId!.Value,
                    model.TransDate == default ? DateTime.Today : model.TransDate.Date,
                    model.AddressId!.Value,
                    (byte)model.SupplyTypeId!.Value,
                    model.Qty,
                    model.Remarks);
                TempData["Success"] = "✅ Stationery supply added successfully!";
            }
            catch (SqlException ex)
            {
                _logger.LogError(ex, "PSPhilatelic AddStationeryTransaction SQL error {Number}.", ex.Number);
                TempData["Error"] = MapStationerySqlError(ex.Number, model.Remarks, model.SupplyTypeId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PSPhilatelic AddStationeryTransaction failed.");
                TempData["Error"] = "❌ Unexpected Error! Please contact system administrator.";
            }

            return RedirectToAction(nameof(StationeryIssue), new { itemId = PositiveOrNull(model.FilterItemId) });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult UpdateStationeryTransaction(PSStationeryTransactionInputModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            if (model.TransId <= 0)
            {
                TempData["Warning"] = "Please select a record from the grid.";
                return RedirectToAction(nameof(StationeryIssue), new { itemId = PositiveOrNull(model.ItemId) });
            }

            string? error = ValidateStationeryTransaction(model);
            if (error != null)
            {
                TempData["Warning"] = error;
                return RedirectToAction(nameof(StationeryIssue), new { itemId = PositiveOrNull(model.ItemId) });
            }

            try
            {
                int rows = _dal.UpdateStationeryTransaction(
                    model.TransId,
                    model.ItemId!.Value,
                    model.TransDate == default ? DateTime.Today : model.TransDate.Date,
                    model.AddressId!.Value,
                    (byte)model.SupplyTypeId!.Value,
                    model.Qty,
                    model.Remarks);

                if (rows == 0)
                {
                    TempData["Error"] = "Record no longer exists. Reload.";
                }
                else
                {
                    TempData["Success"] = "Update Seccesfully";
                }
            }
            catch (SqlException ex)
            {
                _logger.LogError(ex, "PSPhilatelic UpdateStationeryTransaction SQL error {Number}.", ex.Number);
                TempData["Error"] = MapStationerySqlError(ex.Number, model.Remarks, model.SupplyTypeId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PSPhilatelic UpdateStationeryTransaction failed for TransId {TransId}.", model.TransId);
                TempData["Error"] = "❌ Unexpected Error! Please contact system administrator.";
            }

            return RedirectToAction(nameof(StationeryIssue), new { itemId = PositiveOrNull(model.ItemId) });
        }

        /// <summary>Print view equivalent of rptStationery.rdlc.</summary>
        [HttpGet]
        public IActionResult PrintStationery(int? itemId)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            if (!itemId.HasValue || itemId.Value <= 0)
            {
                TempData["Warning"] = "Select an item first.";
                return RedirectToAction(nameof(StationeryIssue));
            }

            string? itemName = _dal.GetStationeryItemName(itemId.Value);
            if (itemName == null)
            {
                TempData["Warning"] = "Select an item first.";
                return RedirectToAction(nameof(StationeryIssue));
            }

            List<PSStationeryTransactionRow> rows = _dal.GetStationeryTransactions(itemId.Value);
            if (rows.Count == 0)
            {
                TempData["Warning"] = "Grid mein koi data mojud nahi hai.";
                return RedirectToAction(nameof(StationeryIssue), new { itemId = itemId.Value });
            }

            return View(new PSStationeryReportViewModel
            {
                ItemName = itemName,
                Balance = _dal.GetStationeryBalance(itemId.Value),
                Rows = rows,
                GeneratedAt = DateTime.Now
            });
        }

        // ---------------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------------

        private PSStationeryItemsViewModel BuildStationeryItemsModel()
        {
            DataTable dt = _dal.GetStationeryItems();
            var items = new List<PSStationeryItemRow>(dt.Rows.Count);
            foreach (DataRow row in dt.Rows)
            {
                items.Add(new PSStationeryItemRow(
                    Convert.ToInt32(row["ItemId"]),
                    Convert.ToString(row["ItemName"]) ?? string.Empty,
                    row["Remarks"] == DBNull.Value ? null : Convert.ToString(row["Remarks"])));
            }

            return new PSStationeryItemsViewModel { Items = items };
        }

        private PSStationeryIssueViewModel BuildStationeryIssueModel(int? itemId)
        {
            int? selected = PositiveOrNull(itemId);
            var model = new PSStationeryIssueViewModel
            {
                SelectedItemId = selected,
                Items = ToSelectList(_dal.GetStationeryItems(), "ItemId", "ItemName"),
                Addresses = ToSelectList(_dal.GetStationeryAddresses(), "Id", "Addressdetail"),
                SupplyTypes = PostalStampLegacy.SupplyTypeChoices(3, 4),
                Rows = _dal.GetStationeryTransactions(selected),
                Balance = selected.HasValue ? _dal.GetStationeryBalance(selected.Value) : null
            };

            if (selected.HasValue)
                model.Form.FilterItemId = selected.Value;

            return model;
        }

        private string? ValidateStationeryTransaction(PSStationeryTransactionInputModel model)
        {
            if (model.Qty == 0)
                return "⚠️ Please enter Quantity! Quantity cannot be zero.";

            if (model.Qty < 1 || model.Qty > MaxStationeryQty)
                return $"⚠️ Quantity must be between 1 and {MaxStationeryQty}.";

            if (!model.ItemId.HasValue || model.ItemId.Value <= 0 || !_dal.StationeryItemExists(model.ItemId.Value))
                return "⚠️ Please select an Item!";

            if (!model.AddressId.HasValue || model.AddressId.Value <= 0 || !_dal.BureauExists(model.AddressId.Value))
                return "⚠️ Please select an Address!";

            if (!model.SupplyTypeId.HasValue || model.SupplyTypeId.Value is not (3 or 4))
                return "⚠️ Please select a Supply Type!";

            string remarks = (model.Remarks ?? string.Empty).Trim();
            if (remarks.Length > MaxStationeryRemarks)
                return $"⚠️ Remarks is too long! Maximum {MaxStationeryRemarks} characters allowed. Current length: {remarks.Length}";

            return null;
        }

        private static string MapStationerySqlError(int number, string? remarks, int? supplyTypeId)
        {
            int length = (remarks ?? string.Empty).Trim().Length;
            return number switch
            {
                547 => "❌ Invalid Reference! One of the selected values does not exist in the database. Please refresh the page and try again.",
                2627 or 2601 => "❌ Duplicate Entry! This transaction already exists in the database.",
                8152 or 2628 => $"❌ Data Too Long! Remarks text exceeds the maximum length ({MaxStationeryRemarks} characters). Current length: {length}",
                245 => "❌ Data Type Mismatch! The selected values contain invalid data types.",
                220 => $"❌ Value Out of Range! Supply Type ID must be between 0 and 255. Selected value: {supplyTypeId}",
                -1 or -2 => "❌ Connection Timeout! Unable to connect to database. Please check your network connection.",
                _ => "❌ Database Error! Please contact system administrator."
            };
        }

        private static bool InQtyRange(int qty) => qty is >= 0 and <= MaxQty;

        private static int? PositiveOrNull(int? value) => value.HasValue && value.Value > 0 ? value : null;

        private static List<SelectListItem> ToSelectList(DataTable table, string valueColumn, string textColumn)
        {
            var items = new List<SelectListItem>(table.Rows.Count);
            foreach (DataRow row in table.Rows)
            {
                string value = Convert.ToString(row[valueColumn]) ?? string.Empty;
                string text = row[textColumn] == DBNull.Value ? string.Empty : (Convert.ToString(row[textColumn]) ?? string.Empty);
                items.Add(new SelectListItem { Value = value, Text = text });
            }
            return items;
        }
    }
}
