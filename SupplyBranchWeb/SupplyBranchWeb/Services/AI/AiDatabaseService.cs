using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using SupplyBranchWeb.Helpers;

namespace SupplyBranchWeb.Services.AI
{
    /// <summary>
    /// Result of one Phase 10 database-explorer turn. Either <see cref="Tool"/> is set (handled by the
    /// existing chat pipeline) or the provider failed while planning and the caller returns a provider
    /// failure turn.
    /// </summary>
    public sealed class AiDatabaseTurn
    {
        public AiToolOutcome? Tool { get; init; }

        public bool ProviderFailed { get; init; }

        public string Category { get; init; } = string.Empty;

        public string Message { get; init; } = string.Empty;

        public int? StatusCode { get; init; }

        public int? RetryAfterSeconds { get; init; }

        public long LatencyMs { get; init; }
    }

    /// <summary>
    /// Phase 10: administrator-only READ-ONLY database explorer layered AFTER all existing Phase 4-9
    /// routes. The model never writes SQL and never picks raw SQL: it returns a structured query plan
    /// which the server validates against the live schema catalogue and turns into a parameterized
    /// SELECT. Restricted columns (password/secret/token/hash-like, e.g. UsersInfo.Password) are never
    /// listed to the planner, never expanded by "*" and rejected if named. Schema questions (list
    /// tables/views, columns of a named relation) are answered deterministically with no provider call.
    /// All outcomes are audit logged without user text, filter values or secrets.
    /// </summary>
    public sealed class AiDatabaseService
    {
        public const string ToolName = "database_explorer";
        public const string SourceLabel = "Database explorer (read-only, admin)";

        private const int CommandTimeoutSeconds = 8;
        private const int MaxCellCharacters = 160;
        private const int MaxDataCharacters = 14000;
        private const int MaxDeterministicCharacters = 6000;
        private const int PlannerMaxOutputTokens = 900;

        private const string PermissionDeniedReply =
            "The read-only database explorer is available to administrators only. Your account can still use the predefined read-only lookups, drafts and other assistant features allowed by your permissions.";

        private const string BlockedColumnReply =
            "Restricted columns such as passwords, tokens, secrets and hashes are never available through the assistant or the database explorer. Please ask about non-restricted columns instead.";

        private const string RawSqlReply =
            "Raw SQL and data-changing statements are not allowed. The database explorer only runs safe read-only queries built by the app from approved tables, columns and filters.";

        private const string InvalidPlanReply =
            "I could not turn that question into a safe read-only database query. Please ask more specifically, for example: \"How many indents are in IndentMaster?\" or \"List tables in database\".";

        private const string UnsupportedReply =
            "That question cannot be answered by the read-only database explorer. It only reads data with safe, server-built queries; it never changes data, approves, issues or deletes anything. Try asking for a specific table, count, list or columns instead.";

        private const string SchemaFailedReply =
            "The read-only database explorer could not read the database schema right now. Please try again later, or use the normal screens in the app.";

        private const string QueryFailedReply =
            "The read-only database query could not be completed right now. Please try again later, or use the normal screens in the app.";

        private const string PlanningFailedReply =
            "The read-only database query could not be planned right now. Nothing was changed. Please try again later, or use the normal screens in the app.";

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

        private static readonly Regex SchemaWordRegex = new(
            @"\b(database|db|schema|tables?|columns?|fields?|records?|rows?)\b",
            RegexFlags);

        private static readonly Regex DataSignalRegex = new(
            @"\b(kitne|kitni|kitna|kitnay|how\s+many|count|total|list|show|dikhao|dikha|batao|bata|bataiye|bataye|sabse\s+zyada|highest|most|top|average|avg|sum|min|minimum|max|maximum|details?|search|find|dhund\w*|dhond\w*|nikalo|nikal\s+do|all|sab|kaunse|kaunsi|which)\b",
            RegexFlags);

        private static readonly Regex EntityNounRegex = new(
            @"\b(users?|user\s+accounts?|offices?|files?|indents?|suppl(?:y|ies)|stock|stamps?|commemorative|invoices?|returns?|roles?|modules?|zones?|categories|category|denominations?|bureaus?|bureau|transactions?|designs?|issues?|entries|entry|records?|rows?|data|demands?|sales?|stationery|items?|tasks?|permissions?|access|tables?|views?|relations?)\b",
            RegexFlags);

