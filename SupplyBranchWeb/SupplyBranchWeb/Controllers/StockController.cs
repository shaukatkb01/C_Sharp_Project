using Microsoft.AspNetCore.Mvc;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    public class StockController : BaseController
    {
        private readonly StockDAL _stockDal;
        private readonly ICurrentUserService _currentUser;

        public StockController(PermissionService permissions, StockDAL stockDal, ICurrentUserService currentUser)
            : base(permissions)
        {
            _stockDal = stockDal;
            _currentUser = currentUser;
        }

        public IActionResult In()
        {
            if (!Can("StockIn")) return AccessDenied();

            ViewBag.Categories = _stockDal.GetCategories();
            ViewBag.History = _stockDal.GetStockInHistory();
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult In(int categoryId, int denominationId, int boxQty, int packetQty, int sheetQty,
            int stampQty, string? remarks)
        {
            if (!Can("StockIn")) return AccessDenied();

            if (categoryId <= 0 || denominationId <= 0)
            {
                TempData["Error"] = "Please select a category and denomination.";
                return RedirectToAction(nameof(In));
            }

            if (boxQty < 0 || packetQty < 0 || sheetQty < 0 || stampQty < 0)
            {
                TempData["Error"] = "Quantities cannot be negative.";
                return RedirectToAction(nameof(In));
            }

            if (boxQty + packetQty + sheetQty + stampQty <= 0)
            {
                TempData["Error"] = "Enter at least one quantity to add to stock.";
                return RedirectToAction(nameof(In));
            }

            try
            {
                bool ok = _stockDal.StockIn(categoryId, denominationId, boxQty, packetQty, sheetQty, stampQty,
                    remarks ?? string.Empty, _currentUser.UserId);

                TempData[ok ? "Success" : "Error"] = ok
                    ? "Stock added successfully."
                    : "Stock could not be added.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
            }

            return RedirectToAction(nameof(In));
        }

        public IActionResult Balance(string? q)
        {
            if (!Can("StockBalance")) return AccessDenied();

            ViewBag.Search = q;
            return View(_stockDal.GetStockBalance());
        }

        public IActionResult Adjustment()
        {
            if (!Can("StockAdjustment")) return AccessDenied();

            ViewBag.Categories = _stockDal.GetCategories();
            ViewBag.History = _stockDal.GetAdjustmentHistory();
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Adjustment(int categoryId, int denominationId, string adjustType, int boxQty,
            int packetQty, int sheetQty, int stampQty, string? reason)
        {
            if (!Can("StockAdjustment")) return AccessDenied();

            if (categoryId <= 0 || denominationId <= 0)
            {
                TempData["Error"] = "Please select a category and denomination.";
                return RedirectToAction(nameof(Adjustment));
            }

            string type = (adjustType ?? string.Empty).Trim().ToUpperInvariant();
            if (type != "ADD" && type != "LESS")
            {
                TempData["Error"] = "Select whether to add or remove stock.";
                return RedirectToAction(nameof(Adjustment));
            }

            if (boxQty < 0 || packetQty < 0 || sheetQty < 0 || stampQty < 0)
            {
                TempData["Error"] = "Quantities cannot be negative.";
                return RedirectToAction(nameof(Adjustment));
            }

            if (boxQty + packetQty + sheetQty + stampQty <= 0)
            {
                TempData["Error"] = "Enter at least one quantity to adjust.";
                return RedirectToAction(nameof(Adjustment));
            }

            try
            {
                bool ok = _stockDal.AdjustStock(categoryId, denominationId, type, boxQty, packetQty, sheetQty,
                    stampQty, reason ?? string.Empty);

                TempData[ok ? "Success" : "Error"] = ok
                    ? "Stock adjusted successfully."
                    : "No stock record exists for this category and denomination.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
            }

            return RedirectToAction(nameof(Adjustment));
        }

        [HttpGet]
        public IActionResult Denominations(int categoryId)
        {
            if (!CanAny("StockIn", "StockAdjustment", "IndentEntryer", "SaleReturn")) return Forbid();

            var list = _stockDal.GetDenominationsByCategory(categoryId).Rows
                .Cast<System.Data.DataRow>()
                .Select(row => new
                {
                    id = row["DenominationID"],
                    text = Convert.ToString(row.Table.Columns.Contains("DisplayDenomination")
                        ? row["DisplayDenomination"]
                        : row["Denomination"])
                });

            return Json(list);
        }
    }
}
