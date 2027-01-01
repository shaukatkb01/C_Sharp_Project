namespace SupplyBranchWeb.Services.AI
{
    /// <summary>
    /// Canonical provider names. Only these providers are ever accepted from configuration,
    /// cookies or form posts — the browser can never point the app at an arbitrary service or URL.
    /// </summary>
    public static class AiProviderNames
    {
        public const string Gemini = "Gemini";
        public const string Groq = "Groq";

        public static readonly string[] All = { Gemini, Groq };

        public static string? Normalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;

            string trimmed = value.Trim();
            foreach (string name in All)
            {
                if (string.Equals(name, trimmed, StringComparison.OrdinalIgnoreCase))
                    return name;
            }

            return null;
        }
    }

    /// <summary>
    /// Bound from the "AI" configuration section. No API keys are ever stored in appsettings.json:
    /// production keys come from Azure App Service Application settings / environment variables
    /// (AI__Gemini__ApiKey, AI__Groq__ApiKey) and local development uses dotnet user-secrets.
    /// </summary>
    public sealed class AiOptions
    {
        public const string SectionName = "AI";

        public string DefaultProvider { get; set; } = AiProviderNames.Gemini;

        public int RequestTimeoutSeconds { get; set; } = 60;

        public AiChatOptions Chat { get; set; } = new();

        public AiProviderOptions Gemini { get; set; } = new();

        public AiProviderOptions Groq { get; set; } = new();
    }

    /// <summary>
    /// Non-secret chat limits (bound from AI:Chat). They protect the free-tier quota from accidental
    /// over-use: input length, how much history is kept, and per-user messages per minute / per day.
    /// Values are clamped in code (see AiChatService / AiChatRateLimiter).
    /// </summary>
    public sealed class AiChatOptions
    {
        public int MaxInputCharacters { get; set; } = 4000;

        public int MaxHistoryMessages { get; set; } = 12;

        /// <summary>Total characters of history + current message sent to the provider (keeps prompts inside free-tier token limits).</summary>
        public int MaxPromptCharacters { get; set; } = 6000;

        public int MaxMessagesPerMinute { get; set; } = 10;

        public int MaxMessagesPerDay { get; set; } = 50;
    }

    public sealed class AiProviderOptions
    {
        /// <summary>Server-side secret. Leave empty in appsettings.json; supply via environment / user secrets.</summary>
        public string ApiKey { get; set; } = string.Empty;

        /// <summary>Model ID available on the provider's free tier. Must match the provider's allowed pattern.</summary>
        public string Model { get; set; } = string.Empty;

        /// <summary>Provider REST API base URL. Defaults are the official free-tier endpoints.</summary>
        public string BaseUrl { get; set; } = string.Empty;
    }
}
