using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace SupplyBranchWeb.Services.AI
{
    /// <summary>
    /// GroqCloud free plan via its OpenAI-compatible chat completions endpoint.
    /// Only free-plan models (for example openai/gpt-oss-120b) should be configured; no paid
    /// fallback or retry is attempted here.
    /// </summary>
    public sealed class GroqAiProvider : AiProviderBase
    {
        public const string DefaultModelId = "openai/gpt-oss-120b";
        public const string DefaultApiBaseUrl = "https://api.groq.com/openai/v1";

        public GroqAiProvider(IHttpClientFactory httpClientFactory, IOptionsMonitor<AiOptions> options, ILogger<GroqAiProvider> logger)
            : base(httpClientFactory, options, logger)
        {
        }

        public override string Name => AiProviderNames.Groq;

        public override string DisplayName => "Groq";

        public override string Role => "Alternative";

        // Phase 12: the configured free-plan Groq model is text-only, so attachments are never sent here.
        // AiChatService refuses attachment turns for this provider before any HTTP call is made.
        public override bool SupportsAttachments => false;

        public override string FreeTierNote =>
            "GroqCloud free plan (rate-limited per model; free limits and model names can change). Only free-plan models are used — the app never upgrades to a paid tier.";

        public override string KeySettingName => "AI__Groq__ApiKey";

        protected override AiProviderOptions ProviderOptions => CurrentOptions.Groq;

        protected override string DefaultModel => DefaultModelId;

        protected override string DefaultBaseUrl => DefaultApiBaseUrl;

        protected override string ModelPattern => @"^[A-Za-z0-9._/-]+$";

        protected override string BuildEndpointUrl() => $"{BaseUrl}/chat/completions";

        protected override void ConfigureRequest(HttpRequestMessage httpRequest)
        {
            httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);
        }

        protected override string BuildRequestBody(AiChatRequest request)
        {
            var messages = new List<object>();

            if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
                messages.Add(new { role = "system", content = request.SystemPrompt });

            foreach (AiChatMessage message in request.Messages ?? new List<AiChatMessage>())
            {
                string role;
                if (string.Equals(message.Role, "assistant", StringComparison.OrdinalIgnoreCase))
                    role = "assistant";
                else if (string.Equals(message.Role, "system", StringComparison.OrdinalIgnoreCase))
                    role = "system";
                else
                    role = "user";

                messages.Add(new { role, content = message.Content ?? string.Empty });
            }

            var payload = new Dictionary<string, object?>
            {
                ["model"] = Model,
                ["messages"] = messages,
                ["max_completion_tokens"] = ClampMaxOutputTokens(request.MaxOutputTokens)
            };

            if (request.Temperature.HasValue)
                payload["temperature"] = Math.Clamp(request.Temperature.Value, 0d, 2d);

            return JsonSerializer.Serialize(payload);
        }

        protected override (string? Text, string? Problem) ParseSuccessBody(string body)
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(body);
                JsonElement root = document.RootElement;

                if (!root.TryGetProperty("choices", out JsonElement choices) ||
                    choices.ValueKind != JsonValueKind.Array ||
                    choices.GetArrayLength() == 0)
                {
                    return (null, "Response did not include any choices.");
                }

                JsonElement first = choices[0];
                if (first.ValueKind != JsonValueKind.Object ||
                    !first.TryGetProperty("message", out JsonElement message) ||
                    message.ValueKind != JsonValueKind.Object)
                {
                    return (string.Empty, null);
                }

                if (!message.TryGetProperty("content", out JsonElement content))
                    return (string.Empty, null);

                if (content.ValueKind == JsonValueKind.String)
                    return (content.GetString() ?? string.Empty, null);

                if (content.ValueKind == JsonValueKind.Array)
                {
                    var builder = new StringBuilder();
                    foreach (JsonElement part in content.EnumerateArray())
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

                return (string.Empty, null);
            }
            catch (JsonException)
            {
                return (null, "Response was not valid JSON.");
            }
        }
    }
}
