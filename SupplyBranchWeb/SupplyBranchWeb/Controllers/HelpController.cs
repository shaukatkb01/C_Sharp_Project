using Microsoft.AspNetCore.Mvc;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    public class HelpController : BaseController
    {
        public HelpController(PermissionService permissions) : base(permissions)
        {
        }

        public IActionResult Guide()
        {
            if (!Can("Help")) return AccessDenied();
            return View();
        }

        public IActionResult About()
        {
            if (!Can("Help")) return AccessDenied();
            return View();
        }
    }
}
