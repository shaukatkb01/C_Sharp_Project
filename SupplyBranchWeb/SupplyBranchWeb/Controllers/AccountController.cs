using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Helpers;
using SupplyBranchWeb.Models;
using SupplyBranchWeb.Services;

namespace SupplyBranchWeb.Controllers
{
    public class AccountController : Controller
    {
        private const string RecentUsersCookie = "sb-recent-users";

        private readonly UserDAL _userDal;
        private readonly ICurrentUserService _currentUser;
        private readonly ILogger<AccountController> _logger;
        private readonly DatabaseBackupService _databaseBackup;

        public AccountController(UserDAL userDal, ICurrentUserService currentUser, ILogger<AccountController> logger, DatabaseBackupService databaseBackup)
        {
            _userDal = userDal;
            _currentUser = currentUser;
            _logger = logger;
            _databaseBackup = databaseBackup;
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult Login(string? returnUrl = null)
        {
            if (User?.Identity?.IsAuthenticated ?? false)
                return RedirectToAction("Index", "Home");

            ViewBag.RecentUsers = ReadRecentUsers();
            return View(new LoginViewModel { ReturnUrl = returnUrl });
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginViewModel model)
        {
            ViewBag.RecentUsers = ReadRecentUsers();

            if (!ModelState.IsValid)
                return View(model);

            try
            {
                User? user = _userDal.Login(model.UserName, model.Password);

                if (user == null)
                {
                    ModelState.AddModelError(string.Empty, "Invalid username or password, or the account is inactive.");
                    return View(model);
                }

                var claims = new List<Claim>
                {
                    new Claim(ClaimTypes.NameIdentifier, user.UserID.ToString()),
                    new Claim(ClaimTypes.Name, user.UserName ?? string.Empty),
                    new Claim("FullName", user.FullName ?? string.Empty)
                };

                var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
                await HttpContext.SignInAsync(
                    CookieAuthenticationDefaults.AuthenticationScheme,
                    new ClaimsPrincipal(identity),
                    new AuthenticationProperties { IsPersistent = false });

                RememberRecentUser(user.UserName ?? string.Empty);
                _logger.LogInformation("User {UserName} signed in.", user.UserName);

                if (!string.IsNullOrWhiteSpace(model.ReturnUrl) && Url.IsLocalUrl(model.ReturnUrl))
                    return Redirect(model.ReturnUrl);

                return RedirectToAction("Index", "Home");
            }
            catch (InvalidOperationException ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
                return View(model);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Login failed for {UserName}", model.UserName);
                ModelState.AddModelError(string.Empty, "Unable to sign in right now. Please try again.");
                return View(model);
            }
        }

        [HttpGet]
        public IActionResult Logout()
        {
            if (_databaseBackup.IsConfigured || !string.Equals(_currentUser.UserName, "admin", StringComparison.OrdinalIgnoreCase))
                return RedirectToAction("Index", "Home");

            ViewBag.BackupFolder = _databaseBackup.GetDefaultFolder();
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout(string? backupFolder)
        {
            if (!_databaseBackup.IsConfigured && !string.Equals(_currentUser.UserName, "admin", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning("User {UserName} logged out before an admin configured automatic database backups.", _currentUser.UserName);
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return RedirectToAction(nameof(Login));
            }

            try
            {
                if (!_databaseBackup.IsConfigured)
                {
                    if (!string.IsNullOrWhiteSpace(backupFolder))
                        _databaseBackup.SetFolder(backupFolder);

                    if (!_databaseBackup.IsConfigured)
                    {
                        ModelState.AddModelError(string.Empty, "Choose a backup folder to finish the one-time setup.");
                        ViewBag.BackupFolder = _databaseBackup.GetDefaultFolder();
                        return View("Logout");
                    }
                }

                string backupPath = _databaseBackup.CreateBackup("SupplyDB_Logout", overwriteExisting: true);
                _logger.LogInformation("Automatic logout backup created at {BackupPath} for user {UserName}", backupPath, _currentUser.UserName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Automatic logout backup failed for user {UserName}", _currentUser.UserName);
                ModelState.AddModelError(string.Empty, "Logout cancelled because the database backup could not be completed: " + ex.Message);
                ViewBag.BackupFolder = _databaseBackup.IsConfigured
                    ? _databaseBackup.GetConfiguredFolder()
                    : _databaseBackup.GetDefaultFolder();
                return View("Logout");
            }

            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction(nameof(Login));
        }

        [HttpGet]
        public IActionResult ChangePassword()
        {
            return View(new ChangePasswordViewModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult ChangePassword(ChangePasswordViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            bool changed = _userDal.ChangePassword(
                _currentUser.UserId,
                model.CurrentPassword,
                model.NewPassword);

            if (!changed)
            {
                ModelState.AddModelError(string.Empty, "The current password is incorrect.");
                return View(model);
            }

            TempData["Success"] = "Password changed successfully.";
            return RedirectToAction("Index", "Home");
        }

        private List<string> ReadRecentUsers()
        {
            string? raw = Request.Cookies[RecentUsersCookie];
            if (string.IsNullOrWhiteSpace(raw))
                return new List<string>();

            return raw.Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(name => name.Trim())
                .Where(name => name.Length > 0)
                .Take(6)
                .ToList();
        }

        private void RememberRecentUser(string userName)
        {
            if (string.IsNullOrWhiteSpace(userName))
                return;

            List<string> users = ReadRecentUsers();
            users.RemoveAll(name => string.Equals(name, userName, StringComparison.OrdinalIgnoreCase));
            users.Insert(0, userName);

            Response.Cookies.Append(
                RecentUsersCookie,
                string.Join("|", users.Take(6)),
                new CookieOptions
                {
                    HttpOnly = true,
                    SameSite = SameSiteMode.Lax,
                    Expires = DateTimeOffset.Now.AddDays(90)
                });
        }
    }
}
