using Microsoft.AspNetCore.Mvc;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Models;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    public sealed class PostalStampController : BaseController
    {
        private const string ModuleCode = "POSTALSTAMP";
        private readonly PostalStampDAL _dal;

        public PostalStampController(PermissionService permissions, PostalStampDAL dal)
            : base(permissions)
        {
            _dal = dal;
        }

        [HttpGet]
        public IActionResult Index(string? q)
        {
            if (!Can(ModuleCode))
                return AccessDenied();

            var model = new PostalStampDashboardViewModel
            {
                FileIndexCount = _dal.CountTable("FileIndex"),
                InvoiceCount = _dal.CountTable("InvoiceRegister"),
                CommStampCount = _dal.CountTable("CommStamp"),
                PendingInvoiceCount = _dal.CountTable("PendingInvoice"),
                PhilatelicSupplyCount = _dal.CountTable("PhilatelicSupply"),
                StationeryTransactionCount = _dal.CountTable("StationeryTransactions"),
                RecentFiles = _dal.SearchFiles(q)
            };

            ViewBag.Search = q;
            ViewBag.FileTypes = _dal.GetFileTypes();
            return View(model);
        }
    }
}
