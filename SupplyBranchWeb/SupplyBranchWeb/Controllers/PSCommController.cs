using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Models;
using SupplyBranchWeb.Services;
using System.Data;
using System.Globalization;

namespace SupplyBranchWeb.Controllers
{
    /// <summary>
    /// PS Branch > Comm Details. Converted from the WinForms forms:
    /// Form1.cs (Add New Comm Details), IssueCorrection.cs (Edit / Update), SearchComm.cs (Search + Print).
    /// </summary>
    public sealed class PSCommController : BaseController
    {
        private const string ModuleCode = "POSTALSTAMP";
        private const decimal MaxPrice = 10000m;
        private const int MaxQty = 1000000;
        private const int MaxDesignNo = 255;       // Design.*DesignNo is tinyint in SupplyDB
        private const int MaxRemarksLength = 1000; // CommStamp.Remarks nvarchar(1000)
        private const int MaxFileSubjectLength = 510;
        private const long MaxImageBytes = 5 * 1024 * 1024;
        private const string UploadVirtualRoot = "uploads/postalstamp";

        private readonly PSCommDAL _dal;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<PSCommController> _logger;

        public PSCommController(PermissionService permissions, PSCommDAL dal, IWebHostEnvironment env, ILogger<PSCommController> logger)
            : base(permissions)
        {
            _dal = dal;
            _env = env;
            _logger = logger;
        }

        // ---------------------------------------------------------------------
        // Add New Comm Details (Form1.cs)
        // ---------------------------------------------------------------------

        [HttpGet]
        public IActionResult Add()
        {
            if (!Can(ModuleCode)) return AccessDenied();

            var model = new PSCommAddViewModel
            {
                PendingFiles = LoadPendingFiles(),
                DateOfIssue = DateOnly.FromDateTime(DateTime.Today),
                PostmarkPrice = 1850m
            };
            model.IssueNo = _dal.GetNextIssueNumber(model.DateOfIssue.Year);
            return View(model);
        }

