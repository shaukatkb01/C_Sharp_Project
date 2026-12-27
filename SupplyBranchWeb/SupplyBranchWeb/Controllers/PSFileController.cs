using Microsoft.AspNetCore.Mvc;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Helpers;
using SupplyBranchWeb.Models;
using SupplyBranchWeb.Services;
using System.Data;

namespace SupplyBranchWeb.Controllers
{
    /// <summary>
    /// PS Branch > File Index. Converted from the WinForms forms:
    /// AddFileNo.cs (Add New File), FileCorrection.cs (Edit/Update), searchFile.cs (Search + register print).
    /// </summary>
    public sealed class PSFileController : BaseController
    {
        private const string ModuleCode = "POSTALSTAMP";
        private const int FileNoMaxLength = 150;   // nvarchar(300)
        private const int SubjectMaxLength = 255;  // nvarchar(510)
        private const int RemarkMaxLength = 255;   // nvarchar(510)

        private readonly PSFileDAL _dal;

        public PSFileController(PermissionService permissions, PSFileDAL dal)
            : base(permissions)
        {
            _dal = dal;
        }

        // ---------------------------------------------------------------------
        // Add New File (AddFileNo.cs)
        // ---------------------------------------------------------------------

        [HttpGet]
        public IActionResult Add(int? fileType)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            var model = new PSFileAddViewModel
            {
                FileTypes = _dal.GetFileTypes(),
                DateOfCreation = DateTime.Today
            };

            if (fileType.HasValue && _dal.FileTypeExists(fileType.Value))
            {
                model.FileType = fileType.Value;
                if (PostalStampLegacy.IsAutoNumberedType(fileType.Value))
                {
                    // WinForms: selecting FileType 1..4 auto-generates the file number and subject.
                    model.FileNo = _dal.GenerateNewFileNumber();
                    model.FileSubject = PostalStampLegacy.SubjectForType(fileType.Value);
                }
                else
                {
                    model.FileSubject = PostalStampLegacy.SubjectForType(fileType.Value);
                }
            }

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Add(PSFileAddViewModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            model.FileTypes = _dal.GetFileTypes();

            if (!model.FileType.HasValue || !_dal.FileTypeExists(model.FileType.Value))
            {
                ModelState.AddModelError(string.Empty, "Please select File Type.");
            }

            int fileType = model.FileType ?? 0;
            bool autoNumbered = PostalStampLegacy.IsAutoNumberedType(fileType);

            // Rule from AddFileNo: types 1..4 always get the generated "Ps.3-n/yyyy" number,
            // other types (General / Other) use the number typed by the user.
            if (autoNumbered)
                model.FileNo = _dal.GenerateNewFileNumber();

            model.FileNo = (model.FileNo ?? string.Empty).Trim();
            model.FileSubject = (model.FileSubject ?? string.Empty).Trim();
            model.Remark = (model.Remark ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(model.FileNo))
                ModelState.AddModelError(string.Empty, "Please select File Type and ensure File Number is generated.");

            if (string.IsNullOrWhiteSpace(model.FileSubject))
                ModelState.AddModelError(string.Empty, "File Subject is required.");

            if (model.FileNo.Length > FileNoMaxLength)
                ModelState.AddModelError(string.Empty, $"File Number cannot exceed {FileNoMaxLength} characters.");

            if (model.FileSubject.Length > SubjectMaxLength)
                ModelState.AddModelError(string.Empty, $"File Subject cannot exceed {SubjectMaxLength} characters.");

            if ((model.Remark?.Length ?? 0) > RemarkMaxLength)
                ModelState.AddModelError(string.Empty, $"Remark cannot exceed {RemarkMaxLength} characters.");

            if (model.DateOfCreation == default)
                model.DateOfCreation = DateTime.Today;

            if (!ModelState.IsValid)
            {
                if (autoNumbered)
                    model.FileNo = _dal.GenerateNewFileNumber();
                return View(model);
            }

            int statusValue = PostalStampLegacy.StatusForType(fileType);

            try
            {
                bool ok = _dal.InsertFile(fileType, model.FileNo, model.FileSubject, model.DateOfCreation, model.Remark, statusValue);
                if (!ok)
                {
                    TempData["Error"] = "File could not be added.";
                    return View(model);
                }

                TempData["Success"] = "File Added Successfully!";
                return RedirectToAction(nameof(Add));
            }
            catch (Exception)
            {
                TempData["Error"] = "General Error: the file could not be saved. Please check the entered values and try again.";
                if (autoNumbered) model.FileNo = _dal.GenerateNewFileNumber();
                return View(model);
            }
        }

        // ---------------------------------------------------------------------
        // Edit / Update File (FileCorrection.cs)
        // ---------------------------------------------------------------------

        [HttpGet]
        public IActionResult Correction(int? id)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            var model = new PSFileEditViewModel
            {
                Files = _dal.GetFileList(),
                FileTypes = _dal.GetFileTypes()
            };