        private static readonly Regex DistinctiveRelationRegex = new(
            @"\b(?:AcknowldeType|CommStamp|DbVersion|DemandDetail|DemandMaster|DispatchType|FileIndex2?|FileType|IndentDetail|IndentMaster|InvoiceRegister|IssueMaleList|OfficeZone|PendingInvoice|PhilatelicSupply|PhilitelicBuearu|SaleReturnDetail|SaleReturnMaster|SaleReturnStock|SignatureAuthority|SinglMaleList|StampCategory|StampImage|StationeryItems|StationeryTransactions|StockAdjustment|StockMaster|StockPhilQuantity|StockPrice|StockStationeryQuantity|StockTransaction|SupplyDetail|SupplyMaster|SupplyType|SystemModules|ToDoList|UnitConversionMaster|UserModuleAccess|UserRoles|UsersInfo|vw_?\w+)\b",
            RegexFlags);

        private static readonly Regex SensitiveTokenRegex = new(
            @"\b(password|passwords|passwd|pwd|secret|secrets|token|tokens|salt|hash|hashes|api[\s_-]?key|private[\s_-]?key)\b",
            RegexFlags);

        private static readonly Regex RawSqlMessageRegex = new(
            @"\bselect\s+(?:\*|count\s*\([^)]*\)|top\s+\d+\s+[A-Za-z0-9_\[\]\*, ]+|[A-Za-z_][A-Za-z0-9_\[\]]*(?:\s*,\s*[A-Za-z_][A-Za-z0-9_\[\]]*)*)\s+from\b|\binsert\s+into\b|\bupdate\s+[A-Za-z_\[\]\w]+\s+set\b|\bdelete\s+from\b|\bdrop\s+(?:table|database|view)\b|\balter\s+table\b|\btruncate\s+table\b|\bcreate\s+(?:table|view|procedure|login|user)\b|\bexec(?:ute)?\s+[A-Za-z_]\w*|\bxp_\w+|\bsp_\w+|\binformation_schema\b|\bsysobjects\b|\bsys\.tables\b|\bunion\s+select\b|;\s*(?:drop|delete|update|insert)\b",
            RegexFlags | RegexOptions.Singleline);

        private static readonly Regex ColumnWordRegex = new(@"\b(columns?|fields?|structure)\b", RegexFlags);
        private static readonly Regex TablesWordRegex = new(@"\b(tables?|views?|relations?)\b", RegexFlags);
        private static readonly Regex SchemaContextRegex = new(@"\b(database|db|schema)\b", RegexFlags);

        private readonly DBHelper _db;
        private readonly PermissionService _permissions;
        private readonly ICurrentUserService _currentUser;
        private readonly ILogger<AiDatabaseService> _logger;

        public AiDatabaseService(
            DBHelper db,
            PermissionService permissions,
            ICurrentUserService currentUser,
            ILogger<AiDatabaseService> logger)
        {
            _db = db;
            _permissions = permissions;
            _currentUser = currentUser;
            _logger = logger;
        }

        /// <summary>
        /// Conservative explorer trigger: how-to/definition, approve/issue and plain conversation messages
        /// return false. True when the message names the schema/data explicitly (database, table, columns,
        /// records, rows, a real relation name, raw SQL), or combines a strong list/count/aggregate word
        /// with an entity noun. The existing Phase 4-9 routes run BEFORE this and keep their messages.
        /// </summary>
        public static bool IsExplorerIntent(string? message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return false;

            string lower = message.Trim().ToLowerInvariant();

            if (ApproveRequestRegex.IsMatch(lower) || IssueRequestRegex.IsMatch(lower))
                return false;

            bool rawSql = RawSqlMessageRegex.IsMatch(lower);
            bool strong = SchemaWordRegex.IsMatch(lower) || DistinctiveRelationRegex.IsMatch(lower) || rawSql;
            if (HowToRegex.IsMatch(lower) && !strong)
                return false;

            if (strong)
                return true;

            return DataSignalRegex.IsMatch(lower) && EntityNounRegex.IsMatch(lower);
        }

