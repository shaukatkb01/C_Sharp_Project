using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SupplyBranchWeb.DataAccess;

namespace SupplyBranchWeb.Services.AI
{
    /// <summary>
    /// Phase 8: generic confirmation-gated action framework for the remaining Supply Branch data changes
    /// (indent correction, stock in, stock adjustment, PS file add/update, PS commemorative issue add).
    /// One request = one provider extraction call (JSON fields only, never chosen by the model) ->
    /// deterministic validation with the same rules as the matching screen -> one pending action in the
    /// server-side session (30 minutes, bound to the user name) shown on the action draft card -> explicit
    /// Confirm click -> fresh re-validation -> the existing DAL method runs. Nothing is written before
    /// Confirm; Clear chat, Cancel or expiry discards the pending action. Approve / issue / delete are NOT
    /// supported: the assistant never approves, issues or changes any supply/indent/invoice status.
    /// Audit lines ("AI action audit: ...") never contain message text, remarks or API keys.
    /// </summary>
    public sealed partial class AiActionService
    {
        public const string SessionKey = "sb_ai_pending_action";

        public const string TypeIndentUpdate = "indent_update";
        public const string TypeStockIn = "stock_in";
        public const string TypeStockAdjustment = "stock_adjustment";
        public const string TypePsFileAdd = "ps_file_add";
        public const string TypePsFileUpdate = "ps_file_update";
        public const string TypePsCommAdd = "ps_comm_add";

        private const int MaxDraftAgeMinutes = 30;
        private const int ExtractionMaxOutputTokens = 700;

        private static readonly RegexOptions RegexFlags =
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        // Approve / issue requests are NEVER handled by the assistant (they stay manual on normal screens).
        private static readonly Regex ApproveRegex = new(
            @"\b(approve|approves|approved|approving|approval|manzoor|manzoori)\b",
            RegexFlags);

        private static readonly Regex IssueVerbRegex = new(
            @"\bissue\s+(kar|karo|kardo|kro|karein|karna|do|dein|de|dijiye|this|that|the|it|supply|supplies|indent|indents|invoice|invoices|draft|drafts|all|pending)\b|\b(supply|supplies|indent|indents|invoice|invoices|draft|drafts)\b.{0,25}\bissue\b|\bissue\s+(supply|supplies|indent|indents|invoice|invoices|draft|drafts)\b",
            RegexFlags);

        private static readonly Regex HowToRegex = new(
            @"\b(kaise|kesay|kese|how\s+to|how\s+do|how\s+can|how\s+does|explain|explanation|difference|differences|define|definition|meaning|matlab|versus|vs|what\s+is|what\s+are|kya\s+hai|kya\s+hain|tarika|tareeqa|method|steps|process)\b",
            RegexFlags);

        private static readonly Regex IndentKeywordRegex = new(@"\bindents?\b|\u0627\u0646\u0688\u06CC\u0646\u0679", RegexFlags);

        private static readonly Regex IndentStrongUpdateRegex = new(
            @"\b(update|edit|correct|correction|modify|change|tabdeel|badlo|badal|badal\s*do|sudhaar|theek\s*kar|theek\s*karo|replace|remove)\b",
            RegexFlags);

        private static readonly Regex IndentReferenceRegex = new(
            @"\bindent\s*(?:no\.?|number|#|id)\b|\b(?:is|this|that|us|existing|purana|pichla|previous)\s+indent\b|\bindent\s*(?:ko|mein|me|ki|ka)\b",
            RegexFlags);

        private static readonly Regex IndentItemChangeRegex = new(
            @"\b(items?\s+(?:add|remove|change|badal|update|replace)|add\s+(?:an?\s+)?item|remove\s+(?:an?\s+)?item|denomination\s+(?:add|change|remove))\b",
            RegexFlags);

        private static readonly Regex IndentAddVerbRegex = new(@"\b(add|daal|daal\s*do|barha|include)\b", RegexFlags);

        private static readonly Regex IndentCreateRegex = new(
            @"\b(naya|nayi|naye|new|create|banayein|banayen|banao|bana\s*do)\b",
            RegexFlags);

        private static readonly Regex StockKeywordRegex = new(@"\bstock\b|\u0633\u0679\u0627\u06A9", RegexFlags);

