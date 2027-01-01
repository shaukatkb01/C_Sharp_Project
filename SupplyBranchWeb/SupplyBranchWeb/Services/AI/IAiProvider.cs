namespace SupplyBranchWeb.Services.AI
{
    /// <summary>
    /// Common provider interface for the zero-cost AI backends (Google Gemini Free Tier, Groq Free API).
    /// Business logic (database lookups, reports, confirmed data entry) is layered on top of this
    /// in later phases; providers only handle the external HTTP call and error normalisation.
    /// </summary>
    public interface IAiProvider
    {
        string Name { get; }

        string DisplayName { get; }

        /// <summary>"Primary" or "Alternative" — display hint only.</summary>
        string Role { get; }

        /// <summary>Short note about free-tier data/limits shown on the admin page.</summary>
        string FreeTierNote { get; }

        /// <summary>Name of the server-side setting that holds the API key (e.g. AI__Gemini__ApiKey).</summary>
        string KeySettingName { get; }

        /// <summary>Effective model ID (validated configured value or safe default).</summary>
        string Model { get; }

        /// <summary>True when a non-empty API key exists in server-side configuration. The key itself is never exposed.</summary>
        bool IsConfigured { get; }

        /// <summary>
        /// True when this provider can read image / audio attachments on the free tier (Phase 12).
        /// Text-only providers (Groq with the configured model) say false and the app never sends files to them.
        /// </summary>
        bool SupportsAttachments { get; }

        /// <summary>Sends a minimal prompt to verify key, model and network. Never throws for provider errors.</summary>
        Task<AiConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken = default);

        /// <summary>Generic text generation used by the assistant phases. Never throws for provider/network errors.</summary>
        Task<AiChatResult> GenerateAsync(AiChatRequest request, CancellationToken cancellationToken = default);
    }
}
