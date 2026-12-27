using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Models;
using SupplyBranchWeb.Services;
using System.Data;

namespace SupplyBranchWeb.Controllers
{
    /// <summary>
    /// PS Branch > Address Book. Converted from the WinForms forms:
    /// Address.cs (Add / Edit Address), DispatchType.cs (Dispatch Type), Signature.cs (Signature Authority).
    /// Spec: Docs/ps-branch/05-address-admin-items.md sections 1-3.
    /// </summary>
    public sealed class PSAddressController : BaseController
    {
        private const string ModuleCode = "POSTALSTAMP";
        private const int MaxAddressNameLength = 500;      // PhilitelicBuearu.Name nvarchar(500)
        private const int MaxAddressCityLength = 255;      // PhilitelicBuearu.City nvarchar(255)
        private const int MaxDispatchTypeLength = 50;      // DispatchType.DispatchType nvarchar(50)
        private const int MaxDispatchRemarksLength = 500;  // DispatchType.Remarks nvarchar(500)
        private const int MaxSignatureFieldLength = 100;   // SignatureAuthority nchar(100)

        private readonly PSAddressDAL _dal;
        private readonly ILogger<PSAddressController> _logger;

        public PSAddressController(PermissionService permissions, PSAddressDAL dal, ILogger<PSAddressController> logger)
            : base(permissions)
        {
            _dal = dal;
            _logger = logger;
        }

        // =================================================================
        // 1. Address Book - Add / Edit Address (Address.cs)
        // =================================================================

