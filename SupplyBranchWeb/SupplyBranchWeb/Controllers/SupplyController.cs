using System.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Helpers;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    public class SupplyController : BaseController
    {
        private readonly SupplyDAL _supplyDal;
        private readonly StockDAL _stockDal;
        private readonly OfficeDAL _officeDal;
        private readonly SupplyNumberGenerator _numberGenerator;

        public SupplyController(
            PermissionService permissions,
            SupplyDAL supplyDal,
            StockDAL stockDal,
            OfficeDAL officeDal,
            SupplyNumberGenerator numberGenerator) : base(permissions)
        {
            _supplyDal = supplyDal;
            _stockDal = stockDal;
            _officeDal = officeDal;
            _numberGenerator = numberGenerator;
        }

        private static readonly string[] DispatchModes =
        {
            "By Post", "By Local Delivery", "By RMS", "By Courier", "By Hand", "Other"
        };

        private static readonly string[] PackingTypes =
        {
            "Bags", "Case", "Sheets", "Labels", "Packet", "Parcel", "Envelope", "Other"
        };

        // -----------------------------------------------------------------
        // Supply search (pending indents)
        // -----------------------------------------------------------------
        public IActionResult Index(int? officeId, DateTime? fromDate, DateTime? toDate, int filterType = 0,
            string? indentNo = null)
        {
            if (!CanAny("SupplySearch", "IndentEntryer")) return AccessDenied();

            ViewBag.Offices = _officeDal.GetByZone(0);
            ViewBag.OfficeId = officeId;
            ViewBag.FromDate = fromDate;
            ViewBag.ToDate = toDate;
            ViewBag.FilterType = filterType;
            ViewBag.IndentNo = indentNo;

            return View(_supplyDal.GetPendingIndent(officeId ?? 0, fromDate, toDate, filterType, indentNo ?? string.Empty));
        }

        // -----------------------------------------------------------------
        // Draft list
        // -----------------------------------------------------------------
        public IActionResult Drafts(int? officeId, int statusId, DateTime? fromDate, DateTime? toDate,
            string? supplyNo = null)
        {
            if (!Can("DraftSearch")) return AccessDenied();

            ViewBag.Offices = _officeDal.GetByZone(0);
            ViewBag.Statuses = _supplyDal.GetDraftStatus();
            ViewBag.OfficeId = officeId;
            ViewBag.StatusId = statusId;
            ViewBag.FromDate = fromDate;
            ViewBag.ToDate = toDate;
            ViewBag.SupplyNo = supplyNo;

            return View(_supplyDal.GetDraftSupply(officeId ?? 0, statusId, fromDate, toDate, supplyNo ?? string.Empty));
        }

        // -----------------------------------------------------------------
        // New supply from an indent
        // -----------------------------------------------------------------
        [HttpGet]
        public IActionResult Create(int indentId)
        {
            if (!Can("SupplySearch")) return AccessDenied();

            DataTable header = _supplyDal.GetIndentHeader(indentId);
            if (header.Rows.Count == 0)
            {
                TempData["Error"] = "Indent not found.";
                return RedirectToAction(nameof(Index));
            }

            int indentStatus = ToInt(header.Rows[0]["IndentStatus"]);
            if (indentStatus == 7)
            {
                TempData["Warning"] = "This indent is already closed. No further supply can be made.";
                return RedirectToAction(nameof(Index));
            }

            DataTable items = _supplyDal.GetIndentItems(indentId);
            if (items.Rows.Count == 0)
            {
                TempData["Warning"] = "This indent has no pending items.";
                return RedirectToAction(nameof(Index));
            }

            SupplyNumberInfo info = _numberGenerator.GenerateSupplyNumber(indentId);

            ViewBag.Header = header.Rows[0];
            ViewBag.Items = items;
            ViewBag.SupplyTypes = _supplyDal.GetSupplyTypes();
            ViewBag.SupplyInfo = info;
            ViewBag.DispatchModes = DispatchModes;
            ViewBag.PackingTypes = PackingTypes;
            ViewBag.IsExisting = false;
            ViewBag.SupplyId = 0;

            return View("Entry");
        }

        // -----------------------------------------------------------------
        // Existing supply (draft / approved / issued)
        // -----------------------------------------------------------------
        [HttpGet]
        public IActionResult Edit(int id)
        {
            if (!CanAny("DraftSearch", "SupplySearch")) return AccessDenied();

            DataTable header = _supplyDal.GetDraftHeader(id);
            if (header.Rows.Count == 0)
            {
                TempData["Error"] = "Supply not found.";
                return RedirectToAction(nameof(Index));
            }

            DataRow h = header.Rows[0];
            int statusId = ToInt(h["StatusID"]);

            if (statusId == 3 || statusId == 4)
            {
                TempData["Warning"] = "This supply is already issued or cancelled and cannot be edited.";
                return RedirectToAction(nameof(Details), new { id });
            }

            int indentId = ToInt(h["IndentID"]);

            ViewBag.Header = _supplyDal.GetIndentHeader(indentId).Rows[0];
            ViewBag.DraftHeader = h;
            ViewBag.Items = _supplyDal.GetSupplyDetailsForEdit(id);
            ViewBag.SupplyTypes = _supplyDal.GetSupplyTypes();
            ViewBag.SupplyInfo = _supplyDal.GetSupplyNumberInfo(id);
            ViewBag.DispatchModes = DispatchModes;
            ViewBag.PackingTypes = PackingTypes;
            ViewBag.Stock = _stockDal.GetStockTransactionsBySupplyID(id);
            ViewBag.IsExisting = true;
            ViewBag.SupplyId = id;

            return View("Entry");
        }

        // -----------------------------------------------------------------
        // Save draft (new or existing)
        // -----------------------------------------------------------------
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SaveDraft(
            int indentId, int supplyId, int supplyTypeId, DateTime supplyDate, string dispatchMode,
            string packingType, string? otherPackingType, int packingQty, string? remarks,
            int[]? detailId, int[]? categoryId, int[]? denominationId, int[]? piecesPerSheet,
            int[]? supplySheets, int[]? supplyPieces, int[]? allowedPieces,
            string[]? ledgerFolio, string[]? caseNoFrom, string[]? caseNoTo, string[]? caseCode,
            int[]? stockBox, int[]? stockPacket, int[]? stockSheet, int[]? stockStamp)
        {
            if (!CanAny("SupplySearch", "DraftSearch")) return AccessDenied();

            List<SupplyLine> lines = BuildSupplyLines(detailId, categoryId, denominationId, piecesPerSheet,
                supplySheets, supplyPieces, ledgerFolio, caseNoFrom, caseNoTo, caseCode);

            if (lines.Count == 0)
            {
                TempData["Error"] = "Please enter Supply Quantity for at least one item.";
                return RedirectToAction(supplyId > 0 ? nameof(Edit) : nameof(Create), new { id = supplyId, indentId });
            }

            if (supplyTypeId <= 0 || string.IsNullOrWhiteSpace(dispatchMode) || string.IsNullOrWhiteSpace(packingType))
            {
                TempData["Error"] = "Supply type, dispatch mode and packing type are required.";
                return RedirectToAction(supplyId > 0 ? nameof(Edit) : nameof(Create), new { id = supplyId, indentId });
            }

            string packing = packingType.Trim();

            if (string.Equals(packing, "Other", StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrWhiteSpace(otherPackingType))
            {
                TempData["Error"] = "Please specify the other packing type.";
                return RedirectToAction(supplyId > 0 ? nameof(Edit) : nameof(Create), new { id = supplyId, indentId });
            }

            if (string.Equals(packing, "Case", StringComparison.OrdinalIgnoreCase))
            {
                // Case No From / To / Code are deliberately NOT required on draft.
                // They are validated when the supply is approved or issued.
                decimal cases = 0;
                foreach (SupplyLine line in lines)
                {
                    int sheetsPerCase = _supplyDal.GetSheetsPerCase(line.CategoryID, line.DenominationID);
                    if (sheetsPerCase > 0)
                        cases += (decimal)line.SupplySheets / sheetsPerCase;
                }

                if (cases % 1 != 0)
                {
                    TempData["Error"] = $"Case quantity {cases:0.##} is not a whole number. Adjust the supply quantities so that complete cases are supplied.";
                    return RedirectToAction(supplyId > 0 ? nameof(Edit) : nameof(Create), new { id = supplyId, indentId });
                }

                packingQty = (int)cases;
            }

            if (packingQty < 0)
            {
                TempData["Error"] = "Packing quantity cannot be negative.";
                return RedirectToAction(supplyId > 0 ? nameof(Edit) : nameof(Create), new { id = supplyId, indentId });
            }

            List<StockLine> stock = BuildStockLines(categoryId, denominationId, stockBox, stockPacket, stockSheet, stockStamp);

            // Stock entry is automatic: if no stock was posted, derive it from the
            // supply quantity exactly like the desktop frmSupply (Sheet = sheets, Stamp = loose pieces).
            if (stock.Count == 0)
                stock = BuildAutoStockLines(lines);

            if (stock.Count == 0)
            {
                TempData["Error"] = "Please enter Supply Quantity for at least one item.";
                return RedirectToAction(supplyId > 0 ? nameof(Edit) : nameof(Create), new { id = supplyId, indentId });
            }

            string? stockError = ValidateStockPacking(packing, stock);
            if (stockError != null)
            {
                TempData["Error"] = stockError;
                return RedirectToAction(supplyId > 0 ? nameof(Edit) : nameof(Create), new { id = supplyId, indentId });
            }

            int indentStatusId = ComputeIndentStatus(detailId, allowedPieces, lines);

            try
            {
                if (supplyId <= 0)
                {
                    SupplyNumberInfo info = _numberGenerator.GenerateSupplyNumber(indentId);

                    int newId = _supplyDal.CreateSupplyDraft(info, indentId, supplyTypeId, dispatchMode, packing,
                        otherPackingType ?? string.Empty, packingQty, remarks ?? string.Empty, indentStatusId,
                        supplyDate == default ? DateTime.Today : supplyDate, lines, stock);

                    _supplyDal.EnsureValidInvoice(newId, true);

                    TempData["Success"] = "Draft saved successfully.";
                    return RedirectToAction(nameof(Edit), new { id = newId });
                }

                DataTable header = _supplyDal.GetDraftHeader(supplyId);
                string invoiceNo = header.Rows.Count > 0 ? Convert.ToString(header.Rows[0]["InvoiceNo"]) ?? string.Empty : string.Empty;

                _supplyDal.UpdateSupplyDraft(supplyId, supplyTypeId,
                    supplyDate == default ? DateTime.Today : supplyDate, dispatchMode, packing,
                    otherPackingType ?? string.Empty, packingQty, invoiceNo, remarks ?? string.Empty,
                    indentStatusId, lines, stock);

                _supplyDal.EnsureValidInvoice(supplyId, true);

                int indentStatus = ToInt(_supplyDal.GetDraftHeader(supplyId).Rows[0]["StatusID"]);
                if (indentStatus == 2)
                    _supplyDal.UpdateIndentStatusAfterSupply(supplyId, indentId);

                TempData["Success"] = "Changes saved successfully.";
                return RedirectToAction(nameof(Edit), new { id = supplyId });
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(supplyId > 0 ? nameof(Edit) : nameof(Create), new { id = supplyId, indentId });
            }
        }

        // -----------------------------------------------------------------
        // Details
        // -----------------------------------------------------------------
        [HttpGet]
        public IActionResult Details(int id)
        {
            if (!CanAny("SupplySearch", "DraftSearch")) return AccessDenied();

            DataTable draft = _supplyDal.GetDraftHeader(id);
            if (draft.Rows.Count == 0)
            {
                TempData["Error"] = "Supply not found.";
                return RedirectToAction(nameof(Index));
            }

            DataTable header = _supplyDal.GetSupplyHeader(id);
            DataTable over = _supplyDal.GetOverSuppliedItems(id);

            ViewBag.DraftHeader = draft.Rows[0];
            ViewBag.Header = header.Rows.Count > 0 ? header.Rows[0] : null;
            ViewBag.Details = _supplyDal.GetSupplyDetails(id);
            ViewBag.Stock = _stockDal.GetStockTransactionsBySupplyID(id);
            ViewBag.OverSupply = over;
            ViewBag.Performa = _supplyDal.GetSupplyPerformaHeader(id, null);

            return View();
        }

        // -----------------------------------------------------------------
        // Approve
        // -----------------------------------------------------------------
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Approve(int id, bool confirmOver = false)
        {
            if (!Can("DraftSearch")) return AccessDenied();

            try
            {
                DataTable draft = _supplyDal.GetDraftHeader(id);
                if (draft.Rows.Count == 0)
                {
                    TempData["Error"] = "Supply not found.";
                    return RedirectToAction(nameof(Drafts));
                }

                DataRow h = draft.Rows[0];
                int statusId = ToInt(h["StatusID"]);
                if (statusId != 1)
                {
                    TempData["Warning"] = "Only a draft supply can be approved.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                string? caseError = ValidateCaseNumbers(id, Convert.ToString(h["PackingType"]), ToInt(h["PackingQty"]));
                if (caseError != null)
                {
                    TempData["Warning"] = caseError;
                    return RedirectToAction(nameof(Edit), new { id });
                }

                DataTable over = _supplyDal.GetOverSuppliedItems(id);
                if (over.Rows.Count > 0 && !confirmOver)
                {
                    TempData["Warning"] = DescribeOverSupply(over);
                    return RedirectToAction(nameof(Details), new { id });
                }

                int indentId = ToInt(h["IndentID"]);
                SupplyNumberInfo? currentInfo = _supplyDal.GetSupplyNumberInfo(id);
                if (currentInfo == null)
                {
                    TempData["Error"] = "Current supply number information could not be found.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                string financialYear = currentInfo.FinancialYear;
                var office = _supplyDal.GetOfficeInfo(indentId);

                if (office.OfficeID <= 0)
                {
                    TempData["Error"] = "Office information could not be found.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                int requiredGlobal = _supplyDal.GetNextAvailableGlobalSequence(id, financialYear);
                int requiredOffice = _supplyDal.GetNextAvailableOfficeSequence(id, office.OfficeID, financialYear);

                if (currentInfo.GlobalSequence != requiredGlobal || currentInfo.OfficeSequence != requiredOffice)
                {
                    bool updated = _supplyDal.UpdateDraftSupplyNumber(id, requiredGlobal, requiredOffice,
                        office.OfficeCode, financialYear);

                    TempData[updated ? "Warning" : "Error"] = updated
                        ? "The supply number was corrected according to the current sequence. Please review and approve again."
                        : "Unable to correct the supply number.";

                    return RedirectToAction(nameof(Details), new { id });
                }

                if (!_supplyDal.CanApproveDraftSequentially(id))
                {
                    TempData["Warning"] = "This supply cannot be approved yet because an earlier draft supply is still pending approval. Please approve draft supplies in sequence.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                SupplyNumberInfo info = _numberGenerator.GenerateApprovedSupplyNumber(indentId);
                _supplyDal.EnsureValidInvoice(id, false);

                _supplyDal.ApproveSupply(id, info, ToInt(h["SupplyType"]),
                    Convert.ToString(h["DispatchMode"]) ?? string.Empty,
                    Convert.ToString(h["PackingType"]) ?? string.Empty,
                    Convert.ToString(h["OtherPackingType"]) ?? string.Empty,
                    ToInt(h["PackingQty"]),
                    Convert.ToString(h["Remarks"]) ?? string.Empty);

                _supplyDal.UpdateIndentStatusAfterSupply(id, indentId);

                TempData["Success"] = "Supply approved successfully.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Details), new { id });
            }
        }

        // -----------------------------------------------------------------
        // Issue
        // -----------------------------------------------------------------
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Issue(int id)
        {
            if (!Can("DraftSearch")) return AccessDenied();

            try
            {
                DataTable draft = _supplyDal.GetDraftHeader(id);
                if (draft.Rows.Count == 0)
                {
                    TempData["Error"] = "Supply not found.";
                    return RedirectToAction(nameof(Drafts));
                }

                string? caseError = ValidateCaseNumbers(id, Convert.ToString(draft.Rows[0]["PackingType"]), ToInt(draft.Rows[0]["PackingQty"]));
                if (caseError != null)
                {
                    TempData["Warning"] = caseError;
                    return RedirectToAction(nameof(Edit), new { id });
                }

                _supplyDal.IssueSupplyWithStock(id);
                TempData["Success"] = "Supply issued successfully. Stock has been deducted.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
            }

            return RedirectToAction(nameof(Details), new { id });
        }

        // -----------------------------------------------------------------
        // Cancel draft
        // -----------------------------------------------------------------
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Cancel(int id)
        {
            if (!Can("DraftSearch")) return AccessDenied();

            try
            {
                _supplyDal.CancelSupply(id);
                TempData["Success"] = "Draft supply cancelled.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
            }

            return RedirectToAction(nameof(Drafts));
        }

        // -----------------------------------------------------------------
        // Delete draft
        // -----------------------------------------------------------------
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult DeleteDraft(int id)
        {
            if (!Can("DraftSearch")) return AccessDenied();

            try
            {
                bool ok = _supplyDal.DeleteDraftSupply(id);
                TempData[ok ? "Success" : "Error"] = ok
                    ? "Draft supply deleted."
                    : "Only a draft supply can be deleted.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
            }

            return RedirectToAction(nameof(Drafts));
        }

        // -----------------------------------------------------------------
        // Performa (printable)
        // -----------------------------------------------------------------
        [HttpGet]
        public IActionResult Performa(int id, bool? addDate)
        {
            if (!CanAny("SupplySearch", "DraftSearch", "DemandPrint")) return AccessDenied();

            bool showDate = addDate ?? false;

            ViewBag.Header = _supplyDal.GetSupplyPerformaHeader(id, showDate);
            ViewBag.Details = _supplyDal.GetSupplyPerformaDetail(id);
            ViewBag.SupplyId = id;
            ViewBag.AddDate = showDate;

            return View();
        }

        // -----------------------------------------------------------------
        // Helpers
        // -----------------------------------------------------------------
        [HttpGet]
        public IActionResult StockBalance(int categoryId, int denominationId)
        {
            if (!Permissions.IsAuthenticated) return Forbid();

            DataRow? row = _stockDal.GetStockBalance(categoryId, denominationId);
            if (row == null)
                return Json(new { box = 0, packet = 0, sheet = 0, stamp = 0 });

            return Json(new
            {
                box = ToInt(row["BoxQty"]),
                packet = ToInt(row["PacketQty"]),
                sheet = ToInt(row["SheetQty"]),
                stamp = ToInt(row["StampQty"])
            });
        }

        private static List<SupplyLine> BuildSupplyLines(
            int[]? detailId, int[]? categoryId, int[]? denominationId, int[]? piecesPerSheet,
            int[]? supplySheets, int[]? supplyPieces, string[]? ledgerFolio,
            string[]? caseNoFrom, string[]? caseNoTo, string[]? caseCode)
        {
            List<SupplyLine> lines = new List<SupplyLine>();

            if (detailId == null || categoryId == null || denominationId == null || piecesPerSheet == null ||
                supplySheets == null || supplyPieces == null)
                return lines;

            int count = new[]
            {
                detailId.Length, categoryId.Length, denominationId.Length, piecesPerSheet.Length,
                supplySheets.Length, supplyPieces.Length
            }.Min();

            for (int i = 0; i < count; i++)
            {
                int sheets = Math.Max(0, supplySheets[i]);
                int pieces = Math.Max(0, supplyPieces[i]);

                if (sheets == 0 && pieces == 0) continue;

                int perSheet = Math.Max(0, piecesPerSheet[i]);

                lines.Add(new SupplyLine
                {
                    IndentDetailID = detailId[i],
                    CategoryID = categoryId[i],
                    DenominationID = denominationId[i],
                    SupplySheets = sheets,
                    PiecesPerSheet = perSheet,
                    LoosePieces = pieces,
                    TotalPieces = (sheets * perSheet) + pieces,
                    LedgerFolio = ValueAt(ledgerFolio, i),
                    CaseNoFrom = ValueAt(caseNoFrom, i),
                    CaseNoTo = ValueAt(caseNoTo, i),
                    CaseCode = ValueAt(caseCode, i)
                });
            }

            return lines;
        }

        private static List<StockLine> BuildStockLines(int[]? categoryId, int[]? denominationId,
            int[]? stockBox, int[]? stockPacket, int[]? stockSheet, int[]? stockStamp)
        {
            List<StockLine> lines = new List<StockLine>();

            if (categoryId == null || denominationId == null)
                return lines;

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

                StockLine existing = lines.FirstOrDefault(l =>
                    l.CategoryID == categoryId[i] && l.DenominationID == denominationId[i]);

                if (existing != null)
                {
                    existing.BoxQty += box;
                    existing.PacketQty += packet;
                    existing.SheetQty += sheet;
                    existing.StampQty += stamp;
                }
                else
                {
                    lines.Add(new StockLine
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

            return lines;
        }

        private static List<StockLine> BuildAutoStockLines(List<SupplyLine> lines)
        {
            List<StockLine> stock = new List<StockLine>();

            foreach (SupplyLine line in lines)
            {
                StockLine existing = stock.FirstOrDefault(s =>
                    s.CategoryID == line.CategoryID && s.DenominationID == line.DenominationID);

                if (existing != null)
                {
                    existing.SheetQty += line.SupplySheets;
                    existing.StampQty += line.LoosePieces;
                }
                else
                {
                    stock.Add(new StockLine
                    {
                        CategoryID = line.CategoryID,
                        DenominationID = line.DenominationID,
                        SheetQty = line.SupplySheets,
                        StampQty = line.LoosePieces
                    });
                }
            }

            return stock;
        }

        private string? ValidateCaseNumbers(int supplyId, string? packingType, int packingQty)
        {
            if (!string.Equals((packingType ?? string.Empty).Trim(), "Case", StringComparison.OrdinalIgnoreCase))
                return null;

            DataTable details = _supplyDal.GetSupplyDetails(supplyId);
            long totalCases = 0;

            foreach (DataRow row in details.Rows)
            {
                int sheets = ToInt(row["SupplySheets"]);
                int pieces = ToInt(row["SupplyPieces"]);
                if (sheets == 0 && pieces == 0) continue;

                string fromText = (Convert.ToString(row["CaseNoFrom"]) ?? string.Empty).Trim();
                string toText = (Convert.ToString(row["CaseNoTo"]) ?? string.Empty).Trim();
                string code = (Convert.ToString(row["CaseCode"]) ?? string.Empty).Trim();

                if (!int.TryParse(fromText, out int caseFrom) || !int.TryParse(toText, out int caseTo) || caseFrom <= 0 || code.Length == 0)
                    return "Case packing requires positive numeric Case From and Case To values and a Case Code for every supplied item.";

                if (caseTo < caseFrom)
                    return "Case To must be greater than or equal to Case From for every supplied item.";

                totalCases += (long)caseTo - caseFrom + 1;
            }

            if (totalCases != packingQty)
                return $"The total case range count ({totalCases}) must match Packing Qty ({packingQty}) before approval or issue.";

            return null;
        }

        private static string? ValidateStockPacking(string packingType, List<StockLine> stock)
        {
            bool hasBox = stock.Any(s => s.BoxQty > 0);
            bool hasPacket = stock.Any(s => s.PacketQty > 0);
            bool hasSheet = stock.Any(s => s.SheetQty > 0);
            bool hasStamp = stock.Any(s => s.StampQty > 0);

            if (string.Equals(packingType, "Case", StringComparison.OrdinalIgnoreCase))
                return null;

            if (string.Equals(packingType, "Packet", StringComparison.OrdinalIgnoreCase))
            {
                if (!hasPacket) return "Packet packing is selected. Please enter Packet Qty in the Stock Entry.";
                if (hasBox) return "Case quantity cannot be entered together with Packet packing.";
                return null;
            }

            if (string.Equals(packingType, "Sheets", StringComparison.OrdinalIgnoreCase))
            {
                if (!hasSheet) return "Sheets packing is selected. Please enter Sheet Qty in the Stock Entry.";
                if (hasBox) return "Case quantity cannot be entered together with Sheets packing.";
                return null;
            }

            if (string.Equals(packingType, "Labels", StringComparison.OrdinalIgnoreCase))
            {
                if (!hasStamp) return "Labels packing is selected. Please enter Stamp Qty in the Stock Entry.";
                if (hasBox) return "Case quantity cannot be entered together with Labels packing.";
                return null;
            }

            if (hasBox) return "Case quantity can only be entered with Case packing.";
            if (!hasPacket && !hasSheet && !hasStamp)
                return "Please enter at least one Packet, Sheet or Stamp quantity in the Stock Entry.";

            return null;
        }

        private static int ComputeIndentStatus(int[]? detailId, int[]? allowedPieces, List<SupplyLine> lines)
        {
            Dictionary<int, int> supplied = lines
                .GroupBy(l => l.IndentDetailID)
                .ToDictionary(g => g.Key, g => g.Sum(l => l.TotalPieces));

            int stillPending = 0;

            if (detailId != null)
            {
                for (int i = 0; i < detailId.Length; i++)
                {
                    int allowed = ValueAt(allowedPieces, i);
                    supplied.TryGetValue(detailId[i], out int sup);
                    int left = allowed - sup;
                    if (left > 0) stillPending += left;
                }
            }

            return stillPending <= 0 ? 7 : 6;
        }

        private static string DescribeOverSupply(DataTable over)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(
                "Together with the other approved / issued supplies, the following items exceed the indent quantity: ");

            foreach (DataRow r in over.Rows)
            {
                sb.AppendFormat("{0} {1}: indent {2:N0}, already supplied {3:N0}, this supply {4:N0}. ",
                    Convert.ToString(r["CategoryName"]),
                    DocumentPrintFormat.DenominationText(r["Denomination"], string.Empty),
                    ToInt(r["IndentTotal"]),
                    ToInt(r["AlreadySupplied"]),
                    ToInt(r["ThisSupply"]));
            }

            sb.Append("Tick 'Approve anyway' and confirm to continue.");
            return sb.ToString();
        }

        private static int ValueAt(int[]? values, int index) =>
            values != null && index < values.Length ? values[index] : 0;

        private static string ValueAt(string[]? values, int index) =>
            values != null && index < values.Length ? (values[index] ?? string.Empty).Trim() : string.Empty;

        private static int ToInt(object? value) =>
            value == null || value == DBNull.Value ? 0 : Convert.ToInt32(value);
    }
}
