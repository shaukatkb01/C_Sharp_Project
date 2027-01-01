using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SupplyBranchWeb.Services.AI
{
    /// <summary>
    /// Phase 11: administrator-only CONTROLLED WRITE AGENT layered after the existing Phase 4-9 routes
    /// and alongside the Phase 10 read-only explorer. The model never writes SQL: it returns one strict
    /// JSON insert/update plan; the app validates it against the live schema, checks rows/foreign keys,
    /// stores an unsaved draft in the server-side session, and shows a confirmation card. Only an
    /// explicit Confirm click executes the parameterized INSERT/UPDATE. Delete, approve and issue are
    /// never available here; passwords are never read and a new password is hashed immediately and
    /// hidden. All outcomes are audit logged without field values or secrets.
    /// </summary>
    public sealed partial class AiAgentService
    {
        public const string SessionKey = "sb_ai_agent_draft";
        public const string ToolName = "agent_change";
        public const string ToolLabel = "AI agent (admin, confirm required)";
        public const string SavedLabel = "AI agent saved (admin)";

        private const int MaxDraftAgeMinutes = 30;
        private const int PlannerMaxOutputTokens = 900;

        private const string PermissionDeniedReply =
            "The AI agent (database changes) is available to administrators only. Nothing was saved. Your account can still use the predefined read-only lookups, drafts and other assistant features allowed by your permissions.";

        private const string BlockedSensitiveReply =
            "Restricted columns such as passwords, tokens, secrets and hashes can never be read through the assistant. Only an explicit new password for UsersInfo can be set, and it is hashed and hidden. Nothing was saved.";

        private const string BlockedOperationReply =
            "Delete, approve and issue actions are not available through the AI assistant. Records are never deleted, and approval/issue stays manual on the normal screens. Nothing was saved.";

        private const string RawSqlReply =
            "Raw SQL and data-changing SQL statements are not allowed. The AI agent only prepares validated insert/update drafts that the app saves after you click Confirm.";

        private const string UnsupportedReply =
            "I could not prepare a database change draft for that request. Please tell me the table or record, which fields to add or change, and their values. Delete, approve and issue are never done by the assistant. Nothing was saved.";

        private const string InvalidPlanReply =
            "I could not prepare a safe database change draft for that request. Please include the table/record, the exact fields and their new values, and ask again. Nothing was saved.";

        private const string SchemaFailedReply =
            "The AI agent could not read the database schema right now. Nothing was saved. Please try again later.";

        private const string PlanningFailedReply =
            "The database change draft could not be prepared right now. Nothing was saved. Please try again later.";

        private const string CheckFailedReply =
            "The database change could not be checked right now. Nothing was saved. Please try again later.";

        private static readonly RegexOptions RegexFlags = RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        private static readonly Regex HowToRegex = new(
            @"\b(kaise|kesay|kese|how\s+to|how\s+do|how\s+can|how\s+does|explain|explanation|difference|differences|define|definition|meaning|matlab|versus|vs|what\s+is|what\s+are|kya\s+hai|kya\s+hot[ae]|kia\s+hai|what'?s)\b",
            RegexFlags);

        private static readonly Regex ApproveRequestRegex = new(
            @"\b(approve|approves|approved|approving|approval|manzoor|manzoori)\b",
            RegexFlags);

        private static readonly Regex IssueRequestRegex = new(
            @"\b(issue|issues)\s+(?:kar\w*|ker\w*|kr\w*|kij\w*|de\w*|do|dena|please)\b|\bjari\s+(?:kar\w*|kij\w*|do|dena|dein)\b",
            RegexFlags);

        private static readonly Regex DeleteVerbRegex = new(
            @"\b(delete|deletes|deleting|remove|removes|removing|drop|erase|purge|truncate|hata\s*do|hatao|hata\s*dein|mita\s*do|mitao|mita\s*dein)\b",
            RegexFlags);

        private static readonly Regex WriteVerbRegex = new(
            @"\b(add|adds|insert|inserts|create|creates|save|saves|update|updates|edit|edits|modify|modifies|change|changes|set|sets|enter|enters|correct|corrects|fix|fixes|register|registers|assign|assigns|reset|resets|banao|banayein|bana\s+do|bana\s+dein|dal\s+do|dal\s+dein|dalo|lagao|lag\s+do|lagayein|badal\s+do|badlo|badal\s+dein|update\s+karo|add\s+karo|save\s+karo|thik\s+karo|theek\s+karo|tabdeel|bhar\s+do|bhardo|nikal\s+do)\b",
            RegexFlags);

        private static readonly Regex SchemaWordRegex = new(
            @"\b(database|db|schema|tables?|records?|rows?)\b",
            RegexFlags);

        private static readonly Regex EntityNounRegex = new(
            @"\b(users?|user\s+accounts?|offices?|files?|indents?|suppl(?:y|ies)|stock|stamps?|commemorative|invoices?|returns?|roles?|modules?|zones?|categories|category|denominations?|bureaus?|bureau|transactions?|designs?|issues?|entries|entry|records?|rows?|data|demands?|sales?|stationery|items?|tasks?|permissions?|access|tables?|views?|relations?)\b",
            RegexFlags);

        private static readonly Regex DistinctiveRelationRegex = new(
            @"\b(?:AcknowldeType|CommStamp|DbVersion|DemandDetail|DemandMaster|DispatchType|FileIndex2?|FileType|IndentDetail|IndentMaster|InvoiceRegister|IssueMaleList|OfficeZone|PendingInvoice|PhilatelicSupply|PhilitelicBuearu|SaleReturnDetail|SaleReturnMaster|SaleReturnStock|SignatureAuthority|SinglMaleList|StampCategory|StampImage|StationeryItems|StationeryTransactions|StockAdjustment|StockMaster|StockPhilQuantity|StockPrice|StockStationeryQuantity|StockTransaction|SupplyDetail|SupplyMaster|SupplyType|SystemModules|ToDoList|UnitConversionMaster|UserModuleAccess|UserRoles|UsersInfo|vw_?\w+)\b",
            RegexFlags);

        private static readonly Regex RawSqlMessageRegex = new(
            @"\bselect\s+(?:\*|count\s*\([^)]*\)|top\s+\d+\s+[A-Za-z0-9_\[\]\*, ]+|[A-Za-z_][A-Za-z0-9_\[\]]*(?:\s*,\s*[A-Za-z_][A-Za-z0-9_\[\]]*)*)\s+from\b|\binsert\s+into\b|\bupdate\s+[A-Za-z_\[\]\w]+\s+set\b|\bdelete\s+from\b|\bdrop\s+(?:table|database|view)\b|\balter\s+table\b|\btruncate\s+table\b|\bcreate\s+(?:table|view|procedure|login|user)\b|\bexec(?:ute)?\s+[A-Za-z_]\w*|\bxp_\w+|\bsp_\w+|\binformation_schema\b|\bsysobjects\b|\bsys\.tables\b|\bunion\s+select\b|;\s*(?:drop|delete|update|insert)\b",
            RegexFlags | RegexOptions.Singleline);

        private readonly Helpers.DBHelper _db;
        private readonly PermissionService _permissions;
        private readonly ICurrentUserService _currentUser;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly ILogger<AiAgentService> _logger;

        public AiAgentService(
            Helpers.DBHelper db,
            PermissionService permissions,
            ICurrentUserService currentUser,
            IHttpContextAccessor httpContextAccessor,
            ILogger<AiAgentService> logger)
        {
            _db = db;
            _permissions = permissions;
            _currentUser = currentUser;
            _httpContextAccessor = httpContextAccessor;
            _logger = logger;
        }

        private string CurrentUser() => _currentUser.UserName ?? string.Empty;

        private bool HasAccess() => _permissions.IsAuthenticated && _permissions.IsAdmin;

        /// <summary>True when the message asks to delete data (always refused; never reaches a provider).</summary>
        public static bool IsDeleteIntent(string? message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return false;
            string lower = message.Trim().ToLowerInvariant();
            if (!DeleteVerbRegex.IsMatch(lower))
                return false;
            return SchemaWordRegex.IsMatch(lower) || EntityNounRegex.IsMatch(lower) || DistinctiveRelationRegex.IsMatch(lower);
        }

        /// <summary>
        /// Conservative write-agent trigger: an add/create/update/edit verb combined with a data target
        /// (table, record, entity noun or explicit relation name). How-to, approve/issue, delete and plain
        /// chat messages return false, and all existing Phase 4-9 routes run before this.
        /// </summary>
        public static bool IsWriteIntent(string? message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return false;
            string lower = message.Trim().ToLowerInvariant();
            if (HowToRegex.IsMatch(lower))
                return false;
            if (ApproveRequestRegex.IsMatch(lower) || IssueRequestRegex.IsMatch(lower))
                return false;
            if (IsDeleteIntent(lower))
                return false;
            if (!WriteVerbRegex.IsMatch(lower))
                return false;
            return SchemaWordRegex.IsMatch(lower) || EntityNounRegex.IsMatch(lower) || DistinctiveRelationRegex.IsMatch(lower);
        }

        private static readonly Regex PasswordWordRegex = new(
            @"\b(password|passwd|pwd|passcode)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// History-safe text for an agent turn. A message that mentions a password is replaced by a
        /// placeholder so a new plaintext password typed for UsersInfo is never stored in or shown
        /// from the chat history (the draft keeps only the server-side P1: hash and masks it on the card).
        /// </summary>
        public static string RedactForHistory(string? message)
        {
            string text = message ?? string.Empty;
            if (!PasswordWordRegex.IsMatch(text))
                return text;
            return "(message hidden - it mentioned a password; a new password is hashed on save and never shown)";
        }

        /// <summary>Deterministic refusal for delete requests (no provider call, nothing changed).</summary>
        public AiToolOutcome BuildDeleteBlockedOutcome()
        {
            long started = Stopwatch.GetTimestamp();
            string user = CurrentUser();
            Audit("delete", "-", "blocked", 0, user, started);
            return AiToolOutcome.DeterministicWithSource(
                ToolName,
                "blocked_delete",
                BlockedOperationReply,
                new AiChatSource
                {
                    Tool = ToolName,
                    Label = ToolLabel,
                    Detail = "Delete blocked",
                    Rows = 0,
                    VerifiedSummary = true
                });
        }

        // ------------------------------------------------------------------
        // Prepare one confirmation-gated insert/update draft
        // ------------------------------------------------------------------

        public async Task<AiAgentTurnResult> PrepareAsync(string? userMessage, IAiProvider provider, CancellationToken cancellationToken)
        {
            long started = Stopwatch.GetTimestamp();
            string user = CurrentUser();
            string message = (userMessage ?? string.Empty).Trim();
            if (message.Length == 0 || !IsWriteIntent(message))
                return new AiAgentTurnResult();

            if (!HasAccess())
            {
                Audit("write", "-", "permission_denied", 0, user, started);
                return Deterministic("permission_denied", PermissionDeniedReply, "Permission required");
            }

            string lower = message.ToLowerInvariant();
            if (RawSqlMessageRegex.IsMatch(lower))
            {
                Audit("write", "-", "blocked_sql", 0, user, started);
                return Deterministic("blocked_sql", RawSqlReply, "Raw SQL not allowed");
            }

            AiDatabaseCatalog catalog;
            try
            {
                catalog = AiDatabaseCatalog.Get(_db);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI agent could not load the schema catalogue for {User}.", user);
                Audit("write", "-", "error", 0, user, started);
                return Deterministic("error", SchemaFailedReply, "Schema unavailable");
            }

            var request = new AiChatRequest
            {
                SystemPrompt = catalog.WritePlannerPrompt,
                Messages = new List<AiChatMessage> { new() { Role = "user", Content = "User request: " + message } },
                MaxOutputTokens = PlannerMaxOutputTokens,
                Temperature = 0
            };

            AiChatResult result;
            try
            {
                result = await provider.GenerateAsync(request, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI agent planner call failed for {User}.", user);
                Audit("write", "-", "provider_error", 0, user, started);
                return Deterministic("error", PlanningFailedReply, "Planning failed");
            }

            if (!result.Success)
            {
                Audit("write", "-", "provider_failed", 0, user, started);
                return new AiAgentTurnResult
                {
                    ProviderFailed = true,
                    Category = AiResponseParsing.Category(result.ErrorKind),
                    Message = result.ErrorMessage,
                    StatusCode = result.StatusCode,
                    RetryAfterSeconds = result.RetryAfterSeconds,
                    LatencyMs = result.LatencyMs
                };
            }

            if (!TryParseJsonObject(result.Text, out JsonElement planRoot))
            {
                if (RawSqlMessageRegex.IsMatch(result.Text ?? string.Empty))
                {
                    Audit("write", "-", "blocked_sql", 0, user, started);
                    return Deterministic("blocked_sql", RawSqlReply, "Raw SQL not allowed");
                }
                Audit("write", "-", "invalid_plan", 0, user, started);
                return Deterministic("invalid_plan", InvalidPlanReply, "Invalid plan");
            }

            if (TryProp(planRoot, "unsupported", out JsonElement unsupportedEl) &&
                unsupportedEl.ValueKind == JsonValueKind.True)
            {
                Audit("write", "-", "unsupported", 0, user, started);
                return Deterministic("unsupported", UnsupportedReply, "Not a safe single insert/update");
            }

            if (HasRawSqlKey(planRoot))
            {
                Audit("write", "-", "blocked_sql", 0, user, started);
                return Deterministic("blocked_sql", RawSqlReply, "Raw SQL not allowed");
            }

            AiAgentPlanResult plan = AiAgentPlanBuilder.Build(catalog, planRoot);
            if (plan.Status == AiAgentPlanStatus.BlockedOperation)
            {
                Audit("write", "-", "blocked_operation", 0, user, started);
                return Deterministic("blocked_operation", BlockedOperationReply, "Operation blocked");
            }
            if (plan.Status == AiAgentPlanStatus.BlockedSensitive)
            {
                string tableName = plan.Relation?.Name ?? "-";
                Audit(plan.Operation.Length > 0 ? plan.Operation : "write", tableName, "blocked_column", 0, user, started);
                return Deterministic("blocked_column", BlockedSensitiveReply, "Restricted column requested");
            }
            if (plan.Status != AiAgentPlanStatus.Ok || plan.Relation == null)
            {
                _logger.LogWarning("AI agent plan rejected for {User}: reason={Reason}.", user, plan.FailureCode);
                Audit(plan.Operation.Length > 0 ? plan.Operation : "write", plan.Relation?.Name ?? "-", "invalid_plan", 0, user, started);
                return Deterministic("invalid_plan", InvalidPlanMessage(plan.FailureCode), plan.FailureCode == "approval_status_blocked" ? "Approval status blocked" : "Invalid plan");
            }

            DraftBuildResult build;
            try
            {
                build = BuildDraftFromPlan(catalog, plan);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI agent draft validation failed for {User} ({Operation} {Table}).", user, plan.Operation, plan.Relation.Name);
                Audit(plan.Operation, plan.Relation.Name, "error", 0, user, started);
                return Deterministic("error", CheckFailedReply, "Validation check failed");
            }

            if (build.Draft == null)
            {
                Audit(plan.Operation, plan.Relation.Name, "validation_failed", 0, user, started);
                return Deterministic("validation_failed", build.ErrorMessage, ValidationDetail(build.ErrorCode));
            }

            AiAgentDraft draft = build.Draft;
            draft.DraftId = Guid.NewGuid().ToString("N");
            draft.UserName = user;
            draft.CreatedUtc = DateTime.UtcNow;

            HttpContext? context = _httpContextAccessor.HttpContext;
            if (context == null)
            {
                Audit(plan.Operation, plan.Relation.Name, "error", 0, user, started);
                return Deterministic("error", PlanningFailedReply, "Session unavailable");
            }

            bool replaced = ReadPendingAgentDraft(context) != null;
            try
            {
                context.Session.SetString(SessionKey, JsonSerializer.Serialize(draft));
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Could not save the pending AI agent draft in session: {Message}", ex.Message);
                Audit(plan.Operation, plan.Relation.Name, "error", 0, user, started);
                return Deterministic("error", PlanningFailedReply, "Session unavailable");
            }

            Audit(plan.Operation, plan.Relation.Name, "draft_ready", 1, user, started);
            string opLower = draft.IsUpdate ? "update" : "insert";
            return new AiAgentTurnResult
            {
                Draft = draft,
                Outcome = "draft_ready",
                Reply = BuildDraftReply(draft, replaced, provider.DisplayName),
                LatencyMs = result.LatencyMs,
                Source = new AiChatSource
                {
                    Tool = ToolName,
                    Label = ToolLabel,
                    Detail = $"{opLower} {draft.Table} - draft ready",
                    Rows = 1,
                    VerifiedSummary = true
                }
            };
        }

        private static string BuildDraftReply(AiAgentDraft draft, bool replaced, string providerDisplayName)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"{(draft.IsUpdate ? "Update" : "Insert")} draft for table {draft.Table} is ready for your review ({providerDisplayName}). Nothing has been saved yet.");
            sb.AppendLine("Check every field on the agent draft card below.");
            sb.AppendLine("Click \"Confirm and save\" to save the change. The draft expires after 30 minutes, and clearing the chat discards it.");
            if (replaced)
                sb.AppendLine("This replaces the previous pending draft.");
            return sb.ToString().TrimEnd();
        }

        // ------------------------------------------------------------------
        // Pending agent draft in the server-side session
        // ------------------------------------------------------------------

        /// <summary>Pending agent draft for the signed-in user, or null when none / expired / another user's.</summary>
        public AiAgentDraft? GetPendingAgentDraft()
        {
            HttpContext? context = _httpContextAccessor.HttpContext;
            if (context == null)
                return null;
            AiAgentDraft? draft = ReadPendingAgentDraft(context);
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

        /// <summary>Removes any pending agent draft (used by "Clear chat").</summary>
        public void ClearPendingAgentDraft()
        {
            _httpContextAccessor.HttpContext?.Session.Remove(SessionKey);
        }

        private static AiAgentDraft? ReadPendingAgentDraft(HttpContext context)
        {
            string? raw = context.Session.GetString(SessionKey);
            if (string.IsNullOrWhiteSpace(raw))
                return null;
            try
            {
                return JsonSerializer.Deserialize<AiAgentDraft>(raw);
            }
            catch (JsonException)
            {
                context.Session.Remove(SessionKey);
                return null;
            }
        }

        private static bool IsExpired(AiAgentDraft draft) =>
            draft.CreatedUtc == default ||
            DateTime.UtcNow - draft.CreatedUtc > TimeSpan.FromMinutes(MaxDraftAgeMinutes);

        // ------------------------------------------------------------------
        // Explicit Confirm / Cancel (user click on the agent draft card)
        // ------------------------------------------------------------------

        public AiAgentConfirmResult ConfirmPendingDraft(string? draftId)
        {
            long started = Stopwatch.GetTimestamp();
            string user = CurrentUser();
            HttpContext? context = _httpContextAccessor.HttpContext;
            if (context == null || user.Length == 0)
                return new AiAgentConfirmResult { Outcome = "none", Message = "Please sign in again to confirm an agent draft. Nothing was saved." };

            AiAgentDraft? draft = ReadPendingAgentDraft(context);
            if (draft == null || !string.Equals(draft.UserName, user, StringComparison.OrdinalIgnoreCase))
            {
                Audit("confirm", "-", "none", 0, user, started);
                return new AiAgentConfirmResult { Outcome = "none", Message = "There is no pending agent draft to confirm. Nothing was saved." };
            }

            string operation = draft.IsUpdate ? "update" : "insert";
            string table = string.IsNullOrWhiteSpace(draft.Table) ? "-" : draft.Table;

            if (IsExpired(draft))
            {
                context.Session.Remove(SessionKey);
                Audit(operation, table, "expired", 0, user, started);
                return new AiAgentConfirmResult
                {
                    Outcome = "expired",
                    Operation = operation,
                    Table = table,
                    Message = "The pending agent draft expired (drafts are valid for 30 minutes). Nothing was saved. Please ask again to prepare a new draft."
                };
            }

            if (!string.IsNullOrWhiteSpace(draftId) && !string.Equals(draftId, draft.DraftId, StringComparison.Ordinal))
            {
                Audit(operation, table, "stale", 0, user, started);
                return new AiAgentConfirmResult
                {
                    Outcome = "stale",
                    Operation = operation,
                    Table = table,
                    Message = "That draft is no longer the current draft. Nothing was saved. Please review the latest agent draft card on this page."
                };
            }

            if (!HasAccess())
            {
                context.Session.Remove(SessionKey);
                Audit(operation, table, "permission_denied", 0, user, started);
                return new AiAgentConfirmResult
                {
                    Outcome = "permission_denied",
                    Operation = operation,
                    Table = table,
                    Message = PermissionDeniedReply
                };
            }

            AiDatabaseCatalog catalog;
            try
            {
                catalog = AiDatabaseCatalog.Get(_db);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI agent confirm could not load the schema catalogue for {User}.", user);
                Audit(operation, table, "error", 0, user, started);
                return new AiAgentConfirmResult
                {
                    Outcome = "save_failed",
                    Operation = operation,
                    Table = table,
                    Message = "The database schema could not be read right now. Nothing was saved. The draft is still pending; try Confirm again."
                };
            }

            ConfirmExecutionResult done;
            try
            {
                done = ExecuteConfirmed(catalog, draft);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI agent draft save failed for {User} ({Operation} {Table}).", user, operation, table);
                Audit(operation, table, "save_failed", 0, user, started);
                return new AiAgentConfirmResult
                {
                    Outcome = "save_failed",
                    Operation = operation,
                    Table = table,
                    Message = "The database change could not be saved right now. Nothing was saved. The draft is still pending; you can try Confirm again."
                };
            }

            if (done.Outcome == "ok")
            {
                context.Session.Remove(SessionKey);
                Audit(operation, table, "ok", done.Rows, user, started);
                return new AiAgentConfirmResult
                {
                    Outcome = "ok",
                    Saved = true,
                    Operation = operation,
                    Table = table,
                    Message = done.Message,
                    Source = new AiChatSource
                    {
                        Tool = ToolName,
                        Label = SavedLabel,
                        Detail = $"{operation} {table} - saved",
                        Rows = done.Rows,
                        VerifiedSummary = true
                    }
                };
            }

            if (done.Outcome == "validation_failed")
            {
                context.Session.Remove(SessionKey);
                Audit(operation, table, "validation_failed", 0, user, started);
                return new AiAgentConfirmResult
                {
                    Outcome = "validation_failed",
                    Operation = operation,
                    Table = table,
                    Message = done.Message.Length > 0 ? done.Message : "The draft did not pass validation. Nothing was saved."
                };
            }

            Audit(operation, table, done.Outcome.Length > 0 ? done.Outcome : "save_failed", 0, user, started);
            return new AiAgentConfirmResult
            {
                Outcome = "save_failed",
                Operation = operation,
                Table = table,
                Message = done.Message.Length > 0 ? done.Message : "The database change could not be saved right now. Nothing was saved. The draft is still pending; try Confirm again."
            };
        }

        public AiAgentConfirmResult CancelPendingDraft(string? draftId)
        {
            long started = Stopwatch.GetTimestamp();
            string user = CurrentUser();
            HttpContext? context = _httpContextAccessor.HttpContext;
            if (context == null || user.Length == 0)
                return new AiAgentConfirmResult { Outcome = "none", Message = "Please sign in again to cancel an agent draft. Nothing was saved." };

            AiAgentDraft? draft = ReadPendingAgentDraft(context);
            if (draft == null || !string.Equals(draft.UserName, user, StringComparison.OrdinalIgnoreCase))
            {
                Audit("cancel", "-", "none", 0, user, started);
                return new AiAgentConfirmResult { Outcome = "none", Message = "There is no pending agent draft to cancel. Nothing was saved." };
            }

            string operation = draft.IsUpdate ? "update" : "insert";
            string table = string.IsNullOrWhiteSpace(draft.Table) ? "-" : draft.Table;

            if (IsExpired(draft))
            {
                context.Session.Remove(SessionKey);
                Audit(operation, table, "expired", 0, user, started);
                return new AiAgentConfirmResult
                {
                    Outcome = "expired",
                    Operation = operation,
                    Table = table,
                    Message = "The pending agent draft expired (drafts are valid for 30 minutes). Nothing was saved."
                };
            }

            if (!string.IsNullOrWhiteSpace(draftId) && !string.Equals(draftId, draft.DraftId, StringComparison.Ordinal))
            {
                Audit(operation, table, "stale", 0, user, started);
                return new AiAgentConfirmResult
                {
                    Outcome = "stale",
                    Operation = operation,
                    Table = table,
                    Message = "That draft is no longer the current draft. Nothing was saved. Please review the latest agent draft card on this page."
                };
            }

            context.Session.Remove(SessionKey);
            Audit(operation, table, "cancelled", 0, user, started);
            return new AiAgentConfirmResult
            {
                Outcome = "cancelled",
                Operation = operation,
                Table = table,
                Message = "Agent draft cancelled. Nothing was saved."
            };
        }

        // ------------------------------------------------------------------
        // Shared helpers
        // ------------------------------------------------------------------

        private static AiAgentTurnResult Deterministic(string outcome, string reply, string detail) => new()
        {
            Tool = AiToolOutcome.DeterministicWithSource(
                ToolName,
                outcome,
                reply,
                new AiChatSource
                {
                    Tool = ToolName,
                    Label = ToolLabel,
                    Detail = detail,
                    Rows = 0,
                    VerifiedSummary = true
                }),
            Outcome = outcome
        };

        private void Audit(string operation, string table, string outcome, int rows, string user, long startedTimestamp)
        {
            if (string.IsNullOrWhiteSpace(user))
                user = "(unknown)";
            long elapsedMs = (long)Stopwatch.GetElapsedTime(startedTimestamp).TotalMilliseconds;
            _logger.LogInformation(
                "AI agent audit: user={User}, tool=agent_change, operation={Operation}, table={Table}, outcome={Outcome}, rows={Rows}, durationMs={DurationMs}, timestampUtc={Timestamp:o}.",
                user, operation, table, outcome, rows, elapsedMs, DateTimeOffset.UtcNow);
        }

        private static string ValidationDetail(string code) => code switch
        {
            "row_not_found" => "Row not found",
            "row_ambiguous" => "More than one matching row",
            "foreign_key_missing" => "Foreign key value not found",
            "approval_status_blocked" => "Approval status blocked",
            _ => "Validation failed"
        };

        private static string InvalidPlanMessage(string code) => code switch
        {
            "approval_status_blocked" =>
                "The assistant never approves or issues records, so it cannot set a status to Approved or Issued. Approve and issue stay manual on the normal screens. Nothing was saved.",
            "missing_required" =>
                "Some required columns for this new record are missing. Please include every required field and ask again. Nothing was saved.",
            "view_read_only" =>
                "Views are read-only and cannot be changed. Please ask to add or update a table record instead. Nothing was saved.",
            "primary_key_change" =>
                "The assistant cannot change primary key or key columns. Please update non-key fields, or add a new record instead. Nothing was saved.",
            "key_missing_primary_key" =>
                "To update a record the draft must include every primary key column of that table. Nothing was saved.",
            "invalid_password_value" =>
                "A new password must be a text value between 4 and 128 characters. Nothing was saved.",
            "no_values" =>
                "No fields to save were given. Please include the values to add or change. Nothing was saved.",
            _ => InvalidPlanReply
        };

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
            try
            {
                using JsonDocument doc = JsonDocument.Parse(text[start..(end + 1)]);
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

        private static bool TryProp(JsonElement obj, string name, out JsonElement value)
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

        private static bool HasRawSqlKey(JsonElement plan)
        {
            string[] blocked = { "sql", "rawsql", "raw_sql", "statement", "query", "script", "command" };
            foreach (JsonProperty property in plan.EnumerateObject())
            {
                foreach (string name in blocked)
                {
                    if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            return false;
        }
    }
}