        private static readonly Regex StockAdjustRegex = new(
            @"\b(adjust|adjustment)\b.{0,30}\bstock\b|\bstock\b.{0,30}\b(adjust|adjustment|kam|less|minus|deduct|deduction|reduce|decrease|ghata|ghatana|nikal|nikalo|remove|wapas)\b",
            RegexFlags);

        private static readonly Regex StockInRegex = new(
            @"\bstock\s*(?:in|add|entry|enter|receive|received|jama|plus)\b|\bstock\b.{0,30}\b(?:add|enter|jama|daal|daal\s*do|barhao|barha\s*do|increase|plus)\b|\b(?:add|enter|jama|daal|daal\s*do|barhao|increase)\b.{0,25}\bstock\b",
            RegexFlags);

        private static readonly Regex IssueWordRegex = new(@"\bissue\b", RegexFlags);

        private static readonly Regex CommIssueContextRegex = new(
            @"\b(comm\s*issue|comm\s+stamp|commemorative|souvenir|ps\s+issue|postal\s*stamp|stamp\s+issue|issue\s+no\.?|date\s+of\s+issue|stamp\s+price|fdc|leaflet|postmark)\b",
            RegexFlags);

        private static readonly Regex AddVerbRegex = new(
            @"\b(add|create|save|enter|new|naya|nayi|naye|banayein|banayen|banao|bana\s*do|entry|darj|likh\s*do|record)\b",
            RegexFlags);

        private static readonly Regex PsFileStrongRegex = new(
            @"\b(ps\s*files?|file\s*index|file\s*type|file\s*subject|postal\s*stamp\s*branch\s*files?)\b",
            RegexFlags);

        private static readonly Regex FileWordRegex = new(@"\bfiles?\b", RegexFlags);

        private static readonly Regex PsFileContextRegex = new(
            @"\b(ps\s*files?|ps\s+branch|postal\s*stamp|stamp\s*branch|commemorative\s*files?|souvenir\s*files?|file\s*index|file\s*type|file\s*subject)\b|\bps\b.{0,25}\bfiles?\b",
            RegexFlags);

        private static readonly Regex PsFileUpdateVerbRegex = new(
            @"\b(update|edit|correct|correction|modify|change|tabdeel|badlo|badal|badal\s*do|sudhaar|theek\s*kar|theek\s*karo)\b",
            RegexFlags);

        private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly string[] DateFormats =
        {
            "yyyy-MM-dd", "yyyy/M/d", "yyyy/MM/dd", "d-M-yyyy", "dd-MM-yyyy", "d/M/yyyy", "dd/MM/yyyy",
            "d MMM yyyy", "dd MMM yyyy", "d MMMM yyyy", "dd MMMM yyyy", "MMM d, yyyy", "MMMM d, yyyy"
        };

        private readonly PermissionService _permissions;
        private readonly ICurrentUserService _currentUser;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly IndentDAL _indentDal;
        private readonly OfficeDAL _officeDal;
        private readonly StockDAL _stockDal;
        private readonly PSFileDAL _fileDal;
        private readonly PSCommDAL _commDal;
        private readonly AiDataToolService _tools;
        private readonly ILogger<AiActionService> _logger;

        public AiActionService(
            PermissionService permissions,
            ICurrentUserService currentUser,
            IHttpContextAccessor httpContextAccessor,
            IndentDAL indentDal,
            OfficeDAL officeDal,
            StockDAL stockDal,
            PSFileDAL fileDal,
            PSCommDAL commDal,
            AiDataToolService tools,
            ILogger<AiActionService> logger)
        {
            _permissions = permissions;
            _currentUser = currentUser;
            _httpContextAccessor = httpContextAccessor;
            _indentDal = indentDal;
            _officeDal = officeDal;
            _stockDal = stockDal;
            _fileDal = fileDal;
            _commDal = commDal;
            _tools = tools;
            _logger = logger;
        }

