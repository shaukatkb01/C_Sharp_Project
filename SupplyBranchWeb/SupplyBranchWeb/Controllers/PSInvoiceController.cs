using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Helpers;
using SupplyBranchWeb.Models;
using SupplyBranchWeb.Services;
using System.Data;

namespace SupplyBranchWeb.Controllers
{
    /// <summary>
    /// PS Branch > Invoice Work. Converted from the WinForms forms:
    /// InvoiceEntrycs.cs (Generate Invoice), InvoiceCorection.cs (Invoice Correction),
    /// InvoiceAcknowlodge.cs (Acknowledge Invoice), InvoicePrint.cs (Print Invoice / Register)
    /// and PendingInvoicePrint.cs (Pending Invoice reminder letter).
    /// (PendingInvoice.cs is an orphaned, broken legacy form and is intentionally not ported.)
    /// </summary>
    public sealed class PSInvoiceController : BaseController
    {
        private const string ModuleCode = "POSTALSTAMP";
        private const int MaxQty = 32767;              // PhilatelicSupply quantities are smallint
        private const int MaxEntryRemarks = 100;       // PendingInvoice.Remarks nvarchar(100) in SupplyDB
        private const int MaxCorrectionRemarks = 500;  // InvoiceRegister.Remarks varchar(500)
        private const int MaxPendingRemarks = 100;     // PendingInvoice.Remarks nvarchar(100) in SupplyDB
        private const decimal MaxTotal = 9_999_999.99m; // InvoiceRegister.Totalamount decimal(9,2)

        private readonly PSInvoiceDAL _dal;
        private readonly ILogger<PSInvoiceController> _logger;

        public PSInvoiceController(PermissionService permissions, PSInvoiceDAL dal, ILogger<PSInvoiceController> logger)
            : base(permissions)
        {
            _dal = dal;
            _logger = logger;
        }

        // ---------------------------------------------------------------------
        // Generate Invoice (InvoiceEntrycs.cs)
        // ---------------------------------------------------------------------