        [HttpGet]
        public IActionResult NextIssueNo(int year)
        {
            if (!Can(ModuleCode)) return AccessDenied();
            if (year < 1900 || year > 2100) return BadRequest(new { error = "Invalid year." });

            return Json(new { issueNo = _dal.GetNextIssueNumber(year) });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Add(PSCommAddViewModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            model.PendingFiles = LoadPendingFiles();
            model.FileType = 0;
            var errors = new List<string>();

            if (model.DateOfIssue == default || model.DateOfIssue.Year < 1900 || model.DateOfIssue.Year > 2100)
            {
                errors.Add("Please select a valid Date of Issue.");
                model.DateOfIssue = DateOnly.FromDateTime(DateTime.Today);
            }

            // Always recompute the issue number server-side (legacy COUNT(*) + 1 for the year).
            model.IssueNo = _dal.GetNextIssueNumber(model.DateOfIssue.Year);

            DataRow? pendingFile = null;
            if (!model.FileId.HasValue)
            {
                errors.Add("Please select a File Number.");
            }
            else
            {
                pendingFile = _dal.GetPendingFile(model.FileId.Value);
                if (pendingFile == null)
                {
                    errors.Add("Please select a File Number.");
                }
                else
                {
                    model.FileType = Convert.ToInt32(pendingFile["FileType"]);
                }
            }

            bool souvenirEnabled = model.FileType is 2 or 4;
            if (!souvenirEnabled)
            {
                // Souvenir controls are disabled for these file types in the desktop form.
                model.SouvenirPrice = 0m;
                model.SouvenirDesignNo = 0;
                model.SouvenirQty = 0;
            }

            // Exact legacy validation messages, in the same order as Form1.IsFormValid.
            if (model.StampPrice <= 0 || model.StampDesignNo <= 0)
                errors.Add("Stamp Price and Design Number are mandatory.");

            if (model.StampFCQty <= 0 || model.StampQty <= 0)
                errors.Add("Free of Cast Stamp and Stamp Printing Qty are mandatory!");

            if (model.FDCPrice <= 0 || model.LeafletPrice <= 0 || model.FDCQty <= 0 || model.LeafletQty <= 0)
                errors.Add("FDC and Leaflet details are mandatory!");

            if (model.FileType == 2 && (model.SouvenirPrice <= 0 || model.SouvenirDesignNo <= 0))
                errors.Add("Souvenir Price and Design NO are mandatory for this File Type!");

            ValidateRanges(
                model.StampPrice, model.SouvenirPrice, model.FDCPrice, model.LeafletPrice, model.PostmarkPrice,
                model.StampDesignNo, model.SouvenirDesignNo,
                model.StampFCQty, model.StampQty, model.SouvenirQty, model.FDCQty, model.LeafletQty, model.PostmarkQty,
                model.Remarks, errors);

            if (errors.Count > 0)
            {
                foreach (string error in errors)
                    ModelState.AddModelError(string.Empty, error);
                return View(model);
            }

            var input = new PSCommAddInput(
                model.FileId!.Value,
                model.DateOfIssue,
                model.StampPrice, model.SouvenirPrice, model.FDCPrice, model.LeafletPrice, model.PostmarkPrice,
                model.StampDesignNo, model.SouvenirDesignNo,
                model.StampQty, model.SouvenirQty, model.FDCQty, model.StampFCQty, model.LeafletQty, model.PostmarkQty,
                model.Remarks);

            try
            {
                PSCommCreateResult saved = _dal.CreateIssue(input);
                TempData["Success"] = "All data is saved in tables..";
                return RedirectToAction(nameof(Add));
            }
            catch (SqlException ex)
            {
                _logger.LogError(ex, "PS Comm Add failed for FileId {FileId}", model.FileId);
                if (ex.Number is 2601 or 2627)
                    ModelState.AddModelError(string.Empty, "Save Error (Data Rollbacked): this file already has an issue or a duplicate key was found.");
                else
                    ModelState.AddModelError(string.Empty, "Save Error (Data Rollbacked): the issue could not be saved. Please check the entered values and try again.");
                model.IssueNo = _dal.GetNextIssueNumber(model.DateOfIssue.Year);
                return View(model);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PS Comm Add failed for FileId {FileId}", model.FileId);
                ModelState.AddModelError(string.Empty, "Save Error (Data Rollbacked): the issue could not be saved. Please try again.");
                model.IssueNo = _dal.GetNextIssueNumber(model.DateOfIssue.Year);
                return View(model);
            }
        }

        // ---------------------------------------------------------------------
        // Edit / Update Comm Issue (IssueCorrection.cs)
        // ---------------------------------------------------------------------

        [HttpGet]
        public IActionResult Correction(int? issueId)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            var model = new PSCommEditViewModel { IssueOptions = LoadIssueOptions() };

            if (issueId.HasValue)
            {
                DataRow? row = _dal.GetIssueDetails(issueId.Value);
                if (row == null)
                {
                    ModelState.AddModelError(string.Empty, "Please select an Issue.");
                    return View(model);
                }

                MapDetailsToModel(model, row);
            }

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(20 * 1024 * 1024)]
        public IActionResult Correction(PSCommEditViewModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            model.IssueOptions = LoadIssueOptions();
            var errors = new List<string>();

            if (!model.IssueId.HasValue)
            {
                errors.Add("Please select an Issue.");
                AddErrors(errors);
                return View(model);
            }

            DataRow? issue = _dal.GetIssueForUpdate(model.IssueId.Value);
            DataRow? details = _dal.GetIssueDetails(model.IssueId.Value);
            if (issue == null || details == null)
            {
                errors.Add("Please select an Issue.");
                AddErrors(errors);
                return View(model);
            }

            // Trusted values from the database (never from posted hidden fields).
            int issueId = model.IssueId.Value;
            int fileId = Convert.ToInt32(issue["FileNo"]);
            string issueNoText = Convert.ToString(issue["IssueNo"]) ?? string.Empty;
            string fileNo = details["FileNumber"] == DBNull.Value ? string.Empty : Convert.ToString(details["FileNumber"]) ?? string.Empty;
            int fileType = details["FileType"] == DBNull.Value ? 0 : Convert.ToInt32(details["FileType"]);

            if (fileId <= 0)
                errors.Add("Please select a File.");

            model.FileId = fileId;
            model.FileNo = fileNo;
            model.IssueNo = issueNoText;
            model.FileType = fileType;

            // Reload values the web form keeps disabled/preserved so error re-renders stay faithful.
            decimal existingSouvenirPrice = details["SouvenirPrice"] == DBNull.Value ? 0m : Convert.ToDecimal(details["SouvenirPrice"]);
            int existingSouvenirDesign = details["SouvenirDesignNo"] == DBNull.Value ? 0 : Convert.ToInt32(details["SouvenirDesignNo"]);
            int existingSouvenirQty = details["SouvenirQty"] == DBNull.Value ? 0 : Convert.ToInt32(details["SouvenirQty"]);

            bool souvenirEnabled = fileType is 2 or 4;
            if (!souvenirEnabled)
            {
                // Disabled HTML inputs are not posted; the desktop form re-saved the loaded values.
                model.SouvenirPrice = existingSouvenirPrice;
                model.SouvenirDesignNo = existingSouvenirDesign;
                model.SouvenirQty = existingSouvenirQty;
            }

            if (model.DateOfIssue == default || model.DateOfIssue.Year < 1900 || model.DateOfIssue.Year > 2100)
                errors.Add("Please select a valid Date of Issue.");

            model.FileSubject = (model.FileSubject ?? string.Empty).Trim();
            if (model.FileSubject.Length > MaxFileSubjectLength)
                errors.Add($"File Subject cannot exceed {MaxFileSubjectLength} characters.");

            ValidateRanges(
                model.StampPrice, model.SouvenirPrice, model.FDCPrice, model.LeafletPrice, model.PostmarkPrice,
                model.StampDesignNo, model.SouvenirDesignNo,
                model.StampFCQty, model.StampQty, model.SouvenirQty, model.FDCQty, model.LeafletQty, model.PostmarkQty,
                model.Remarks, errors);

            string? existingStampPath = details["StampImagePath"] == DBNull.Value ? null : Convert.ToString(details["StampImagePath"]);
            string? existingSouvenirPath = details["SouvenirImagePath"] == DBNull.Value ? null : Convert.ToString(details["SouvenirImagePath"]);

            if (errors.Count > 0)
            {
                model.StampImagePath = existingStampPath;
                model.SouvenirImagePath = existingSouvenirPath;
                model.HasStampImage = ResolveExistingUpload(existingStampPath) != null;
                model.HasSouvenirImage = ResolveExistingUpload(existingSouvenirPath) != null;
                AddErrors(errors);
                return View(model);
            }

            // Image uploads: only replace a path when a new file is uploaded; otherwise keep the stored path
            // (the desktop form wiped both paths unless the images were picked again in the same session).
            string? newStampPath = existingStampPath;
            string? newSouvenirPath = existingSouvenirPath;

            if (model.StampImageFile != null && model.StampImageFile.Length > 0)
            {
                string? uploaded = SaveImage(model.StampImageFile, issueNoText, "stamp", existingStampPath, errors);
                if (uploaded != null) newStampPath = uploaded;
            }

            if (souvenirEnabled && model.SouvenirImageFile != null && model.SouvenirImageFile.Length > 0)
            {
                string? uploaded = SaveImage(model.SouvenirImageFile, issueNoText, "souvenir", existingSouvenirPath, errors);
                if (uploaded != null) newSouvenirPath = uploaded;
            }

            if (errors.Count > 0)
            {
                model.StampImagePath = newStampPath;
                model.SouvenirImagePath = newSouvenirPath;
                model.HasStampImage = ResolveExistingUpload(newStampPath) != null;
                model.HasSouvenirImage = ResolveExistingUpload(newSouvenirPath) != null;
                AddErrors(errors);
                return View(model);
            }

            var input = new PSCommEditInput(
                issueId,
                model.DateOfIssue,
                model.StampPrice, model.SouvenirPrice, model.FDCPrice, model.LeafletPrice, model.PostmarkPrice,
                model.StampDesignNo, model.SouvenirDesignNo,
                model.StampQty, model.SouvenirQty, model.FDCQty, model.StampFCQty, model.LeafletQty, model.PostmarkQty,
                model.Remarks, model.FileSubject, newStampPath, newSouvenirPath, fileId, issueNoText);

            try
            {
                _dal.UpdateIssue(input);
                TempData["Success"] = "All Tables Updated Successfully!";
                return RedirectToAction(nameof(Correction));
            }
            catch (SqlException ex)
            {
                _logger.LogError(ex, "PS Comm Correction failed for IssueId {IssueId}", issueId);
                ModelState.AddModelError(string.Empty, "Update Error: the issue could not be updated. Please check the entered values and try again.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PS Comm Correction failed for IssueId {IssueId}", issueId);
                ModelState.AddModelError(string.Empty, "Update Error: the issue could not be updated. Please try again.");
            }

            model.StampImagePath = newStampPath;
            model.SouvenirImagePath = newSouvenirPath;
            model.HasStampImage = ResolveExistingUpload(newStampPath) != null;
            model.HasSouvenirImage = ResolveExistingUpload(newSouvenirPath) != null;
            return View(model);
        }

