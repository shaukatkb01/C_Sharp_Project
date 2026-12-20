using Microsoft.AspNetCore.Mvc;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    public class UserManagementController : BaseController
    {
        private readonly UserDAL _userDal;
        private readonly ModuleDAL _moduleDal;
        private readonly ICurrentUserService _currentUser;

        public UserManagementController(
            PermissionService permissions,
            UserDAL userDal,
            ModuleDAL moduleDal,
            ICurrentUserService currentUser) : base(permissions)
        {
            _userDal = userDal;
            _moduleDal = moduleDal;
            _currentUser = currentUser;
        }

        private bool IsAdminUser => Permissions.IsAdmin;

        public IActionResult Index(int? userId)
        {
            if (!Can("Master") || !IsAdminUser) return AccessDenied();

            ViewBag.Users = _userDal.GetAllUsers(_currentUser.UserId);
            ViewBag.Modules = _moduleDal.GetActiveModules();

            int selected = userId ?? 0;
            ViewBag.SelectedUserId = selected;

            if (selected > 0)
            {
                ViewBag.SelectedUser = _userDal.GetUserByID(selected);
                ViewBag.AllowedModuleIds = _moduleDal.GetUserModuleIDs(selected);
            }

            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult AddUser(string fullName, string userName, string password, string confirmPassword,
            string? email, string? authorityId)
        {
            if (!Can("Master") || !IsAdminUser) return AccessDenied();

            if (string.IsNullOrWhiteSpace(fullName) || string.IsNullOrWhiteSpace(userName))
            {
                TempData["Error"] = "Full name and username are required.";
                return RedirectToAction(nameof(Index));
            }

            if (string.IsNullOrWhiteSpace(password) || password != confirmPassword)
            {
                TempData["Error"] = "Password is required and must match the confirmation.";
                return RedirectToAction(nameof(Index));
            }

            if (_userDal.UserNameExists(userName))
            {
                TempData["Error"] = $"Username '{userName.Trim()}' is already taken.";
                return RedirectToAction(nameof(Index));
            }

            bool ok = _userDal.AddUser(fullName, userName, password, email ?? string.Empty, authorityId ?? string.Empty);

            TempData[ok ? "Success" : "Error"] = ok
                ? "User added successfully."
                : "Could not add the user.";

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult UpdateUser(int userId, string fullName, string userName, string? email, string? authorityId)
        {
            if (!Can("Master") || !IsAdminUser) return AccessDenied();

            if (userId <= 0 || string.IsNullOrWhiteSpace(fullName) || string.IsNullOrWhiteSpace(userName))
            {
                TempData["Error"] = "Full name and username are required.";
                return RedirectToAction(nameof(Index), new { userId });
            }

            if (_userDal.UserNameExistsForOtherUser(userName, userId))
            {
                TempData["Error"] = $"Username '{userName.Trim()}' is already taken.";
                return RedirectToAction(nameof(Index), new { userId });
            }

            try
            {
                _userDal.UpdateUser(userId, fullName, userName, email ?? string.Empty, authorityId ?? string.Empty);
                TempData["Success"] = "User updated.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
            }

            return RedirectToAction(nameof(Index), new { userId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult ToggleStatus(int userId, bool isActive)
        {
            if (!Can("Master") || !IsAdminUser) return AccessDenied();

            bool ok = _userDal.ToggleUserStatus(userId, isActive);

            TempData[ok ? "Success" : "Error"] = ok
                ? (isActive ? "User enabled." : "User disabled.")
                : "Could not change the user status.";

            return RedirectToAction(nameof(Index), new { userId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SavePermissions(int userId, int[]? moduleIds)
        {
            if (!Can("Master") || !IsAdminUser) return AccessDenied();

            if (userId <= 0)
            {
                TempData["Error"] = "Select a user first.";
                return RedirectToAction(nameof(Index));
            }

            _moduleDal.SaveUserModulePermissions(userId, moduleIds ?? Array.Empty<int>());

            TempData["Success"] = "Module permissions saved.";
            return RedirectToAction(nameof(Index), new { userId });
        }
    }
}
