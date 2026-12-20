using Microsoft.AspNetCore.Mvc;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Models;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    public class OfficeController : BaseController
    {
        private readonly OfficeDAL _dal;
        private readonly OfficeZoneDAL _zoneDal;

        public OfficeController(PermissionService permissions, OfficeDAL dal, OfficeZoneDAL zoneDal) : base(permissions)
        {
            _dal = dal;
            _zoneDal = zoneDal;
        }

        public IActionResult Index(string? q)
        {
            if (!Can("Master")) return AccessDenied();

            ViewBag.Search = q;
            ViewBag.Zones = _zoneDal.GetZones();

            return View(string.IsNullOrWhiteSpace(q) ? _dal.GetAll() : _dal.Search(q.Trim()));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Save(Office model)
        {
            if (!Can("Master")) return AccessDenied();

            string officeName = (model.OfficeName ?? string.Empty).Trim();
            string fileNo = (model.OfficeFileNo ?? string.Empty).Trim();
            string code = (model.OfficeCode ?? string.Empty).Trim();

            if (officeName.Length == 0 || model.ZoneID <= 0)
            {
                TempData["Error"] = "Office name and zone are required.";
                return RedirectToAction(nameof(Index));
            }

            if (_dal.IsOfficeExists(officeName, model.ZoneID, model.OfficeID))
            {
                TempData["Error"] = $"Office '{officeName}' already exists in this zone.";
                return RedirectToAction(nameof(Index));
            }

            if (fileNo.Length > 0 && _dal.IsFileNoExists(fileNo, model.OfficeID))
            {
                TempData["Error"] = $"File No '{fileNo}' is already used by another office.";
                return RedirectToAction(nameof(Index));
            }

            Office office = new Office
            {
                OfficeID = model.OfficeID,
                OfficeName = officeName,
                OfficeFileNo = fileNo,
                OfficeCode = code,
                ZoneID = model.ZoneID
            };

            bool ok = model.OfficeID > 0 ? _dal.Update(office) : _dal.Save(office);

            TempData[ok ? "Success" : "Error"] = ok
                ? (model.OfficeID > 0 ? "Office updated." : "Office added.")
                : "Could not save the office.";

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
                    ? "Office deleted."
                    : "Office could not be deleted.";
            }
            catch
            {
                TempData["Error"] = "This office is in use and cannot be deleted.";
            }

            return RedirectToAction(nameof(Index));
        }
    }
}
