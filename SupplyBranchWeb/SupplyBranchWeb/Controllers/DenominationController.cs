using Microsoft.AspNetCore.Mvc;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Models;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    public class DenominationController : BaseController
    {
        private readonly DenominationDAL _dal;
        private readonly StampCategoryDAL _categoryDal;

        public DenominationController(PermissionService permissions, DenominationDAL dal, StampCategoryDAL categoryDal)
            : base(permissions)
        {
            _dal = dal;
            _categoryDal = categoryDal;
        }

        public IActionResult Index(string? q)
        {
            if (!Can("Master")) return AccessDenied();

            ViewBag.Search = q;
            ViewBag.Categories = _categoryDal.GetAll();

            return View(string.IsNullOrWhiteSpace(q) ? _dal.GetAll() : _dal.Search(q.Trim()));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Save(DenominationModel model)
        {
            if (!Can("Master")) return AccessDenied();

            if (model.CategoryID <= 0 || model.Denomination <= 0)
            {
                TempData["Error"] = "Category and denomination value are required.";
                return RedirectToAction(nameof(Index));
            }

            if (_dal.Exists(model.CategoryID, model.Denomination, model.DenominationID))
            {
                TempData["Error"] = "This denomination already exists for the selected category.";
                return RedirectToAction(nameof(Index));
            }

            DenominationModel denomination = new DenominationModel
            {
                DenominationID = model.DenominationID,
                CategoryID = model.CategoryID,
                Denomination = model.Denomination
            };

            bool ok = model.DenominationID > 0 ? _dal.Update(denomination) : _dal.Insert(denomination);

            TempData[ok ? "Success" : "Error"] = ok
                ? (model.DenominationID > 0 ? "Denomination updated." : "Denomination added.")
                : "Could not save the denomination.";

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
                    ? "Denomination deleted."
                    : "Denomination could not be deleted.";
            }
            catch
            {
                TempData["Error"] = "This denomination is in use and cannot be deleted.";
            }

            return RedirectToAction(nameof(Index));
        }
    }
}
