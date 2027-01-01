namespace SupplyBranchWeb.Services.AI
{
    /// <summary>
    /// Stores the user's chosen AI provider in a small HTTP-only cookie that contains only the
    /// provider name ("Gemini" or "Groq"), never a key or any other secret. Values are validated
    /// against the server-side allowlist on every request.
    /// </summary>
    public sealed class AiProviderSelection
    {
        public const string CookieName = "sb_ai_provider";

        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly AiProviderRegistry _registry;

        public AiProviderSelection(IHttpContextAccessor httpContextAccessor, AiProviderRegistry registry)
        {
            _httpContextAccessor = httpContextAccessor;
            _registry = registry;
        }

        /// <summary>Selected provider name for the current browser, falling back to the server default.</summary>
        public string Resolve(HttpContext? context = null)
        {
            HttpContext? httpContext = context ?? _httpContextAccessor.HttpContext;
            string? cookieValue = null;

            if (httpContext != null && httpContext.Request.Cookies.TryGetValue(CookieName, out string? value))
                cookieValue = value;

            return _registry.ResolveName(cookieValue);
        }

        public string Set(HttpContext context, string providerName)
        {
            IAiProvider provider = _registry.Find(providerName)
                ?? throw new ArgumentException("Unknown AI provider.", nameof(providerName));

            context.Response.Cookies.Append(CookieName, provider.Name, new CookieOptions
            {
                HttpOnly = true,
                IsEssential = true,
                SameSite = SameSiteMode.Lax,
                Secure = context.Request.IsHttps,
                Expires = DateTimeOffset.UtcNow.AddDays(180),
                Path = "/"
            });

            return provider.Name;
        }
    }
}
