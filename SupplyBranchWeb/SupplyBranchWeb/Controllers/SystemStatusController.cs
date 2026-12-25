using Microsoft.AspNetCore.Mvc;
using SupplyBranchWeb.Helpers;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    public class SystemStatusController : BaseController
    {
        private readonly DBHelper _db;
        private readonly ILogger<SystemStatusController> _logger;
        private readonly IWebHostEnvironment _environment;

        public SystemStatusController(
            PermissionService permissions,
            DBHelper db,
            ILogger<SystemStatusController> logger,
            IWebHostEnvironment environment)
            : base(permissions)
        {
            _db = db;
            _logger = logger;
            _environment = environment;
        }

        [HttpGet]
        public IActionResult Index()
        {
            if (!Permissions.IsAdmin) return AccessDenied();

            bool databaseConnected;
            try
            {
                databaseConnected = Convert.ToInt32(_db.ExecuteScalar("SELECT 1")) == 1;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "System status check could not connect to the database.");
                databaseConnected = false;
            }

            ViewBag.DatabaseConnected = databaseConnected;
            ViewBag.CheckedAt = DateTimeOffset.Now;
            ViewBag.EnvironmentName = _environment.EnvironmentName;
            ViewBag.RuntimeVersion = Environment.Version.ToString();

            return View();
        }
    }
}
