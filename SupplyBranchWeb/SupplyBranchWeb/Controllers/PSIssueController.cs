using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Helpers;
using SupplyBranchWeb.Models;
using SupplyBranchWeb.Services;
using System.Data;
using System.Globalization;
using System.Text.Json;

namespace SupplyBranchWeb.Controllers
{
    /// <summary>
    /// PS Branch > Issue Printing Work. Converted from the WinForms forms:
    /// DistributionList.cs (Add Supply Distribution), IssuePrinting.cs (9 report buttons),
    /// IssueMaillist.cs (Issue Mail List), SingleMaillist.cs (Single Mail List) and
    /// WNS02.cs (WNS02 Form). The 12 RDLC reports are rendered as Razor print views.
    /// </summary>
    public sealed class PSIssueController : BaseController
    {
        private const string ModuleCode = "POSTALSTAMP";
        private const int MaxQty = 32767;                    // PhilatelicSupply quantities are smallint
        private const int MaxK = 255;                        // IssueMaleList.K / SinglMaleList.K tinyint
        private const int MaxG = 32767;                      // IssueMaleList.G / SinglMaleList.G smallint
        private const int SingleMailMaxKG = 100;             // SingleMaillist NumericUpDown maximum
        private const decimal MaxTotal = 9_999_999.99m;     // InvoiceRegister.Totalamount decimal(9,2)
        private static readonly DateTime DefaultDeliveryDate = new(2026, 1, 1); // picker_DilverDate default

        private readonly PSIssueDAL _dal;
        private readonly ILogger<PSIssueController> _logger;

        public PSIssueController(PermissionService permissions, PSIssueDAL dal, ILogger<PSIssueController> logger)
            : base(permissions)
        {
            _dal = dal;
            _logger = logger;
        }

        // =================================================================
        // 1. Add Supply Distribution (DistributionList.cs)
        // =================================================================