        [HttpGet]
        public IActionResult Entry()
        {
            if (!Can(ModuleCode)) return AccessDenied();

            PSInvoiceEntryViewModel model = BuildEntryModel();
            string? last = TempData["LastInvoiceNo"] as string;
            model.LastInvoiceNo = string.IsNullOrWhiteSpace(last) ? (_dal.GetLastInvoiceNo() ?? "No Record") : last;
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Entry(PSInvoiceEntryViewModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            var errors = new List<string>();
            bool fileValid = model.FileId.HasValue && model.FileId.Value > 0 && _dal.IsInvoiceFile(model.FileId.Value);

            if (!fileValid)
                errors.Add("Please select a valid FileNo.");
            if (!model.BureauId.HasValue || model.BureauId.Value <= 0 || !_dal.BureauExists(model.BureauId.Value))
                errors.Add("Please select a valid Address To.");
            if (model.Date == default)
                errors.Add("Please select a valid Date.");
            if (!InQtyRange(model.StampsQty) || !InQtyRange(model.FdcQty) || !InQtyRange(model.LeafletQty)
                || !InQtyRange(model.FdccQty) || !InQtyRange(model.PostmarkQty))
                errors.Add($"Quantities must be between 0 and {MaxQty}.");

            string remarks = model.Remarks ?? string.Empty;
            if (remarks.Length > MaxEntryRemarks)
                errors.Add($"Remarks cannot exceed {MaxEntryRemarks} characters.");

            if (fileValid)
            {
                PSInvoiceFileDetails details = _dal.GetFileDetails(model.FileId!.Value);
                model.FdcPrice = details.FdcPrice;
                model.LeafletPrice = details.LeafletPrice;
                model.PostmarkPrice = details.PostmarkPrice;
                model.Balance = details.Balance;
                model.TotalAmount = ComputeTotal(model.FdcQty, model.LeafletQty, model.PostmarkQty,
                    details.FdcPrice, details.LeafletPrice, details.PostmarkPrice);

                if (model.TotalAmount > MaxTotal)
                    errors.Add("Total amount exceeds the maximum allowed value.");
            }

            if (errors.Count > 0)
            {
                foreach (string error in errors) ModelState.AddModelError(string.Empty, error);
                FillEntryLookups(model);
                model.LastInvoiceNo = _dal.GetLastInvoiceNo() ?? "No Record";
                return View(model);
            }

            try
            {
                string? invoiceRemarks = string.IsNullOrWhiteSpace(remarks) ? null : remarks;
                PSInvoiceSaveResult result = _dal.SaveEntry(
                    model.FileId!.Value,
                    model.BureauId!.Value,
                    model.Date,
                    model.StampsQty,
                    model.FdcQty,
                    model.LeafletQty,
                    model.FdccQty,
                    model.PostmarkQty,
                    model.TotalAmount,
                    invoiceRemarks,
                    remarks,   // PhilatelicSupply.Remark (legacy stores the raw string)
                    remarks);  // PendingInvoice.Remarks (legacy stores the raw string)

                TempData["Success"] = $"Invoice {result.InvoiceNo} Saved Successfully!";
                TempData["LastInvoiceNo"] = result.InvoiceNo;
                return RedirectToAction(nameof(Entry));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PSInvoice Entry save failed for file {FileId}.", model.FileId);
                ModelState.AddModelError(string.Empty,
                    "Save Error: Invoice could not be saved. Please check the entered values and try again.");
                FillEntryLookups(model);
                model.LastInvoiceNo = _dal.GetLastInvoiceNo() ?? "No Record";
                return View(model);
            }
        }

        /// <summary>JSON for FileNo selection: StockPrice prices + StockManager balance.</summary>
        [HttpGet]
        public IActionResult EntryDetails(int fileId)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            try
            {
                if (fileId <= 0 || !_dal.IsInvoiceFile(fileId))
                    return Json(new { error = "Invalid file." });

                PSInvoiceFileDetails details = _dal.GetFileDetails(fileId);
                return Json(new
                {
                    fdcPrice = details.FdcPrice,
                    leafletPrice = details.LeafletPrice,
                    postmarkPrice = details.PostmarkPrice,
                    priceFound = details.PriceFound,
                    stampBalance = details.Balance.Stamp,
                    fdcBalance = details.Balance.Fdc,
                    leafletBalance = details.Balance.Leaflet,
                    fdccBalance = details.Balance.Fdcc,
                    postmarkBalance = details.Balance.Postmark
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PSInvoice EntryDetails failed for file {FileId}.", fileId);
                return Json(new { error = "Data Load Error" });
            }
        }

        // ---------------------------------------------------------------------
        // Invoice Correction (InvoiceCorection.cs)
        // ---------------------------------------------------------------------

        [HttpGet]
        public IActionResult Correction(int? invoiceId)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            var model = new PSInvoiceCorrectionViewModel
            {
                Invoices = ToSelectList(_dal.GetInvoiceList(), "Id", "InvoiceNo"),
                Bureaus = ToSelectList(_dal.GetBureauNames(), "Id", "PhilitelicBuearuName")
            };

            if (invoiceId.HasValue && invoiceId.Value > 0)
            {
                DataRow? row = _dal.GetCorrectionDetails(invoiceId.Value);
                if (row == null)
                {
                    model.LoadError = "Invoice Register Record not found";
                }
                else
                {
                    MapCorrectionRow(model, row);
                }
            }

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SaveCorrection(PSInvoiceCorrectionViewModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            DataRow? row = model.InvoiceId.HasValue && model.InvoiceId.Value > 0
                ? _dal.GetCorrectionDetails(model.InvoiceId.Value)
                : null;

            string? error = null;
            if (!model.InvoiceId.HasValue || model.InvoiceId.Value <= 0)
                error = "Please select an Invoice No.";
            else if (row == null)
                error = "Invoice Register Record not found";
            else if (!model.BureauId.HasValue || model.BureauId.Value <= 0 || !_dal.BureauExists(model.BureauId.Value))
                error = "Please select a valid Address To.";
            else if (model.IssueDate == default)
                error = "Please select a valid Date.";
            else if (!InQtyRange(model.StampsQty) || !InQtyRange(model.FdcQty) || !InQtyRange(model.LeafletQty)
                     || !InQtyRange(model.FdccQty) || !InQtyRange(model.PostmarkQty))
                error = $"Quantities must be between 0 and {MaxQty}.";
            else if ((model.Remarks?.Length ?? 0) > MaxCorrectionRemarks)
                error = $"Remarks cannot exceed {MaxCorrectionRemarks} characters.";

            if (error != null)
            {
                TempData["Error"] = error;
                return RedirectToAction(nameof(Correction), new { invoiceId = model.InvoiceId });
            }

            // Total is recalculated server-side from the quantities and StockPrice (same formula
            // as Generate Invoice) so changing quantities in correction keeps the total correct.
            decimal total = ComputeTotal(model.FdcQty, model.LeafletQty, model.PostmarkQty,
                DecimalValue(row!, "FDCPrice"), DecimalValue(row!, "LeafletPrice"), DecimalValue(row!, "PostmarkPrice"));

            if (total > MaxTotal)
            {
                TempData["Error"] = "Total amount exceeds the maximum allowed value.";
                return RedirectToAction(nameof(Correction), new { invoiceId = model.InvoiceId });
            }

            try
            {
                _dal.SaveCorrection(
                    model.InvoiceId!.Value,
                    model.BureauId!.Value,
                    model.IssueDate,
                    model.StampsQty,
                    model.FdcQty,
                    model.LeafletQty,
                    model.FdccQty,
                    model.PostmarkQty,
                    total,
                    model.Remarks);

                TempData["Success"] = "Invoice Data sucessfully update";
                return RedirectToAction(nameof(Correction));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PSInvoice SaveCorrection failed for invoice {InvoiceId}.", model.InvoiceId);
                TempData["Error"] = "InvoiceRegister data update error. Please check the entered values and try again.";
                return RedirectToAction(nameof(Correction), new { invoiceId = model.InvoiceId });
            }
        }

        // ---------------------------------------------------------------------
        // Acknowledge Invoice (InvoiceAcknowlodge.cs)
        // ---------------------------------------------------------------------

        [HttpGet]
        public IActionResult Acknowledge(int status = 2, int? invoiceId = null)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            int tab = status == 1 ? 1 : 2;
            return View(BuildAcknowledgeModel(tab, invoiceId));
        }

        /// <summary>cmb_InvoiceNo_SelectedIndexChanged: PendingInvoice details for the combo selection.</summary>
        [HttpGet]
        public IActionResult AcknowledgeDetails(int invoiceId)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            try
            {
                DataRow? row = invoiceId > 0 ? _dal.GetAcknowledgeDetails(invoiceId) : null;
                if (row == null) return Json(new { found = false });

                return Json(new
                {
                    found = true,
                    receivingDate = row["ReceivingDate"] == DBNull.Value
                        ? string.Empty
                        : Convert.ToDateTime(row["ReceivingDate"]).ToString("yyyy-MM-dd"),
                    pageNo = row["PageNoInFile"] == DBNull.Value ? string.Empty : Convert.ToString(row["PageNoInFile"]),
                    remarks = row["Remarks"] == DBNull.Value ? string.Empty : Convert.ToString(row["Remarks"])
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PSInvoice AcknowledgeDetails failed for invoice {InvoiceId}.", invoiceId);
                return Json(new { found = false, error = "Error loading details" });
            }
        }

        /// <summary>Legacy button1_Click (Save): acknowledge the selected pending invoice.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult AcknowledgeSave(int invoiceId, int status = 2, DateTime? receivingDate = null, int? pageNo = null, string? remarks = null)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            int tab = status == 1 ? 1 : 2;

            if (invoiceId <= 0)
            {
                TempData["Warning"] = "Select Invoice No first  to update status";
                return RedirectToAction(nameof(Acknowledge), new { status = tab });
            }

            if (!receivingDate.HasValue || receivingDate.Value == default)
            {
                TempData["Warning"] = "Please select a receiving date first.";
                return RedirectToAction(nameof(Acknowledge), new { status = tab });
            }

            if (pageNo.HasValue && (pageNo.Value < 0 || pageNo.Value > 255))
            {
                TempData["Warning"] = "Page No must be between 0 and 255.";
                return RedirectToAction(nameof(Acknowledge), new { status = tab });
            }

            if ((remarks?.Length ?? 0) > MaxPendingRemarks)
            {
                TempData["Warning"] = $"Remark cannot exceed {MaxPendingRemarks} characters.";
                return RedirectToAction(nameof(Acknowledge), new { status = tab });
            }

            // Save only acknowledges invoices that are currently in the Pending list.
            bool inPendingList = false;
            foreach (DataRow row in _dal.GetAcknowledgeInvoiceOptions(2).Rows)
            {
                if (Convert.ToInt32(row["Id"]) == invoiceId) { inPendingList = true; break; }
            }
            if (!inPendingList)
            {
                TempData["Error"] = "No record found to update.";
                return RedirectToAction(nameof(Acknowledge), new { status = tab });
            }

            try
            {
                int rows = _dal.AcknowledgeSave(invoiceId, receivingDate.Value, pageNo, remarks);
                if (rows > 0)
                {
                    // Legacy refreshes the Accepted list after acknowledging.
                    TempData["Success"] = "Invoice Acknowledged successfully!";
                    return RedirectToAction(nameof(Acknowledge), new { status = 1 });
                }

                TempData["Error"] = "No record found to update.";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PSInvoice AcknowledgeSave failed for invoice {InvoiceId}.", invoiceId);
                TempData["Error"] = "Error updating invoice. Please try again.";
            }

            return RedirectToAction(nameof(Acknowledge), new { status = tab });
        }

        /// <summary>
        /// Legacy btn_update_Click — spec 04 §4.3 recommended rule: update ReceivingDate /
        /// PageNoInFile / Remarks of the selected record while keeping the current tab's
        /// AcknowledgeStatus (the legacy inverted Accepted -> Pending branch is not reproduced).
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult AcknowledgeUpdate(int invoiceId, int status = 2, DateTime? receivingDate = null, int? pageNo = null, string? remarks = null)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            int tab = status == 1 ? 1 : 2;

            if (invoiceId <= 0)
            {
                TempData["Warning"] = "First select a record from the list!";
                return RedirectToAction(nameof(Acknowledge), new { status = tab });
            }

            if (tab == 2 && !pageNo.HasValue)
            {
                TempData["Warning"] = "must insert Page number";
                return RedirectToAction(nameof(Acknowledge), new { status = tab });
            }

            if (tab == 2 && (!receivingDate.HasValue || receivingDate.Value == default))
            {
                TempData["Warning"] = "Please select a receiving date first.";
                return RedirectToAction(nameof(Acknowledge), new { status = tab });
            }

            if (pageNo.HasValue && (pageNo.Value < 0 || pageNo.Value > 255))
            {
                TempData["Warning"] = "Page No must be between 0 and 255.";
                return RedirectToAction(nameof(Acknowledge), new { status = tab });
            }

            if ((remarks?.Length ?? 0) > MaxPendingRemarks)
            {
                TempData["Warning"] = $"Remark cannot exceed {MaxPendingRemarks} characters.";
                return RedirectToAction(nameof(Acknowledge), new { status = tab });
            }

            DateTime? effectiveDate = receivingDate.HasValue && receivingDate.Value != default
                ? receivingDate.Value.Date
                : null;

            try
            {
                int rows = _dal.AcknowledgeUpdate(invoiceId, effectiveDate, pageNo, remarks, tab);
                if (rows > 0)
                    TempData["Success"] = "Record Update ho gaya!";
                else
                    TempData["Error"] = "No record found to update.";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PSInvoice AcknowledgeUpdate failed for invoice {InvoiceId}.", invoiceId);
                TempData["Error"] = "Update Error: Record could not be updated. Please try again.";
            }

            return RedirectToAction(nameof(Acknowledge), new { status = tab });
        }

