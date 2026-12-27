using Microsoft.AspNetCore.Mvc;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    /// <summary>
    /// PS Branch > Postal Stamp Reports index. The desktop ReportViewer forms are replaced by
    /// browser print views on each module's existing page; this landing page links to the
    /// report / print entry points (same POSTALSTAMP module gate).
    /// </summary>
    public sealed class PSReportsController : BaseController
    {
        private const string ModuleCode = "POSTALSTAMP";

        public PSReportsController(PermissionService permissions) : base(permissions)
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
