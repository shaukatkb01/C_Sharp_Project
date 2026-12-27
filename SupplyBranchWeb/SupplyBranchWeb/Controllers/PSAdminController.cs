using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Models;
using SupplyBranchWeb.Services;
using System.Data;

namespace SupplyBranchWeb.Controllers
{
    /// <summary>
    /// PS Branch > Administration. Converted from the WinForms forms:
    /// UserRoles.cs (Allow User / roles bookkeeping) and Registor.cs (Register User).
    /// Both routes are admin-only and reuse the web authentication / user model:
    ///  - legacy Roles/UserRoles are kept for parity only and do NOT grant web access;
    ///  - real access is granted per user in UserManagement (UserModuleAccess);
    ///  - new users are created through UserDAL.AddUser (PBKDF2 hash, IsActive = 1), never plaintext.
    /// Spec: Docs/ps-branch/05-address-admin-items.md section 4.
    /// </summary>
    public sealed class PSAdminController : BaseController
    {
        private const string ModuleCode = "POSTALSTAMP";
        private const int MaxUserFieldLength = 50; // UsersInfo character columns are nvarchar(50)

        private readonly PSAdminDAL _dal;
        private readonly UserDAL _userDal;
        private readonly ILogger<PSAdminController> _logger;

        public PSAdminController(PermissionService permissions, PSAdminDAL dal, UserDAL userDal, ILogger<PSAdminController> logger)
            : base(permissions)
        {
            _dal = dal;
            _userDal = userDal;
            _logger = logger;
        }

        private bool CanAccess => Can(ModuleCode) && Permissions.IsAdmin;

        // =================================================================
        // 4.2 Allow User (UserRoles.cs)
        // =================================================================

