using Microsoft.AspNetCore.Mvc;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    public abstract class BaseController : Controller
    {
        protected readonly PermissionService Permissions;

        protected BaseController(PermissionService permissions)
        {
            Permissions = permissions;
        }

        protected bool Can(string? moduleCode) => Permissions.Can(moduleCode);

        protected bool CanAny(params string[] moduleCodes) =>
            moduleCodes != null && moduleCodes.Any(code => Permissions.Can(code));

        protected IActionResult AccessDenied() => RedirectToAction("AccessDenied", "Home");
    }
}