        /// <summary>
        /// Deterministic router: returns the Phase 8 action type for the message, or null when the message
        /// is not a supported confirmed action (lookups, drafts of Phases 5/6, plain chat, how-to questions
        /// and ANY approve/issue request always return null).
        /// </summary>
        public static string? DetectActionType(string? message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return null;

            string lower = message.Trim().ToLowerInvariant();

            if (ApproveRegex.IsMatch(lower) || IssueVerbRegex.IsMatch(lower) || HowToRegex.IsMatch(lower))
                return null;

            bool psFileStrong = PsFileStrongRegex.IsMatch(lower);

            // 1) Postal Stamp Branch: new commemorative issue (PS Comm Add screen port).
            if (IssueWordRegex.IsMatch(lower) && CommIssueContextRegex.IsMatch(lower) &&
                AddVerbRegex.IsMatch(lower) && !psFileStrong)
                return TypePsCommAdd;

            // 2) Postal Stamp Branch: File Index update / add.
            if (PsFileContextRegex.IsMatch(lower) && FileWordRegex.IsMatch(lower))
            {
                if (PsFileUpdateVerbRegex.IsMatch(lower))
                    return TypePsFileUpdate;
                if (AddVerbRegex.IsMatch(lower))
                    return TypePsFileAdd;
            }

            // 3) Stock adjustment / stock in.
            if (StockKeywordRegex.IsMatch(lower))
            {
                if (StockAdjustRegex.IsMatch(lower))
                    return TypeStockAdjustment;
                if (StockInRegex.IsMatch(lower))
                    return TypeStockIn;
            }

            // 4) Indent correction (existing indent only; new indent drafts stay in Phase 5).
            if (IndentKeywordRegex.IsMatch(lower))
            {
                if (IndentStrongUpdateRegex.IsMatch(lower))
                    return TypeIndentUpdate;
                if (IndentReferenceRegex.IsMatch(lower) &&
                    (IndentItemChangeRegex.IsMatch(lower) || IndentAddVerbRegex.IsMatch(lower)) &&
                    !IndentCreateRegex.IsMatch(lower))
                    return TypeIndentUpdate;
            }

            return null;
        }

        private string CurrentUser() => _currentUser.UserName ?? string.Empty;

        private bool HasPermission(string actionType) => _permissions.IsAuthenticated && actionType switch
        {
            TypeIndentUpdate => _permissions.Can("IndentCorrection"),
            TypeStockIn => _permissions.Can("StockIn"),
            TypeStockAdjustment => _permissions.Can("StockAdjustment"),
            TypePsFileAdd or TypePsFileUpdate or TypePsCommAdd => _permissions.Can("POSTALSTAMP"),
            _ => false
        };

        private static bool IsKnownAction(string? actionType) => actionType is
            TypeIndentUpdate or TypeStockIn or TypeStockAdjustment or TypePsFileAdd or TypePsFileUpdate or TypePsCommAdd;

        // -----------------------------------------------------------------
        // Draft preparation (one provider call: extract fields, then validate)
        // -----------------------------------------------------------------

        public async Task<AiActionOutcome> PrepareAsync(string message, string actionType, IAiProvider provider, CancellationToken cancellationToken)
        {
            long started = Stopwatch.GetTimestamp();
            string user = CurrentUser();
            string draftAction = AuditAction(actionType, "draft");

            if (!IsKnownAction(actionType))
                return new AiActionOutcome { Outcome = "error", Reply = "That action is not supported by the assistant. Nothing was saved." };

            if (!HasPermission(actionType))
            {
                Audit(draftAction, "permission_denied", string.Empty, 0, started);
                return new AiActionOutcome { Outcome = "permission_denied", Reply = PermissionDeniedReply(actionType) };
            }

            var request = new AiChatRequest
            {
                SystemPrompt = BuildExtractionPrompt(actionType).Replace("{TODAY}", DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), StringComparison.Ordinal),
                Messages = new List<AiChatMessage> { new() { Role = "user", Content = message } },
                MaxOutputTokens = ExtractionMaxOutputTokens,
                Temperature = 0
            };