        // ---------------------------------------------------------------------
        // Search Comm Issues (SearchComm.cs) + RDLC print equivalent
        // ---------------------------------------------------------------------

        [HttpGet]
        public IActionResult Search(string? q, DateOnly? from, DateOnly? to, bool searchByDate = false, string? search = null)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            // The form posts search=1 (hidden field); also accept search=true/on.
            bool searchRequested = search == "1"
                || string.Equals(search, "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(search, "on", StringComparison.OrdinalIgnoreCase);

            var model = BuildSearchModel(q, from, to, searchByDate, searchRequested);
            return View(model);
        }

        [HttpGet]
        public IActionResult SearchReport(string? q, DateOnly? from, DateOnly? to, bool searchByDate = false, bool searched = true)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            PSCommSearchViewModel search = BuildSearchModel(q, from, to, searchByDate, searched);
            var report = new PSCommSearchReportViewModel
            {
                HasSearched = search.HasSearched,
                Rows = search.HasSearched ? search.Rows : new List<PSCommSearchRow>(),
                SearchCriteria = "Search Results for: " + (search.Q ?? string.Empty),
                FromDate = search.FromDate.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture),
                ToDate = search.ToDate.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture)
            };

            return View(report);
        }

        /// <summary>Streams a stored issue image (stamp or souvenir) for previews/thumbnails.</summary>
        [HttpGet]
        public IActionResult Image(int issueId, string kind = "stamp")
        {
            if (!Can(ModuleCode)) return AccessDenied();

            DataRow? details = _dal.GetIssueDetails(issueId);
            if (details == null) return NotFound();

            string? stored = kind.Equals("souvenir", StringComparison.OrdinalIgnoreCase)
                ? (details["SouvenirImagePath"] == DBNull.Value ? null : Convert.ToString(details["SouvenirImagePath"]))
                : (details["StampImagePath"] == DBNull.Value ? null : Convert.ToString(details["StampImagePath"]));

            string? fullPath = ResolveExistingUpload(stored);
            if (fullPath == null) return NotFound();

            string ext = Path.GetExtension(fullPath).ToLowerInvariant();
            string contentType = ext == ".png" ? "image/png" : "image/jpeg";
            Response.Headers["Cache-Control"] = "no-store";
            return PhysicalFile(fullPath, contentType);
        }

        // ---------------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------------

        private List<PSCommFileOption> LoadPendingFiles()
        {
            DataTable dt = _dal.GetPendingFiles();
            var list = new List<PSCommFileOption>(dt.Rows.Count);
            foreach (DataRow row in dt.Rows)
            {
                list.Add(new PSCommFileOption
                {
                    Id = Convert.ToInt32(row["Id"]),
                    FileNo = Convert.ToString(row["FileNo"]) ?? string.Empty,
                    FileSubject = Convert.ToString(row["FileSubject"]) ?? string.Empty,
                    FileType = row["FileType"] == DBNull.Value ? 0 : Convert.ToInt32(row["FileType"])
                });
            }
            return list;
        }

        private List<PSCommIssueOption> LoadIssueOptions()
        {
            DataTable dt = _dal.GetIssueList();
            var list = new List<PSCommIssueOption>(dt.Rows.Count);
            foreach (DataRow row in dt.Rows)
            {
                list.Add(new PSCommIssueOption
                {
                    IssueId = Convert.ToInt32(row["IssueId"]),
                    IssueNo = Convert.ToString(row["IssueNo"]) ?? string.Empty
                });
            }
            return list;
        }

        private void MapDetailsToModel(PSCommEditViewModel model, DataRow row)
        {
            model.IssueId = row["IssueId"] == DBNull.Value ? model.IssueId : Convert.ToInt32(row["IssueId"]);
            model.FileId = row["FileNo"] == DBNull.Value ? 0 : Convert.ToInt32(row["FileNo"]);
            model.FileNo = row["FileNumber"] == DBNull.Value ? string.Empty : Convert.ToString(row["FileNumber"]) ?? string.Empty;
            model.IssueNo = Convert.ToString(row["IssueNo"]) ?? string.Empty;
            model.FileSubject = row["FileSubject"] == DBNull.Value ? string.Empty : Convert.ToString(row["FileSubject"]) ?? string.Empty;
            model.DateOfIssue = row["DateOfIssue"] == DBNull.Value
                ? DateOnly.FromDateTime(DateTime.Today)
                : DateOnly.FromDateTime(Convert.ToDateTime(row["DateOfIssue"]));
            model.FileType = row["FileType"] == DBNull.Value ? 0 : Convert.ToInt32(row["FileType"]);

            model.StampDesignNo = row["StampDesignNo"] == DBNull.Value ? 0 : Convert.ToInt32(row["StampDesignNo"]);
            model.SouvenirDesignNo = row["SouvenirDesignNo"] == DBNull.Value ? 0 : Convert.ToInt32(row["SouvenirDesignNo"]);

            model.StampPrice = row["StampPrice"] == DBNull.Value ? 0m : Convert.ToDecimal(row["StampPrice"]);
            model.SouvenirPrice = row["SouvenirPrice"] == DBNull.Value ? 0m : Convert.ToDecimal(row["SouvenirPrice"]);
            model.FDCPrice = row["FDCPrice"] == DBNull.Value ? 0m : Convert.ToDecimal(row["FDCPrice"]);
            model.LeafletPrice = row["LeafletPrice"] == DBNull.Value ? 0m : Convert.ToDecimal(row["LeafletPrice"]);
            model.PostmarkPrice = row["PostmarkPrice"] == DBNull.Value ? 0m : Convert.ToDecimal(row["PostmarkPrice"]);

            model.StampQty = row["StampQty"] == DBNull.Value ? 0 : Convert.ToInt32(row["StampQty"]);
            model.SouvenirQty = row["SouvenirQty"] == DBNull.Value ? 0 : Convert.ToInt32(row["SouvenirQty"]);
            model.FDCQty = row["FDCQty"] == DBNull.Value ? 0 : Convert.ToInt32(row["FDCQty"]);
            model.StampFCQty = row["StampFCQty"] == DBNull.Value ? 0 : Convert.ToInt32(row["StampFCQty"]);
            model.LeafletQty = row["LeafletQty"] == DBNull.Value ? 0 : Convert.ToInt32(row["LeafletQty"]);
            model.PostmarkQty = row["PostMarkQty"] == DBNull.Value ? 0 : Convert.ToInt32(row["PostMarkQty"]);

            model.Remarks = row["CommRemarks"] == DBNull.Value ? string.Empty : Convert.ToString(row["CommRemarks"]);
            model.StampImagePath = row["StampImagePath"] == DBNull.Value ? null : Convert.ToString(row["StampImagePath"]);
            model.SouvenirImagePath = row["SouvenirImagePath"] == DBNull.Value ? null : Convert.ToString(row["SouvenirImagePath"]);
            model.HasStampImage = ResolveExistingUpload(model.StampImagePath) != null;
            model.HasSouvenirImage = ResolveExistingUpload(model.SouvenirImagePath) != null;
        }

        private static void ValidateRanges(
            decimal stampPrice, decimal souvenirPrice, decimal fdcPrice, decimal leafletPrice, decimal postmarkPrice,
            int stampDesignNo, int souvenirDesignNo,
            int stampFCQty, int stampQty, int souvenirQty, int fdcQty, int leafletQty, int postmarkQty,
            string? remarks, List<string> errors)
        {
            if (stampPrice < 0 || stampPrice > MaxPrice
                || souvenirPrice < 0 || souvenirPrice > MaxPrice
                || fdcPrice < 0 || fdcPrice > MaxPrice
                || leafletPrice < 0 || leafletPrice > MaxPrice
                || postmarkPrice < 0 || postmarkPrice > MaxPrice)
            {
                errors.Add($"Prices must be between 0 and {MaxPrice:0}.");
            }

            if (stampDesignNo < 0 || stampDesignNo > MaxDesignNo || souvenirDesignNo < 0 || souvenirDesignNo > MaxDesignNo)
                errors.Add($"Design numbers must be between 0 and {MaxDesignNo}.");

            if (stampFCQty < 0 || stampFCQty > MaxQty
                || stampQty < 0 || stampQty > MaxQty
                || souvenirQty < 0 || souvenirQty > MaxQty
                || fdcQty < 0 || fdcQty > MaxQty
                || leafletQty < 0 || leafletQty > MaxQty
                || postmarkQty < 0 || postmarkQty > MaxQty)
            {
                errors.Add($"Quantities must be between 0 and {MaxQty}.");
            }

            if ((remarks?.Length ?? 0) > MaxRemarksLength)
                errors.Add($"Remarks cannot exceed {MaxRemarksLength} characters.");
        }

        private void AddErrors(List<string> errors)
        {
            foreach (string error in errors)
                ModelState.AddModelError(string.Empty, error);
        }

        private PSCommSearchViewModel BuildSearchModel(string? q, DateOnly? from, DateOnly? to, bool searchByDate, bool searchRequested)
        {
            DateOnly today = DateOnly.FromDateTime(DateTime.Today);
            DateOnly fromDate = searchByDate && from.HasValue ? from.Value : new DateOnly(1947, 8, 14);
            DateOnly toDate = searchByDate && to.HasValue ? to.Value : today;
            string? query = string.IsNullOrWhiteSpace(q) ? null : q.Trim();

            bool hasSearched = searchRequested || !string.IsNullOrWhiteSpace(query);

            var model = new PSCommSearchViewModel
            {
                Q = query,
                SearchByDate = searchByDate,
                FromDate = fromDate,
                ToDate = toDate,
                HasSearched = hasSearched
            };

            if (hasSearched)
            {
                List<PSCommSearchRow> rows = _dal.SearchIssues(
                    query,
                    fromDate.ToDateTime(TimeOnly.MinValue),
                    toDate.ToDateTime(TimeOnly.MinValue));

                foreach (PSCommSearchRow row in rows)
                {
                    if (ResolveExistingUpload(row.StampImagePath) != null)
                        row.StampImageUrl = Url.Action("Image", "PSComm", new { issueId = row.IssueId, kind = "stamp" });
                }

                model.Rows = rows;
            }

            return model;
        }

        /// <summary>
        /// Resolves a stored image path to a physical file, restricted to the web uploads folder.
        /// Legacy absolute disk paths (C:\...) are not served.
        /// </summary>
        private string? ResolveExistingUpload(string? storedPath)
        {
            if (string.IsNullOrWhiteSpace(storedPath)) return null;

            string relative = storedPath.Replace('\\', '/').Trim().TrimStart('/');
            if (!relative.StartsWith(UploadVirtualRoot + "/", StringComparison.OrdinalIgnoreCase))
                return null;

            string webRoot = Path.GetFullPath(_env.WebRootPath);
            string uploadsRoot = Path.GetFullPath(Path.Combine(webRoot, UploadVirtualRoot));
            string fullPath = Path.GetFullPath(Path.Combine(webRoot, relative));

            if (!fullPath.StartsWith(uploadsRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return null;

            return System.IO.File.Exists(fullPath) ? fullPath : null;
        }

        private string? SaveImage(IFormFile file, string issueNoText, string kind, string? previousStoredPath, List<string> errors)
        {
            string ext = (Path.GetExtension(file.FileName) ?? string.Empty).ToLowerInvariant();
            if (ext != ".jpg" && ext != ".jpeg" && ext != ".png")
            {
                errors.Add($"{kind} image: only JPG and PNG files are allowed.");
                return null;
            }

            if (file.Length > MaxImageBytes)
            {
                errors.Add($"{kind} image: file size cannot exceed 5 MB.");
                return null;
            }

            string safeIssue = SanitizeFolderName(issueNoText);
            if (string.IsNullOrEmpty(safeIssue))
            {
                errors.Add("Issue number is not valid for image storage.");
                return null;
            }

            string relative = $"{UploadVirtualRoot}/issues/{safeIssue}/{kind}{ext}";
            string folder = Path.Combine(_env.WebRootPath, "uploads", "postalstamp", "issues", safeIssue);
            Directory.CreateDirectory(folder);
            string fullPath = Path.Combine(folder, kind + ext);

            try
            {
                using (FileStream stream = new FileStream(fullPath, FileMode.Create))
                    file.CopyTo(stream);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to save PS Comm image to {Path}", fullPath);
                errors.Add($"{kind} image could not be saved.");
                return null;
            }

            // Remove a previously uploaded file with a different extension (e.g. old stamp.png -> new stamp.jpg).
            string? oldFull = ResolveExistingUpload(previousStoredPath);
            if (oldFull != null && !oldFull.Equals(fullPath, StringComparison.OrdinalIgnoreCase))
            {
                try { System.IO.File.Delete(oldFull); } catch { /* non critical */ }
            }

            return relative;
        }

        private static string SanitizeFolderName(string value)
        {
            var chars = new List<char>(value.Length);
            foreach (char c in value)
                chars.Add(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
            return new string(chars.ToArray());
        }
    }
}