        [HttpGet]
        public IActionResult Index(int? editId)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            var page = new PSAddressPageViewModel();
            try
            {
                page.Addresses = LoadAddresses();
                page.BpsOptions = LoadBpsOptions();

                if (editId.HasValue && editId.Value > 0)
                {
                    DataRow? row = _dal.GetAddress(editId.Value);
                    if (row == null)
                    {
                        TempData["Warning"] = "The selected address no longer exists.";
                    }
                    else
                    {
                        page.Form = new PSAddressFormModel
                        {
                            Id = Convert.ToInt32(row["Id"]),
                            Name = StringValue(row, "Name"),
                            City = row["City"] == DBNull.Value ? null : StringValue(row, "City"),
                            Address = StringValue(row, "Address"),
                            Bps = row["BPS"] == DBNull.Value ? (byte?)null : Convert.ToByte(row["BPS"])
                        };
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unable to load address book.");
                TempData["Error"] = "Address list could not be loaded. Please try again.";
            }

            return View(page);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SaveAddress(PSAddressFormModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            string name = (model.Name ?? string.Empty).Trim();
            string city = (model.City ?? string.Empty).Trim();
            string address = (model.Address ?? string.Empty).Trim();

            // Legacy Add rule (both modes in the web form): every field is required.
            if (name.Length == 0 || city.Length == 0 || address.Length == 0 || !model.Bps.HasValue)
                ModelState.AddModelError(string.Empty, "Please Fill all the fields");

            if (name.Length > MaxAddressNameLength)
                ModelState.AddModelError(nameof(model.Name), $"Name must be {MaxAddressNameLength} characters or fewer.");
            if (city.Length > MaxAddressCityLength)
                ModelState.AddModelError(nameof(model.City), $"City must be {MaxAddressCityLength} characters or fewer.");

            if (model.Bps.HasValue)
            {
                try
                {
                    if (!_dal.BpsExists(model.Bps.Value))
                        ModelState.AddModelError(nameof(model.Bps), "Please select a valid BPS.");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Unable to validate BPS {Bps}.", model.Bps);
                    ModelState.AddModelError(string.Empty, "Address could not be saved. Please try again.");
                }
            }

            model.Name = name;
            model.City = city;
            model.Address = address;

            if (!ModelState.IsValid) return RenderIndex(model);

            try
            {
                if (model.Id <= 0)
                {
                    _dal.InsertAddress(name, address, city, model.Bps!.Value);
                    TempData["Success"] = "Address Added Successfully!";
                    return RedirectToAction(nameof(Index));
                }

                int rows = _dal.UpdateAddress(model.Id, name, address, city, model.Bps!.Value);
                if (rows == 0)
                {
                    TempData["Warning"] = "The selected address no longer exists.";
                    return RedirectToAction(nameof(Index));
                }

                TempData["Success"] = "Address Updated Successfully!";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unable to save address (Id {Id}).", model.Id);
                ModelState.AddModelError(string.Empty, "Address could not be saved. Please try again.");
                return RenderIndex(model);
            }
        }

        // =================================================================
        // 2. Dispatch Type (DispatchType.cs)
        // =================================================================

        [HttpGet]
        public IActionResult DispatchType(int? editId)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            var page = new PSDispatchTypePageViewModel();
            try
            {
                page.Items = LoadDispatchTypes();

                if (editId.HasValue && editId.Value > 0)
                {
                    if (editId.Value > 255)
                    {
                        TempData["Warning"] = "The selected dispatch type no longer exists.";
                    }
                    else
                    {
                        DataRow? row = _dal.GetDispatchType((byte)editId.Value);
                        if (row == null)
                        {
                            TempData["Warning"] = "The selected dispatch type no longer exists.";
                        }
                        else
                        {
                            page.Form = new PSDispatchTypeFormModel
                            {
                                Id = Convert.ToByte(row["ID"]),
                                DispatchType = StringValue(row, "DispatchType").Trim(),
                                Remarks = row["Remarks"] == DBNull.Value ? null : StringValue(row, "Remarks").Trim()
                            };
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unable to load dispatch types.");
                TempData["Error"] = "Dispatch types could not be loaded. Please try again.";
            }

            return View(page);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SaveDispatchType(PSDispatchTypeFormModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            string dispatchType = (model.DispatchType ?? string.Empty).Trim();
            string? remarks = string.IsNullOrWhiteSpace(model.Remarks) ? null : model.Remarks.Trim();

            if (dispatchType.Length == 0)
                ModelState.AddModelError(nameof(model.DispatchType), "Please enter a dispatch type.");
            else if (dispatchType.Length > MaxDispatchTypeLength)
                ModelState.AddModelError(nameof(model.DispatchType), $"Dispatch type must be {MaxDispatchTypeLength} characters or fewer.");

            if (remarks != null && remarks.Length > MaxDispatchRemarksLength)
                ModelState.AddModelError(nameof(model.Remarks), $"Remarks must be {MaxDispatchRemarksLength} characters or fewer.");

            model.DispatchType = dispatchType;
            model.Remarks = remarks;

            if (!ModelState.IsValid) return RenderDispatchType(model);

            try
            {
                if (model.Id == 0)
                {
                    _dal.InsertDispatchType(dispatchType, remarks);
                    TempData["Success"] = "Dispatch type added successfully!";
                    return RedirectToAction(nameof(DispatchType));
                }

                int rows = _dal.UpdateDispatchType(model.Id, dispatchType, remarks);
                if (rows == 0)
                {
                    TempData["Warning"] = "The dispatch type was not found (it may have already been deleted).";
                    return RedirectToAction(nameof(DispatchType));
                }

                TempData["Success"] = "Dispatch type updated successfully!";
                return RedirectToAction(nameof(DispatchType));
            }
            catch (SqlException ex) when (ex.Number == 51000)
            {
                _logger.LogWarning(ex, "DispatchType ID range is full.");
                ModelState.AddModelError(string.Empty, "The Dispatch Type ID range is full (maximum 255).");
                return RenderDispatchType(model);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unable to save dispatch type (Id {Id}).", model.Id);
                ModelState.AddModelError(string.Empty, "Dispatch type could not be saved. Please try again.");
                return RenderDispatchType(model);
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult DeleteDispatchType(byte id)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            if (id == 0)
            {
                TempData["Warning"] = "Please select a dispatch type to delete.";
                return RedirectToAction(nameof(DispatchType));
            }

            try
            {
                int rows = _dal.DeleteDispatchType(id);
                if (rows > 0)
                    TempData["Success"] = "Dispatch type deleted successfully!";
                else
                    TempData["Warning"] = "The dispatch type was not found (it may have already been deleted).";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unable to delete dispatch type {Id}.", id);
                TempData["Error"] = "Dispatch type could not be deleted. Please try again.";
            }

            return RedirectToAction(nameof(DispatchType));
        }

        // =================================================================
        // 3. Signature Authority (Signature.cs)
        // =================================================================

        [HttpGet]
        public IActionResult Signature(int? editId)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            var page = new PSSignaturePageViewModel();
            try
            {
                page.Items = LoadSignatures();

                if (editId.HasValue && editId.Value > 0)
                {
                    if (editId.Value > 255)
                    {
                        TempData["Warning"] = "The selected signature authority no longer exists.";
                    }
                    else
                    {
                        DataRow? row = _dal.GetSignatureAuthority((byte)editId.Value);
                        if (row == null)
                        {
                            TempData["Warning"] = "The selected signature authority no longer exists.";
                        }
                        else
                        {
                            page.Form = new PSSignatureFormModel
                            {
                                Id = Convert.ToByte(row["Id"]),
                                Designation = StringValue(row, "SignatureAuthority").Trim(),
                                Name = StringValue(row, "Name").Trim(),
                                Remark = StringValue(row, "Remark").Trim()
                            };
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unable to load signature authorities.");
                TempData["Error"] = "Signature authorities could not be loaded. Please try again.";
            }

            return View(page);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SaveSignature(PSSignatureFormModel model)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            string designation = (model.Designation ?? string.Empty).Trim();
            string? name = string.IsNullOrWhiteSpace(model.Name) ? null : model.Name.Trim();
            string? remark = string.IsNullOrWhiteSpace(model.Remark) ? null : model.Remark.Trim();

            // New web validation (legacy saved blank values although the column is NOT NULL).
            if (designation.Length == 0)
                ModelState.AddModelError(nameof(model.Designation), "Authority is required.");
            else if (designation.Length > MaxSignatureFieldLength)
                ModelState.AddModelError(nameof(model.Designation), $"Authority must be {MaxSignatureFieldLength} characters or fewer.");

            if (name != null && name.Length > MaxSignatureFieldLength)
                ModelState.AddModelError(nameof(model.Name), $"Name must be {MaxSignatureFieldLength} characters or fewer.");
            if (remark != null && remark.Length > MaxSignatureFieldLength)
                ModelState.AddModelError(nameof(model.Remark), $"Remark must be {MaxSignatureFieldLength} characters or fewer.");

            model.Designation = designation;
            model.Name = name;
            model.Remark = remark;

            if (!ModelState.IsValid) return RenderSignature(model);

            bool isUpdate = model.Id.HasValue && model.Id.Value > 0;

            try
            {
                if (!isUpdate)
                {
                    _dal.InsertSignatureAuthority(designation, name, remark);
                    TempData["Success"] = "Added Successfully!";
                    return RedirectToAction(nameof(Signature));
                }

                int rows = _dal.UpdateSignatureAuthority(model.Id!.Value, designation, name, remark);
                if (rows > 1)
                {
                    _logger.LogWarning(
                        "SignatureAuthority update for Id {Id} affected {Rows} rows (duplicate legacy rows present).",
                        model.Id.Value, rows);
                }
                if (rows == 0)
                {
                    TempData["Warning"] = "The selected signature authority no longer exists.";
                    return RedirectToAction(nameof(Signature));
                }

                TempData["Success"] = "Updated Successfully!";
                return RedirectToAction(nameof(Signature));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unable to save signature authority (Id {Id}).", model.Id);
                ModelState.AddModelError(string.Empty, "Signature authority could not be saved. Please try again.");
                return RenderSignature(model);
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult DeleteSignature(byte id)
        {
            if (!Can(ModuleCode)) return AccessDenied();

            if (id == 0)
            {
                TempData["Warning"] = "Please select a signature authority to delete.";
                return RedirectToAction(nameof(Signature));
            }

            try
            {
                int rows = _dal.DeleteSignatureAuthority(id);
                if (rows > 1)
                {
                    _logger.LogWarning(
                        "SignatureAuthority delete for Id {Id} affected {Rows} rows (duplicate legacy rows present).",
                        id, rows);
                }

                if (rows > 0)
                    TempData["Success"] = "Deleted Successfully!";
                else
                    TempData["Warning"] = "The selected signature authority no longer exists.";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unable to delete signature authority {Id}.", id);
                TempData["Error"] = "Signature authority could not be deleted. Please try again.";
            }

            return RedirectToAction(nameof(Signature));
        }

        // =================================================================
        // Helpers
        // =================================================================

        private ViewResult RenderIndex(PSAddressFormModel form)
        {
            var page = new PSAddressPageViewModel { Form = form };
            try
            {
                page.Addresses = LoadAddresses();
                page.BpsOptions = LoadBpsOptions();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unable to reload address book lists.");
                ModelState.AddModelError(string.Empty, "Address list could not be loaded. Please try again.");
            }
            return View(nameof(Index), page);
        }

        private ViewResult RenderDispatchType(PSDispatchTypeFormModel form)
        {
            var page = new PSDispatchTypePageViewModel { Form = form };
            try
            {
                page.Items = LoadDispatchTypes();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unable to reload dispatch types.");
                ModelState.AddModelError(string.Empty, "Dispatch types could not be loaded. Please try again.");
            }
            return View(nameof(DispatchType), page);
        }

        private ViewResult RenderSignature(PSSignatureFormModel form)
        {
            var page = new PSSignaturePageViewModel { Form = form };
            try
            {
                page.Items = LoadSignatures();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unable to reload signature authorities.");
                ModelState.AddModelError(string.Empty, "Signature authorities could not be loaded. Please try again.");
            }
            return View(nameof(Signature), page);
        }

        private List<PSAddressRowViewModel> LoadAddresses()
        {
            var list = new List<PSAddressRowViewModel>();
            DataTable dt = _dal.GetAddresses();
            foreach (DataRow r in dt.Rows)
            {
                list.Add(new PSAddressRowViewModel
                {
                    Id = Convert.ToInt32(r["Id"]),
                    Name = StringValue(r, "Name"),
                    City = r["City"] == DBNull.Value ? null : StringValue(r, "City"),
                    Address = StringValue(r, "Address"),
                    Bps = Convert.ToByte(r["BPS"]),
                    BpsValue = r["BPSValue"] == DBNull.Value ? (byte?)null : Convert.ToByte(r["BPSValue"])
                });
            }
            return list;
        }

        private List<PSBpsOptionViewModel> LoadBpsOptions()
        {
            var list = new List<PSBpsOptionViewModel>();
            DataTable dt = _dal.GetBpsOptions();
            foreach (DataRow r in dt.Rows)
            {
                list.Add(new PSBpsOptionViewModel
                {
                    BpsId = Convert.ToByte(r["BPSID"]),
                    Bps = Convert.ToByte(r["BPS"])
                });
            }
            return list;
        }

        private List<PSDispatchTypeRowViewModel> LoadDispatchTypes()
        {
            var list = new List<PSDispatchTypeRowViewModel>();
            DataTable dt = _dal.GetDispatchTypes();
            foreach (DataRow r in dt.Rows)
            {
                list.Add(new PSDispatchTypeRowViewModel
                {
                    Id = Convert.ToByte(r["ID"]),
                    DispatchType = StringValue(r, "DispatchType").Trim(),
                    Remarks = r["Remarks"] == DBNull.Value ? null : StringValue(r, "Remarks").Trim()
                });
            }
            return list;
        }

        private List<PSSignatureRowViewModel> LoadSignatures()
        {
            var list = new List<PSSignatureRowViewModel>();
            DataTable dt = _dal.GetSignatureAuthorities();
            foreach (DataRow r in dt.Rows)
            {
                list.Add(new PSSignatureRowViewModel
                {
                    Id = Convert.ToByte(r["Id"]),
                    Designation = StringValue(r, "SignatureAuthority").Trim(),
                    Name = NullIfBlank(StringValue(r, "Name")),
                    Remark = NullIfBlank(StringValue(r, "Remark"))
                });
            }
            return list;
        }

        private static string StringValue(DataRow row, string column)
        {
            if (!row.Table.Columns.Contains(column)) return string.Empty;
            return row[column] == DBNull.Value ? string.Empty : Convert.ToString(row[column]) ?? string.Empty;
        }

        private static string? NullIfBlank(string value)
        {
            string trimmed = value.Trim();
            return trimmed.Length == 0 ? null : trimmed;
        }
    }
}