            AiChatResult result;
            try
            {
                result = await provider.GenerateAsync(request, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI action extraction call failed for {User}, action={Action}.", user, actionType);
                Audit(draftAction, "provider_error", string.Empty, 0, started);
                return new AiActionOutcome { Outcome = "error", Reply = DraftFailedReply(actionType) };
            }

            if (!result.Success)
            {
                Audit(draftAction, "provider_failed", string.Empty, 0, started);
                return new AiActionOutcome
                {
                    Outcome = "provider_failed",
                    ProviderFailed = true,
                    Category = AiResponseParsing.Category(result.ErrorKind),
                    Message = result.ErrorMessage,
                    StatusCode = result.StatusCode,
                    RetryAfterSeconds = result.RetryAfterSeconds,
                    LatencyMs = result.LatencyMs
                };
            }

            if (!TryParseJsonObject(result.Text, out JsonElement json))
            {
                Audit(draftAction, "extraction_failed", string.Empty, 0, started);
                return new AiActionOutcome { Outcome = "extraction_failed", Reply = GuidanceReply(actionType), LatencyMs = result.LatencyMs };
            }

            ActionPreparation prep;
            try
            {
                prep = PrepareFromExtracted(actionType, json, message, user);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI action draft validation failed for {User}, action={Action}.", user, actionType);
                Audit(draftAction, "error", string.Empty, 0, started);
                return new AiActionOutcome { Outcome = "error", Reply = DraftFailedReply(actionType) };
            }

            if (prep.Draft == null)
            {
                Audit(draftAction, prep.Outcome, prep.Reference, 0, started);
                return new AiActionOutcome { Outcome = prep.Outcome, Reply = prep.Reply, LatencyMs = result.LatencyMs };
            }

            HttpContext? context = _httpContextAccessor.HttpContext;
            if (context == null)
            {
                Audit(draftAction, "error", prep.Reference, 0, started);
                return new AiActionOutcome { Outcome = "error", Reply = DraftFailedReply(actionType) };
            }

            bool replaced = ReadPendingAction(context) != null;
            try
            {
                context.Session.SetString(SessionKey, JsonSerializer.Serialize(prep.Draft));
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Could not save the pending AI action draft in session: {Message}", ex.Message);
                Audit(draftAction, "error", prep.Reference, 0, started);
                return new AiActionOutcome { Outcome = "error", Reply = DraftFailedReply(actionType) };
            }

            int rows = prep.Draft.Table?.Rows.Count ?? 1;
            Audit(draftAction, "draft_ready", prep.Reference, rows, started);
            return new AiActionOutcome
            {
                Outcome = "draft_ready",
                Reply = BuildDraftReply(prep.Draft, replaced, provider.DisplayName),
                Draft = prep.Draft,
                LatencyMs = result.LatencyMs
            };
        }