        // ---------------------------------------------------------------------
        // Print Invoice / Invoice Register (InvoicePrint.cs)
        // ---------------------------------------------------------------------

        [HttpGet]
        public IActionResult Print()
        {
            if (!Can(ModuleCode)) return AccessDenied();

            var model = new PSInvoicePrintViewModel
            {
                FromDate = new DateTime(1947, 1, 14),
                ToDate = DateTime.Today,
                Invoices = ToSelectList(_dal.GetInvoiceList(), "Id", "InvoiceNo"),
                AcknowledgeTypes = ToSelectList(_dal.GetAcknowledgeTypes(), "ID", "AcknowledgeType"),
                DispatchTypes = ToSelectList(_dal.GetDispatchTypes(), "ID", "DispatchType")
            };

            return View(model);
        }

        /// <summary>Legacy exportBtn_Click "Print Single" (Report/SingleInvoice.rdlc).</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult PrintSingle(int? invoiceId, int? dispatchTypeId)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            string? dispatchName = dispatchTypeId.HasValue && dispatchTypeId.Value > 0
                ? _dal.GetDispatchTypeName(dispatchTypeId.Value)
                : null;

            if (!invoiceId.HasValue || invoiceId.Value <= 0 || !dispatchTypeId.HasValue || dispatchTypeId.Value <= 0
                || !_dal.InvoiceExists(invoiceId.Value) || dispatchName == null)
            {
                TempData["Error"] = "Please select Invoice and DispatchType Number.";
                return RedirectToAction(nameof(Print));
            }