        [HttpGet]
        public IActionResult UserRoles(int? userId)
        {
            if (!CanAccess) return AccessDenied();

            var page = new PSUserRolesPageViewModel
            {
                SelectedUserId = userId.HasValue && userId.Value > 0 ? userId : null
            };

            try
            {
                page.Users = LoadUsers();
                page.Roles = LoadRoles();
                page.Assignments = LoadAssignments();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unable to load legacy user roles.");
                TempData["Error"] = "User roles could not be loaded. Please try again.";
            }

            return View(page);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult AssignRole(int userId, int roleId)
        {
            if (!CanAccess) return AccessDenied();

            if (userId <= 0 || roleId <= 0)
            {
                // Legacy message kept verbatim (typo included) for parity with UserRoles.cs.
                TempData["Warning"] = "Please Selecte User and Assigned a role first";
                return RedirectToAction(nameof(UserRoles), new { userId = userId > 0 ? userId : (int?)null });
            }

            try
            {
                if (!_dal.UserExists(userId) || !_dal.RoleExists(roleId))
                {
                    TempData["Warning"] = "Please select a valid user and role.";
                    return RedirectToAction(nameof(UserRoles), new { userId });
                }

                if (_dal.RoleAssigned(userId, roleId))
                {
                    TempData["Warning"] = "Perhaps this role has already been assigned!";
                    return RedirectToAction(nameof(UserRoles), new { userId });
                }

                _dal.AssignRole(userId, roleId);
                TempData["Success"] = "Role Assigned Successfully!";
            }
            catch (SqlException ex) when (ex.Number == 2627 || ex.Number == 2601)
            {
                TempData["Warning"] = "Perhaps this role has already been assigned!";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unable to assign legacy role {RoleId} to user {UserId}.", roleId, userId);
                TempData["Error"] = "Role could not be assigned. Please try again.";
            }

            return RedirectToAction(nameof(UserRoles), new { userId });
        }

        /// <summary>
        /// Per-role removal (recommended web variant in spec 4.2.8): the legacy screen deleted all
        /// non-Admin roles of the selected user in one unconfirmed click. The Admin role (RoleID = 1)
        /// can never be removed here, matching the legacy "AND RoleID != 1" rule.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult RemoveRole(int userId, int roleId)
        {
            if (!CanAccess) return AccessDenied();

            if (userId <= 0)
            {
                TempData["Warning"] = "Please Select User first";
                return RedirectToAction(nameof(UserRoles));
            }

            if (roleId <= 0)
            {
                TempData["Warning"] = "Please select a valid user and role.";
                return RedirectToAction(nameof(UserRoles), new { userId });
            }

            if (roleId == 1)
            {
                TempData["Warning"] = "The Admin role cannot be removed from this screen.";
                return RedirectToAction(nameof(UserRoles), new { userId });
            }

            try
            {
                int rows = _dal.RemoveRole(userId, roleId);
                if (rows > 0)
                    TempData["Success"] = "Role removed successfully!";
                else
                    TempData["Warning"] = "No role was removed (User might be Admin).";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unable to remove legacy role {RoleId} from user {UserId}.", roleId, userId);
                TempData["Error"] = "Role could not be removed. Please try again.";
            }

            return RedirectToAction(nameof(UserRoles), new { userId });
        }

        // =================================================================
        // 4.3 Register User (Registor.cs)
        // =================================================================

        [HttpGet]
        public IActionResult Register()
        {
            if (!CanAccess) return AccessDenied();

            var model = new PSRegisterViewModel { Roles = SafeLoadRoles() };
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Register(PSRegisterViewModel model)
        {
            if (!CanAccess) return AccessDenied();

            string fullName = (model.FullName ?? string.Empty).Trim();
            string userName = (model.UserName ?? string.Empty).Trim();
            string email = (model.Email ?? string.Empty).Trim();
            string password = model.Password ?? string.Empty;
            string confirmPassword = model.ConfirmPassword ?? string.Empty;

            model.FullName = fullName;
            model.UserName = userName;
            model.Email = email;

            // Validation order follows the spec (section 7.2).
            if (!model.AcceptTerms)
                ModelState.AddModelError(nameof(model.AcceptTerms), "You must accept the Terms of Service to register.");

            if (fullName.Length == 0 || userName.Length == 0 || email.Length == 0 || string.IsNullOrWhiteSpace(password))
                ModelState.AddModelError(string.Empty, "All fields are required. Please complete the form.");

            if (fullName.Length > MaxUserFieldLength)
                ModelState.AddModelError(nameof(model.FullName), $"Full Name must be {MaxUserFieldLength} characters or fewer.");
            if (userName.Length > MaxUserFieldLength)
                ModelState.AddModelError(nameof(model.UserName), $"User Name must be {MaxUserFieldLength} characters or fewer.");
            if (email.Length > MaxUserFieldLength)
                ModelState.AddModelError(nameof(model.Email), $"Email must be {MaxUserFieldLength} characters or fewer.");

            if (email.Length > 0 && !email.Contains('@'))
                ModelState.AddModelError(nameof(model.Email), "Email adress must have '@'!");

            if (string.IsNullOrWhiteSpace(confirmPassword) || !string.Equals(password, confirmPassword, StringComparison.Ordinal))
                ModelState.AddModelError(nameof(model.ConfirmPassword), "Password is required and must match the confirmation.");

            bool duplicateUserName = false;
            if (userName.Length > 0 && userName.Length <= MaxUserFieldLength)
            {
                try
                {
                    duplicateUserName = _userDal.UserNameExists(userName);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Unable to check whether username {UserName} exists.", userName);
                    ModelState.AddModelError(string.Empty, "The user could not be registered. Please try again.");
                }
            }
            if (duplicateUserName)
                ModelState.AddModelError(nameof(model.UserName), "This username is already registered.\nPlease choose a different username.");

            if (model.LegacyRoleId.HasValue && model.LegacyRoleId.Value > 0)
            {
                try
                {
                    if (!_dal.RoleExists(model.LegacyRoleId.Value))
                        ModelState.AddModelError(nameof(model.LegacyRoleId), "Please select a valid legacy role.");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Unable to validate legacy role {RoleId}.", model.LegacyRoleId);
                    ModelState.AddModelError(string.Empty, "The user could not be registered. Please try again.");
                }
            }

            if (!ModelState.IsValid)
                return RenderRegisterInvalid(model);

            try
            {
                // Always create the web login through UserDAL (hashed password, IsActive = 1).
                bool created = _userDal.AddUser(fullName, userName, password, email, string.Empty);
                if (!created)
                {
                    _logger.LogWarning("UserDAL.AddUser returned false for user {UserName}.", userName);
                    ModelState.AddModelError(string.Empty, "The user could not be registered. Please try again.");
                    return RenderRegisterInvalid(model);
                }
            }
            catch (SqlException ex) when (ex.Number == 2627 || ex.Number == 2601)
            {
                // UQ_UserName race: another request registered the same username between check and insert.
                ModelState.AddModelError(nameof(model.UserName), "This username is already registered.\nPlease choose a different username.");
                return RenderRegisterInvalid(model);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unable to register user {UserName}.", userName);
                ModelState.AddModelError(string.Empty, "The user could not be registered. Please try again.");
                return RenderRegisterInvalid(model);
            }

            TempData["Success"] = "Registration was successful.\nYou can now log in.";

            // Optional legacy role bookkeeping (does not grant web module access).
            if (model.LegacyRoleId.HasValue && model.LegacyRoleId.Value > 0)
            {
                try
                {
                    int? newUserId = _dal.GetUserIdByUserName(userName);
                    if (newUserId.HasValue && newUserId.Value > 0)
                        _dal.AssignRole(newUserId.Value, model.LegacyRoleId.Value);

                    if (!newUserId.HasValue || newUserId.Value <= 0)
                        TempData["Warning"] = "User registered, but the legacy role could not be assigned. Assign it on the User Roles page.";
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "User {UserName} registered but legacy role {RoleId} could not be assigned.",
                        userName, model.LegacyRoleId.Value);
                    TempData["Warning"] = "User registered, but the legacy role could not be assigned. Assign it on the User Roles page.";
                }
            }

            return RedirectToAction(nameof(Register));
        }

        // =================================================================
        // Helpers
        // =================================================================

        private ViewResult RenderRegisterInvalid(PSRegisterViewModel model)
        {
            // Never re-populate password fields after a failed post.
            model.Password = string.Empty;
            model.ConfirmPassword = string.Empty;
            model.Roles = SafeLoadRoles();
            return View(nameof(Register), model);
        }

        private List<PSRoleOptionViewModel> SafeLoadRoles()
        {
            try
            {
                return LoadRoles();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unable to load legacy roles.");
                return new List<PSRoleOptionViewModel>();
            }
        }

        private List<PSUserOptionViewModel> LoadUsers()
        {
            var list = new List<PSUserOptionViewModel>();
            DataTable dt = _dal.GetUsersForRoles();
            foreach (DataRow r in dt.Rows)
            {
                list.Add(new PSUserOptionViewModel
                {
                    UserId = Convert.ToInt32(r["UserID"]),
                    FullName = Convert.ToString(r["FullName"]) ?? string.Empty,
                    UserName = Convert.ToString(r["UserName"]) ?? string.Empty
                });
            }
            return list;
        }

        private List<PSRoleOptionViewModel> LoadRoles()
        {
            var list = new List<PSRoleOptionViewModel>();
            DataTable dt = _dal.GetRoles();
            foreach (DataRow r in dt.Rows)
            {
                list.Add(new PSRoleOptionViewModel
                {
                    RoleId = Convert.ToInt32(r["RoleID"]),
                    RoleName = Convert.ToString(r["RoleName"]) ?? string.Empty
                });
            }
            return list;
        }

        private List<PSUserRoleRowViewModel> LoadAssignments()
        {
            var list = new List<PSUserRoleRowViewModel>();
            DataTable dt = _dal.GetUserRoles();
            foreach (DataRow r in dt.Rows)
            {
                list.Add(new PSUserRoleRowViewModel
                {
                    UserId = Convert.ToInt32(r["UserID"]),
                    FullName = Convert.ToString(r["FullName"]) ?? string.Empty,
                    UserName = Convert.ToString(r["UserName"]) ?? string.Empty,
                    RoleId = Convert.ToInt32(r["RoleID"]),
                    RoleName = Convert.ToString(r["RoleName"]) ?? string.Empty,
                    AssignedAt = r["AssignedAt"] == DBNull.Value ? (DateTime?)null : Convert.ToDateTime(r["AssignedAt"])
                });
            }
            return list;
        }
    }
}