        private static string BuildDraftReply(AiPendingAction draft, bool replaced, string providerDisplayName)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"{draft.ActionLabel} draft is ready for your review ({providerDisplayName}). Nothing has been saved yet.");
            sb.AppendLine("Check every field and row on the action draft card below.");
            sb.AppendLine($"Click \"{draft.ConfirmLabel}\" to save the change. The draft expires after 30 minutes, and clearing the chat discards it.");
            if (replaced)
                sb.AppendLine("This replaces the previous pending draft.");
            return sb.ToString().TrimEnd();
        }

        // -----------------------------------------------------------------
        // Pending action in the server-side session
        // -----------------------------------------------------------------

        /// <summary>Pending action for the signed-in user, or null when none / expired / another user's.</summary>
        public AiPendingAction? GetPendingAction()
        {
            HttpContext? context = _httpContextAccessor.HttpContext;
            if (context == null)
                return null;

            AiPendingAction? draft = ReadPendingAction(context);
            if (draft == null)
                return null;

            string user = CurrentUser();
            if (user.Length == 0 ||
                !string.Equals(draft.UserName, user, StringComparison.OrdinalIgnoreCase) ||
                IsExpired(draft))
            {
                context.Session.Remove(SessionKey);
                return null;
            }

            return draft;
        }

        /// <summary>Removes any pending action draft (used by "Clear chat").</summary>
        public void ClearPendingAction()
        {
            _httpContextAccessor.HttpContext?.Session.Remove(SessionKey);
        }

        private static AiPendingAction? ReadPendingAction(HttpContext context)
        {
            string? raw = context.Session.GetString(SessionKey);
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            try
            {
                return JsonSerializer.Deserialize<AiPendingAction>(raw);
            }
            catch (JsonException)
            {
                context.Session.Remove(SessionKey);
                return null;
            }
        }

        private static bool IsExpired(AiPendingAction draft) =>
            draft.CreatedUtc == default ||
            DateTime.UtcNow - draft.CreatedUtc > TimeSpan.FromMinutes(MaxDraftAgeMinutes);

        // -----------------------------------------------------------------
        // Confirm / Cancel (explicit user click on the action draft card)
        // -----------------------------------------------------------------

        public AiActionConfirmResult ConfirmPendingAction(string? draftId)
        {
            long started = Stopwatch.GetTimestamp();
            string user = CurrentUser();
            HttpContext? context = _httpContextAccessor.HttpContext;
            if (context == null || user.Length == 0)
                return new AiActionConfirmResult { Outcome = "none", Message = "Please sign in again to confirm an action draft. Nothing was saved." };

            AiPendingAction? draft = ReadPendingAction(context);
            if (draft == null || !string.Equals(draft.UserName, user, StringComparison.OrdinalIgnoreCase))
            {
                Audit("action_confirm", "none", string.Empty, 0, started);
                return new AiActionConfirmResult { Outcome = "none", Message = "There is no pending action draft to confirm. Nothing was saved." };
            }

            string action = AuditAction(draft.ActionType, "confirm");

            if (IsExpired(draft))
            {
                context.Session.Remove(SessionKey);
                Audit(action, "expired", draft.Reference, 0, started);
                return new AiActionConfirmResult
                {
                    Outcome = "expired",
                    ActionType = draft.ActionType,
                    Message = "The pending action draft expired (drafts are valid for 30 minutes). Nothing was saved. Please ask again to prepare a new draft."
                };
            }

            if (!string.IsNullOrWhiteSpace(draftId) && !string.Equals(draftId, draft.DraftId, StringComparison.Ordinal))
            {
                Audit(action, "stale", draft.Reference, 0, started);
                return new AiActionConfirmResult
                {
                    Outcome = "stale",
                    ActionType = draft.ActionType,
                    Message = "That draft is no longer the current draft. Nothing was saved. Please review the latest action draft card on this page."
                };
            }

            if (!HasPermission(draft.ActionType))
            {
                context.Session.Remove(SessionKey);
                Audit(action, "permission_denied", draft.Reference, 0, started);
                return new AiActionConfirmResult { Outcome = "permission_denied", ActionType = draft.ActionType, Message = PermissionDeniedReply(draft.ActionType) };
            }

            AiActionHandlerResult done;
            try
            {
                done = ExecuteAction(draft, user);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI action {Action} execution failed for {User}.", draft.ActionType, user);
                Audit(action, "save_failed", draft.Reference, 0, started);
                return new AiActionConfirmResult { Outcome = "save_failed", ActionType = draft.ActionType, Message = SaveFailedReply(draft) };
            }

            if (done.Outcome == "ok")
            {
                context.Session.Remove(SessionKey);
                Audit(action, "ok", done.Reference.Length > 0 ? done.Reference : draft.Reference, done.Rows, started);
                return new AiActionConfirmResult
                {
                    Outcome = "ok",
                    Message = done.Message,
                    Saved = true,
                    ActionType = draft.ActionType,
                    Source = done.Source
                };
            }

            if (done.Outcome == "validation_failed")
            {
                context.Session.Remove(SessionKey);
                Audit(action, "validation_failed", done.Reference.Length > 0 ? done.Reference : draft.Reference, 0, started);
                return new AiActionConfirmResult { Outcome = "validation_failed", ActionType = draft.ActionType, Message = done.Message };
            }

            // save_failed: keep the draft pending so the user can retry Confirm or Cancel.
            Audit(action, done.Outcome.Length > 0 ? done.Outcome : "save_failed", draft.Reference, 0, started);
            return new AiActionConfirmResult
            {
                Outcome = "save_failed",
                ActionType = draft.ActionType,
                Message = done.Message.Length > 0 ? done.Message : SaveFailedReply(draft)
            };
        }

        public AiActionConfirmResult CancelPendingAction(string? draftId)
        {
            long started = Stopwatch.GetTimestamp();
            string user = CurrentUser();
            HttpContext? context = _httpContextAccessor.HttpContext;
            if (context == null || user.Length == 0)
                return new AiActionConfirmResult { Outcome = "none", Message = "Please sign in again to cancel an action draft. Nothing was saved." };

            AiPendingAction? draft = ReadPendingAction(context);
            if (draft == null || !string.Equals(draft.UserName, user, StringComparison.OrdinalIgnoreCase))
            {
                Audit("action_cancel", "none", string.Empty, 0, started);
                return new AiActionConfirmResult { Outcome = "none", Message = "There is no pending action draft to cancel. Nothing was saved." };
            }

            string action = AuditAction(draft.ActionType, "cancel");

            if (!string.IsNullOrWhiteSpace(draftId) && !string.Equals(draftId, draft.DraftId, StringComparison.Ordinal))
            {
                Audit(action, "stale", draft.Reference, 0, started);
                return new AiActionConfirmResult
                {
                    Outcome = "stale",
                    ActionType = draft.ActionType,
                    Message = "That draft is no longer the current draft. Nothing was cancelled. Please use the latest action draft card on this page."
                };
            }

            context.Session.Remove(SessionKey);
            Audit(action, "cancelled", draft.Reference, 0, started);
            return new AiActionConfirmResult
            {
                Outcome = "cancelled",
                ActionType = draft.ActionType,
                Message = $"Action draft cancelled ({draft.ActionLabel}). Nothing was saved."
            };
        }

        private static string AuditAction(string? actionType, string phase) =>
            (IsKnownAction(actionType) ? actionType : "action") + "_" + phase;

        // -----------------------------------------------------------------
        // Shared formatting / parsing helpers (also used by the partial files)
        // -----------------------------------------------------------------

        private static string NewDraftId() => Guid.NewGuid().ToString("N");

        private static string FormatAmount(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        private static string FormatDate(DateTime date) =>
            date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " (" + date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) + ")";

        private static string CleanSingleLine(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            var builder = new StringBuilder(value.Length);
            foreach (char ch in value.Trim())
            {
                if (char.IsControl(ch))
                    builder.Append(' ');
                else
                    builder.Append(ch);
            }

            return WhitespaceRegex.Replace(builder.ToString(), " ").Trim();
        }

        private static string CleanName(string? value)
        {
            string text = CleanSingleLine(value);
            while (text.EndsWith('.')) text = text[..^1].TrimEnd();
            return text;
        }

        private static string NormalizeKey(string? value)
        {
            string text = CleanName(value).ToLowerInvariant();
            text = Regex.Replace(text, @"[^a-z0-9]+", " ", RegexOptions.CultureInvariant);
            return WhitespaceRegex.Replace(text, " ").Trim();
        }

        private static string Truncate(string value, int max)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= max) return value ?? string.Empty;
            return value[..max].TrimEnd() + "\u2026";
        }

        private static bool TryParseDate(string? raw, out DateTime date)
        {
            date = default;
            string text = CleanSingleLine(raw);
            if (text.Length == 0)
                return false;

            if (DateTime.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out DateTime exact))
            {
                date = exact.Date;
                return true;
            }

            if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out DateTime parsed))
            {
                date = parsed.Date;
                return true;
            }

            return false;
        }

        private static bool TryParseJsonObject(string? reply, out JsonElement root)
        {
            root = default;
            if (string.IsNullOrWhiteSpace(reply))
                return false;

            string text = reply.Trim();
            if (text.StartsWith("```", StringComparison.Ordinal))
            {
                int firstLineEnd = text.IndexOf('\n');
                if (firstLineEnd >= 0)
                    text = text[(firstLineEnd + 1)..];
                int fence = text.LastIndexOf("```", StringComparison.Ordinal);
                if (fence >= 0)
                    text = text[..fence];
                text = text.Trim();
            }

            int start = text.IndexOf('{');
            int end = text.LastIndexOf('}');
            if (start < 0 || end <= start)
                return false;

            string json = text[start..(end + 1)];
            try
            {
                using JsonDocument doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    return false;
                root = doc.RootElement.Clone();
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        private static bool TryGetProperty(JsonElement obj, string name, out JsonElement value)
        {
            if (obj.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty property in obj.EnumerateObject())
                {
                    if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        value = property.Value;
                        return true;
                    }
                }
            }

            value = default;
            return false;
        }

        private static string ReadText(JsonElement obj, string name)
        {
            if (!TryGetProperty(obj, name, out JsonElement value))
                return string.Empty;

            return value.ValueKind switch
            {
                JsonValueKind.String => value.GetString() ?? string.Empty,
                JsonValueKind.Number => value.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => string.Empty
            };
        }

        private static bool ReadBool(JsonElement obj, string name)
        {
            if (!TryGetProperty(obj, name, out JsonElement value))
                return false;

            return value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String => string.Equals(value.GetString()?.Trim(), "true", StringComparison.OrdinalIgnoreCase),
                JsonValueKind.Number => value.TryGetInt32(out int number) && number != 0,
                _ => false
            };
        }

        /// <summary>Reads a JSON number or numeric string; empty / null / non-numeric returns false.</summary>
        private static bool TryReadDecimal(JsonElement obj, string name, out decimal value)
        {
            value = 0m;
            if (!TryGetProperty(obj, name, out JsonElement element))
                return false;

            if (element.ValueKind == JsonValueKind.Number)
                return element.TryGetDecimal(out value);

            if (element.ValueKind == JsonValueKind.String)
            {
                string raw = (element.GetString() ?? string.Empty).Trim();
                return raw.Length > 0 && decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
            }

            return false;
        }

        /// <summary>Reads an integer field; missing / empty returns 0; non-integer text returns false.</summary>
        private static bool TryReadInt(JsonElement obj, string name, out int value)
        {
            value = 0;
            if (!TryReadDecimal(obj, name, out decimal parsed))
                return !TryGetProperty(obj, name, out JsonElement raw) || raw.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined;

            if (parsed != decimal.Truncate(parsed) || parsed < int.MinValue || parsed > int.MaxValue)
                return false;

            value = (int)parsed;
            return true;
        }

        private static string Str(DataRow row, string column)
        {
            if (!row.Table.Columns.Contains(column) || row[column] == DBNull.Value)
                return string.Empty;

            return CleanSingleLine(Convert.ToString(row[column], CultureInfo.InvariantCulture));
        }

        private static DateTime? Date(DataRow row, string column)
        {
            if (!row.Table.Columns.Contains(column) || row[column] == DBNull.Value)
                return null;

            return row[column] is DateTime value ? value : null;
        }

        private static int ToInt(object? value)
        {
            if (value == null || value == DBNull.Value) return 0;
            try { return Convert.ToInt32(value, CultureInfo.InvariantCulture); }
            catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException) { return 0; }
        }

        private static decimal ToDecimal(object? value)
        {
            if (value == null || value == DBNull.Value) return 0m;
            try { return Convert.ToDecimal(value, CultureInfo.InvariantCulture); }
            catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException) { return 0m; }
        }

        private void Audit(string action, string outcome, string? reference, int rows, long startedTimestamp)
        {
            long elapsedMs = (long)Stopwatch.GetElapsedTime(startedTimestamp).TotalMilliseconds;
            string user = CurrentUser();
            if (user.Length == 0) user = "(unknown)";
            string safeRef = Regex.Replace(reference ?? string.Empty, @"[^A-Za-z0-9_=,/\-.]", "_");
            if (safeRef.Length > 80) safeRef = safeRef[..80];

            _logger.LogInformation(
                "AI action audit: user={User}, action={Action}, outcome={Outcome}, ref={Reference}, rows={Rows}, durationMs={DurationMs}, timestampUtc={Timestamp:o}.",
                user, action, outcome, safeRef, rows, elapsedMs, DateTimeOffset.UtcNow);
        }

        /// <summary>Result of the deterministic validation step for one action request.</summary>
        private sealed class ActionPreparation
        {
            public string Outcome { get; init; } = "error";

            public string Reply { get; init; } = string.Empty;

            public AiPendingAction? Draft { get; init; }

            public string Reference { get; init; } = string.Empty;

            public static ActionPreparation Fail(string outcome, string reply, string reference = "") =>
                new() { Outcome = outcome, Reply = reply, Reference = reference };

            public static ActionPreparation Ready(AiPendingAction draft) =>
                new() { Outcome = "draft_ready", Draft = draft, Reference = draft.Reference };
        }

        /// <summary>Result of executing a confirmed action (re-validation + existing DAL call).</summary>
        private sealed class AiActionHandlerResult
        {
            public string Outcome { get; init; } = "save_failed";

            public string Message { get; init; } = string.Empty;

            public AiChatSource? Source { get; init; }

            public string Reference { get; init; } = string.Empty;

            public int Rows { get; init; }

            public static AiActionHandlerResult Ok(string message, AiChatSource source, string reference, int rows) =>
                new() { Outcome = "ok", Message = message, Source = source, Reference = reference, Rows = rows };

            public static AiActionHandlerResult ValidationFailed(string message, string reference = "") =>
                new() { Outcome = "validation_failed", Message = message, Reference = reference };

            public static AiActionHandlerResult SaveFailed(string message) =>
                new() { Outcome = "save_failed", Message = message };
        }
    }
}
