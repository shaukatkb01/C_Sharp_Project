using System.Data;
using Microsoft.AspNetCore.Mvc;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Models;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    public class IndentController : BaseController
    {
        private readonly IndentDAL _indentDal;
        private readonly OfficeDAL _officeDal;
        private readonly StockDAL _stockDal;

        public IndentController(PermissionService permissions, IndentDAL indentDal, OfficeDAL officeDal, StockDAL stockDal)
            : base(permissions)
        {
            _indentDal = indentDal;
            _officeDal = officeDal;
            _stockDal = stockDal;
        }

        // -----------------------------------------------------------------
        // List / search
        // -----------------------------------------------------------------
        public IActionResult Index(int? zoneId, int? officeId, DateTime? fromDate, DateTime? toDate, string? indentNo)
        {
            if (!CanAny("IndentEntryer", "IndentCorrection", "IndentEntryer")) return AccessDenied();

            ViewBag.Zones = _indentDal.GetZones();
            ViewBag.Offices = _officeDal.GetByZone(0);
            ViewBag.ZoneId = zoneId;
            ViewBag.OfficeId = officeId;
            ViewBag.FromDate = fromDate;
            ViewBag.ToDate = toDate;
            ViewBag.IndentNo = indentNo;

            DataTable indents = _indentDal.SearchIndent(
                zoneId > 0 ? zoneId : null,
                officeId > 0 ? officeId : null,
                fromDate,
                toDate,
                indentNo ?? string.Empty);

            return View(indents);
        }

        // -----------------------------------------------------------------
        // Create
        // -----------------------------------------------------------------
        [HttpGet]
        public IActionResult Create()
        {
            if (!Can("IndentEntryer")) return AccessDenied();

            LoadLookups();
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Create(string indentNo, DateTime indentDate, int officeId, string? remarks,
            int[]? categoryId, int[]? denominationId, int[]? sheetQty, int[]? pieceQty, int[]? piecesPerSheet)
        {
            if (!Can("IndentEntryer")) return AccessDenied();

            indentNo = (indentNo ?? string.Empty).Trim();

            if (indentNo.Length == 0 || officeId <= 0)
            {
                TempData["Error"] = "Indent No and office are required.";
                LoadLookups();
                return View();
            }

            if (_indentDal.Exists(indentNo))
            {
                TempData["Error"] = $"Indent No '{indentNo}' already exists.";
                LoadLookups();
                return View();
            }

            DataTable items = BuildItems(categoryId, denominationId, sheetQty, pieceQty, piecesPerSheet);

            if (items.Rows.Count == 0)
            {
                TempData["Error"] = "Add at least one item to the indent.";
                LoadLookups();
                return View();
            }

            if (HasMixedServiceCategory(items))
            {
                TempData["Error"] = "Service Postage cannot be mixed with other categories in one indent. Keep Service Postage items alone, or remove them.";
                LoadLookups();
                return View();
            }

            IndentMasterModel master = new IndentMasterModel
            {
                IndentNo = indentNo,
                IndentDate = indentDate == default ? DateTime.Today : indentDate,
                OfficeID = officeId,
                Remarks = remarks ?? string.Empty
            };

            try
            {
                bool ok = _indentDal.SaveIndent(master, items);
                TempData[ok ? "Success" : "Error"] = ok
                    ? "Indent saved successfully."
                    : "The indent could not be saved.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
                LoadLookups();
                return View();
            }

            return RedirectToAction(nameof(Index));
        }

        // -----------------------------------------------------------------
        // Edit
        // -----------------------------------------------------------------
        [HttpGet]
        public IActionResult Edit(int id)
        {
            if (!Can("IndentCorrection")) return AccessDenied();

            DataRow? header = _indentDal.GetIndentHeader(id);
            if (header == null)
            {
                TempData["Error"] = "Indent not found.";
                return RedirectToAction(nameof(Index));
            }

            if (_indentDal.HasSupplyRecords(id))
            {
                TempData["Warning"] = "Supply has already been processed for this indent, so it cannot be modified.";
                return RedirectToAction(nameof(Details), new { id });
            }

            ViewBag.Header = header;
            ViewBag.Details = _indentDal.GetIndentDetails(id);
            LoadLookups();
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Edit(int indentId, string indentNo, DateTime indentDate, int officeId, string? remarks,
            int[]? categoryId, int[]? denominationId, int[]? sheetQty, int[]? pieceQty, int[]? piecesPerSheet)
        {
            if (!Can("IndentCorrection")) return AccessDenied();

            indentNo = (indentNo ?? string.Empty).Trim();

            if (indentId <= 0)
            {
                TempData["Error"] = "Indent not found.";
                return RedirectToAction(nameof(Index));
            }

            if (_indentDal.HasSupplyRecords(indentId))
            {
                TempData["Warning"] = "Supply has already been processed for this indent, so it cannot be modified.";
                return RedirectToAction(nameof(Details), new { id = indentId });
            }

            if (indentNo.Length == 0 || officeId <= 0)
            {
                TempData["Error"] = "Indent No and office are required.";
                return RedirectToAction(nameof(Edit), new { id = indentId });
            }

            if (_indentDal.Exists(indentNo, indentId))
            {
                TempData["Error"] = $"Indent No '{indentNo}' already exists.";
                return RedirectToAction(nameof(Edit), new { id = indentId });
            }

            DataTable items = BuildItems(categoryId, denominationId, sheetQty, pieceQty, piecesPerSheet);

            if (items.Rows.Count == 0)
            {
                TempData["Error"] = "Add at least one item to the indent.";
                return RedirectToAction(nameof(Edit), new { id = indentId });
            }

            if (HasMixedServiceCategory(items))
            {
                TempData["Error"] = "Service Postage cannot be mixed with other categories in one indent. Keep Service Postage items alone, or remove them.";
                return RedirectToAction(nameof(Edit), new { id = indentId });
            }

            IndentMasterModel master = new IndentMasterModel
            {
                IndentID = indentId,
                IndentNo = indentNo,
                IndentDate = indentDate == default ? DateTime.Today : indentDate,
                OfficeID = officeId,
                Remarks = remarks ?? string.Empty
            };

            try
            {
                bool ok = _indentDal.UpdateIndent(master, items);
                TempData[ok ? "Success" : "Error"] = ok
                    ? "Indent updated successfully."
                    : "The indent could not be updated.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
            }

            return RedirectToAction(nameof(Index));
        }

        // -----------------------------------------------------------------
        // Details / delete
        // -----------------------------------------------------------------
        [HttpGet]
        public IActionResult Details(int id)
        {
            if (!CanAny("IndentEntryer", "IndentCorrection", "SupplySearch")) return AccessDenied();

            DataRow? header = _indentDal.GetIndentHeader(id);
            if (header == null)
            {
                TempData["Error"] = "Indent not found.";
                return RedirectToAction(nameof(Index));
            }

            ViewBag.Header = header;
            ViewBag.Details = _indentDal.GetIndentDetails(id);
            ViewBag.HasSupply = _indentDal.HasSupplyRecords(id);

            int officeId = Convert.ToInt32(header["OfficeID"]);
            ViewBag.OfficeName = _officeDal.GetByZone(0).Rows
                .Cast<DataRow>()
                .Where(r => Convert.ToInt32(r["OfficeID"]) == officeId)
                .Select(r => Convert.ToString(r["OfficeName"]))
                .FirstOrDefault() ?? ("Office #" + officeId);

            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Delete(int id)
        {
            if (!Can("IndentCorrection")) return AccessDenied();

            if (_indentDal.HasSupplyRecords(id))
            {
                TempData["Warning"] = "Supply has already been processed for this indent, so it cannot be deleted.";
                return RedirectToAction(nameof(Index));
            }

            try
            {
                bool ok = _indentDal.DeleteIndent(id);
                TempData[ok ? "Success" : "Error"] = ok
                    ? "Indent deleted."
                    : "Indent could not be deleted.";
            }
            catch
            {
                TempData["Error"] = "Indent could not be deleted.";
            }

            return RedirectToAction(nameof(Index));
        }

        // -----------------------------------------------------------------
        // AJAX
        // -----------------------------------------------------------------
        [HttpGet]
        public IActionResult Offices(int zoneId)
        {
            if (!Permissions.IsAuthenticated) return Forbid();

            var list = _officeDal.GetByZone(zoneId).Rows
                .Cast<DataRow>()
                .Select(row => new { id = row["OfficeID"], text = Convert.ToString(row["OfficeName"]) });

            return Json(list);
        }

        [HttpGet]
        public IActionResult Denominations(int categoryId)
        {
            if (!Permissions.IsAuthenticated) return Forbid();

            var list = _indentDal.GetDenominations(categoryId).Rows
                .Cast<DataRow>()
                .Select(row => new
                {
                    id = row["DenominationID"],
                    text = Convert.ToString(row["DisplayDenomination"]),
                    piecesPerSheet = Convert.ToInt32(row["PiecesPerSheet"])
                });

            return Json(list);
        }

        // -----------------------------------------------------------------
        private void LoadLookups()
        {
            ViewBag.Zones = _indentDal.GetZones();
            ViewBag.Offices = _officeDal.GetByZone(0);
            ViewBag.Categories = _indentDal.GetCategories();
        }

        // Service Postage is a standalone category: it cannot be indented
        // together with any other stamp / stationery category.
        private bool HasMixedServiceCategory(DataTable items)
        {
            DataTable categories = _indentDal.GetCategories();

            int serviceCategoryId = 0;
            foreach (DataRow category in categories.Rows)
            {
                string name = (Convert.ToString(category["Name"]) ?? string.Empty).Trim();
                if (string.Equals(name, "Service Postage", StringComparison.OrdinalIgnoreCase))
                {
                    serviceCategoryId = Convert.ToInt32(category["CategoryID"]);
                    break;
                }
            }

            if (serviceCategoryId == 0) return false;

            bool hasService = false;
            bool hasOther = false;

            foreach (DataRow row in items.Rows)
            {
                if (Convert.ToInt32(row["CategoryID"]) == serviceCategoryId) hasService = true;
                else hasOther = true;
            }

            return hasService && hasOther;
        }

        private static DataTable BuildItems(int[]? categoryId, int[]? denominationId, int[]? sheetQty,
            int[]? pieceQty, int[]? piecesPerSheet)
        {
            DataTable dt = new DataTable();
            dt.Columns.Add("CategoryID", typeof(int));
            dt.Columns.Add("DenominationID", typeof(int));
            dt.Columns.Add("SheetQty", typeof(int));
            dt.Columns.Add("PieceQty", typeof(int));
            dt.Columns.Add("PiecesPerSheet", typeof(int));
            dt.Columns.Add("TotalPieces", typeof(int));

            if (categoryId == null || denominationId == null || sheetQty == null ||
                pieceQty == null || piecesPerSheet == null)
                return dt;

            int count = new[]
            {
                categoryId.Length, denominationId.Length, sheetQty.Length, pieceQty.Length, piecesPerSheet.Length
            }.Min();

            for (int i = 0; i < count; i++)
            {
                if (categoryId[i] <= 0 || denominationId[i] <= 0) continue;

                int sheets = Math.Max(0, sheetQty[i]);
                int pieces = Math.Max(0, pieceQty[i]);
                int perSheet = Math.Max(0, piecesPerSheet[i]);
                int total = (sheets * perSheet) + pieces;

                if (total <= 0) continue;

                DataRow row = dt.NewRow();
                row["CategoryID"] = categoryId[i];
                row["DenominationID"] = denominationId[i];
                row["SheetQty"] = sheets;
                row["PieceQty"] = pieces;
                row["PiecesPerSheet"] = perSheet;
                row["TotalPieces"] = total;
                dt.Rows.Add(row);
            }

            return dt;
        }
    }
}
