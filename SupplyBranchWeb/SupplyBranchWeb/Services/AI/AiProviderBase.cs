using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace SupplyBranchWeb.Services.AI
{
    /// <summary>
    /// Shared plumbing for free-tier AI providers: API-key presence check, timeout, HTTP execution,
    /// error normalisation and the minimal connection test. Derived providers only build their
    /// request/endpoint and parse a successful response.
    /// </summary>
    public abstract class AiProviderBase : IAiProvider
    {
        private const string HttpClientName = "AI";
        private const string TestPrompt = "Reply with the single word OK.";
        private const int DefaultModelMaxLength = 128;
        private const int MaxOutputTokensCap = 8192;

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IOptionsMonitor<AiOptions> _options;
        private readonly ILogger _logger;

        protected AiProviderBase(IHttpClientFactory httpClientFactory, IOptionsMonitor<AiOptions> options, ILogger logger)
        {
            _httpClientFactory = httpClientFactory;
            _options = options;
            _logger = logger;
        }

        public abstract string Name { get; }

        public abstract string DisplayName { get; }

        public abstract string Role { get; }

        public abstract string FreeTierNote { get; }

        public abstract string KeySettingName { get; }

        public abstract bool SupportsAttachments { get; }

        protected abstract AiProviderOptions ProviderOptions { get; }

        protected abstract string DefaultModel { get; }

        protected abstract string DefaultBaseUrl { get; }

        /// <summary>Validated model name pattern; invalid configured values fall back to the safe default.</summary>
        protected virtual string ModelPattern => "^[A-Za-z0-9._-]+$";

        protected AiOptions CurrentOptions => _options.CurrentValue;

        protected string ApiKey => (ProviderOptions.ApiKey ?? string.Empty).Trim();

        public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);

        public string Model
        {
            get
            {
                string configured = (ProviderOptions.Model ?? string.Empty).Trim();
                if (configured.Length is > 0 and <= DefaultModelMaxLength && Regex.IsMatch(configured, ModelPattern))
                    return configured;

                return DefaultModel;
            }
        }

        /// <summary>
        /// Uses the configured base URL only when it is absolute HTTPS (or HTTP on loopback for local
        /// mock testing). Browser input never influences this value.
        /// </summary>
        protected string BaseUrl
        {
            get
            {
                string configured = (ProviderOptions.BaseUrl ?? string.Empty).Trim().TrimEnd('/');
                if (Uri.TryCreate(configured, UriKind.Absolute, out Uri? uri) &&
                    (uri.Scheme == Uri.UriSchemeHttps || (uri.IsLoopback && uri.Scheme == Uri.UriSchemeHttp)))
                {
                    return configured;
                }

                return DefaultBaseUrl;
            }
        }

        protected int TimeoutSeconds => Math.Clamp(CurrentOptions.RequestTimeoutSeconds, 5, 120);

        protected string NotConfiguredMessage =>
            $"The {DisplayName} API key is not configured on the server. Add the '{KeySettingName}' setting in Azure App Service → Environment variables → App settings (older portal: Configuration → Application settings; locally: dotnet user-secrets), then restart the app.";

        protected abstract string BuildEndpointUrl();

        protected abstract string BuildRequestBody(AiChatRequest request);

        protected abstract void ConfigureRequest(HttpRequestMessage httpRequest);

        protected abstract (string? Text, string? Problem) ParseSuccessBody(string body);

        public Task<AiChatResult> GenerateAsync(AiChatRequest request, CancellationToken cancellationToken = default) =>
            ExecuteAsync(request, cancellationToken);

        public async Task<AiConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken = default)
        {
            DateTimeOffset checkedAt = DateTimeOffset.Now;

            if (!IsConfigured)
            {
                return new AiConnectionTestResult
                {
                    Success = false,
                    Provider = Name,
                    DisplayName = DisplayName,
                    Model = Model,
                    Category = AiResponseParsing.Category(AiErrorKind.NotConfigured),
                    Message = NotConfiguredMessage,
                    LatencyMs = 0,
                    CheckedAt = checkedAt
                };
            }

            long started = Stopwatch.GetTimestamp();
            AiChatResult result = await GenerateAsync(new AiChatRequest
            {
                Messages = { new AiChatMessage { Role = "user", Content = TestPrompt } },
                MaxOutputTokens = 128
            }, cancellationToken);
            long elapsed = ElapsedMs(started);

            string? preview = null;
            if (result.Success && !string.IsNullOrWhiteSpace(result.Text))
            {
                string clean = Regex.Replace(result.Text.Trim(), "\\s+", " ");
                preview = clean.Length > 80 ? clean[..80].TrimEnd() + "…" : clean;
            }

            string message = result.Success
                ? $"Connection successful — {DisplayName} ({result.Model}) responded in {elapsed} ms."
                : result.ErrorMessage;

            return new AiConnectionTestResult
            {
                Success = result.Success,
                Provider = Name,
                DisplayName = DisplayName,
                Model = result.Model,
                Category = result.Success ? "ok" : AiResponseParsing.Category(result.ErrorKind),
                Message = message,
                StatusCode = result.StatusCode,
                LatencyMs = elapsed,
                RetryAfterSeconds = result.RetryAfterSeconds,
                CheckedAt = checkedAt,
                ReplyPreview = preview
            };
        }

        private async Task<AiChatResult> ExecuteAsync(AiChatRequest request, CancellationToken cancellationToken)
        {
            long started = Stopwatch.GetTimestamp();
            string model = Model;

            if (!IsConfigured)
                return AiChatResult.Fail(AiErrorKind.NotConfigured, NotConfiguredMessage, null, null, 0, Name, model);

            try
            {
                using HttpClient client = _httpClientFactory.CreateClient(HttpClientName);
                client.Timeout = System.Threading.Timeout.InfiniteTimeSpan;
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));

                using var httpRequest = new HttpRequestMessage(HttpMethod.Post, BuildEndpointUrl());
                httpRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                ConfigureRequest(httpRequest);
                httpRequest.Content = new StringContent(BuildRequestBody(request ?? new AiChatRequest()), Encoding.UTF8, "application/json");

                using HttpResponseMessage response = await client.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
                string body = await response.Content.ReadAsStringAsync(timeoutCts.Token);
                long elapsed = ElapsedMs(started);

                if (!response.IsSuccessStatusCode)
                {
                    int status = (int)response.StatusCode;
                    int? retryAfter = AiResponseParsing.FromRetryAfter(response.Headers.RetryAfter)
                                      ?? AiResponseParsing.ExtractRetryDelaySeconds(body);
                    string detail = AiResponseParsing.ExtractErrorMessage(body, ApiKey);
                    AiErrorKind kind = AiResponseParsing.MapStatus(status, detail);

                    _logger.LogWarning(
                        "AI provider {Provider} returned HTTP {Status} ({Kind}) in {ElapsedMs} ms.",
                        Name, status, kind, elapsed);

                    return AiChatResult.Fail(kind, BuildFailureMessage(kind, status, detail, retryAfter), status, retryAfter, elapsed, Name, model);
                }

                (string? text, string? problem) = ParseSuccessBody(body);
                if (problem != null)
                {
                    _logger.LogWarning("AI provider {Provider} returned an unexpected response: {Problem}", Name, problem);
                    return AiChatResult.Fail(
                        AiErrorKind.InvalidResponse,
                        BuildFailureMessage(AiErrorKind.InvalidResponse, (int)response.StatusCode, null, null),
                        (int)response.StatusCode,
                        null,
                        elapsed,
                        Name,
                        model);
                }

                return AiChatResult.Ok(text ?? string.Empty, elapsed, Name, model);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                long elapsed = ElapsedMs(started);
                _logger.LogWarning("AI provider {Provider} timed out after {Seconds}s.", Name, TimeoutSeconds);
                return AiChatResult.Fail(AiErrorKind.Timeout, BuildFailureMessage(AiErrorKind.Timeout, null, null, null), null, null, elapsed, Name, model);
            }
            catch (OperationCanceledException)
            {
                long elapsed = ElapsedMs(started);
                _logger.LogWarning("AI provider {Provider} request was cancelled by the caller.", Name);
                return AiChatResult.Fail(AiErrorKind.Timeout, "The AI request was cancelled before it completed.", null, null, elapsed, Name, model);
            }
            catch (HttpRequestException ex)
            {
                long elapsed = ElapsedMs(started);
                _logger.LogWarning("AI provider {Provider} network error: {Message}", Name, ex.Message);
                return AiChatResult.Fail(AiErrorKind.Network, BuildFailureMessage(AiErrorKind.Network, null, null, null), null, null, elapsed, Name, model);
            }
            catch (Exception ex)
            {
                long elapsed = ElapsedMs(started);
                _logger.LogWarning("AI provider {Provider} call failed: {Message}", Name, ex.Message);
                return AiChatResult.Fail(AiErrorKind.InvalidResponse, BuildFailureMessage(AiErrorKind.InvalidResponse, null, null, null), null, null, elapsed, Name, model);
            }
        }

        private string BuildFailureMessage(AiErrorKind kind, int? statusCode, string? detail, int? retryAfter)
        {
            string message = kind switch
            {
                AiErrorKind.NotConfigured => NotConfiguredMessage,
                AiErrorKind.InvalidApiKey =>
                    $"The API key was rejected by {DisplayName}. Check that the '{KeySettingName}' value is a valid, active {Name} API key, then try again.",
                AiErrorKind.RateLimited =>
                    $"The free-tier rate limit or quota for {DisplayName} looks exhausted. The AI request was stopped and was NOT sent to any paid service. Wait for the limit to reset or switch to the other free provider."
                    + (retryAfter is > 0 ? $" Suggested retry after about {retryAfter} seconds." : string.Empty),
                AiErrorKind.Timeout =>
                    $"{DisplayName} did not respond within {TimeoutSeconds} seconds, so the request was stopped. Free-tier models can be slow at peak times — please try again.",
                AiErrorKind.Network =>
                    $"Could not reach {DisplayName} from the server. Check the app's outbound internet connection and try again.",
                AiErrorKind.ModelNotFound =>
                    $"The configured model '{Model}' is not available for this API key. Update the model name in Azure App Service configuration (for example AI__{Name}__Model) and restart the app.",
                AiErrorKind.ProviderUnavailable =>
                    $"{DisplayName} is temporarily unavailable (HTTP {statusCode?.ToString() ?? "?"}). Please try again later.",
                AiErrorKind.BadRequest =>
                    $"{DisplayName} rejected the request (HTTP 400). Check the configured model name and API key.",
                AiErrorKind.InvalidResponse =>
                    $"{DisplayName} returned an unexpected response. The configured model may have changed or be unavailable; check the model setting and try again.",
                _ => $"{DisplayName} request failed{(statusCode.HasValue ? $" (HTTP {statusCode})" : string.Empty)}."
            };

            if (!string.IsNullOrWhiteSpace(detail) &&
                kind is AiErrorKind.RateLimited or AiErrorKind.BadRequest or AiErrorKind.InvalidApiKey or AiErrorKind.Unknown)
            {
                message += $" Provider detail: {detail}";
            }

            return message;
        }

        protected static int ClampMaxOutputTokens(int requested) => Math.Clamp(requested, 16, MaxOutputTokensCap);

        private static long ElapsedMs(long startedTimestamp) =>
            (long)Stopwatch.GetElapsedTime(startedTimestamp).TotalMilliseconds;
    }
}
