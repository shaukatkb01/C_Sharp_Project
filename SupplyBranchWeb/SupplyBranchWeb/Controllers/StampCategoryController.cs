using Microsoft.AspNetCore.Mvc;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Models;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    public class StampCategoryController : BaseController
    {
        private readonly StampCategoryDAL _dal;

        public StampCategoryController(PermissionService permissions, StampCategoryDAL dal) : base(permissions)
        {
            _dal = dal;
        }

        public IActionResult Index(string? q)
        {
            if (!Can("Master")) return AccessDenied();

            ViewBag.Search = q;
            return View(string.IsNullOrWhiteSpace(q) ? _dal.GetAll() : _dal.Search(q.Trim()));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Save(StampCategoryModel model)
        {
            if (!Can("Master")) return AccessDenied();

            string name = (model.Name ?? string.Empty).Trim();

            if (name.Length == 0)
            {
                TempData["Error"] = "Category name is required.";
                return RedirectToAction(nameof(Index));
            }

            if (_dal.Exists(name, model.CategoryID))
            {
                TempData["Error"] = $"Category '{name}' already exists.";
                return RedirectToAction(nameof(Index));
            }

            StampCategoryModel category = new StampCategoryModel
            {
                CategoryID = model.CategoryID,
                Name = name,
                Description = (model.Description ?? string.Empty).Trim()
            };

            bool ok = model.CategoryID > 0 ? _dal.Update(category) : _dal.Insert(category);

            TempData[ok ? "Success" : "Error"] = ok
                ? (model.CategoryID > 0 ? "Category updated." : "Category added.")
                : "Could not save the category.";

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
                    ? "Category deleted."
                    : "Category could not be deleted.";
            }
            catch
            {
                TempData["Error"] = "This category is in use and cannot be deleted.";
            }

            return RedirectToAction(nameof(Index));
        }
    }
}
