using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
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

        public AccountController(UserDAL userDal, ICurrentUserService currentUser, ILogger<AccountController> logger)
        {
            _userDal = userDal;
            _currentUser = currentUser;
            _logger = logger;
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
            catch (SqlException ex) when (ex.Number == 40615)
            {
                _logger.LogError(ex, "Azure SQL firewall blocked a login database request.");
                ModelState.AddModelError(
                    string.Empty,
                    "Database access is blocked by the Azure SQL firewall. Add this computer's current public IP to the firewall rules for supplybranch-sql-pk01, then wait up to five minutes and try again.");
                return View(model);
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
            return RedirectToAction("Index", "Home");
        }

        [HttpPost]
        [ActionName(nameof(Logout))]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> LogoutPost()
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            _logger.LogInformation("User {UserName} signed out.", _currentUser.UserName);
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