        [HttpGet]
        public IActionResult Distribution()
        {
            if (!Can(ModuleCode)) return AccessDenied();
            return View(BuildDistributionModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Distribution(PSIssueDistributionPostModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            // Legacy restricted the file combo and Save button to Admin in the UI only;
            // the web version enforces the same rule server-side.
            if (!Permissions.IsAdmin)
            {
                _logger.LogWarning("Non-admin user attempted a supply distribution save.");
                return AccessDenied();
            }

            if (!model.FileId.HasValue || model.FileId.Value <= 0 || !_dal.IsDistributionFile(model.FileId.Value))
            {
                TempData["Error"] = "Please select a valid File.";
                return RedirectToAction(nameof(Distribution));
            }

            int fileId = model.FileId.Value;
            PSDistributionFileDetails details = _dal.GetDistributionFileDetails(fileId);
            List<(int Id, string Name)> bureauList = LoadBureauList(_dal.GetBureauLookup());
            var dispatchIds = new HashSet<int>();
            foreach (DataRow r in _dal.GetDispatchTypes().Rows)
                dispatchIds.Add(Convert.ToInt32(r["ID"]));

            var posted = new Dictionary<int, PSDistributionRowInput>();
            if (model.Rows != null)
            {
                foreach (PSDistributionRowInput row in model.Rows)
                {
                    if (row.RowNo >= 1 && row.RowNo <= PSDistributionRules.RowCount)
                        posted[row.RowNo] = row;
                }
            }

            var errors = new List<string>();
            var saveRows = new List<PSDistributionSaveRow>();
            var missingDispatchRows = new List<int>();

            for (int i = 1; i <= PSDistributionRules.RowCount; i++)
            {
                int? bureauId = ResolveDistributionBureau(i, bureauList);
                if (!bureauId.HasValue) continue;

                posted.TryGetValue(i, out PSDistributionRowInput? p);

                // Dispatch Type is only accepted for the enabled rows (1-20, 25).
                int? dispatchId = null;
                if (PSDistributionRules.DispatchEnabled(i) && p?.DispatchTypeId.HasValue == true
                    && dispatchIds.Contains(p.DispatchTypeId.Value))
                {
                    dispatchId = p.DispatchTypeId;
                }

                int stamps = 0, fdc = 0, leaflet = 0, fdcc = 0, postmark = 0;
                if (PSDistributionRules.StampsEnabled(i)) stamps = p?.StampsQty ?? 0;
                if (PSDistributionRules.FdcEnabled(i)) fdc = p?.FdcQty ?? 0;
                if (PSDistributionRules.LeafletEnabled(i)) leaflet = p?.LeafletQty ?? 0;
                if (PSDistributionRules.FdccEnabled(i)) fdcc = p?.FdccQty ?? 0;
                if (PSDistributionRules.PostmarkEnabled(i)) postmark = p?.PostmarkQty ?? 0;

                // Legacy opening StockPhilQuantity values are copied into the receive rows 21-23
                // (server-side, because those inputs are disabled in the UI).
                if (i == 21) stamps = details.StampFcQty;
                else if (i == 22) { fdc = details.FdcQty; leaflet = details.LeafletQty; }
                else if (i == 23) postmark = details.PostmarkQty;

                if (!InQtyRange(stamps) || !InQtyRange(fdc) || !InQtyRange(leaflet)
                    || !InQtyRange(fdcc) || !InQtyRange(postmark))
                {
                    errors.Add($"Row {i}: quantities must be between 0 and {MaxQty}.");
                    continue;
                }

                // Total is only computed for rows whose result box is text_i_TA (1-19, 25).
                decimal amount = 0m;
                if (PSDistributionRules.TotalEnabled(i))
                {
                    amount = decimal.Round(
                        fdc * details.FdcPrice + leaflet * details.LeafletPrice + postmark * details.PostmarkPrice,
                        2, MidpointRounding.AwayFromZero);
                    if (amount > MaxTotal)
                    {
                        errors.Add($"Row {i}: total amount exceeds the maximum allowed value.");
                        continue;
                    }
                }

                // IssueMaleList rows are written for rows 1-20 except row 2; SupplyDB requires DispatchType NOT NULL.
                if (i >= 1 && i <= 20 && i != 2 && !dispatchId.HasValue)
                    missingDispatchRows.Add(i);

                saveRows.Add(new PSDistributionSaveRow(
                    i, bureauId.Value, dispatchId, stamps, fdc, leaflet, fdcc, postmark, amount));
            }

            if (missingDispatchRows.Count > 0)
                errors.Add("Please select Dispatch Type for row(s) " + string.Join(", ", missingDispatchRows) + ".");

            if (errors.Count > 0)
            {
                TempData["Error"] = string.Join(" ", errors.Distinct());
                return RedirectToAction(nameof(Distribution));
            }

            try
            {
                PSDistributionSaveResult result = _dal.SaveDistribution(fileId, saveRows);
                _logger.LogInformation(
                    "Supply distribution saved for file {FileId}: {Invoices} invoice(s), {MailRows} mail-list row(s), {SupplyRows} supply row(s).",
                    fileId, result.InvoicesCreated, result.MailListRows, result.SupplyRows);
                TempData["Success"] = "Saved Successfully!";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Supply distribution save failed for file {FileId}.", fileId);
                TempData["Error"] = "Save Error: Unable to save the distribution. Please try again.";
            }

            return RedirectToAction(nameof(Distribution));
        }

        [HttpGet]
        public IActionResult DistributionFile(int fileId)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            PSDistributionFileDetails d = _dal.GetDistributionFileDetails(fileId);
            return Json(new
            {
                priceFound = d.PriceFound,
                fdcPrice = d.FdcPrice,
                leafletPrice = d.LeafletPrice,
                postmarkPrice = d.PostmarkPrice,
                quantityFound = d.QuantityFound,
                stampFcQty = d.StampFcQty,
                fdcQty = d.FdcQty,
                leafletQty = d.LeafletQty,
                postmarkQty = d.PostmarkQty
            });
        }

        private PSIssueDistributionViewModel BuildDistributionModel()
        {
            List<(int Id, string Name)> bureauList = LoadBureauList(_dal.GetBureauLookup());
            var model = new PSIssueDistributionViewModel
            {
                IsAdmin = Permissions.IsAdmin,
                Files = ToSelectList(_dal.GetDistributionFiles(), "Id", "Filedetail"),
                DispatchTypes = ToSelectListTrimmed(_dal.GetDispatchTypes(), "ID", "DispatchType")
            };

            for (int i = 1; i <= PSDistributionRules.RowCount; i++)
            {
                int? bureauId = ResolveDistributionBureau(i, bureauList);
                string bureauName = string.Empty;
                if (bureauId.HasValue)
                {
                    foreach ((int Id, string Name) b in bureauList)
                    {
                        if (b.Id == bureauId.Value) { bureauName = b.Name; break; }
                    }
                }

                model.Rows.Add(new PSDistributionRow
                {
                    RowNo = i,
                    Caption = PSDistributionRules.Caption(i),
                    BureauId = bureauId,
                    BureauName = bureauName,
                    DispatchControlPresent = PSDistributionRules.DispatchControlPresent(i),
                    DispatchEnabled = PSDistributionRules.DispatchEnabled(i),
                    StampsEnabled = PSDistributionRules.StampsEnabled(i),
                    FdcEnabled = PSDistributionRules.FdcEnabled(i),
                    LeafletEnabled = PSDistributionRules.LeafletEnabled(i),
                    FdccEnabled = PSDistributionRules.FdccEnabled(i),
                    PostmarkEnabled = PSDistributionRules.PostmarkEnabled(i),
                    TotalEnabled = PSDistributionRules.TotalEnabled(i)
                });
            }

            return model;
        }

        /// <summary>
        /// Row i gets the i-th bureau row (ORDER BY Id ASC); row 26 is pinned to PhilitelicBuearu.Id = 24
        /// (legacy drop_26_Phil.SelectedValue = 24). Missing bureaus stay unassigned.
        /// </summary>
        private static int? ResolveDistributionBureau(int rowNo, List<(int Id, string Name)> bureauList)
        {
            if (rowNo == 26)
            {
                foreach ((int Id, string Name) b in bureauList)
                {
                    if (b.Id == 24) return 24;
                }
                return null;
            }
            return bureauList.Count >= rowNo ? bureauList[rowNo - 1].Id : null;
        }

        private static bool InQtyRange(int value) => value >= 0 && value <= MaxQty;

        // =================================================================
        // 2. Issue Printing Work (IssuePrinting.cs) - 9 report buttons
        // =================================================================

        [HttpGet]
        public IActionResult Printing()
        {
            if (!Can(ModuleCode)) return AccessDenied();
            return View(BuildPrintingModel());
        }

        [HttpGet]
        public IActionResult IssueFile(int fileId)
        {
            if (!Can(ModuleCode)) return AccessDenied();
            int? fileType = _dal.GetFileType(fileId);
            return Json(new
            {
                fileType,
                enableSouvenir = fileType == 2 || fileType == 4,
                salientText = fileType.HasValue ? BuildSalientTextForIssue(fileId) : PSIssueLegacy.DefaultSalientText
            });
        }

        private PSIssuePrintingViewModel BuildPrintingModel()
        {
            var model = new PSIssuePrintingViewModel
            {
                Issues = ToSelectList(_dal.GetIssueNumbers(), "FileId", "IssueDetail"),
                Signatures = ToSelectList(_dal.GetSignatureAuthorities(), "Id", "SignatureAuthority"),
                BpsOptions = ToSelectList(_dal.GetBpsOptions(), "BPSID", "BPS"),
                DgRefer = PSIssueLegacy.DefaultDgReference,
                SalientText = PSIssueLegacy.DefaultSalientText,
                DeliveryDate = DefaultDeliveryDate,
                DeliveryChecked = false
            };

            // Restore the last submitted values (after printing, pressing Back or a warning redirect).
            PSIssuePrintingState? state = ReadPrintingState();
            if (state != null)
            {
                model.IssueId = state.IssueId;
                model.SignatureId = state.SignatureId;
                model.BpsId = state.BpsId;
                if (!string.IsNullOrEmpty(state.AddressOption)) model.AddressOption = state.AddressOption!;
                model.DgRefer = state.DgRefer ?? PSIssueLegacy.DefaultDgReference;
                model.StampOption = state.StampOption ?? string.Empty;
                model.SouvenirOption = state.SouvenirOption ?? string.Empty;
                model.Joborder = state.Joborder ?? string.Empty;
                model.JoborderSouv = state.JoborderSouv ?? string.Empty;
                model.SalientText = state.Salient ?? PSIssueLegacy.DefaultSalientText;
                model.DeliveryChecked = state.DeliveryChecked;
                model.DeliveryDate = state.DeliveryDate ?? DefaultDeliveryDate;
            }

            // Souvenir controls are only enabled for FileType 2 (Stamp + Souvenir) and
            // 4 (Souvenir only); legacy cmb_Issue_No_SelectedIndexChanged.
            if (model.IssueId.HasValue)
            {
                int? fileType = _dal.GetFileType(model.IssueId.Value);
                model.SouvenirEnabled = !fileType.HasValue || fileType == 2 || fileType == 4;
            }

            return model;
        }

        private const string PrintingStateSessionPrefix = "PSIssue.Printing.State.";

        private string PrintingStateSessionKey =>
            PrintingStateSessionPrefix + (User?.Identity?.Name ?? string.Empty);

        /// <summary>Keep the submitted form values in session so printing and coming Back does not clear the form.</summary>
        private void RememberPrintingState(PSIssuePrintingPostModel model)
        {
            if (model == null) return;
            try
            {
                var state = new PSIssuePrintingState
                {
                    IssueId = model.IssueId,
                    SignatureId = model.SignatureId,
                    BpsId = model.BpsId,
                    AddressOption = model.AddressOption,
                    DgRefer = model.DgRefer,
                    StampOption = model.StampOption,
                    SouvenirOption = model.SouvenirOption,
                    Joborder = model.Joborder,
                    JoborderSouv = model.JoborderSouv,
                    Salient = model.Salient,
                    DeliveryDate = model.DeliveryDate,
                    DeliveryChecked = model.DeliveryChecked
                };
                HttpContext.Session.SetString(PrintingStateSessionKey, JsonSerializer.Serialize(state));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not save Issue Printing Work form state.");
            }
        }

        private PSIssuePrintingState? ReadPrintingState()
        {
            try
            {
                string? json = HttpContext.Session.GetString(PrintingStateSessionKey);
                if (string.IsNullOrEmpty(json)) return null;
                return JsonSerializer.Deserialize<PSIssuePrintingState>(json);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not read Issue Printing Work form state.");
                return null;
            }
        }

        /// <summary>Salient-features template with the values available in SupplyDB for the selected issue.</summary>
        private string BuildSalientTextForIssue(int issueId)
        {
            DataTable dt = _dal.GetSalientFeatureInfo(issueId);
            if (dt.Rows.Count == 0) return PSIssueLegacy.DefaultSalientText;

            DataRow r = dt.Rows[0];
            DateTime? dateOfIssue = r["DateOfIssue"] == DBNull.Value
                ? null
                : Convert.ToDateTime(r["DateOfIssue"], CultureInfo.InvariantCulture);
            decimal? stampPrice = r["StampPrice"] == DBNull.Value
                ? null
                : Convert.ToDecimal(r["StampPrice"], CultureInfo.InvariantCulture);
            decimal? souvenirPrice = r["SouvenirPrice"] == DBNull.Value
                ? null
                : Convert.ToDecimal(r["SouvenirPrice"], CultureInfo.InvariantCulture);
            int quantity = r["StampQuantity"] == DBNull.Value
                ? 0
                : Convert.ToInt32(r["StampQuantity"], CultureInfo.InvariantCulture);
            string printers = r["Printers"] == DBNull.Value ? string.Empty : (Convert.ToString(r["Printers"]) ?? string.Empty);

            return PSIssueLegacy.BuildSalientText(
                new PSIssueLegacy.PSIssueSalientData(dateOfIssue, stampPrice, souvenirPrice, quantity, printers));
        }

        private bool IsUnchangedIssueSalient(string normalizedSalient, int issueId)
        {
            string template = PSIssueLegacy.NormalizeNewlines(BuildSalientTextForIssue(issueId));
            return string.Equals(
                normalizedSalient.TrimEnd('\r', '\n'),
                template.TrimEnd('\r', '\n'),
                StringComparison.Ordinal);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult PrintDistribution(PSIssuePrintingPostModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();
            RememberPrintingState(model);

            if (!model.IssueId.HasValue)
                return WarnToPrinting("Select an Issue Number.");

            int issueId = model.IssueId.Value;
            DataTable dt = _dal.GetDistributionReport(issueId);
            if (dt.Rows.Count == 0)
                return WarnToPrinting("No Distribution record found for this issue.");

            return View("PrintSupply", _dal.MapSupplyReport(dt));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult PrintPromptOrder(PSIssuePrintingPostModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();
            RememberPrintingState(model);

            string? signature = ResolveSignature(model.SignatureId);
            if (!model.IssueId.HasValue || signature == null)
                return WarnToPrinting("Please select an Issue Number.");

            string dgRefer = model.DgRefer ?? string.Empty;
            if (dgRefer.Length <= PSIssueLegacy.DefaultDgReferenceLength)
                return WarnToPrinting("Reference  mein kuch naya likhna lazmi hai!");

            int issueId = model.IssueId.Value;
            string deliveryText = DeliveryEnabled(model)
                ? "Please supply of above items should be by the First half of " + ResolveDeliveryDate(model).ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)
                : "Please supply of above items should be Immediately";

            DataRow? row = GetPrintOrderRow(model, issueId, signature, dgRefer, deliveryText);
            if (row == null)
                return WarnToPrinting("Record nahi mila! Check karein ID: " + issueId.ToString(CultureInfo.InvariantCulture));

            return View("PrintPromptOrder", _dal.MapPrintOrder(row.Table));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult PrintFoundationOrder(PSIssuePrintingPostModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();
            RememberPrintingState(model);

            string? signature = ResolveSignature(model.SignatureId);
            if (!model.IssueId.HasValue || signature == null)
                return WarnToPrinting("Please select an Issue Number.");

            string dgRefer = model.DgRefer ?? string.Empty;
            if (dgRefer.Length <= PSIssueLegacy.DefaultDgReferenceLength)
                return WarnToPrinting("Reference  mein kuch naya likhna lazmi hai!");

            int issueId = model.IssueId.Value;
            string deliveryText = DeliveryEnabled(model)
                ? "by the first half of " + ResolveDeliveryDate(model).ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)
                : "Immediately";

            DataRow? row = GetPrintOrderRow(model, issueId, signature, dgRefer, deliveryText);
            if (row == null)
                return WarnToPrinting("Record nahi mila! Check karein ID: " + issueId.ToString(CultureInfo.InvariantCulture));

            return View("PrintFoundationOrder", _dal.MapPrintOrder(row.Table));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult PrintNspcOrder(PSIssuePrintingPostModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();
            RememberPrintingState(model);

            string? signature = ResolveSignature(model.SignatureId);
            if (!model.IssueId.HasValue || signature == null)
                return WarnToPrinting("Please select an Issue Number.");

            string stampOption = model.StampOption ?? string.Empty;
            string souvenirOption = model.SouvenirOption ?? string.Empty;
            string joborder = model.Joborder ?? string.Empty;
            string souvenirJoborder = model.JoborderSouv ?? string.Empty;
            string dgRefer = model.DgRefer ?? string.Empty;

            if ((string.IsNullOrWhiteSpace(stampOption) && string.IsNullOrWhiteSpace(souvenirOption))
                || (string.IsNullOrWhiteSpace(joborder) && string.IsNullOrWhiteSpace(souvenirJoborder)))
            {
                return WarnToPrinting("Please insert Stamp or Souvenir Option and Joborder number fist");
            }

            if (dgRefer.Length <= PSIssueLegacy.DefaultDgReferenceLength)
                return WarnToPrinting("Reference  mein kuch naya likhna lazmi hai!");

            if (string.IsNullOrWhiteSpace(stampOption) || string.IsNullOrWhiteSpace(joborder) || string.IsNullOrWhiteSpace(dgRefer))
                return WarnToPrinting("Please fill in all the required fields: Stamp Option, Job Order No, Souvenir Option, and DG Reference.");

            int issueId = model.IssueId.Value;
            string deliveryText = DeliveryEnabled(model)
                ? "Please supply of above items should be by the First half of " + ResolveDeliveryDate(model).ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)
                : "Please supply of above items should be Immediately";

            // Web adaptation: the souvenir inputs are disabled for non-souvenir files (FileType not 2/4),
            // so the browser does not post them; force the legacy disabled-box values to empty.
            int? fileType = _dal.GetFileType(issueId);
            if (fileType != 2 && fileType != 4)
            {
                souvenirOption = string.Empty;
                souvenirJoborder = string.Empty;
            }

            DataRow? row = GetPrintOrderRow(model, issueId, signature, dgRefer, deliveryText, stampOption, joborder, souvenirOption, souvenirJoborder);
            if (row == null)
                return WarnToPrinting("Record nahi mila! Check karein ID: " + issueId.ToString(CultureInfo.InvariantCulture));

            return View("PrintNspcOrder", _dal.MapPrintOrder(row.Table));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult PrintDgCircular(PSIssuePrintingPostModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();
            RememberPrintingState(model);

            string? signature = ResolveSignature(model.SignatureId);
            if (!model.IssueId.HasValue || signature == null)
                return WarnToPrinting("Please select Issue Number and Signature first.");

            string salient = PSIssueLegacy.NormalizeNewlines(model.Salient);
            if (PSIssueLegacy.SalientLength(salient) <= PSIssueLegacy.DefaultSalientLength
                || IsUnchangedIssueSalient(salient, model.IssueId.Value))
                return WarnToPrinting("Please insert in silent feture msut!");

            int issueId = model.IssueId.Value;
            DataTable dt = _dal.GetDgCircular(issueId, signature);
            if (dt.Rows.Count == 0)
                return WarnToPrinting("Record nahi mila! Check karein ID: " + issueId.ToString(CultureInfo.InvariantCulture));

            return View("PrintDgCircular", _dal.MapDgCircular(dt));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult PrintDgQty(PSIssuePrintingPostModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();
            RememberPrintingState(model);

            string? signature = ResolveSignature(model.SignatureId);
            if (!model.IssueId.HasValue || signature == null)
                return WarnToPrinting("Please select an Issue Number.");

            string salient = PSIssueLegacy.NormalizeNewlines(model.Salient);
            if (PSIssueLegacy.SalientLength(salient) == PSIssueLegacy.DefaultSalientLength
                || IsUnchangedIssueSalient(salient, model.IssueId.Value))
                return WarnToPrinting("Please insert in silent feture msut!");

            int issueId = model.IssueId.Value;
            DataTable dt = _dal.GetDgQty(issueId, signature, salient);
            if (dt.Rows.Count == 0)
                return WarnToPrinting("Pahly Distribution List ki entry kary (No data found for this Issue)." + issueId.ToString(CultureInfo.InvariantCulture));

            return View("PrintDgQty", _dal.MapDgQty(dt));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult PrintTags(PSIssuePrintingPostModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();
            RememberPrintingState(model);

            if (!model.IssueId.HasValue)
                return WarnToPrinting("Please select an Issue Number.");

            int issueId = model.IssueId.Value;
            string signature = ResolveSignature(model.SignatureId) ?? string.Empty;
            DataTable dt = _dal.GetTags(issueId, signature);
            if (dt.Rows.Count == 0)
                return WarnToPrinting("Record nahi mila! Check karein ID: " + issueId.ToString(CultureInfo.InvariantCulture));

            return View("PrintTags", _dal.MapTags(dt));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult PrintInvoices(PSIssuePrintingPostModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();
            RememberPrintingState(model);

            string? signature = ResolveSignature(model.SignatureId);
            if (!model.IssueId.HasValue || signature == null)
                return WarnToPrinting("Please select an Issue Number and Signature Authority.");

            int issueId = model.IssueId.Value;
            DataTable dt = _dal.GetIssueInvoices(issueId, signature);
            if (dt.Rows.Count == 0)
                return WarnToPrinting("No invoices found for this issue.");

            return View("PrintIssueInvoice", _dal.MapIssueInvoices(dt));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult PrintOfficerAddress(PSIssuePrintingPostModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();
            RememberPrintingState(model);

            if (!model.BpsId.HasValue || model.BpsId.Value < 1 || model.BpsId.Value > 255)
                return WarnToPrinting("Select BPS first");

            string printOption = model.AddressOption ?? string.Empty;
            DataTable dt;
            try
            {
                dt = _dal.GetOfficerAddress(model.BpsId.Value);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Officer address report failed for BPSID {BpsId}.", model.BpsId.Value);
                TempData["Error"] = "Error: Unable to load officer address.";
                return RedirectToAction(nameof(Printing));
            }

            if (dt.Rows.Count == 0)
                return WarnToPrinting("Is BPS kay koy Address nahi mila.");

            return View("PrintOfficerAddress", _dal.MapOfficerAddress(dt, printOption));
        }

        private DataRow? GetPrintOrderRow(
            PSIssuePrintingPostModel model,
            int issueId,
            string signature,
            string dgRefer,
            string deliveryText,
            string? stampOption = null,
            string? joborder = null,
            string? souvenirOption = null,
            string? souvenirJoborder = null)
        {
            DataTable dt = _dal.GetPrintOrder(
                issueId,
                signature,
                dgRefer,
                stampOption ?? model.StampOption ?? string.Empty,
                joborder ?? model.Joborder ?? string.Empty,
                souvenirOption ?? model.SouvenirOption ?? string.Empty,
                souvenirJoborder ?? model.JoborderSouv ?? string.Empty,
                deliveryText);
            return dt.Rows.Count > 0 ? dt.Rows[0] : null;
        }

        private static bool DeliveryEnabled(PSIssuePrintingPostModel model) => model.DeliveryChecked;

        private static DateTime ResolveDeliveryDate(PSIssuePrintingPostModel model) =>
            model.DeliveryDate ?? DefaultDeliveryDate;

        private string? ResolveSignature(int? signatureId)
        {
            if (!signatureId.HasValue) return null;
            foreach (DataRow r in _dal.GetSignatureAuthorities().Rows)
            {
                if (Convert.ToInt32(r["Id"]) == signatureId.Value)
                    return (Convert.ToString(r["SignatureAuthority"]) ?? string.Empty).Trim();
            }
            return null;
        }

        private IActionResult WarnToPrinting(string message)
        {
            TempData["Warning"] = message;
            return RedirectToAction(nameof(Printing));
        }

        // =================================================================
        // 3. Issue Mail List (IssueMaillist.cs)
        // =================================================================

        [HttpGet]
        public IActionResult MailList()
        {
            if (!Can(ModuleCode)) return AccessDenied();
            return View(BuildMailListModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult MailList(PSMailListSaveModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            if (!model.FileId.HasValue)
            {
                TempData["Warning"] = "Select Issue No first!";
                return RedirectToAction(nameof(MailList));
            }

            int fileId = model.FileId.Value;
            List<(int Id, string Name)> bureauList = LoadBureauList(_dal.GetBureauLookup());
            var dispatchIds = new HashSet<int>();
            foreach (DataRow r in _dal.GetDispatchTypes().Rows)
                dispatchIds.Add(Convert.ToInt32(r["ID"]));

            var rows = new List<PSMailListSaveRow>();
            var errors = new List<string>();
            var seen = new HashSet<int>();

            foreach (PSMailListRowInput input in model.Rows ?? new List<PSMailListRowInput>())
            {
                if (input.RowNo < 1 || input.RowNo > 20 || input.RowNo == 2) continue;
                if (!seen.Add(input.RowNo)) continue;

                int? bureauId = ResolveMailListBureau(input.RowNo, bureauList);
                if (!bureauId.HasValue) continue;

                int k = input.K ?? 0;
                int g = input.G ?? 0;
                if (k < 0 || k > MaxK || g < 0 || g > MaxG)
                {
                    errors.Add($"Row {input.RowNo}: K must be 0-{MaxK} and G must be 0-{MaxG}.");
                    continue;
                }

                if (!input.DispatchTypeId.HasValue || !dispatchIds.Contains(input.DispatchTypeId.Value))
                {
                    errors.Add($"Row {input.RowNo}: please select Dispatch Type.");
                    continue;
                }

                rows.Add(new PSMailListSaveRow(input.RowNo, bureauId.Value, k, g, input.DispatchTypeId.Value));
            }

            if (errors.Count > 0)
            {
                TempData["Error"] = string.Join(" ", errors.Distinct());
                return RedirectToAction(nameof(MailList));
            }

            try
            {
                int affected = _dal.SaveMailList(fileId, rows);
                if (affected > 0)
                    TempData["Success"] = "MaleList Data successfully updated!";
                else
                    TempData["Warning"] = "No record found to update for this Issue.";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Issue mail list save failed for file {FileId}.", fileId);
                TempData["Error"] = "Could not save mail list. Please try again.";
            }

            return RedirectToAction(nameof(MailList));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult MailListPrint(PSMailListSaveModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            if (!model.HeaderDispatchTypeId.HasValue)
            {
                TempData["Warning"] = "Please select Dispatch Type first.";
                return RedirectToAction(nameof(MailList));
            }

            if (!_dal.DispatchTypeExists(model.HeaderDispatchTypeId.Value))
            {
                TempData["Warning"] = "Please select Dispatch Type first.";
                return RedirectToAction(nameof(MailList));
            }

            // Legacy print query ignores the issue combo; the web version scopes by the selected
            // issue when one is chosen (spec 02 §3.8 recommendation).
            int? fileFilter = model.FileId.HasValue ? model.FileId.Value : null;
            DataTable dt = _dal.GetMailListReport(model.HeaderDispatchTypeId.Value, fileFilter);
            if (dt.Rows.Count == 0)
            {
                TempData["Warning"] = "no data found in mailist relating to this issue.";
                return RedirectToAction(nameof(MailList));
            }

            return View("PrintMailList", _dal.MapMailList(dt, isSingle: false));
        }

        private PSIssueMailListViewModel BuildMailListModel()
        {
            List<(int Id, string Name)> bureauList = LoadBureauList(_dal.GetBureauLookup());
            Dictionary<int, int> preselected = _dal.GetFirstDispatchTypesByAddress();

            var model = new PSIssueMailListViewModel
            {
                Issues = ToSelectList(_dal.GetIssueNumbers(), "FileId", "IssueDetail"),
                DispatchTypes = ToSelectListTrimmed(_dal.GetDispatchTypes(), "ID", "DispatchType")
            };

            for (int i = 1; i <= 20; i++)
            {
                if (i == 2) continue;
                int? bureauId = ResolveMailListBureau(i, bureauList);
                string bureauName = string.Empty;
                int? dispatchId = null;
                if (bureauId.HasValue)
                {
                    foreach ((int Id, string Name) b in bureauList)
                    {
                        if (b.Id == bureauId.Value) { bureauName = b.Name; break; }
                    }
                    if (preselected.TryGetValue(bureauId.Value, out int d)) dispatchId = d;
                }

                model.Rows.Add(new PSMailListRowViewModel
                {
                    RowNo = i,
                    BureauId = bureauId,
                    BureauName = bureauName,
                    K = 0,
                    G = 0,
                    DispatchTypeId = dispatchId
                });
            }

            return model;
        }

        /// <summary>
        /// IssueMaillist.FillBureauDropdowns: row i gets the i-th bureau row (ORDER BY Id ASC);
        /// when the index is out of range the legacy code falls back to index 23 (24th row).
        /// </summary>
        private static int? ResolveMailListBureau(int rowNo, List<(int Id, string Name)> bureauList)
        {
            int targetIndex = rowNo - 1;
            if (targetIndex >= 0 && targetIndex < bureauList.Count)
                return bureauList[targetIndex].Id;
            if (bureauList.Count > 23)
                return bureauList[23].Id;
            return null;
        }

        // =================================================================
        // 4. Single Mail List (SingleMaillist.cs)
        // =================================================================

        [HttpGet]
        public IActionResult SingleMail()
        {
            if (!Can(ModuleCode)) return AccessDenied();

            var model = new PSSingleMailViewModel
            {
                Files = ToSelectList(_dal.GetSingleMailFiles(), "Id", "FileNo"),
                DispatchTypes = ToSelectListTrimmed(_dal.GetDispatchTypes(), "ID", "DispatchType"),
                Bureaus = ToSelectList(_dal.GetBureauAddresses(), "Id", "Address")
            };
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SingleMail(PSSingleMailPostModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            if (!model.FileId.HasValue || !model.FilterDispatchTypeId.HasValue
                || !_dal.FileExists(model.FileId.Value)
                || !_dal.DispatchTypeExists(model.FilterDispatchTypeId.Value))
            {
                TempData["Warning"] = "Please select Issue No and Dispatch Type first!";
                return RedirectToAction(nameof(SingleMail));
            }

            if (model.Rows == null || model.Rows.Count == 0)
            {
                TempData["Warning"] = "Please add at least one row before saving!";
                return RedirectToAction(nameof(SingleMail));
            }

            var bureauIds = new HashSet<int>();
            foreach (DataRow r in _dal.GetBureauAddresses().Rows)
                bureauIds.Add(Convert.ToInt32(r["Id"]));
            var dispatchIds = new HashSet<int>();
            foreach (DataRow r in _dal.GetDispatchTypes().Rows)
                dispatchIds.Add(Convert.ToInt32(r["ID"]));

            var rows = new List<PSMailListSaveRow>();
            var errors = new List<string>();
            int rowNo = 0;

            foreach (PSSingleMailRowInput input in model.Rows)
            {
                rowNo++;
                // Rows whose bureau combo is still unselected are skipped silently (legacy).
                if (!input.BureauId.HasValue || input.BureauId.Value <= 0) continue;

                if (!bureauIds.Contains(input.BureauId.Value))
                {
                    errors.Add($"Row {rowNo}: please select a valid Bureau.");
                    continue;
                }

                int k = input.K ?? 0;
                int g = input.G ?? 0;
                if (k < 0 || k > SingleMailMaxKG || g < 0 || g > SingleMailMaxKG)
                {
                    errors.Add($"Row {rowNo}: K and G must be between 0 and {SingleMailMaxKG}.");
                    continue;
                }

                // SupplyDB.SinglMaleList.DispatchType is NOT NULL; legacy inserted NULL for unselected rows.
                if (!input.DispatchTypeId.HasValue || !dispatchIds.Contains(input.DispatchTypeId.Value))
                {
                    errors.Add($"Row {rowNo}: please select Dispatch Type.");
                    continue;
                }

                rows.Add(new PSMailListSaveRow(rowNo, input.BureauId.Value, k, g, input.DispatchTypeId.Value));
            }

            if (errors.Count > 0)
            {
                TempData["Error"] = string.Join(" ", errors.Distinct());
                return RedirectToAction(nameof(SingleMail));
            }

            try
            {
                // Legacy truncated SinglMaleList without a transaction; the web version wraps
                // TRUNCATE + INSERT in one transaction (spec 02 §4.7 recommended fix).
                _dal.ReplaceSingleMail(model.FileId.Value, rows);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Single mail list save failed for file {FileId}.", model.FileId.Value);
                TempData["Warning"] = "Error during saving: Could not save the single mail list.";
                return RedirectToAction(nameof(SingleMail));
            }

            DataTable dt = _dal.GetSingleMailReport(model.FilterDispatchTypeId.Value);
            if (dt.Rows.Count == 0)
            {
                TempData["Warning"] = "No data found for report.";
                return RedirectToAction(nameof(SingleMail));
            }

            return View("PrintSingleMail", _dal.MapMailList(dt, isSingle: true));
        }

        // =================================================================
        // 5. WNS02 Form (WNS02.cs)
        // =================================================================

        [HttpGet]
        public IActionResult Wns02()
        {
            if (!Can(ModuleCode)) return AccessDenied();

            List<SelectListItem> signatures = ToSelectList(_dal.GetWnsSignatures(), "Id", "SignatureAuthority");
            var model = new PSWns02ViewModel
            {
                Signatures = signatures,
                // Legacy DataSource binding auto-selects the first row when rows exist.
                SignatureId = signatures.Count > 0 && int.TryParse(signatures[0].Value, out int first) ? first : null,
                Title = "Mr.",
                FromDate = DateTime.Today,
                ToDate = DateTime.Today
            };
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Wns02(PSWns02PostModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            DataRow? signatureRow = null;
            if (model.SignatureId.HasValue)
            {
                foreach (DataRow r in _dal.GetWnsSignatures().Rows)
                {
                    if (Convert.ToInt32(r["Id"]) == model.SignatureId.Value)
                    {
                        signatureRow = r;
                        break;
                    }
                }
            }

            if (signatureRow == null)
            {
                // Legacy showed no message and just focused the combo; the web version explains the guard.
                TempData["Warning"] = "Please select Signature first.";
                return RedirectToAction(nameof(Wns02));
            }

            DateTime fromDate = (model.FromDate ?? DateTime.Today).Date;
            if (fromDate >= DateTime.Today)
            {
                TempData["Warning"] = "Select date first";
                return RedirectToAction(nameof(Wns02));
            }

            DateTime toDate = (model.ToDate ?? DateTime.Today).Date;
            string title = model.Title is "Mr." or "Mrs." or "Ms." ? model.Title! : string.Empty;
            string signature = (Convert.ToString(signatureRow["SignatureAuthority"]) ?? string.Empty).Trim();
            object rawName = signatureRow["Name"];
            string? name = rawName == null || rawName == DBNull.Value ? null : (Convert.ToString(rawName) ?? string.Empty).Trim();

            DataTable dt = _dal.GetWns02Report(fromDate, toDate, signature, name, title);
            if (dt.Rows.Count == 0)
            {
                TempData["Warning"] = "No any Commemorative Stamp Issue found in selected Dates.";
                return RedirectToAction(nameof(Wns02));
            }

            return View("PrintWns02", _dal.MapWns02(dt));
        }

        // =================================================================
        // Helpers
        // =================================================================

        private static List<(int Id, string Name)> LoadBureauList(DataTable table)
        {
            var list = new List<(int Id, string Name)>(table.Rows.Count);
            foreach (DataRow row in table.Rows)
            {
                int id = Convert.ToInt32(row["Id"]);
                string name = row["PhilitelicBuearuName"] == DBNull.Value
                    ? string.Empty
                    : Convert.ToString(row["PhilitelicBuearuName"]) ?? string.Empty;
                list.Add((id, name));
            }
            return list;
        }

        private static List<SelectListItem> ToSelectList(DataTable table, string valueColumn, string textColumn)
        {
            var items = new List<SelectListItem>(table.Rows.Count);
            foreach (DataRow row in table.Rows)
            {
                if (row[valueColumn] == DBNull.Value) continue;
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
                if (row[valueColumn] == DBNull.Value) continue;
                string value = Convert.ToString(row[valueColumn]) ?? string.Empty;
                string text = row[textColumn] == DBNull.Value ? string.Empty : (Convert.ToString(row[textColumn]) ?? string.Empty).Trim();
                items.Add(new SelectListItem { Value = value, Text = text });
            }
            return items;
        }
    }
}
