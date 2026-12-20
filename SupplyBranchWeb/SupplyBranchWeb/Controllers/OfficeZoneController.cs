using Microsoft.AspNetCore.Mvc;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Models;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    public class OfficeZoneController : BaseController
    {
        private readonly OfficeZoneDAL _dal;

        public OfficeZoneController(PermissionService permissions, OfficeZoneDAL dal) : base(permissions)
        {
            _dal = dal;
        }

        public IActionResult Index(string? q)
        {
            if (!Can("Master")) return AccessDenied();

            ViewBag.Search = q;
            return View(_dal.GetAll());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Save(OfficeZone model)
        {
            if (!Can("Master")) return AccessDenied();

            string name = (model.ZoneName ?? string.Empty).Trim();

            if (name.Length == 0)
            {
                TempData["Error"] = "Zone name is required.";
                return RedirectToAction(nameof(Index));
            }

            if (_dal.IsZoneExists(name, model.ZoneID))
            {
                TempData["Error"] = $"Zone '{name}' already exists.";
                return RedirectToAction(nameof(Index));
            }

            bool ok = model.ZoneID > 0
                ? _dal.Update(new OfficeZone { ZoneID = model.ZoneID, ZoneName = name })
                : _dal.Save(new OfficeZone { ZoneName = name });

            TempData[ok ? "Success" : "Error"] = ok
                ? (model.ZoneID > 0 ? "Zone updated." : "Zone added.")
                : "Could not save the zone.";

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
                    ? "Zone deleted."
                    : "Zone could not be deleted.";
            }
            catch
            {
                TempData["Error"] = "This zone is in use and cannot be deleted.";
            }

            return RedirectToAction(nameof(Index));
        }
    }
}
