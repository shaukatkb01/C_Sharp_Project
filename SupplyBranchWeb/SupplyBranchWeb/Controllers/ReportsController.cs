using System.Data;
using Microsoft.AspNetCore.Mvc;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Helpers;
using SupplyBranchWeb.Models;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    public class ReportsController : BaseController
    {
        private readonly ReportDAL _reportDal;
        private readonly SupplyDAL _supplyDal;
        private readonly OfficeDAL _officeDal;

        public ReportsController(PermissionService permissions, ReportDAL reportDal, SupplyDAL supplyDal, OfficeDAL officeDal)
            : base(permissions)
        {
            _reportDal = reportDal;
            _supplyDal = supplyDal;
            _officeDal = officeDal;
        }

        // -----------------------------------------------------------------
        // General reports
        // -----------------------------------------------------------------
        [HttpGet]
        public IActionResult Index(string? reportType, int? categoryId, int? denominationId,
            int? officeId, int? statusId, DateTime? fromDate, DateTime? toDate,
            string? transactionType, string? financialYear)
        {
            if (!Can("GeneralReport")) return AccessDenied();

            reportType = ReportBuilder.Normalize(reportType);

            bool isSupply = reportType is "office-wise-supply" or "category-wise-supply" or
                "supply-register" or "dispatch-register" or "invoice-register" or "index-register";
            bool isIndent = reportType is "indent-register" or "pending-supplies" or
                "office-wise-indent" or "category-wise-indent";
            bool isStock = reportType is "current-stock" or "stock-register";
            bool isSaleReturn = reportType == "sale-return-register";

            DateTime from = fromDate ?? new DateTime(DateTime.Today.Year, 1, 1);
            DateTime to = toDate ?? DateTime.Today;

            DataTable categories = _reportDal.GetCategories();
            DataTable offices = _officeDal.GetByZone(0);
            DataTable denominations = _reportDal.GetDenominations(categoryId);

            ViewBag.ReportType = reportType;
            ViewBag.CategoryId = categoryId;
            ViewBag.DenominationId = denominationId;
            ViewBag.OfficeId = officeId;
            ViewBag.StatusId = statusId;
            ViewBag.FromDate = from;
            ViewBag.ToDate = to;
            ViewBag.TransactionType = string.IsNullOrWhiteSpace(transactionType) ? "All" : transactionType;
            ViewBag.FinancialYear = financialYear;
            ViewBag.IsSupply = isSupply;
            ViewBag.IsIndent = isIndent;
            ViewBag.IsStock = isStock;
            ViewBag.ShowOffice = !isStock;
            ViewBag.ShowDates = reportType != "current-stock";
            ViewBag.ShowStatus = isSupply || isSaleReturn;
            ViewBag.ShowFinancialYear = isSupply || isSaleReturn;
            ViewBag.ShowDenomination = isIndent || isStock || isSaleReturn;
            ViewBag.ShowTransactionType = reportType == "stock-register";
            ViewBag.Categories = categories;
            ViewBag.Offices = offices;
            ViewBag.Denominations = denominations;

            ReportFilter filter = new ReportFilter
            {
                CategoryID = categoryId > 0 ? categoryId : null,
                DenominationID = denominationId > 0 ? denominationId : null,
                OfficeID = officeId > 0 ? officeId : null,
                StatusID = isSupply && statusId > 0 ? statusId : null,
                FromDate = reportType == "current-stock" ? null : from,
                ToDate = reportType == "current-stock" ? null : to,
                FinancialYear = isSupply && !string.IsNullOrWhiteSpace(financialYear) ? financialYear : null
            };

            DataTable data;

            switch (reportType)
            {
                case "office-wise-supply":
                case "dispatch-register":
                    filter.StatusID = 3;
                    data = _reportDal.GetSupplyRegister(filter);
                    break;

                case "supply-register":
                    filter.SupplyRegisterOnly = true;
                    data = _reportDal.GetSupplyRegister(filter);
                    break;

                case "category-wise-supply":
                case "index-register":
                    data = _reportDal.GetSupplyRegister(filter);
                    break;

                case "invoice-register":
                    data = _reportDal.GetSupplyRegister(filter)
                        .DefaultView
                        .ToTable(true, "OfficeName", "SupplyNo", "InvoiceNo");
                    break;

                case "indent-register":
                case "pending-supplies":
                    data = _reportDal.GetIndentCurrentBalanceReport(filter);
                    if (reportType == "pending-supplies") data = PendingOnly(data);
                    break;

                case "office-wise-indent":
                case "category-wise-indent":
                    data = _reportDal.GetIndentRegister(filter);
                    break;

                case "current-stock":
                    data = _reportDal.GetCurrentStockReport(categoryId ?? 0, denominationId ?? 0);
                    break;

                case "stock-register":
                    data = _reportDal.GetStockTransaction(categoryId ?? 0, denominationId ?? 0,
                        string.IsNullOrWhiteSpace(transactionType) ? "All" : transactionType, from, to);
                    break;

                case "sale-return-register":
                    data = _reportDal.GetSaleReturnRegister(filter);
                    break;

                default:
                    data = _reportDal.GetIndentCurrentBalanceReport(filter);
                    break;
            }

            ReportDefinition definition = ReportBuilder.Create(reportType);

            if (reportType == "stock-register")
            {
                definition.Totals = ReportBuilder.StockTotals(data);
                definition.Summary = "Total Transactions: " + data.Rows.Count.ToString("#,##0") +
                    "     |     Newest first     |     IN = receipts / opening, OUT = issues to offices";
            }
            else if (reportType == "current-stock")
            {
                definition.Summary = "Total items: " + data.Rows.Count.ToString("#,##0") +
                    "      |      Grouped by stamp category      |      Quantities in stored units: Box / Packet / Sheets / Pieces";
            }

            ReportPageModel model = new ReportPageModel
            {
                Definition = definition,
                Rows = ReportBuilder.BuildRows(definition, data),
                TotalRecords = data.Rows.Count,
                FilterSummary = BuildFilterSummary(reportType, isStock, from, to, officeId, categoryId,
                    denominationId, statusId, transactionType, financialYear,
                    categories, offices, denominations)
            };

            return View(model);
        }

        private static DataTable PendingOnly(DataTable data)
        {
            DataTable copy = data.Clone();

            foreach (DataRow row in data.Rows)
            {
                long sheets = ToLong(row.Table.Columns.Contains("CurrentBalanceSheets") ? row["CurrentBalanceSheets"] : null);
                long pieces = ToLong(row.Table.Columns.Contains("CurrentBalancePieces") ? row["CurrentBalancePieces"] : null);

                if (sheets > 0 || pieces > 0)
                {
                    copy.ImportRow(row);
                }
            }

            return copy;
        }

        private static long ToLong(object? value)
        {
            if (value == null || value == DBNull.Value) return 0;
            return long.TryParse(Convert.ToString(value), out long result) ? result : 0;
        }

        private static string BuildFilterSummary(string reportType, bool isStock, DateTime from, DateTime to,
            int? officeId, int? categoryId, int? denominationId, int? statusId,
            string? transactionType, string? financialYear,
            DataTable categories, DataTable offices, DataTable denominations)
        {
            var parts = new List<string>();

            if (reportType == "current-stock")
            {
                parts.Add("Live stock position");
            }
            else if (reportType == "stock-register")
            {
                string type = string.IsNullOrWhiteSpace(transactionType) ? "All" : transactionType.Trim();
                parts.Add("Period: " + from.ToString("dd-MM-yyyy") + " to " + to.ToString("dd-MM-yyyy"));
                parts.Add(type == "All" ? "All movements" : (type == "IN" ? "Stock In only" : "Stock Out only"));
            }
            else
            {
                parts.Add("Period: " + from.ToString("dd-MM-yyyy") + " to " + to.ToString("dd-MM-yyyy"));
            }

            if (officeId > 0)
            {
                string name = Lookup(offices, "OfficeID", officeId.Value, "OfficeName");
                if (name.Length > 0) parts.Add("Office: " + name);
            }

            if (categoryId > 0)
            {
                string name = Lookup(categories, "CategoryID", categoryId.Value, "Name");
                if (name.Length > 0) parts.Add("Category: " + name.Trim());
            }

            if (denominationId > 0)
            {
                string name = Lookup(denominations, "DenominationID", denominationId.Value, "DisplayDenomination");
                if (name.Length > 0) parts.Add("Denomination: " + name.Trim());
            }

            if (statusId > 0)
            {
                string status = statusId.Value switch
                {
                    1 => "Draft",
                    2 => "Approved",
                    3 => reportType == "sale-return-register" ? "Posted" : "Issued",
                    4 => "Cancelled",
                    5 => "Open",
                    6 => "Partial",
                    7 => "Closed",
                    _ => "Status " + statusId.Value
                };
                parts.Add("Status: " + status);
            }

            if (!string.IsNullOrWhiteSpace(financialYear))
            {
                parts.Add("Financial year: " + financialYear.Trim());
            }

            return string.Join("  ·  ", parts);
        }

        private static string Lookup(DataTable table, string idColumn, int id, string textColumn)
        {
            if (!table.Columns.Contains(idColumn) || !table.Columns.Contains(textColumn)) return string.Empty;

            foreach (DataRow row in table.Rows)
            {
                if (Convert.ToInt32(row[idColumn]) == id)
                {
                    return Convert.ToString(row[textColumn]) ?? string.Empty;
                }
            }

            return string.Empty;
        }

        // -----------------------------------------------------------------
        // Denominations for the selected category (AJAX)
        // -----------------------------------------------------------------
        [HttpGet]
        public IActionResult Denominations(int categoryId)
        {
            if (!Can("GeneralReport")) return Forbid();

            var list = _reportDal.GetDenominations(categoryId).Rows
                .Cast<DataRow>()
                .Select(row => new
                {
                    id = row["DenominationID"],
                    text = Convert.ToString(row["DisplayDenomination"])
                });

            return Json(list);
        }

        [HttpGet]
        public IActionResult Demand(DateTime? fromDate, DateTime? toDate)
        {
            if (!Can("DemandPrint")) return AccessDenied();

            DateTime from = fromDate ?? DateTime.Today.AddMonths(-1);
            DateTime to = toDate ?? DateTime.Today;

            ViewBag.FromDate = from;
            ViewBag.ToDate = to;
            ViewBag.Supplies = _reportDal.GetSupplyMasterByDate(from, to);

            return View();
        }

        // -----------------------------------------------------------------
        // Demand print: selected supplies
        // -----------------------------------------------------------------
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult DemandPrint(string? ids, string? report)
        {
            if (!Can("DemandPrint")) return AccessDenied();

            string safeIds = SupplyDAL.SanitizeIdList(ids ?? string.Empty);

            if (string.IsNullOrWhiteSpace(safeIds))
            {
                TempData["Warning"] = "Please select at least one supply number.";
                return RedirectToAction(nameof(Demand));
            }

            string reportType = (report ?? "demand").Trim().ToLowerInvariant();
            if (reportType != "dispatch" && reportType != "memo" && reportType != "invoice")
                reportType = "demand";

            DataTable headers = _supplyDal.GetSupplyPerformaHeaderForMultiple(safeIds, null);
            DataTable details = _supplyDal.GetSupplyDemandDetailForMultiple(safeIds);

            List<SupplyDocumentPage> pages = new List<SupplyDocumentPage>();

            foreach (DataRow header in headers.Rows.Cast<DataRow>().OrderBy(row => Convert.ToInt32(row["SupplyID"])))
            {
                int supplyId = Convert.ToInt32(header["SupplyID"]);

                pages.Add(new SupplyDocumentPage
                {
                    Header = header,
                    Lines = details.Rows.Cast<DataRow>()
                        .Where(row => Convert.ToInt32(row["SupplyID"]) == supplyId)
                        .ToList()
                });
            }

            ViewBag.ReportType = reportType;
            ViewBag.Pages = pages;
            ViewBag.Headers = headers;
            ViewBag.Details = details;
            ViewBag.Ids = safeIds;

            return View();
        }
    }
}
