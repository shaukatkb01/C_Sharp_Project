namespace SupplyBranchWeb.Services.AI
{
    public enum AiErrorKind
    {
        None,
        NotConfigured,
        InvalidApiKey,
        RateLimited,
        Timeout,
        Network,
        ModelNotFound,
        ProviderUnavailable,
        InvalidResponse,
        BadRequest,
        Unknown
    }

    public sealed class AiChatMessage
    {
        /// <summary>"user" or "assistant" (a "system" role inside Messages is treated as user by Gemini).</summary>
        public string Role { get; set; } = "user";

        public string Content { get; set; } = string.Empty;

        /// <summary>
        /// Optional read-only tool provenance for stored assistant replies (Phase 4). Shown as the
        /// "Source:" line under the reply; never copied into provider request messages.
        /// </summary>
        public AiChatSource? Source { get; set; }
    }

    public sealed class AiChatRequest
    {
        public string? SystemPrompt { get; set; }

        public List<AiChatMessage> Messages { get; set; } = new();

        public int MaxOutputTokens { get; set; } = 1024;

        public double? Temperature { get; set; }

        /// <summary>
        /// Phase 12: image / audio attachments for the last user message. Only providers that report
        /// <see cref="IAiProvider.SupportsAttachments"/> receive them (Gemini inline_data).
        /// </summary>
        public List<AiChatAttachment> Attachments { get; set; } = new();
    }

    public sealed class AiChatResult
    {
        public bool Success { get; init; }

        public string Text { get; init; } = string.Empty;

        public AiErrorKind ErrorKind { get; init; } = AiErrorKind.None;

        public string ErrorMessage { get; init; } = string.Empty;

        public int? StatusCode { get; init; }

        public int? RetryAfterSeconds { get; init; }

        public long LatencyMs { get; init; }

        public string Provider { get; init; } = string.Empty;

        public string Model { get; init; } = string.Empty;

        public static AiChatResult Ok(string text, long latencyMs, string provider, string model) => new()
        {
            Success = true,
            Text = text ?? string.Empty,
            ErrorKind = AiErrorKind.None,
            StatusCode = 200,
            LatencyMs = latencyMs,
            Provider = provider,
            Model = model
        };

        public static AiChatResult Fail(
            AiErrorKind kind,
            string message,
            int? statusCode,
            int? retryAfterSeconds,
            long latencyMs,
            string provider,
            string model) => new()
        {
            Success = false,
            ErrorKind = kind,
            ErrorMessage = message ?? string.Empty,
            StatusCode = statusCode,
            RetryAfterSeconds = retryAfterSeconds,
            LatencyMs = latencyMs,
            Provider = provider,
            Model = model
        };
    }

    /// <summary>Non-secret diagnostics for one provider connection test. Never contains an API key.</summary>
    public sealed class AiConnectionTestResult
    {
        public bool Success { get; init; }

        public string Provider { get; init; } = string.Empty;

        public string DisplayName { get; init; } = string.Empty;

        public string Model { get; init; } = string.Empty;

        /// <summary>Machine-readable category: ok, not_configured, invalid_api_key, rate_limited, timeout, network, model_not_found, provider_unavailable, invalid_response, bad_request, request_failed.</summary>
        public string Category { get; init; } = "request_failed";

        public string Message { get; init; } = string.Empty;

        public int? StatusCode { get; init; }

        public long LatencyMs { get; init; }

        public int? RetryAfterSeconds { get; init; }

        public DateTimeOffset CheckedAt { get; init; }

        public string? ReplyPreview { get; init; }
    }
}
