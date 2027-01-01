using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace SupplyBranchWeb.Services.AI
{
    /// <summary>
    /// Google Gemini Developer API (free tier) via the REST generateContent endpoint.
    /// The API key is sent in the x-goog-api-key header so it never appears in URLs or logs.
    /// </summary>
    public sealed class GeminiAiProvider : AiProviderBase
    {
        public const string DefaultModelId = "gemini-3.5-flash-lite";
        public const string DefaultApiBaseUrl = "https://generativelanguage.googleapis.com/v1beta";

        public GeminiAiProvider(IHttpClientFactory httpClientFactory, IOptionsMonitor<AiOptions> options, ILogger<GeminiAiProvider> logger)
            : base(httpClientFactory, options, logger)
        {
        }

        public override string Name => AiProviderNames.Gemini;

        public override string DisplayName => "Google Gemini";

        public override string Role => "Primary";

        // Phase 12: Gemini accepts images, audio and PDF documents as inline_data parts on the same free tier.
        public override bool SupportsAttachments => true;

        public override string FreeTierNote =>
            "Google AI Studio free tier. Free-tier prompts may be used by Google to improve its products — do not send passwords, API keys or other secrets.";

        public override string KeySettingName => "AI__Gemini__ApiKey";

        protected override AiProviderOptions ProviderOptions => CurrentOptions.Gemini;

        protected override string DefaultModel => DefaultModelId;

        protected override string DefaultBaseUrl => DefaultApiBaseUrl;

        protected override string BuildEndpointUrl() =>
            $"{BaseUrl}/models/{Uri.EscapeDataString(Model)}:generateContent";

        protected override void ConfigureRequest(HttpRequestMessage httpRequest)
        {
            httpRequest.Headers.TryAddWithoutValidation("x-goog-api-key", ApiKey);
        }

        protected override string BuildRequestBody(AiChatRequest request)
        {
            List<AiChatMessage> messages = request.Messages ?? new List<AiChatMessage>();
            List<AiChatAttachment> attachments = request.Attachments ?? new List<AiChatAttachment>();

            // Phase 12: attachments belong to the current (last) user turn only; history turns stay text-only.
            int lastUserIndex = -1;
            for (int i = 0; i < messages.Count; i++)
            {
                if (!string.Equals(messages[i].Role, "assistant", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(messages[i].Role, "model", StringComparison.OrdinalIgnoreCase))
                {
                    lastUserIndex = i;
                }
            }

            var contents = new List<object>();
            for (int i = 0; i < messages.Count; i++)
            {
                AiChatMessage message = messages[i];
                bool fromModel = string.Equals(message.Role, "assistant", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(message.Role, "model", StringComparison.OrdinalIgnoreCase);

                var parts = new List<object>();
                if (!fromModel && i == lastUserIndex && attachments.Count > 0)
                {
                    foreach (AiChatAttachment attachment in attachments)
                    {
                        if (attachment == null || attachment.Data.Length == 0 || string.IsNullOrWhiteSpace(attachment.MimeType))
                            continue;

                        parts.Add(new
                        {
                            inlineData = new
                            {
                                mimeType = attachment.MimeType,
                                data = Convert.ToBase64String(attachment.Data)
                            }
                        });
                    }
                }

                // Text comes after the media parts (Google's recommended order for image / audio understanding).
                parts.Add(new { text = message.Content ?? string.Empty });

                contents.Add(new
                {
                    role = fromModel ? "model" : "user",
                    parts
                });
            }

            var payload = new Dictionary<string, object?>
            {
                ["contents"] = contents
            };

            if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
            {
                payload["systemInstruction"] = new
                {
                    parts = new[] { new { text = request.SystemPrompt } }
                };
            }

            var generationConfig = new Dictionary<string, object?>
            {
                ["maxOutputTokens"] = ClampMaxOutputTokens(request.MaxOutputTokens)
            };

            if (request.Temperature.HasValue)
                generationConfig["temperature"] = Math.Clamp(request.Temperature.Value, 0d, 2d);

            payload["generationConfig"] = generationConfig;
            return JsonSerializer.Serialize(payload);
        }

        protected override (string? Text, string? Problem) ParseSuccessBody(string body)
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(body);
                JsonElement root = document.RootElement;

                if (root.TryGetProperty("promptFeedback", out JsonElement feedback) &&
                    feedback.ValueKind == JsonValueKind.Object &&
                    feedback.TryGetProperty("blockReason", out JsonElement blockReason) &&
                    blockReason.ValueKind == JsonValueKind.String)
                {
                    return (null, "Prompt was blocked by the provider (" + blockReason.GetString() + ").");
                }

                if (!root.TryGetProperty("candidates", out JsonElement candidates) ||
                    candidates.ValueKind != JsonValueKind.Array ||
                    candidates.GetArrayLength() == 0)
                {
                    return (null, "Response did not include any candidates.");
                }

                JsonElement first = candidates[0];
                if (first.ValueKind == JsonValueKind.Object &&
                    first.TryGetProperty("content", out JsonElement content) &&
                    content.ValueKind == JsonValueKind.Object &&
                    content.TryGetProperty("parts", out JsonElement parts) &&
                    parts.ValueKind == JsonValueKind.Array)
                {
                    var builder = new StringBuilder();
                    foreach (JsonElement part in parts.EnumerateArray())
                    {
                        if (part.ValueKind == JsonValueKind.Object &&
                            part.TryGetProperty("text", out JsonElement textElement) &&
                            textElement.ValueKind == JsonValueKind.String)
                        {
                            builder.Append(textElement.GetString());
                        }
                    }

                    return (builder.ToString(), null);
                }

                // HTTP 200 with a valid candidates array is a reachable/working model even when the
                // candidate carries only finish metadata (for example finishReason without text).
                return (string.Empty, null);
            }
            catch (JsonException)
            {
                return (null, "Response was not valid JSON.");
            }
        }
    }
}
