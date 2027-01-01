using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SupplyBranchWeb.Models;
using SupplyBranchWeb.Services;
using SupplyBranchWeb.Services.AI;

namespace SupplyBranchWeb.Controllers
{
    /// <summary>
    /// Admin-only AI provider settings (Phase 2): free-tier provider selection (Gemini primary,
    /// Groq alternative) and per-provider connection tests. API keys remain server-side only and
    /// are never rendered, returned or logged. No paid provider or paid fallback exists.
    /// </summary>
    public sealed class AIController : BaseController
    {
        private readonly AiProviderRegistry _registry;
        private readonly AiProviderSelection _selection;
        private readonly IOptions<AiOptions> _options;
        private readonly ILogger<AIController> _logger;

        public AIController(
            PermissionService permissions,
            AiProviderRegistry registry,
            AiProviderSelection selection,
            IOptions<AiOptions> options,
            ILogger<AIController> logger)
            : base(permissions)
        {
            _registry = registry;
            _selection = selection;
            _options = options;
            _logger = logger;
        }

        // Same admin rule as Administration pages (SystemStatus/UserManagement/PSAdmin).
        private bool CanAccess => Permissions.IsAdmin;

        [HttpGet]
        public IActionResult Index()
        {
            if (!CanAccess) return AccessDenied();

            string selected = _selection.Resolve();
            var model = new AiSettingsViewModel
            {
                DefaultProvider = _registry.DefaultProviderName,
                SelectedProvider = selected,
                TimeoutSeconds = Math.Clamp(_options.Value.RequestTimeoutSeconds, 5, 120),
                Providers = _registry.All
                    .Select(provider => new AiProviderViewModel
                    {
                        Name = provider.Name,
                        DisplayName = provider.DisplayName,
                        Role = provider.Role,
                        Model = provider.Model,
                        FreeTierNote = provider.FreeTierNote,
                        KeySettingName = provider.KeySettingName,
                        KeyConfigured = provider.IsConfigured,
                        IsSelected = string.Equals(provider.Name, selected, StringComparison.OrdinalIgnoreCase)
                    })
                    .ToList()
            };

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SelectProvider(string? provider)
        {
            if (!CanAccess) return AccessDenied();

            IAiProvider? selected = _registry.Find(provider);
            if (selected == null)
            {
                TempData["Warning"] = "Please choose a valid AI provider (Gemini or Groq).";
                return RedirectToAction(nameof(Index));
            }

            _selection.Set(HttpContext, selected.Name);
            TempData["Success"] = $"{selected.DisplayName} selected as the AI provider for this browser.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> TestConnection(string? provider, CancellationToken cancellationToken)
        {
            if (!CanAccess)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    success = false,
                    category = "forbidden",
                    message = "Only the admin user can test AI provider connections."
                });
            }

            IAiProvider? selected = _registry.Find(provider);
            if (selected == null)
            {
                return BadRequest(new
                {
                    success = false,
                    category = "invalid_provider",
                    message = "Please choose a valid AI provider (Gemini or Groq)."
                });
            }

            try
            {
                AiConnectionTestResult result = await selected.TestConnectionAsync(cancellationToken);

                _logger.LogInformation(
                    "AI connection test by {User} for {Provider}: success={Success}, category={Category}, status={Status}, latencyMs={LatencyMs}.",
                    User.Identity?.Name, selected.Name, result.Success, result.Category, result.StatusCode, result.LatencyMs);

                return Json(new
                {
                    success = result.Success,
                    provider = result.Provider,
                    displayName = result.DisplayName,
                    model = result.Model,
                    category = result.Category,
                    message = result.Message,
                    statusCode = result.StatusCode,
                    latencyMs = result.LatencyMs,
                    retryAfterSeconds = result.RetryAfterSeconds,
                    checkedAt = result.CheckedAt,
                    replyPreview = result.ReplyPreview
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during AI connection test for {Provider}.", selected.Name);
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    success = false,
                    category = "request_failed",
                    message = "Unexpected error during the connection test. Please check the server logs and try again."
                });
            }
        }
    }
}
