using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SupplyBranchWeb.Services.AI
{
    /// <summary>
    /// Normalises provider HTTP status codes, error bodies and retry hints into safe, user-facing
    /// categories/messages. Provider-supplied text is truncated and stripped of the API key before display.
    /// </summary>
    internal static class AiResponseParsing
    {
        private const int MaxProviderDetailLength = 240;

        private static readonly Regex RetryDelayRegex =
            new("\"retryDelay\"\\s*:\\s*\"(\\d+)(?:\\.\\d+)?s\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex WhitespaceRegex =
            new("\\s+", RegexOptions.CultureInvariant);

        public static string Category(AiErrorKind kind) => kind switch
        {
            AiErrorKind.None => "ok",
            AiErrorKind.NotConfigured => "not_configured",
            AiErrorKind.InvalidApiKey => "invalid_api_key",
            AiErrorKind.RateLimited => "rate_limited",
            AiErrorKind.Timeout => "timeout",
            AiErrorKind.Network => "network",
            AiErrorKind.ModelNotFound => "model_not_found",
            AiErrorKind.ProviderUnavailable => "provider_unavailable",
            AiErrorKind.InvalidResponse => "invalid_response",
            AiErrorKind.BadRequest => "bad_request",
            _ => "request_failed"
        };

        public static AiErrorKind MapStatus(int statusCode, string? providerDetail)
        {
            string detail = providerDetail ?? string.Empty;

            if (statusCode == 429)
                return AiErrorKind.RateLimited;

            if (statusCode == 401 || statusCode == 403)
                return AiErrorKind.InvalidApiKey;

            if (statusCode == 404)
                return AiErrorKind.ModelNotFound;

            if (statusCode >= 500)
                return AiErrorKind.ProviderUnavailable;

            if (statusCode == 400)
            {
                if (detail.Contains("api key", StringComparison.OrdinalIgnoreCase) ||
                    detail.Contains("api_key", StringComparison.OrdinalIgnoreCase) ||
                    detail.Contains("unauthenticated", StringComparison.OrdinalIgnoreCase) ||
                    detail.Contains("invalid key", StringComparison.OrdinalIgnoreCase))
                {
                    return AiErrorKind.InvalidApiKey;
                }

                return AiErrorKind.BadRequest;
            }

            return AiErrorKind.Unknown;
        }

        /// <summary>Pulls a short, safe error message out of a provider response body.</summary>
        public static string ExtractErrorMessage(string? body, string? apiKey)
        {
            if (string.IsNullOrWhiteSpace(body))
                return string.Empty;

            string text = body;
            try
            {
                using JsonDocument document = JsonDocument.Parse(body);
                JsonElement root = document.RootElement;

                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out JsonElement error))
                {
                    if (error.ValueKind == JsonValueKind.String)
                    {
                        text = error.GetString() ?? string.Empty;
                    }
                    else if (error.ValueKind == JsonValueKind.Object)
                    {
                        if (error.TryGetProperty("message", out JsonElement message) && message.ValueKind == JsonValueKind.String)
                            text = message.GetString() ?? string.Empty;
                        else if (error.TryGetProperty("detail", out JsonElement detail) && detail.ValueKind == JsonValueKind.String)
                            text = detail.GetString() ?? string.Empty;
                    }
                }
                else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("message", out JsonElement topMessage) && topMessage.ValueKind == JsonValueKind.String)
                {
                    text = topMessage.GetString() ?? string.Empty;
                }
                else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("detail", out JsonElement topDetail) && topDetail.ValueKind == JsonValueKind.String)
                {
                    text = topDetail.GetString() ?? string.Empty;
                }
            }
            catch (JsonException)
            {
                // Not JSON (e.g. an HTML error page). Fall back to a trimmed plain-text snippet.
            }

            return Sanitize(text, apiKey, MaxProviderDetailLength);
        }

        /// <summary>Gemini returns RetryInfo as "retryDelay": "34s" inside error details.</summary>
        public static int? ExtractRetryDelaySeconds(string? body)
        {
            if (string.IsNullOrWhiteSpace(body)) return null;

            Match match = RetryDelayRegex.Match(body);
            if (match.Success && int.TryParse(match.Groups[1].Value, out int seconds) && seconds >= 0)
                return seconds;

            return null;
        }

        /// <summary>Reads Retry-After (delta seconds or HTTP date) from response headers.</summary>
        public static int? FromRetryAfter(RetryConditionHeaderValue? header)
        {
            if (header == null) return null;

            if (header.Delta.HasValue)
                return (int)Math.Ceiling(Math.Max(0, header.Delta.Value.TotalSeconds));

            if (header.Date.HasValue)
                return (int)Math.Ceiling(Math.Max(0, (header.Date.Value - DateTimeOffset.UtcNow).TotalSeconds));

            return null;
        }

        private static string Sanitize(string? value, string? apiKey, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;

            string text = WhitespaceRegex.Replace(value, " ").Trim();

            if (!string.IsNullOrWhiteSpace(apiKey))
                text = text.Replace(apiKey, "***", StringComparison.Ordinal);

            // Drop any remaining control characters that could break logs/UI.
            char[] buffer = new char[text.Length];
            int length = 0;
            foreach (char ch in text)
            {
                if (!char.IsControl(ch))
                    buffer[length++] = ch;
            }

            text = new string(buffer, 0, length).Trim();
            if (text.Length > maxLength)
                text = text[..maxLength].TrimEnd() + "…";

            return text;
        }
    }
}
