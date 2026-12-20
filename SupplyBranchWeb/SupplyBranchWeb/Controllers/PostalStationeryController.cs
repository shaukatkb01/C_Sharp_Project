using Microsoft.AspNetCore.Mvc;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    public class PostalStationeryController : BaseController
    {
        public PostalStationeryController(PermissionService permissions) : base(permissions)
        {
        }

        public IActionResult Index()
        {
            if (!Can("SUPPLY")) return AccessDenied();
            return View();
        }
    }
}