            if (id.HasValue)
            {
                DataRow? row = _dal.GetFileById(id.Value);
                if (row == null)
                {
                    TempData["Error"] = "Please select a file first!";
                    return View(model);
                }

                int fileType = Convert.ToInt32(row["FileType"]);
                model.Id = Convert.ToInt32(row["Id"]);
                model.FileType = fileType;
                model.FileNo = Convert.ToString(row["FileNo"]) ?? string.Empty;
                model.FileSubject = Convert.ToString(row["FileSubject"]) ?? string.Empty;
                model.Remark = Convert.ToString(row["Remark"]) ?? string.Empty;
                model.DateOfCreation = row["DateOfCreation"] == DBNull.Value ? null : Convert.ToDateTime(row["DateOfCreation"]);
                model.IsRestricted = PostalStampLegacy.IsAutoNumberedType(fileType);
            }

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Correction(PSFileEditViewModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            model.Files = _dal.GetFileList();
            model.FileTypes = _dal.GetFileTypes();

            if (model.Id <= 0)
            {
                ModelState.AddModelError(string.Empty, "Please select a file first!");
                return View(model);
            }

            DataRow? existing = _dal.GetFileById(model.Id);
            if (existing == null)
            {
                ModelState.AddModelError(string.Empty, "Please select a file first!");
                return View(model);
            }

            int existingType = Convert.ToInt32(existing["FileType"]);
            string existingFileNo = Convert.ToString(existing["FileNo"]) ?? string.Empty;
            bool restricted = PostalStampLegacy.IsAutoNumberedType(existingType);

            model.IsRestricted = restricted;
            model.DateOfCreation = existing["DateOfCreation"] == DBNull.Value ? null : Convert.ToDateTime(existing["DateOfCreation"]);

            if (restricted)
            {
                // WinForms restriction: for auto-numbered file types the File Number and
                // File Type cannot be changed from this screen.
                model.FileNo = existingFileNo;
                model.FileType = existingType;
            }
            else
            {
                if (!model.FileType.HasValue || !_dal.FileTypeExists(model.FileType.Value))
                    ModelState.AddModelError(string.Empty, "Please select a valid File Type.");
            }

            model.FileNo = (model.FileNo ?? string.Empty).Trim();
            model.FileSubject = (model.FileSubject ?? string.Empty).Trim();
            model.Remark = (model.Remark ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(model.FileSubject))
                ModelState.AddModelError(string.Empty, "File Subject is required.");

            if (model.FileNo.Length > FileNoMaxLength)
                ModelState.AddModelError(string.Empty, $"File Number cannot exceed {FileNoMaxLength} characters.");

            if (model.FileSubject.Length > SubjectMaxLength)
                ModelState.AddModelError(string.Empty, $"File Subject cannot exceed {SubjectMaxLength} characters.");

            if ((model.Remark?.Length ?? 0) > RemarkMaxLength)
                ModelState.AddModelError(string.Empty, $"Remark cannot exceed {RemarkMaxLength} characters.");

            if (!ModelState.IsValid)
                return View(model);

            try
            {
                int fileTypeToSave = restricted ? existingType : model.FileType!.Value;
                string fileNoToSave = restricted ? existingFileNo : model.FileNo;

                bool ok = _dal.UpdateFile(model.Id, fileTypeToSave, fileNoToSave, model.FileSubject, model.Remark);
                if (ok)
                {
                    TempData["Success"] = "File Index data has been successfully updated!!";
                    return RedirectToAction(nameof(Correction));
                }

                TempData["Error"] = "File Index data could not be updated!.";
                return RedirectToAction(nameof(Correction), new { id = model.Id });
            }
            catch (Exception)
            {
                ModelState.AddModelError(string.Empty, "Error: the file could not be updated. Please check the entered values and try again.");
                return View(model);
            }
        }

        // ---------------------------------------------------------------------
        // Search File (searchFile.cs)
        // ---------------------------------------------------------------------

        [HttpGet]
        public IActionResult Search(string? q, int? status)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            return View(BuildSearchModel(q, status));
        }

        /// <summary>Print-friendly equivalent of the rptFileSearch / file register RDLC output.</summary>
        [HttpGet]
        public IActionResult Print(string? q, int? status)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            return View(BuildSearchModel(q, status));
        }

        private PSFileSearchViewModel BuildSearchModel(string? q, int? status)
        {
            int? statusFilter = status.HasValue && PostalStampLegacy.Statuses.Any(s => s.Id == status.Value)
                ? status
                : null;
            string? query = string.IsNullOrWhiteSpace(q) ? null : q.Trim();

            string heading;
            if (!string.IsNullOrWhiteSpace(query))
                heading = "Search Results for: " + query;
            else if (statusFilter.HasValue)
                heading = "File Register - Status: " + PostalStampLegacy.StatusName(statusFilter);
            else
                heading = "File Register - All Records";

            return new PSFileSearchViewModel
            {
                Query = query,
                Status = statusFilter,
                Results = _dal.SearchFiles(query, statusFilter),
                Heading = heading
            };
        }
    }
}