        public async Task<AiDatabaseTurn> PrepareAsync(string? userMessage, IAiProvider provider, CancellationToken cancellationToken)
        {
            long started = Stopwatch.GetTimestamp();
            string user = _currentUser.UserName ?? string.Empty;
            if (string.IsNullOrWhiteSpace(user))
                user = "(unknown)";

            string message = (userMessage ?? string.Empty).Trim();
            if (message.Length == 0 || !IsExplorerIntent(message))
                return new AiDatabaseTurn();

            string lower = message.ToLowerInvariant();

            // Admin-only gate. Non-admin users keep every existing module lookup, draft and action.
            if (!_permissions.IsAuthenticated || !_permissions.IsAdmin)
            {
                Audit("permission_denied", "-", 0, user, started);
                return Deterministic("permission_denied", PermissionDeniedReply, "Permission required");
            }

            // Restricted-column requests are refused before any provider call.
            if (SensitiveTokenRegex.IsMatch(lower))
            {
                Audit("blocked_column", "-", 0, user, started);
                return Deterministic("blocked_column", BlockedColumnReply, "Restricted column requested");
            }

            // Raw SQL requests are refused before any provider call; the model never runs SQL.
            if (RawSqlMessageRegex.IsMatch(lower))
            {
                Audit("blocked_sql", "-", 0, user, started);
                return Deterministic("blocked_sql", RawSqlReply, "Raw SQL not allowed");
            }

            AiDatabaseCatalog catalog;
            try
            {
                catalog = AiDatabaseCatalog.Get(_db);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI database explorer could not load the schema catalogue for {User}.", user);
                Audit("error", "-", 0, user, started);
                return Deterministic("error", SchemaFailedReply, "Schema unavailable");
            }

            // Deterministic schema catalogue questions need zero provider calls.
            if (TryAnswerSchemaQuestion(message, lower, catalog, user, started, out AiDatabaseTurn? schemaTurn))
                return schemaTurn!;

            var request = new AiChatRequest
            {
                SystemPrompt = catalog.PlannerPrompt,
                Messages = new List<AiChatMessage> { new() { Role = "user", Content = "User question: " + message } },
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
                _logger.LogError(ex, "AI database planner call failed for {User}.", user);
                Audit("provider_error", "-", 0, user, started);
                return Deterministic("error", PlanningFailedReply, "Planning failed");
            }

            if (!result.Success)
            {
                Audit("provider_failed", "-", 0, user, started);
                return new AiDatabaseTurn
                {
                    ProviderFailed = true,
                    Category = AiResponseParsing.Category(result.ErrorKind),
                    Message = result.ErrorMessage,
                    StatusCode = result.StatusCode,
                    RetryAfterSeconds = result.RetryAfterSeconds,
                    LatencyMs = result.LatencyMs
                };
            }

            if (!TryParseJsonObject(result.Text, out JsonElement plan))
            {
                if (RawSqlMessageRegex.IsMatch(result.Text ?? string.Empty))
                {
                    Audit("blocked_sql", "-", 0, user, started);
                    return Deterministic("blocked_sql", RawSqlReply, "Raw SQL not allowed");
                }
                Audit("invalid_plan", "-", 0, user, started);
                return Deterministic("invalid_plan", InvalidPlanReply, "Invalid plan");
            }

            if (TryProp(plan, "unsupported", out JsonElement unsupportedEl) &&
                unsupportedEl.ValueKind == JsonValueKind.True)
            {
                Audit("unsupported", "-", 0, user, started);
                return Deterministic("unsupported", UnsupportedReply, "Not answerable from schema");
            }

            if (HasRawSqlKey(plan))
            {
                Audit("blocked_sql", "-", 0, user, started);
                return Deterministic("blocked_sql", RawSqlReply, "Raw SQL not allowed");
            }

            AiPlanBuildResult built = AiDatabaseQueryBuilder.Build(catalog, plan);
            if (built.Status == AiPlanStatus.BlockedSensitive)
            {
                Audit("blocked_column", built.RelationName.Length > 0 ? built.RelationName : "-", 0, user, started);
                return Deterministic("blocked_column", BlockedColumnReply, "Restricted column requested");
            }
            if (built.Status != AiPlanStatus.Ok)
            {
                _logger.LogWarning(
                    "AI database planner plan rejected for {User}: reason={Reason}.",
                    user, built.FailureCode);
                Audit("invalid_plan", "-", 0, user, started);
                return Deterministic("invalid_plan", InvalidPlanReply, "Invalid plan");
            }

            return await RunPlanAsync(built, user, started, cancellationToken);
        }

        // ------------------------------------------------------------------
        // Deterministic schema questions (0 provider calls)
        // ------------------------------------------------------------------