            try
            {
                DataTable dt = _dal.GetSingleInvoiceRows(invoiceId.Value, dispatchName);
                PSInvoiceSingleReportViewModel? report = _dal.MapSingleInvoiceReport(dt);
                if (report == null)
                {
                    TempData["Error"] = "Is Issue ke liye koi  Invoice nahi mila.";
                    return RedirectToAction(nameof(Print));
                }

                return View("ReportSingleInvoice", report);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PSInvoice PrintSingle failed for invoice {InvoiceId}.", invoiceId);
                TempData["Error"] = "Report could not be generated. Please try again.";
                return RedirectToAction(nameof(Print));
            }
        }

        /// <summary>Legacy searchBtn_Click "Print Register" (Report/rptInvoiceRegister.rdlc).</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult PrintRegister(int? acknowledgeTypeId, DateTime? fromDate, DateTime? toDate)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            if (!acknowledgeTypeId.HasValue || acknowledgeTypeId.Value is not (1 or 2 or 3))
            {
                TempData["Warning"] = "Please slect type or Invoice";
                return RedirectToAction(nameof(Print));
            }

            DateTime from = fromDate.HasValue && fromDate.Value != default ? fromDate.Value.Date : new DateTime(1947, 1, 14);
            DateTime to = toDate.HasValue && toDate.Value != default ? toDate.Value.Date : DateTime.Today;

