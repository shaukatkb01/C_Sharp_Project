using System.Data;
using Microsoft.AspNetCore.Mvc;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    public class SaleReturnController : BaseController
    {
        private readonly SaleReturnDAL _returnDal;
        private readonly SupplyDAL _supplyDal;
        private readonly StockDAL _stockDal;

        public SaleReturnController(PermissionService permissions, SaleReturnDAL returnDal, SupplyDAL supplyDal, StockDAL stockDal)
            : base(permissions)
        {
            _returnDal = returnDal;
            _supplyDal = supplyDal;
            _stockDal = stockDal;
        }

        // -----------------------------------------------------------------
        // List
        // -----------------------------------------------------------------
        public IActionResult Index(string? returnNo, string? status, DateTime? fromDate, DateTime? toDate)
        {
            if (!Can("SaleReturn")) return AccessDenied();

            DateTime from = fromDate ?? DateTime.Today.AddMonths(-1);
            DateTime to = toDate ?? DateTime.Today;

            ViewBag.ReturnNo = returnNo;
            ViewBag.Status = status ?? "All";
            ViewBag.FromDate = from;
            ViewBag.ToDate = to;

            return View(_returnDal.GetSaleReturns(returnNo ?? string.Empty, status ?? "All", from, to));
        }

        // -----------------------------------------------------------------
        // Entry (new / edit draft)
        // -----------------------------------------------------------------
        [HttpGet]
        public IActionResult Create(int id = 0, int supplyId = 0)
        {
            if (!Can("SaleReturn")) return AccessDenied();

            ViewBag.IssuedSupplies = _supplyDal.GetSuppliesByStatusIDs(new[] { 3 });
            ViewBag.ReturnId = id;
            ViewBag.SupplyId = supplyId;
            ViewBag.Today = DateTime.Today.ToString("yyyy-MM-dd");
            ViewBag.FinancialYear = SupplyDAL.GetFinancialYearsRange(DateTime.Today).CurrentFY;

            DataRow? header = null;
            string returnNo = string.Empty;
            string financialYear = ViewBag.FinancialYear;
            DateTime returnDate = DateTime.Today;
            string remarks = string.Empty;

            if (id > 0)
            {
                DataTable dt = _returnDal.GetSaleReturnHeader(id);
                if (dt.Rows.Count == 0)
                {
                    TempData["Error"] = "Sale return not found.";
                    return RedirectToAction(nameof(Index));
                }

                header = dt.Rows[0];
                supplyId = ToInt(header["SupplyID"]);
                returnNo = Convert.ToString(header["ReturnNo"]) ?? string.Empty;
                financialYear = Convert.ToString(header["FinancialYear"]) ?? financialYear;
                returnDate = Convert.ToDateTime(header["ReturnDate"]);
                remarks = Convert.ToString(header["Remarks"]) ?? string.Empty;

                if (ToInt(header["StatusID"]) == 3)
                {
                    TempData["Warning"] = "This sale return is already posted and cannot be edited.";
                    return RedirectToAction(nameof(Details), new { id });
                }
            }

            ViewBag.ReturnNo = returnNo;
            ViewBag.FinancialYear = financialYear;
            ViewBag.ReturnDate = returnDate.ToString("yyyy-MM-dd");
            ViewBag.Remarks = remarks;
            ViewBag.Header = header;

            DataTable items = new DataTable();
            if (supplyId > 0)
            {
                items = BuildReturnableTable(supplyId, id);
                ViewBag.SupplyHeader = _returnDal.GetSaleReturnHeader(id).Rows.Count > 0
                    ? null
                    : _supplyDal.GetSupplyHeader(supplyId);
                ViewBag.SupplyInfo = _supplyDal.GetDraftHeader(supplyId);
            }

            ViewBag.Items = items;
            ViewBag.Stock = id > 0 ? _returnDal.GetSaleReturnStock(id) : new DataTable();

            return View();
        }

        // -----------------------------------------------------------------
        // Save draft / post
        // -----------------------------------------------------------------
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Save(int returnId, string returnNo, DateTime returnDate, int supplyId, string? remarks,
            int[]? supplyDetailId, int[]? categoryId, int[]? denominationId, int[]? piecesPerSheet,
            int[]? returnSheets, int[]? returnPieces, int[]? maxReturnable,
            string[]? returnRemarks, int[]? stockBox, int[]? stockPacket, int[]? stockSheet, int[]? stockStamp,
            string action = "draft")
        {
            if (!Can("SaleReturn")) return AccessDenied();

            returnNo = (returnNo ?? string.Empty).Trim();

            if (returnNo.Length == 0)
            {
                TempData["Error"] = "Return No is required.";
                return RedirectToAction(nameof(Create), new { id = returnId, supplyId });
            }

            if (supplyId <= 0)
            {
                TempData["Error"] = "Please select an issued supply.";
                return RedirectToAction(nameof(Create), new { id = returnId });
            }

            if (_returnDal.ReturnNoExists(returnNo, returnId))
            {
                TempData["Error"] = $"Return No '{returnNo}' already exists.";
                return RedirectToAction(nameof(Create), new { id = returnId, supplyId });
            }

            List<SaleReturnLine> lines = new List<SaleReturnLine>();
            List<SaleReturnStockLine> stock = new List<SaleReturnStockLine>();

            if (supplyDetailId != null && categoryId != null && denominationId != null && piecesPerSheet != null &&
                returnSheets != null && returnPieces != null)
            {
                int count = new[]
                {
                    supplyDetailId.Length, categoryId.Length, denominationId.Length,
                    piecesPerSheet.Length, returnSheets.Length, returnPieces.Length
                }.Min();

                for (int i = 0; i < count; i++)
                {
                    int sheets = Math.Max(0, returnSheets[i]);
                    int pieces = Math.Max(0, returnPieces[i]);
                    int perSheet = Math.Max(0, piecesPerSheet[i]);
                    int total = (sheets * perSheet) + pieces;

                    if (total <= 0) continue;

                    int allowed = maxReturnable != null && i < maxReturnable.Length ? maxReturnable[i] : int.MaxValue;
                    if (total > allowed)
                    {
                        TempData["Error"] = "Return quantity exceeds the remaining issued balance for one or more items.";
                        return RedirectToAction(nameof(Create), new { id = returnId, supplyId });
                    }

                    lines.Add(new SaleReturnLine
                    {
                        SupplyDetailID = supplyDetailId[i],
                        CategoryID = categoryId[i],
                        DenominationID = denominationId[i],
                        PiecesPerSheet = perSheet,
                        ReturnSheets = sheets,
                        ReturnPieces = pieces,
                        TotalPieces = total,
                        Remarks = ValueAt(returnRemarks, i)
                    });
                }
            }

            if (lines.Count == 0)
            {
                TempData["Error"] = "Enter Return Sheets or Return Pieces for at least one item.";
                return RedirectToAction(nameof(Create), new { id = returnId, supplyId });
            }

            if (categoryId != null && denominationId != null)
            {
                int count = new[]
                {
                    categoryId.Length, denominationId.Length,
                    stockBox?.Length ?? 0, stockPacket?.Length ?? 0, stockSheet?.Length ?? 0, stockStamp?.Length ?? 0
                }.Min();

                for (int i = 0; i < count; i++)
                {
                    int box = Math.Max(0, ValueAt(stockBox, i));
                    int packet = Math.Max(0, ValueAt(stockPacket, i));
                    int sheet = Math.Max(0, ValueAt(stockSheet, i));
                    int stamp = Math.Max(0, ValueAt(stockStamp, i));

                    if (box + packet + sheet + stamp == 0) continue;

                    SaleReturnStockLine existing = stock.FirstOrDefault(s =>
                        s.CategoryID == categoryId[i] && s.DenominationID == denominationId[i]);

                    if (existing != null)
                    {
                        existing.BoxQty += box;
                        existing.PacketQty += packet;
                        existing.SheetQty += sheet;
                        existing.StampQty += stamp;
                    }
                    else
                    {
                        stock.Add(new SaleReturnStockLine
                        {
                            CategoryID = categoryId[i],
                            DenominationID = denominationId[i],
                            BoxQty = box,
                            PacketQty = packet,
                            SheetQty = sheet,
                            StampQty = stamp
                        });
                    }
                }
            }

            string financialYear = SupplyDAL.GetFinancialYearsRange(returnDate).CurrentFY;

            try
            {
                if (string.Equals(action, "post", StringComparison.OrdinalIgnoreCase))
                {
                    int postedId = _returnDal.PostReturnWithStockIn(returnId, returnNo, financialYear, returnDate,
                        supplyId, remarks ?? string.Empty, lines, stock);

                    TempData["Success"] = "Sale return posted successfully. Stock has been added back.";
                    return RedirectToAction(nameof(Details), new { id = postedId });
                }

                int savedId = _returnDal.SaveDraft(returnId, returnNo, financialYear, returnDate, supplyId,
                    remarks ?? string.Empty, lines, stock);

                TempData["Success"] = "Sale return draft saved.";
                return RedirectToAction(nameof(Create), new { id = savedId, supplyId });
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Create), new { id = returnId, supplyId });
            }
        }

        // -----------------------------------------------------------------
        // Details
        // -----------------------------------------------------------------
        [HttpGet]
        public IActionResult Details(int id)
        {
            if (!Can("SaleReturn")) return AccessDenied();

            DataTable header = _returnDal.GetSaleReturnHeader(id);
            if (header.Rows.Count == 0)
            {
                TempData["Error"] = "Sale return not found.";
                return RedirectToAction(nameof(Index));
            }

            ViewBag.Header = header.Rows[0];
            ViewBag.Details = _returnDal.GetSaleReturnDetails(id);
            ViewBag.Stock = _returnDal.GetSaleReturnStock(id);

            return View();
        }

        // -----------------------------------------------------------------
        private DataTable BuildReturnableTable(int supplyId, int excludeReturnId)
        {
            DataTable source = _supplyDal.GetSupplyDetails(supplyId);

            DataTable dt = new DataTable();
            dt.Columns.Add("SupplyDetailID", typeof(int));
            dt.Columns.Add("CategoryID", typeof(int));
            dt.Columns.Add("DenominationID", typeof(int));
            dt.Columns.Add("CategoryName", typeof(string));
            dt.Columns.Add("Denomination", typeof(object));
            dt.Columns.Add("PiecesPerSheet", typeof(int));
            dt.Columns.Add("IssuedSheets", typeof(int));
            dt.Columns.Add("IssuedPieces", typeof(int));
            dt.Columns.Add("AlreadyReturned", typeof(int));
            dt.Columns.Add("MaxReturnable", typeof(int));
            dt.Columns.Add("ReturnSheets", typeof(int));
            dt.Columns.Add("ReturnPieces", typeof(int));
            dt.Columns.Add("ReturnRemarks", typeof(string));
            dt.Columns.Add("StockBox", typeof(int));
            dt.Columns.Add("StockPacket", typeof(int));
            dt.Columns.Add("StockSheet", typeof(int));
            dt.Columns.Add("StockStamp", typeof(int));

            foreach (DataRow src in source.Rows)
            {
                int detailId = ToInt(src["SupplyDetailID"]);
                int issuedTotal = ToInt(src["SupplyTotalPieces"]);
                int alreadyReturned = _returnDal.GetAlreadyReturnedPieces(detailId, excludeReturnId);

                DataRow row = dt.NewRow();
                row["SupplyDetailID"] = detailId;
                row["CategoryID"] = ToInt(src["CategoryID"]);
                row["DenominationID"] = ToInt(src["DenominationID"]);
                row["CategoryName"] = Convert.ToString(src["CategoryName"]);
                row["Denomination"] = src["Denomination"];
                row["PiecesPerSheet"] = ToInt(src["PiecesPerSheet"]);
                row["IssuedSheets"] = ToInt(src["SupplySheets"]);
                row["IssuedPieces"] = issuedTotal;
                row["AlreadyReturned"] = alreadyReturned;
                row["MaxReturnable"] = Math.Max(0, issuedTotal - alreadyReturned);
                row["ReturnSheets"] = 0;
                row["ReturnPieces"] = 0;
                row["ReturnRemarks"] = string.Empty;
                row["StockBox"] = 0;
                row["StockPacket"] = 0;
                row["StockSheet"] = 0;
                row["StockStamp"] = 0;
                dt.Rows.Add(row);
            }

            if (excludeReturnId > 0)
            {
                DataTable savedDetails = _returnDal.GetSaleReturnDetails(excludeReturnId);
                foreach (DataRow saved in savedDetails.Rows)
                {
                    int detailId = ToInt(saved["SupplyDetailID"]);
                    DataRow? row = dt.Rows.Cast<DataRow>().FirstOrDefault(r => ToInt(r["SupplyDetailID"]) == detailId);
                    if (row == null) continue;

                    row["ReturnSheets"] = ToInt(saved["ReturnSheets"]);
                    row["ReturnPieces"] = ToInt(saved["ReturnLoosePieces"]);
                    row["ReturnRemarks"] = Convert.ToString(saved["ReturnRemarks"]) ?? string.Empty;
                }

                DataTable savedStock = _returnDal.GetSaleReturnStock(excludeReturnId);
                foreach (DataRow saved in savedStock.Rows)
                {
                    int cat = ToInt(saved["CategoryID"]);
                    int den = ToInt(saved["DenominationID"]);
                    DataRow? row = dt.Rows.Cast<DataRow>().FirstOrDefault(r =>
                        ToInt(r["CategoryID"]) == cat && ToInt(r["DenominationID"]) == den);
                    if (row == null) continue;

                    row["StockBox"] = ToInt(saved["BoxQty"]);
                    row["StockPacket"] = ToInt(saved["PacketQty"]);
                    row["StockSheet"] = ToInt(saved["SheetQty"]);
                    row["StockStamp"] = ToInt(saved["StampQty"]);
                }
            }

            return dt;
        }

        private static int ValueAt(int[]? values, int index) =>
            values != null && index < values.Length ? values[index] : 0;

        private static string ValueAt(string[]? values, int index) =>
            values != null && index < values.Length ? (values[index] ?? string.Empty).Trim() : string.Empty;

        private static int ToInt(object? value) =>
            value == null || value == DBNull.Value ? 0 : Convert.ToInt32(value);
    }
}