        private bool TryAnswerSchemaQuestion(
            string message,
            string lower,
            AiDatabaseCatalog catalog,
            string user,
            long started,
            out AiDatabaseTurn? turn)
        {
            turn = null;
            List<AiDbRelation> named = FindNamedRelations(message, catalog);
            bool wantsColumns = ColumnWordRegex.IsMatch(lower);
            bool wantsTables = TablesWordRegex.IsMatch(lower);

            if (named.Count > 0 && wantsColumns)
            {
                string reply = BuildColumnsReply(named);
                string relationName = named[0].Name;
                int readable = named.Sum(r => r.ReadableColumnCount);
                Audit("ok", relationName, readable, user, started);
                string detail = named.Count == 1
                    ? $"Schema columns - {relationName}"
                    : $"Schema columns - {relationName} + {named.Count - 1} more";
                turn = new AiDatabaseTurn
                {
                    Tool = AiToolOutcome.DeterministicWithSource(
                        ToolName, "ok", reply,
                        new AiChatSource { Tool = ToolName, Label = SourceLabel, Detail = detail, Rows = readable, VerifiedSummary = true })
                };
                return true;
            }

            if (wantsTables && (SchemaContextRegex.IsMatch(lower) || (named.Count == 0 && DataSignalRegex.IsMatch(lower))))
            {
                string reply = BuildRelationsReply(catalog);
                Audit("ok", "-", catalog.RelationList.Count, user, started);
                int rows = catalog.RelationList.Count;
                turn = new AiDatabaseTurn
                {
                    Tool = AiToolOutcome.DeterministicWithSource(
                        ToolName, "ok", reply,
                        new AiChatSource
                        {
                            Tool = ToolName,
                            Label = SourceLabel,
                            Detail = $"Schema - {catalog.TableCount} tables, {catalog.ViewCount} views",
                            Rows = rows,
                            VerifiedSummary = true
                        })
                };
                return true;
            }

            if (named.Count == 0 && wantsColumns && SchemaContextRegex.IsMatch(lower))
            {
                string hidden = catalog.HiddenColumnCount > 0
                    ? $" {catalog.HiddenColumnCount} restricted column(s) are hidden and never available."
                    : string.Empty;
                string reply =
                    $"Read-only database schema: {catalog.TableCount} tables, {catalog.ViewCount} views and {catalog.ReadableColumnCount} readable columns.{hidden} " +
                    "Ask for the columns of a specific table, for example: \"UsersInfo ke columns dikhao\", or ask \"List tables in database\".";
                Audit("ok", "-", catalog.ReadableColumnCount, user, started);
                turn = new AiDatabaseTurn
                {
                    Tool = AiToolOutcome.DeterministicWithSource(
                        ToolName, "ok", reply,
                        new AiChatSource
                        {
                            Tool = ToolName,
                            Label = SourceLabel,
                            Detail = $"Schema - {catalog.ReadableColumnCount} readable columns",
                            Rows = catalog.ReadableColumnCount,
                            VerifiedSummary = true
                        })
                };
                return true;
            }

            return false;
        }

        private static string BuildRelationsReply(AiDatabaseCatalog catalog)
        {
            var sb = new StringBuilder();
            sb.Append("Read-only database schema: ").Append(catalog.TableCount).Append(" tables and ")
                .Append(catalog.ViewCount).Append(" views (schema dbo). Restricted columns are hidden and raw SQL is not allowed.").AppendLine();
            sb.Append("Tables: ");
            sb.AppendLine(string.Join(", ", catalog.RelationList
                .Where(r => !r.IsView)
                .Select(r => r.Name + " (" + r.ReadableColumnCount.ToString(CultureInfo.InvariantCulture) + ")")));
            sb.Append("Views: ");
            sb.AppendLine(string.Join(", ", catalog.RelationList
                .Where(r => r.IsView)
                .Select(r => r.Name + " (" + r.ReadableColumnCount.ToString(CultureInfo.InvariantCulture) + ")")));
            sb.Append("Ask for the columns of a specific table, for example: \"UsersInfo ke columns dikhao\". Numbers in brackets are readable columns per relation.");
            return sb.ToString();
        }

        private static string BuildColumnsReply(IReadOnlyList<AiDbRelation> relations)
        {
            var sb = new StringBuilder();
            int shownRelations = 0;
            foreach (AiDbRelation relation in relations)
            {
                if (shownRelations >= 5)
                    break;
                if (shownRelations > 0)
                    sb.AppendLine();
                sb.Append(relation.IsView ? "View " : "Table ").Append(relation.Name)
                    .Append(" - ").Append(relation.Description).AppendLine(":");
                sb.Append("Columns (").Append(relation.ReadableColumnCount).Append("): ");
                sb.Append(string.Join(", ", relation.Columns
                    .Where(c => !c.IsSensitive)
                    .Select(c => c.Name + " " + c.DataType)));
                if (relation.HiddenColumnCount > 0)
                    sb.Append(" | ").Append(relation.HiddenColumnCount).Append(" restricted column(s) hidden");
                sb.AppendLine();
                shownRelations++;
            }
            if (relations.Count > shownRelations)
                sb.Append("Ask for the remaining relations one at a time to see their columns.");
            return sb.ToString().TrimEnd();
        }