            try
            {
                DataTable dt = _dal.GetInvoiceRegisterRows(acknowledgeTypeId.Value, from, to);
                if (dt.Rows.Count == 0)
                {
                    TempData["Error"] = "Is Issue ke liye koi  Invoice nahi mila.";
                    return RedirectToAction(nameof(Print));
                }

                return View("ReportInvoiceRegister", new PSInvoiceRegisterReportViewModel
                {
                    FromDate = from,
                    ToDate = to,
                    Rows = _dal.MapInvoiceRegisterRows(dt)
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PSInvoice PrintRegister failed for type {Type}.", acknowledgeTypeId);
                TempData["Error"] = "Report could not be generated. Please try again.";
                return RedirectToAction(nameof(Print));
            }
        }

        // ---------------------------------------------------------------------
        // Pending Invoice / Reminder letter (PendingInvoicePrint.cs)
        // ---------------------------------------------------------------------

        [HttpGet]
        public IActionResult Pending()
        {
            if (!Can(ModuleCode)) return AccessDenied();
            return View(BuildPendingModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Pending(PSInvoicePendingViewModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            model.Addresses = ToSelectListTrimmed(_dal.GetReminderBureaus(), "Id", "Address");
            model.Signatures = ToSelectListTrimmed(_dal.GetSignatureAuthorities(), "Id", "SignatureAuthority");

            var errors = new List<string>();

            if (!model.AddressId.HasValue || model.AddressId.Value <= 0 || !_dal.ReminderBureauExists(model.AddressId.Value))
                errors.Add("Select a Address first");

            if (!model.SignatureId.HasValue || model.SignatureId.Value <= 0 || !_dal.SignatureExists(model.SignatureId.Value))
                errors.Add("Select Signature first");

            if (model.ReminderNo < 1 || model.ReminderNo > 100)
                errors.Add("Reminder No. must be between 1 and 100.");

            if (model.ReminderNo > 1)
            {
                if (!model.LastReminderDate.HasValue || model.LastReminderDate.Value == default
                    || model.LastReminderDate.Value.Date >= DateTime.Today)
                    errors.Add("Select reminder Date");
            }

            if (errors.Count > 0)
            {
                foreach (string error in errors) ModelState.AddModelError(string.Empty, error);
                return View(model);
            }

            try
            {
                DataTable dt = _dal.GetPendingReminderRows(model.AddressId!.Value);
                List<PSInvoiceReminderRow> rows = _dal.MapReminderRows(dt);
                if (rows.Count == 0)
                {
                    TempData["Error"] = "There are no pending invoices for this address!";
                    return RedirectToAction(nameof(Pending));
                }

                bool multiple = rows.Count > 1;
                DateTime lastReminder = model.ReminderNo > 1 && model.LastReminderDate.HasValue
                    ? model.LastReminderDate.Value.Date
                    : DateTime.Today;

                string signatureKey = model.SignatureId!.Value.ToString();
                string signature = model.Signatures.FirstOrDefault(o => o.Value == signatureKey)?.Text
                    ?? string.Empty;

                object addressValue = dt.Rows[0]["Address"];
                string bureauAddress = addressValue == null || addressValue == DBNull.Value
                    ? (model.Addresses.FirstOrDefault(o => o.Value == model.AddressId.Value.ToString())?.Text ?? string.Empty)
                    : (Convert.ToString(addressValue) ?? string.Empty);

                var report = new PSInvoiceReminderReportViewModel
                {
                    BureauAddress = bureauAddress,
                    Signature = signature,
                    PmgsRefer = PSInvoiceLegacy.PmgReference(model.AddressId.Value),
                    SubTop = model.ReminderNo == 1
                        ? PSInvoiceLegacy.SubTopFirstReminder(multiple)
                        : PSInvoiceLegacy.SubTopSecondReminder(multiple, lastReminder),
                    SubBot = PSInvoiceLegacy.SubBottom(multiple),
                    ReminderOrdinal = PSInvoiceLegacy.Ordinal(model.ReminderNo),
                    LetterDate = DateTime.Now,
                    Rows = rows
                };

                return View("ReportPendingInvoiceReminder", report);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PSInvoice Pending reminder failed for bureau {BureauId}.", model.AddressId);
                TempData["Error"] = "Reminder letter could not be generated. Please try again.";
                return RedirectToAction(nameof(Pending));
            }
        }

        // ---------------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------------

        private PSInvoiceEntryViewModel BuildEntryModel()
        {
            var model = new PSInvoiceEntryViewModel
            {
                Date = DateTime.Today,
                Files = ToSelectList(_dal.GetEntryFiles(), "Id", "Filedetail"),
                Bureaus = ToSelectList(_dal.GetBureauAddresses(), "Id", "Address")
            };
            return model;
        }

        private void FillEntryLookups(PSInvoiceEntryViewModel model)
        {
            model.Files = ToSelectList(_dal.GetEntryFiles(), "Id", "Filedetail");
            model.Bureaus = ToSelectList(_dal.GetBureauAddresses(), "Id", "Address");
        }

        private PSInvoicePendingViewModel BuildPendingModel()
        {
            return new PSInvoicePendingViewModel
            {
                ReminderNo = 1,
                Addresses = ToSelectListTrimmed(_dal.GetReminderBureaus(), "Id", "Address"),
                Signatures = ToSelectListTrimmed(_dal.GetSignatureAuthorities(), "Id", "SignatureAuthority")
            };
        }

        private PSInvoiceAcknowledgeViewModel BuildAcknowledgeModel(int tab, int? selectedInvoiceId)
        {
            var model = new PSInvoiceAcknowledgeViewModel
            {
                Status = tab,
                Rows = _dal.MapAcknowledgeRows(_dal.GetAcknowledgeGrid(tab)),
                InvoiceOptions = ToSelectList(_dal.GetAcknowledgeInvoiceOptions(tab), "Id", "InvoiceNo")
            };

            if (selectedInvoiceId.HasValue && selectedInvoiceId.Value > 0
                && model.InvoiceOptions.Any(o => o.Value == selectedInvoiceId.Value.ToString()))
            {
                model.SelectedInvoiceId = selectedInvoiceId.Value;
                DataRow? details = _dal.GetAcknowledgeDetails(selectedInvoiceId.Value);
                if (details != null)
                {
                    model.ReceivingDate = details["ReceivingDate"] == DBNull.Value
                        ? null
                        : Convert.ToDateTime(details["ReceivingDate"]);
                    model.PageNo = details["PageNoInFile"] == DBNull.Value
                        ? null
                        : Convert.ToInt32(details["PageNoInFile"]);
                    model.Remarks = details["Remarks"] == DBNull.Value
                        ? string.Empty
                        : Convert.ToString(details["Remarks"]);
                }
            }

            return model;
        }

        private static void MapCorrectionRow(PSInvoiceCorrectionViewModel model, DataRow row)
        {
            model.InvoiceId = IntValue(row, "Id");
            model.InvoiceNoDisplay = row["InvoiceNo"] == DBNull.Value ? string.Empty : Convert.ToString(row["InvoiceNo"]);
            model.FileId = IntValue(row, "FileNo");
            model.FileNoDisplay = row["FileNumber"] == DBNull.Value
                ? model.FileId.ToString()
                : Convert.ToString(row["FileNumber"]);
            model.FileSubject = row["FileSubject"] == DBNull.Value ? string.Empty : Convert.ToString(row["FileSubject"]);

            if (row["PhiliticBureauName"] != DBNull.Value)
            {
                int bureauId = Convert.ToInt32(row["PhiliticBureauName"]);
                model.BureauId = model.Bureaus.Any(b => b.Value == bureauId.ToString()) ? bureauId : null;
            }

            // Legacy date_Picker loads from PhilatelicSupply.Supply_Date (fallback today).
            model.IssueDate = row["Supply_Date"] == DBNull.Value
                ? DateTime.Today
                : Convert.ToDateTime(row["Supply_Date"]);

            model.FdcPrice = DecimalValue(row, "FDCPrice");
            model.LeafletPrice = DecimalValue(row, "LeafletPrice");
            model.PostmarkPrice = DecimalValue(row, "PostmarkPrice");

            model.StampsQty = IntValue(row, "StampsQty");
            model.FdcQty = IntValue(row, "FDCQty");
            model.LeafletQty = IntValue(row, "LeafletQty");
            model.FdccQty = IntValue(row, "FDCCQty");
            model.PostmarkQty = IntValue(row, "PostmarkQty");
            model.TotalAmount = DecimalValue(row, "Totalamount");

            // Legacy Remark_txt loads InvoiceRegister.Remarks.
            model.Remarks = row["InvoiceRemarks"] == DBNull.Value ? string.Empty : Convert.ToString(row["InvoiceRemarks"]);
        }

        /// <summary>
        /// Legacy CalculateTotal: Total = FDCQty*FDCPrice + LeafletQty*LeafletPrice + PostmarkQty*PostmarkPrice
        /// (Stamp and FDC Cancelled quantities do not contribute).
        /// </summary>
        private static decimal ComputeTotal(int fdcQty, int leafletQty, int postmarkQty, decimal fdcPrice, decimal leafletPrice, decimal postmarkPrice)
        {
            decimal total = (fdcQty * fdcPrice) + (leafletQty * leafletPrice) + (postmarkQty * postmarkPrice);
            return Math.Round(total, 2, MidpointRounding.AwayFromZero);
        }

        private static bool InQtyRange(int qty) => qty is >= 0 and <= MaxQty;

        private static int IntValue(DataRow row, string column)
        {
            object value = row[column];
            return value == null || value == DBNull.Value ? 0 : Convert.ToInt32(value);
        }

        private static decimal DecimalValue(DataRow row, string column)
        {
            object value = row[column];
            return value == null || value == DBNull.Value ? 0m : Convert.ToDecimal(value);
        }

        private static List<SelectListItem> ToSelectList(DataTable table, string valueColumn, string textColumn)
        {
            var items = new List<SelectListItem>(table.Rows.Count);
            foreach (DataRow row in table.Rows)
            {
                string value = Convert.ToString(row[valueColumn]) ?? string.Empty;
                string text = row[textColumn] == DBNull.Value ? string.Empty : (Convert.ToString(row[textColumn]) ?? string.Empty);
                items.Add(new SelectListItem { Value = value, Text = text });
            }
            return items;
        }

        private static List<SelectListItem> ToSelectListTrimmed(DataTable table, string valueColumn, string textColumn)
        {
            var items = new List<SelectListItem>(table.Rows.Count);
            foreach (DataRow row in table.Rows)
            {
                string value = Convert.ToString(row[valueColumn]) ?? string.Empty;
                string text = row[textColumn] == DBNull.Value ? string.Empty : (Convert.ToString(row[textColumn]) ?? string.Empty).Trim();
                items.Add(new SelectListItem { Value = value, Text = text });
            }
            return items;
        }
    }
}
