using Microsoft.AspNetCore.Mvc;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Models;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    public class UnitConversionController : BaseController
    {
        private readonly UnitConversionDAL _dal;
        private readonly StampCategoryDAL _categoryDal;

        public UnitConversionController(PermissionService permissions, UnitConversionDAL dal, StampCategoryDAL categoryDal)
            : base(permissions)
        {
            _dal = dal;
            _categoryDal = categoryDal;
        }

        public IActionResult Index()
        {
            if (!Can("Master")) return AccessDenied();

            ViewBag.Categories = _categoryDal.GetAll();
            return View(_dal.GetAll());
        }

        [HttpGet]
        public IActionResult Denominations(int categoryId)
        {
            if (!Can("Master")) return Forbid();

            var list = _dal.GetDenominations(categoryId).Rows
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

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Save(UnitConversionModel model)
        {
            if (!Can("Master")) return AccessDenied();

            if (model.CategoryID <= 0 || model.DenominationID <= 0)
            {
                TempData["Error"] = "Category and denomination are required.";
                return RedirectToAction(nameof(Index));
            }

            if (model.PacketsPerBox <= 0 || model.SheetsPerPacket <= 0 || model.PiecesPerSheet <= 0)
            {
                TempData["Error"] = "Packets per box, sheets per packet and pieces per sheet must be greater than zero.";
                return RedirectToAction(nameof(Index));
            }

            if (_dal.IsDuplicate(model.ConversionID, model.CategoryID, model.DenominationID))
            {
                TempData["Error"] = "A unit conversion already exists for this category and denomination.";
                return RedirectToAction(nameof(Index));
            }

            UnitConversionModel conversion = new UnitConversionModel
            {
                ConversionID = model.ConversionID,
                CategoryID = model.CategoryID,
                DenominationID = model.DenominationID,
                PacketsPerBox = model.PacketsPerBox,
                SheetsPerPacket = model.SheetsPerPacket,
                PiecesPerSheet = model.PiecesPerSheet,
                Remarks = (model.Remarks ?? string.Empty).Trim()
            };

            bool ok = model.ConversionID > 0 ? _dal.Update(conversion) : _dal.Save(conversion);

            TempData[ok ? "Success" : "Error"] = ok
                ? (model.ConversionID > 0 ? "Unit conversion updated." : "Unit conversion added.")
                : "Could not save the unit conversion.";

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Delete(int id)
        {
            if (!Can("Master")) return AccessDenied();

            try
            {
                bool ok = _dal.Delete(id);
                TempData[ok ? "Success" : "Error"] = ok
                    ? "Unit conversion deleted."
                    : "Unit conversion could not be deleted.";
            }
            catch
            {
                TempData["Error"] = "This unit conversion is in use and cannot be deleted.";
            }

            return RedirectToAction(nameof(Index));
        }
    }
}
