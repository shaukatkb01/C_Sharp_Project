using Microsoft.AspNetCore.Mvc;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    /// <summary>
    /// PS Branch > Items > Add New Items. The WinForms AddItems.cs form is only a launcher with
    /// two buttons (Signature Authority and Dispatch Type); the web version is a landing page
    /// with links to those lookup-maintenance screens. No DAL, no data entry, no POST.
    /// </summary>
    public sealed class PSItemsController : BaseController
    {
        private const string ModuleCode = "POSTALSTAMP";

        public PSItemsController(PermissionService permissions) : base(permissions)
        {
        }

        [HttpGet]
        public IActionResult Index()
        {
            if (!Can(ModuleCode)) return AccessDenied();
            return View();
        }
    }
}