        private static List<AiDbRelation> FindNamedRelations(string message, AiDatabaseCatalog catalog)
        {
            var found = new List<AiDbRelation>();
            foreach (AiDbRelation relation in catalog.RelationList.OrderByDescending(r => r.Name.Length))
            {
                string pattern = @"(?<![A-Za-z0-9_])" + Regex.Escape(relation.Name) + @"(?![A-Za-z0-9_])";
                if (!Regex.IsMatch(message, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    continue;

                if (IsGenericRelationName(relation.Name))
                {
                    string genericPattern =
                        @"(?<![A-Za-z0-9_])(?:" + Regex.Escape(relation.Name) + @"\s+(?:table|view)|(?:table|view)\s+" + Regex.Escape(relation.Name) + @")(?![A-Za-z0-9_])";
                    if (!Regex.IsMatch(message, genericPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                        continue;
                }
                found.Add(relation);
            }
            return found;
        }

        private static bool IsGenericRelationName(string name) =>
            name.Equals("BPS", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Design", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Denomination", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Office", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Roles", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Status", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Type", StringComparison.OrdinalIgnoreCase);

        // ------------------------------------------------------------------
        // Execute the validated, server-built SELECT and format the result
        // ------------------------------------------------------------------

        private async Task<AiDatabaseTurn> RunPlanAsync(
            AiPlanBuildResult plan,
            string user,
            long started,
            CancellationToken cancellationToken)
        {
            var rows = new List<string[]>();
            try
            {
                using SqlConnection con = _db.GetConnection();
                await con.OpenAsync(cancellationToken);
                using SqlCommand cmd = new SqlCommand(plan.Sql, con) { CommandTimeout = CommandTimeoutSeconds };
                foreach (SqlParameter parameter in plan.Parameters)
                    cmd.Parameters.Add(parameter);

                using SqlDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    var cells = new string[reader.FieldCount];
                    for (int i = 0; i < reader.FieldCount; i++)
                        cells[i] = FormatCell(reader.IsDBNull(i) ? null : reader.GetValue(i));
                    rows.Add(cells);
                    if (rows.Count >= plan.Limit)
                        break;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Read-only AI database explorer query failed for {User} (relation={Relation}).", user, plan.RelationName);
                Audit("error", plan.RelationName, 0, user, started);
                return Deterministic("error", QueryFailedReply, "Query failed");
            }

            if (rows.Count == 0)
            {
                Audit("no_data", plan.RelationName, 0, user, started);
                string noDataReply = $"No matching records were found in the Supply Branch database for that read-only query ({plan.Description}).";
                return new AiDatabaseTurn
                {
                    Tool = AiToolOutcome.DeterministicWithSource(
                        ToolName, "no_data", noDataReply,
                        new AiChatSource
                        {
                            Tool = ToolName,
                            Label = SourceLabel,
                            Detail = plan.Description + " - No matching records",
                            Rows = 0,
                            VerifiedSummary = true
                        })
                };
            }

            // Build the row text within the hard data cap, keeping only rows that fit.
            var shown = new List<string[]>();
            var dataLines = new List<string>();
            var deterministicLines = new List<string>();
            int dataBudget = MaxDataCharacters;
            foreach (string[] cells in rows)
            {
                string dataLine = (shown.Count + 1).ToString(CultureInfo.InvariantCulture) + ". " + string.Join(" | ", cells);
                string detLine = (shown.Count + 1).ToString(CultureInfo.InvariantCulture) + ". " + string.Join(" | ",
                    cells.Select((cell, index) =>
                    {
                        string label = index < plan.OutputLabels.Count ? plan.OutputLabels[index] : "Value";
                        return label + ": " + cell;
                    }));
                if (shown.Count > 0 && dataLine.Length + 2 > dataBudget)
                    break;
                shown.Add(cells);
                dataLines.Add(dataLine);
                deterministicLines.Add(detLine);
                dataBudget -= dataLine.Length + 2;
            }
            bool capped = shown.Count < rows.Count;

            var data = new StringBuilder();
            data.AppendLine("TOOL DATA (read-only result from the Supply Branch database; these are the only live facts for this reply):");
            data.AppendLine("Tool: database_explorer");
            data.Append("Scope: ").AppendLine(plan.Description);
            data.Append("Columns: ").AppendLine(string.Join(" | ", plan.OutputLabels));
            if (plan.Note.Length > 0)
                data.Append("Note: ").AppendLine(plan.Note);
            data.Append("Rows returned: ").Append(shown.Count.ToString(CultureInfo.InvariantCulture))
                .Append(" (row limit ").Append(plan.Limit.ToString(CultureInfo.InvariantCulture)).AppendLine(")");
            if (capped)
                data.AppendLine("Note: additional rows were omitted by the display limit.");
            data.AppendLine("Rows:");
            foreach (string line in dataLines)
                data.AppendLine(line);
            data.Append("Note: NULL means no value. Restricted columns are never included.");

            var deterministic = new StringBuilder();
            deterministic.Append("Read-only database result (").Append(plan.Description).Append(", ")
                .Append(shown.Count.ToString(CultureInfo.InvariantCulture))
                .Append(shown.Count == 1 ? " row" : " rows")
                .Append(capped ? ", display capped" : string.Empty).AppendLine("):");
            int detLength = deterministic.Length;
            foreach (string line in deterministicLines)
            {
                if (detLength + line.Length + 2 > MaxDeterministicCharacters)
                {
                    deterministic.AppendLine("... additional rows are not shown here.");
                    break;
                }
                deterministic.AppendLine(line);
                detLength += line.Length + 2;
            }
            deterministic.Append("Read-only query built by the app; restricted columns are never included.");

            Audit("ok", plan.RelationName, shown.Count, user, started);
            string detail = $"{plan.Description} - {shown.Count.ToString(CultureInfo.InvariantCulture)} row(s)" + (capped ? " (capped)" : string.Empty);
            return new AiDatabaseTurn
            {
                Tool = AiToolOutcome.WithData(
                    ToolName,
                    data.ToString(),
                    deterministic.ToString(),
                    new AiChatSource
                    {
                        Tool = ToolName,
                        Label = SourceLabel,
                        Detail = detail,
                        Rows = shown.Count,
                        VerifiedSummary = false
                    })
            };
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------

        private AiDatabaseTurn Deterministic(string outcome, string reply, string sourceDetail) => new()
        {
            Tool = AiToolOutcome.DeterministicWithSource(
                ToolName,
                outcome,
                reply,
                new AiChatSource
                {
                    Tool = ToolName,
                    Label = SourceLabel,
                    Detail = sourceDetail,
                    Rows = 0,
                    VerifiedSummary = true
                })
        };

        private void Audit(string outcome, string relation, int rows, string user, long startedTimestamp)
        {
            long elapsedMs = (long)Stopwatch.GetElapsedTime(startedTimestamp).TotalMilliseconds;
            _logger.LogInformation(
                "AI tool audit: user={User}, tool=database_explorer, outcome={Outcome}, relation={Relation}, rows={Rows}, durationMs={DurationMs}, timestampUtc={Timestamp:o}.",
                user, outcome, relation, rows, elapsedMs, DateTimeOffset.UtcNow);
        }

        private static string FormatCell(object? value)
        {
            if (value == null || value is DBNull)
                return "NULL";

            string text;
            switch (value)
            {
                case DateTime dateTime:
                    text = dateTime.TimeOfDay == TimeSpan.Zero
                        ? dateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                        : dateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                    break;
                case DateTimeOffset offset:
                    text = offset.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                    break;
                case bool boolean:
                    text = boolean ? "Yes" : "No";
                    break;
                case decimal number:
                    text = number.ToString(CultureInfo.InvariantCulture);
                    break;
                case double dbl:
                    text = dbl.ToString("0.############", CultureInfo.InvariantCulture);
                    break;
                case float flt:
                    text = flt.ToString("0.######", CultureInfo.InvariantCulture);
                    break;
                case byte[]:
                    text = "[binary omitted]";
                    break;
                default:
                    text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
                    break;
            }

            var clean = new StringBuilder(text.Length);
            foreach (char ch in text)
                clean.Append(char.IsControl(ch) ? ' ' : ch);
            text = clean.ToString().Trim();
            if (text.Length > MaxCellCharacters)
                text = text[..(MaxCellCharacters - 3)] + "...";
            return text;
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
