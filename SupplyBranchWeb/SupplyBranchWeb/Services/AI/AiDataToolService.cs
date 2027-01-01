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
    /// Phase 4: predefined read-only database tools for the AI Assistant.
    /// The app (not the model) decides when a lookup runs, extracts and validates the arguments, reuses
    /// the existing IndentDAL/OfficeDAL SELECT queries and enforces the existing Indent Details
    /// permissions (IndentEntryer, IndentCorrection or SupplySearch; admin bypass). The model never
    /// writes SQL and cannot insert, update or delete anything. Every run is audit-logged (user, tool,
    /// outcome, matched office/indent id, row count, duration and UTC timestamp) without logging the
    /// user's message text.
    /// </summary>
    public sealed class AiDataToolService
    {
        public const string IndentRegisterLabel = "Indent register (read-only)";
        public const string IndentContextSessionKey = "sb_ai_indent_context";

        private const int MaxIndentContextAgeMinutes = 120;

        private const string ToolLastIndent = "last_indent";
        private const string ToolIndentSearch = "indent_search";
        private const string ToolListIndents = "list_indents";
        private const string ToolIndentBalance = "indent_balance";

        // Phase 9: deterministic follow-up on the indent the user last looked at ("tum dubara dekho
        // database main maujood h", "iska supply aur balance batao"). Runs before the Phase 7 supply
        // lookups because such messages usually have no "indent" keyword.
        private static readonly Regex FollowUpRecheckRegex = new(
            @"\b(dubara|dobara|dubarah|phir\s+se|phirse|again|recheck|re-check|check\s+again|dekh\s+lo|dekho|dekhain|dekh\s+le)\b|\bdatabase\s+(?:main|mein|me)\b|\b(maujood|mojood|moujood)\b|\bexists?\b",
            RegexFlags);

        private static readonly Regex FollowUpBalanceRegex = new(
            @"\b(balance|balances|baqi|baaqi|baqaya|bacha|bachi|bache|remaining|remain|left|bakia)\b",
            RegexFlags);

        private static readonly Regex FollowUpSupplyRegex = new(
            @"\b(suppl(y|ied|ies|ying)|supplied)\b",
            RegexFlags);

        private static readonly Regex FollowUpReferentialRegex = new(
            @"\b(is|iss|iska|iski|iskay|isay|ise|us|uska|uski|usay|use|ye|yeh|yehi|yahi|this|that|it|its|same|remembered|wahi|wohi)\b",
            RegexFlags);

        private static readonly Regex FollowUpSignalRegex = new(
            @"\b(batao|bata|bataen|bataein|bataiye|bataon|batan|dikhao|dikha|dikhaen|dikhaiye|show|tell|check|kitna|kitne|kitni|kitnay|how\s+much|how\s+many|kya|kia|status|details?|view|see|dekho|dekhain)\b",
            RegexFlags);

        // Anything that clearly belongs to another route: stock / PS / invoices / sale returns / drafts,
        // how-to and definition questions, approve / issue requests and unrelated "balance" phrases.
        private static readonly Regex FollowUpExcludeRegex = new(
            @"\bstocks?\b|\b(ps|postal\s*stamps?|ps\s+files?|ps\s+branch|philatelic|bureau|sale\s*returns?|invoices?|drafts?)\b|\b(kaise|kesay|kese|how\s+to|how\s+do|how\s+can|how\s+does|explain|explanation|difference|differences|define|definition|meaning|matlab|versus|vs|tarika|tareeqa|method|steps|process)\b|\b(kya\s+hai|kya\s+hain|kia\s+hai|kia\s+hain|what\s+is|what\s+are)\b|\b(approve|approves|approved|approving|approval|manzoor|manzoori)\b|\b(issue|issues)\s+(kar\w*|ker\w*|kr\w*|kij\w*|de\w*|do|dena|this|that|the|it)\b|\bjari\s+(kar\w*|kij\w*|do|dena|dein)\b|\b(leave|salary|account|bank|payment|budget|fund|loan)\b",
            RegexFlags);

        // "indent 323-2", "indent #40050": a numeric indent reference that the Phase 4 tools do not
        // parse themselves (they need "indent no/number X" or a quoted/slash token).
        private static readonly Regex FollowUpIndentNumberRegex = new(
            @"\bindents?\s*(?:no\.?|number|#|id)?\s*[:#\-]?\s*([a-z0-9/\-.]*\d[a-z0-9/\-.]*)",
            RegexFlags);

        private const int MaxListRows = 10;
        private const int MaxNumberMatches = 5;
        private const int MaxAmbiguousOffices = 5;
        private const int MaxCandidateLength = 80;
        private const int MaxRemarksLength = 120;

        private static readonly string[] IndentViewModules = { "IndentEntryer", "IndentCorrection", "SupplySearch" };

        private static readonly RegexOptions RegexFlags =
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        private static readonly Regex IndentKeywordRegex = new(@"\bindents?\b", RegexFlags);

        // How-to / conceptual questions ("indent kaise banayein", "explain the difference...") stay plain chat.
        private static readonly Regex HowToRegex = new(
            @"\b(kaise|kesay|kese|how\s+to|how\s+do|how\s+can|how\s+does|explain|explanation|difference|differences|define|definition|meaning|matlab|versus|vs)\b",
            RegexFlags);

        private static readonly Regex LastRegex = new(
            @"\b(last|latest|recent|newest|final|previous|pichla|pichhla|pichle|pichli|aakhri|akhri|aakhiri|aakhari|آخری|پچھلا|پچھلی)\b",
            RegexFlags);

        private static readonly Regex PluralIndentsRegex = new(@"\bindents\b", RegexFlags);

        private static readonly Regex StrongListRegex = new(
            @"\b(list|all|show|dikhao|dikha|dikhaen|dikhaiye|search|find|kitne|kitni|kitna|how\s+many|count|ginti)\b",
            RegexFlags);

        private static readonly Regex WeakListRegex = new(
            @"\b(batao|bata|bataen|bataein|bataiye|chahiye|see|check|details|detail|view|history)\b",
            RegexFlags);

        private static readonly Regex WordRegex = new(@"[a-z0-9]+(?:\.[a-z0-9]+)*", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex ExplicitIndentNoRegex = new(
            @"\bindent\s*(?:no\.?|number|#|id)\s*[:#\-]?\s*([A-Za-z0-9][A-Za-z0-9/\-.]{2,})",
            RegexFlags);

        private static readonly Regex QuotedRegex = new("[\"“”'‘’]([^\"“”'‘’]{3,80})[\"“”'‘’]", RegexFlags);

        private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        // Words that carry no office-name signal (Roman Urdu / English question filler + field names).
        // Words that also appear in office names ("office", "officer") are dropped from both sides.
        private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
        {
            "a", "an", "the", "of", "for", "to", "in", "on", "at", "by", "from", "with", "and", "or", "is", "are",
            "was", "were", "be", "been", "being", "this", "that", "these", "those", "it", "its", "as", "if", "then",
            "than", "there", "here", "office", "officer", "offices", "officers",
            "ka", "ki", "ke", "ko", "se", "mein", "me", "main", "mai", "ne", "na", "nhi", "nahi", "ha", "hai", "hain",
            "ho", "hoon", "he", "hen", "aur", "ya", "bhi", "toh", "to", "jo", "wo", "woh", "yeh", "ye", "us", "ap",
            "aap", "apka", "apki", "apke", "please", "plz", "mujhe", "muje", "mery", "mera", "meri", "meray", "apna",
            "apni", "apne", "batao", "bata", "bataen", "bataein", "bataiye", "dein", "do", "dijiye", "kar", "karo",
            "karein", "karna", "karen", "karke", "chahiye", "chahta", "chahti",
            "show", "list", "find", "search", "get", "give", "tell", "my", "all", "recent", "latest", "last", "newest",
            "final", "previous", "pichla", "pichhla", "pichle", "pichli", "aakhri", "akhri", "aakhiri", "aakhari",
            "dikhao", "dikha", "dikhaen", "dikhaiye", "view", "see", "check", "details", "detail", "full", "complete",
            "record", "records", "history", "indent", "indents", "indentno", "indenting",
            "denomination", "denominations", "quantity", "quantities", "qty", "kitni", "kitne", "kitna", "kitnay",
            "kitny", "how", "many", "much", "number", "numbers", "no", "count", "ginti", "total", "status", "remarks",
            "remark", "date", "dates", "tareekh", "updated", "what", "whats", "which", "who", "when", "where", "why",
            "about", "bare", "baray", "baare", "regarding", "related", "kya", "kia", "kab", "kahan", "kaise", "kesay",
            "matlab", "meaning", "versus", "vs"
        };

        private readonly PermissionService _permissions;
        private readonly ICurrentUserService _currentUser;
        private readonly IndentDAL _indentDal;
        private readonly OfficeDAL _officeDal;
        private readonly AiMemoryService _memory;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly ILogger<AiDataToolService> _logger;

        public AiDataToolService(
            PermissionService permissions,
            ICurrentUserService currentUser,
            IndentDAL indentDal,
            OfficeDAL officeDal,
            AiMemoryService memory,
            IHttpContextAccessor httpContextAccessor,
            ILogger<AiDataToolService> logger)
        {
            _permissions = permissions;
            _currentUser = currentUser;
            _indentDal = indentDal;
            _officeDal = officeDal;
            _memory = memory;
            _httpContextAccessor = httpContextAccessor;
            _logger = logger;
        }

        private const string PermissionDeniedReply =
            "Your account does not have permission to view indent records in Supply Branch. Indent lookup uses the same permission as the Indent Details screen (Indent Entryer, Indent Correction or Supply Search module). Please contact an administrator if you need this access.";

        private const string LookupFailedReply =
            "The read-only indent lookup could not be completed right now. Please try again later, or open the Indent screen in the app.";

        /// <summary>
        /// Returns null when the message is not an indent data request (plain chat). Otherwise runs the
        /// matching predefined read-only lookup. Never throws for lookup failures.
        /// </summary>
        public AiToolOutcome? TryRun(string? message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return null;

            string trimmed = message.Trim();
            string lower = trimmed.ToLowerInvariant();

            if (!IndentKeywordRegex.IsMatch(lower) && !trimmed.Contains("انڈینٹ", StringComparison.Ordinal))
                return null;

            if (HowToRegex.IsMatch(lower))
                return null;

            string? candidate = ExtractIndentNumberCandidate(trimmed);
            if (candidate != null)
                return RunByNumber(candidate);

            bool plural = PluralIndentsRegex.IsMatch(lower);
            if (LastRegex.IsMatch(lower) && !plural)
                return RunLastIndent(trimmed);

            if (plural || StrongListRegex.IsMatch(lower))
                return RunListIndents(trimmed, null);

            if (WeakListRegex.IsMatch(lower))
            {
                OfficeResolution resolution = ResolveOffice(trimmed, LoadOffices());
                if (resolution.Kind == OfficeMatchKind.None)
                    return null;

                return RunListIndents(trimmed, resolution);
            }

            return null;
        }

        /// <summary>
        /// Phase 9: deterministic follow-up for the indent the user last looked at ("tum dubara dekho
        /// database main maujood h", "iska supply aur balance batao", "balance kitna hai"). Runs a fresh
        /// read-only query against vwIndentBalance + SupplyMaster every time (no provider call, no cached
        /// figures) using the indent remembered in this session or, for a new chat, the last indent saved
        /// in the user's persistent memory. Returns null when the message is not such a follow-up or
        /// when no indent is remembered, so every other route keeps working exactly as before.
        /// </summary>
        public AiToolOutcome? TryRunFollowUp(string? message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return null;

            string trimmed = message.Trim();
            string lower = trimmed.ToLowerInvariant();

            if (FollowUpExcludeRegex.IsMatch(lower))
                return null;

            // Explicit indent references that Phase 4 parses itself ("indent no X", "indent search by a
            // slash number") stay with Phase 4 - its details reply now also carries supply vs balance.
            string? p4Candidate = ExtractIndentNumberCandidate(trimmed);
            if (p4Candidate != null && IndentKeywordRegex.IsMatch(lower))
                return null;

            // "Treasury Office Quetta ka last indent ..." / "... ke indents ..." are Phase 4 office
            // lookups, not a follow-up on the indent the user happened to view earlier.
            if (IndentKeywordRegex.IsMatch(lower) && PluralIndentsRegex.IsMatch(lower))
                return null;

            if (IndentKeywordRegex.IsMatch(lower) &&
                LastRegex.IsMatch(lower) &&
                !FollowUpReferentialRegex.IsMatch(lower))
            {
                return null;
            }

            string? reference = p4Candidate;
            if (reference == null)
            {
                Match numberRef = FollowUpIndentNumberRegex.Match(lower);
                if (numberRef.Success)
                    reference = CleanCandidate(numberRef.Groups[1].Value);
            }

            bool hasRecheck = FollowUpRecheckRegex.IsMatch(lower);
            bool hasBalance = FollowUpBalanceRegex.IsMatch(lower);
            bool hasSupply = FollowUpSupplyRegex.IsMatch(lower);
            bool hasReferential = FollowUpReferentialRegex.IsMatch(lower);
            bool hasSignal = FollowUpSignalRegex.IsMatch(lower);

            if (!hasRecheck && !hasBalance && !(hasSupply && hasReferential && hasSignal))
                return null;

            // Without any remembered / referenced indent the message is not a follow-up: leave it to the
            // existing routes (Phase 7 lookups, Phase 4 tools or plain chat).
            if (reference == null && GetRememberedIndent() == null && GetPersistentRememberedIndent() == null)
                return null;

            return RunIndentBalanceFollowUp(reference);
        }

        private AiToolOutcome? RunIndentBalanceFollowUp(string? reference)
        {
            const string tool = ToolIndentBalance;
            long started = Stopwatch.GetTimestamp();

            if (!HasIndentAccess())
                return Denied(tool, started);

            try
            {
                int officeId;
                int indentId;

                if (reference != null)
                {
                    string term = reference.Length > MaxCandidateLength ? reference[..MaxCandidateLength] : reference;
                    DataTable matches = _indentDal.SearchIndent(null, null, null, null, term);
                    if (matches.Rows.Count == 0 &&
                        int.TryParse(term, NumberStyles.Integer, CultureInfo.InvariantCulture, out int numericId) &&
                        numericId > 0 &&
                        _indentDal.GetIndentRecord(numericId) != null)
                    {
                        // "indent 40050 ...": a bare numeric Indent ID (the Indent No. itself has no digits
                        // only pattern like this, so this fallback only applies when no Indent No. matched).
                        indentId = numericId;
                        officeId = 0;
                    }
                    else
                    {
                        if (matches.Rows.Count == 0)
                        {
                            Audit(tool, "no_data", null, null, 0, started);
                            return AiToolOutcome.Deterministic(
                                tool,
                                "no_data",
                                $"No indent was found matching \"{term}\". Check the indent number, or open the Indent screen to search.");
                        }

                        if (matches.Rows.Count > 1)
                        {
                            Audit(tool, "ambiguous", null, null, matches.Rows.Count, started);
                            return AiToolOutcome.Deterministic(
                                tool,
                                "ambiguous",
                                $"More than one indent matches \"{term}\". Please write the full indent number, for example: \"indent no <full number> ka supply aur balance batao\".");
                        }

                        indentId = ToInt(matches.Rows[0]["IndentID"]);
                        officeId = 0;
                    }
                }
                else
                {
                    AiIndentContext? context = GetRememberedIndent() ?? GetPersistentRememberedIndent();
                    if (context == null)
                        return null;

                    indentId = context.IndentID;
                    officeId = context.OfficeID;
                }

                if (indentId <= 0)
                    return null;

                DataRow? header = _indentDal.GetIndentRecord(indentId);
                if (header == null)
                {
                    // The remembered indent no longer exists: forget it so the next message is not
                    // answered from a stale reference, then leave routing to the other tools.
                    ClearRememberedIndent();
                    _memory.ClearLastIndent(CurrentUserName());
                    Audit(tool, "no_data", officeId > 0 ? officeId : null, indentId, 0, started);
                    return null;
                }

                officeId = ToInt(header["OfficeID"]);
                DataTable details = _indentDal.GetIndentDetails(indentId);
                DataTable balance = _indentDal.GetIndentBalance(indentId);
                DataTable supplies = _indentDal.GetIndentSupplyRecords(indentId);

                AiToolOutcome outcome = BuildIndentBalanceOutcome(tool, header, details, balance, supplies);

                // Keep the session + persistent memory context fresh so a draft request right after the
                // re-check can use it.
                RememberIndentForUser(header, officeId, indentId);
                Audit(tool, "ok", officeId, indentId, details.Rows.Count, started);
                return outcome;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Read-only AI tool {Tool} failed.", tool);
                Audit(tool, "error", null, null, 0, started);
                return LookupFailed(tool);
            }
        }

        private string CurrentUserName()
        {
            string user = _currentUser.UserName ?? string.Empty;
            return user;
        }

        private AiIndentContext? GetPersistentRememberedIndent()
        {
            string user = CurrentUserName();
            if (user.Length == 0)
                return null;

            try
            {
                return _memory.GetLastIndent(user);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Could not read the persistent AI memory: {Message}", ex.Message);
                return null;
            }
        }

        /// <summary>
        /// Indent remembered from the last successful read-only lookup in this browser session, or null
        /// when none / expired / another user's. Used by Phase 6 supply drafts ("is indent ka ...").
        /// </summary>
        public AiIndentContext? GetRememberedIndent()
        {
            HttpContext? context = _httpContextAccessor.HttpContext;
            if (context == null)
                return null;

            string? raw = context.Session.GetString(IndentContextSessionKey);
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            AiIndentContext? saved;
            try
            {
                saved = JsonSerializer.Deserialize<AiIndentContext>(raw);
            }
            catch (JsonException)
            {
                context.Session.Remove(IndentContextSessionKey);
                return null;
            }

            string user = _currentUser.UserName ?? string.Empty;
            if (saved == null ||
                user.Length == 0 ||
                !string.Equals(saved.UserName, user, StringComparison.OrdinalIgnoreCase) ||
                saved.IndentID <= 0 ||
                saved.SetUtc == default ||
                DateTime.UtcNow - saved.SetUtc > TimeSpan.FromMinutes(MaxIndentContextAgeMinutes))
            {
                context.Session.Remove(IndentContextSessionKey);
                return null;
            }

            return saved;
        }

        /// <summary>Forgets the remembered indent (used by "Clear chat").</summary>
        public void ClearRememberedIndent()
        {
            _httpContextAccessor.HttpContext?.Session.Remove(IndentContextSessionKey);
        }

        /// <summary>
        /// Remembers the viewed indent for this session (drafts, follow-ups) and in the user's
        /// persistent memory so a follow-up in a new chat still knows which indent was last viewed.
        /// Only non-secret header fields (ids, indent number, office name) are stored.
        /// </summary>
        private void RememberIndentForUser(DataRow header, int officeId, int indentId)
        {
            RememberIndentContext(officeId, indentId);
            string user = CurrentUserName();
            if (user.Length == 0 || indentId <= 0)
                return;

            try
            {
                _memory.RememberLastIndent(user, officeId, indentId, Str(header, "IndentNo"), Str(header, "OfficeName"));
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Could not save the remembered indent in persistent memory: {Message}", ex.Message);
            }
        }

        private void RememberIndentContext(int officeId, int indentId)
        {
            HttpContext? context = _httpContextAccessor.HttpContext;
            string user = _currentUser.UserName ?? string.Empty;
            if (context == null || user.Length == 0 || indentId <= 0)
                return;

            try
            {
                var saved = new AiIndentContext
                {
                    UserName = user,
                    IndentID = indentId,
                    OfficeID = officeId,
                    SetUtc = DateTime.UtcNow
                };
                context.Session.SetString(IndentContextSessionKey, JsonSerializer.Serialize(saved));
            }
            catch (Exception ex)
            {
                // A session write failure must never break a read-only lookup.
                _logger.LogWarning("Could not remember the AI indent lookup context in session: {Message}", ex.Message);
            }
        }

        /// <summary>
        /// Resolves an office name from free text using the same rules as the read-only lookups
        /// (exact / small-typo token match; unique, ambiguous or none). Used by Phase 5/6 drafts.
        /// </summary>
        public AiOfficeMatch ResolveOfficeName(string? text)
        {
            OfficeResolution resolution = ResolveOffice(text ?? string.Empty, LoadOffices());
            return new AiOfficeMatch
            {
                Kind = resolution.Kind == OfficeMatchKind.Unique
                    ? AiOfficeMatchKind.Unique
                    : resolution.Kind == OfficeMatchKind.Ambiguous ? AiOfficeMatchKind.Ambiguous : AiOfficeMatchKind.None,
                OfficeID = resolution.Office?.OfficeID ?? 0,
                OfficeName = resolution.Office?.OfficeName ?? string.Empty,
                Candidates = resolution.Candidates.Select(candidate => candidate.OfficeName).ToList(),
                TotalCandidates = resolution.TotalCandidates
            };
        }

        private bool HasIndentAccess() => _permissions.IsAuthenticated && _permissions.CanAny(IndentViewModules);

        private AiToolOutcome Denied(string tool, long started)
        {
            Audit(tool, "permission_denied", null, null, 0, started);
            return AiToolOutcome.Deterministic(tool, "permission_denied", PermissionDeniedReply);
        }

        private static AiToolOutcome LookupFailed(string tool) =>
            AiToolOutcome.Deterministic(tool, "error", LookupFailedReply);

        private AiToolOutcome RunLastIndent(string message)
        {
            const string tool = ToolLastIndent;
            long started = Stopwatch.GetTimestamp();

            if (!HasIndentAccess())
                return Denied(tool, started);

            try
            {
                List<OfficeOption> offices = LoadOffices();
                OfficeResolution resolution = ResolveOffice(message, offices);
                if (resolution.Kind != OfficeMatchKind.Unique || resolution.Office == null)
                    return OfficeClarification(tool, resolution, started, "last indent");

                OfficeOption office = resolution.Office;
                DataRow? header = _indentDal.GetLastIndentByOffice(office.OfficeID);
                if (header == null)
                {
                    Audit(tool, "no_data", office.OfficeID, null, 0, started);
                    return AiToolOutcome.Deterministic(
                        tool,
                        "no_data",
                        $"No indent record was found for {office.OfficeName} in the indent register. Open the Indent screen to check, or ask about another office.");
                }

                int indentId = ToInt(header["IndentID"]);
                DataTable details = _indentDal.GetIndentDetails(indentId);
                DataTable balance = _indentDal.GetIndentBalance(indentId);
                DataTable supplies = _indentDal.GetIndentSupplyRecords(indentId);
                AiToolOutcome outcome = BuildIndentDetailsOutcome(tool, header, details, balance, supplies, isLast: true);
                RememberIndentForUser(header, office.OfficeID, indentId);
                Audit(tool, "ok", office.OfficeID, indentId, details.Rows.Count, started);
                return outcome;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Read-only AI tool {Tool} failed.", tool);
                Audit(tool, "error", null, null, 0, started);
                return LookupFailed(tool);
            }
        }

        private AiToolOutcome RunByNumber(string candidate)
        {
            const string tool = ToolIndentSearch;
            long started = Stopwatch.GetTimestamp();

            if (!HasIndentAccess())
                return Denied(tool, started);

            try
            {
                string term = candidate.Length > MaxCandidateLength ? candidate[..MaxCandidateLength] : candidate;
                DataTable matches = _indentDal.SearchIndent(null, null, null, null, term);
                if (matches.Rows.Count == 0)
                {
                    Audit(tool, "no_data", null, null, 0, started);
                    return AiToolOutcome.Deterministic(
                        tool,
                        "no_data",
                        $"No indent was found matching \"{term}\". Check the indent number, or open the Indent screen to search.");
                }

                if (matches.Rows.Count == 1)
                {
                    int indentId = ToInt(matches.Rows[0]["IndentID"]);
                    DataRow? header = _indentDal.GetIndentRecord(indentId);
                    if (header != null)
                    {
                        DataTable details = _indentDal.GetIndentDetails(indentId);
                        DataTable balance = _indentDal.GetIndentBalance(indentId);
                        DataTable supplies = _indentDal.GetIndentSupplyRecords(indentId);
                        int officeId = ToInt(header["OfficeID"]);
                        AiToolOutcome single = BuildIndentDetailsOutcome(tool, header, details, balance, supplies, isLast: false);
                        RememberIndentForUser(header, officeId, indentId);
                        Audit(tool, "ok", officeId, indentId, details.Rows.Count, started);
                        return single;
                    }
                }

                AiToolOutcome list = BuildIndentListOutcome(
                    tool,
                    matches,
                    officeName: null,
                    scopeLabel: $"matching \"{term}\"",
                    totalMatches: matches.Rows.Count,
                    maxRows: MaxNumberMatches);
                Audit(tool, "ok", null, null, Math.Min(matches.Rows.Count, MaxNumberMatches), started);
                return list;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Read-only AI tool {Tool} failed.", tool);
                Audit(tool, "error", null, null, 0, started);
                return LookupFailed(tool);
            }
        }

        private AiToolOutcome RunListIndents(string message, OfficeResolution? resolution)
        {
            const string tool = ToolListIndents;
            long started = Stopwatch.GetTimestamp();

            if (!HasIndentAccess())
                return Denied(tool, started);

            try
            {
                resolution ??= ResolveOffice(message, LoadOffices());
                if (resolution.Kind == OfficeMatchKind.Ambiguous)
                    return OfficeClarification(tool, resolution, started, "indent list");

                OfficeOption? office = resolution.Kind == OfficeMatchKind.Unique ? resolution.Office : null;
                DataTable rows = _indentDal.SearchIndent(null, office?.OfficeID, null, null, string.Empty);
                if (rows.Rows.Count == 0)
                {
                    Audit(tool, "no_data", office?.OfficeID, null, 0, started);
                    string where = office != null ? $" for {office.OfficeName}" : string.Empty;
                    return AiToolOutcome.Deterministic(tool, "no_data", $"No indent records were found{where} in the indent register.");
                }

                string scope = office != null ? $"for {office.OfficeName}" : "in all offices";
                AiToolOutcome outcome = BuildIndentListOutcome(
                    tool,
                    rows,
                    office?.OfficeName,
                    scope,
                    totalMatches: rows.Rows.Count,
                    maxRows: MaxListRows);
                Audit(tool, "ok", office?.OfficeID, null, Math.Min(rows.Rows.Count, MaxListRows), started);
                return outcome;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Read-only AI tool {Tool} failed.", tool);
                Audit(tool, "error", null, null, 0, started);
                return LookupFailed(tool);
            }
        }

        private AiToolOutcome OfficeClarification(string tool, OfficeResolution resolution, long started, string purpose)
        {
            if (resolution.Kind == OfficeMatchKind.None)
            {
                Audit(tool, "office_required", null, null, 0, started);
                return AiToolOutcome.Deterministic(
                    tool,
                    "office_required",
                    $"Please write the office name for the {purpose} — for example: \"Treasury Office Quetta ka last indent\".");
            }

            var builder = new StringBuilder();
            builder.Append("More than one office matches that name. Please write the full office name:");
            int number = 1;
            foreach (OfficeOption candidate in resolution.Candidates)
                builder.Append('\n').Append(number++).Append(". ").Append(candidate.OfficeName);

            int remaining = resolution.TotalCandidates - resolution.Candidates.Count;
            if (remaining > 0)
                builder.Append("\n…and ").Append(remaining).Append(" more offices.");

            Audit(tool, "ambiguous", null, null, resolution.Candidates.Count, started);
            return AiToolOutcome.Deterministic(tool, "ambiguous", builder.ToString());
        }

        private static AiToolOutcome BuildIndentDetailsOutcome(
            string tool,
            DataRow header,
            DataTable details,
            DataTable balance,
            DataTable supplies,
            bool isLast)
        {
            string officeName = Str(header, "OfficeName");
            string officeCode = Str(header, "OfficeCode");
            string zoneName = Str(header, "ZoneName");
            string indentNo = Str(header, "IndentNo");
            string status = Str(header, "StatusName");
            string remarks = Str(header, "Remarks");
            DateTime? indentDate = Date(header, "IndentDate");

            if (status.Length == 0) status = "Not set";
            if (remarks.Length == 0) remarks = "(none)";
            else if (remarks.Length > MaxRemarksLength) remarks = remarks[..MaxRemarksLength].TrimEnd() + "…";

            // Phase 9: item rows are joined with vwIndentBalance so the reply also shows supplied and
            // balance pieces (the figures that the assistant previously said were not available).
            List<IndentBalanceLine> lines = BuildBalanceLines(details, balance);
            int itemCount = lines.Count;
            int totalPieces = 0;
            int totalSupplied = 0;
            int totalBalance = 0;
            foreach (IndentBalanceLine line in lines)
            {
                totalPieces += line.IndentPieces;
                totalSupplied += line.SuppliedPieces;
                totalBalance += line.BalancePieces;
            }

            var data = new StringBuilder();
            data.AppendLine("TOOL DATA (read-only result from the Supply Branch database; these are the only live facts for this reply):");
            data.Append("Tool: ").AppendLine(tool);
            data.Append("Office: ").AppendLine(officeName);
            if (officeCode.Length > 0) data.Append("Office Code: ").AppendLine(officeCode);
            if (zoneName.Length > 0) data.Append("Zone: ").AppendLine(zoneName);
            data.Append("Indent No: ").AppendLine(indentNo);
            data.Append("Indent Date: ").AppendLine(FormatDate(indentDate));
            data.Append("Status: ").AppendLine(status);
            data.Append("Remarks: ").AppendLine(remarks);
            data.Append("Items: ").AppendLine(itemCount.ToString(CultureInfo.InvariantCulture));

            var reply = new StringBuilder();
            reply.Append(officeName)
                .Append(isLast ? " — last indent" : " — indent details")
                .AppendLine(" (read-only from the Indent register):")
                .AppendLine();
            reply.Append("Indent No: ").AppendLine(indentNo);
            reply.Append("Indent Date: ").AppendLine(FormatDate(indentDate));
            reply.Append("Status: ").AppendLine(status);
            reply.Append("Remarks: ").AppendLine(remarks);

            if (itemCount == 0)
            {
                data.AppendLine("Item rows: none (no denomination rows were found for this indent).");
                reply.AppendLine("Denominations and quantities: none (no item rows were found for this indent).");
            }
            else
            {
                data.Append("Total pieces (all items): ").AppendLine(totalPieces.ToString(CultureInfo.InvariantCulture));
                data.Append("Total supplied pieces (all items): ").AppendLine(totalSupplied.ToString(CultureInfo.InvariantCulture));
                data.Append("Total balance pieces (all items): ").AppendLine(totalBalance.ToString(CultureInfo.InvariantCulture));
                data.AppendLine("Item rows (number. Category | Denomination | Sheets | Loose pieces | Pieces per sheet | Total pieces | Supplied pieces | Balance pieces | Balance sheets):");
                reply.Append("Denominations and quantities (")
                    .Append(itemCount.ToString(CultureInfo.InvariantCulture))
                    .Append(" items, total pieces: ")
                    .Append(totalPieces.ToString(CultureInfo.InvariantCulture))
                    .AppendLine("):");

                int index = 1;
                foreach (IndentBalanceLine line in lines)
                {
                    // The existing part of every line is kept exactly as before (Phase 4 grounding and
                    // tests depend on it); supplied / balance figures are appended at the end.
                    data.Append(index.ToString(CultureInfo.InvariantCulture)).Append(". ")
                        .Append(line.Category).Append(" | ").Append(line.Denomination)
                        .Append(" | Sheets: ").Append(line.IndentSheets.ToString(CultureInfo.InvariantCulture))
                        .Append(" | Loose pieces: ").Append(line.IndentLoosePieces.ToString(CultureInfo.InvariantCulture))
                        .Append(" | Pieces per sheet: ").Append(line.PiecesPerSheet.ToString(CultureInfo.InvariantCulture))
                        .Append(" | Total pieces: ").Append(line.IndentPieces.ToString(CultureInfo.InvariantCulture))
                        .Append(" | Supplied pieces: ").Append(line.SuppliedPieces.ToString(CultureInfo.InvariantCulture))
                        .Append(" | Balance pieces: ").Append(line.BalancePieces.ToString(CultureInfo.InvariantCulture))
                        .Append(" | Balance sheets: ").Append(line.BalanceSheets.ToString(CultureInfo.InvariantCulture))
                        .AppendLine();

                    reply.Append(index.ToString(CultureInfo.InvariantCulture)).Append(". ")
                        .Append(line.Category).Append(" — ").Append(line.Denomination)
                        .Append(" — Sheets: ").Append(line.IndentSheets.ToString(CultureInfo.InvariantCulture))
                        .Append(", Loose pieces: ").Append(line.IndentLoosePieces.ToString(CultureInfo.InvariantCulture))
                        .Append(", Pieces per sheet: ").Append(line.PiecesPerSheet.ToString(CultureInfo.InvariantCulture))
                        .Append(", Total pieces: ").Append(line.IndentPieces.ToString(CultureInfo.InvariantCulture))
                        .Append(", Supplied pieces: ").Append(line.SuppliedPieces.ToString(CultureInfo.InvariantCulture))
                        .Append(", Balance pieces: ").Append(line.BalancePieces.ToString(CultureInfo.InvariantCulture))
                        .AppendLine();

                    index++;
                }

                reply.Append("Total supplied pieces (all items): ").AppendLine(totalSupplied.ToString(CultureInfo.InvariantCulture));
                reply.Append("Total balance pieces (all items): ").AppendLine(totalBalance.ToString(CultureInfo.InvariantCulture));
            }

            AppendSupplyRecords(data, reply, supplies);

            var source = new AiChatSource
            {
                Tool = tool,
                Label = IndentRegisterLabel,
                Detail = $"{officeName} · Indent No: {indentNo} · {itemCount} item(s)",
                Rows = itemCount
            };

            return AiToolOutcome.WithData(tool, data.ToString(), reply.ToString().TrimEnd(), source);
        }

        /// <summary>
        /// Phase 9: deterministic "supply vs balance" reply for one indent (fresh read-only query, no
        /// provider call). Shown for follow-ups such as "tum dubara dekho database main maujood h" or
        /// "iska supply aur balance batao".
        /// </summary>
        private static AiToolOutcome BuildIndentBalanceOutcome(
            string tool,
            DataRow header,
            DataTable details,
            DataTable balance,
            DataTable supplies)
        {
            string officeName = Str(header, "OfficeName");
            string indentNo = Str(header, "IndentNo");
            string status = Str(header, "StatusName");
            DateTime? indentDate = Date(header, "IndentDate");
            if (status.Length == 0) status = "Not set";

            List<IndentBalanceLine> lines = BuildBalanceLines(details, balance);
            int itemCount = lines.Count;
            int totalPieces = 0;
            int totalSupplied = 0;
            int totalBalance = 0;
            foreach (IndentBalanceLine line in lines)
            {
                totalPieces += line.IndentPieces;
                totalSupplied += line.SuppliedPieces;
                totalBalance += line.BalancePieces;
            }

            var reply = new StringBuilder();
            reply.Append(officeName).Append(" — ").Append(indentNo)
                .AppendLine(" (supply vs balance, read-only from the Indent register):")
                .AppendLine();
            reply.Append("Indent Date: ").AppendLine(FormatDate(indentDate));
            reply.Append("Status: ").AppendLine(status);
            reply.Append("Total indent pieces (all items): ").AppendLine(totalPieces.ToString(CultureInfo.InvariantCulture));
            reply.Append("Total supplied pieces (all items): ").AppendLine(totalSupplied.ToString(CultureInfo.InvariantCulture));
            reply.Append("Total balance pieces (all items): ").AppendLine(totalBalance.ToString(CultureInfo.InvariantCulture));

            if (itemCount == 0)
            {
                reply.AppendLine("Denominations and quantities: none (no item rows were found for this indent).");
            }
            else
            {
                reply.Append("Supply vs balance (").Append(itemCount.ToString(CultureInfo.InvariantCulture)).AppendLine(" items):");
                int index = 1;
                foreach (IndentBalanceLine line in lines)
                {
                    reply.Append(index.ToString(CultureInfo.InvariantCulture)).Append(". ")
                        .Append(line.Category).Append(" — ").Append(line.Denomination)
                        .Append(" — Indent: sheets ").Append(line.IndentSheets.ToString(CultureInfo.InvariantCulture))
                        .Append(", loose ").Append(line.IndentLoosePieces.ToString(CultureInfo.InvariantCulture))
                        .Append(", pieces ").Append(line.IndentPieces.ToString(CultureInfo.InvariantCulture))
                        .Append(" | Supplied: sheets ").Append(line.SuppliedSheets.ToString(CultureInfo.InvariantCulture))
                        .Append(", loose ").Append(line.SuppliedLoosePieces.ToString(CultureInfo.InvariantCulture))
                        .Append(", pieces ").Append(line.SuppliedPieces.ToString(CultureInfo.InvariantCulture))
                        .Append(" | Balance: sheets ").Append(line.BalanceSheets.ToString(CultureInfo.InvariantCulture))
                        .Append(", loose ").Append(line.BalanceLoosePieces.ToString(CultureInfo.InvariantCulture))
                        .Append(", pieces ").Append(line.BalancePieces.ToString(CultureInfo.InvariantCulture))
                        .AppendLine();
                    index++;
                }
            }

            var unusedData = new StringBuilder();
            AppendSupplyRecords(unusedData, reply, supplies);

            var source = new AiChatSource
            {
                Tool = tool,
                Label = IndentRegisterLabel,
                // Unlike the last_indent / indent_search detail line this one ends with the live supplied
                // and balance totals so the chat's Source line also shows the verified figures.
                Detail = $"{officeName} · Indent No: {indentNo} · {itemCount} item(s), supplied {totalSupplied}, balance {totalBalance}",
                Rows = itemCount,
                // The whole reply is server-written from the fresh database read (no provider call).
                VerifiedSummary = true
            };

            return new AiToolOutcome
            {
                ToolName = tool,
                Outcome = "ok",
                DeterministicReply = reply.ToString().TrimEnd(),
                Source = source
            };
        }

        private static void AppendSupplyRecords(StringBuilder data, StringBuilder reply, DataTable supplies)
        {
            int count = supplies.Rows.Count;
            if (count == 0)
            {
                data.AppendLine("Supply records: none (no supply has been recorded against this indent yet).");
                reply.AppendLine("Supply records: none (no supply has been recorded against this indent yet).");
                return;
            }

            data.Append("Supply records: ").AppendLine(count.ToString(CultureInfo.InvariantCulture));
            reply.Append("Supply records (").Append(count.ToString(CultureInfo.InvariantCulture)).AppendLine("):");

            int index = 1;
            foreach (DataRow row in supplies.Rows)
            {
                string supplyNo = Str(row, "SupplyNo");
                if (supplyNo.Length == 0) supplyNo = "(no number)";
                string supplyStatus = Str(row, "StatusName");
                if (supplyStatus.Length == 0) supplyStatus = "(not set)";
                string invoiceNo = Str(row, "InvoiceNo");
                if (invoiceNo.Length == 0) invoiceNo = "(none)";
                string supplyDate = FormatDate(Date(row, "SupplyDate"));
                int supplyItems = IntCol(row, "ItemCount");
                int supplyPieces = IntCol(row, "SuppliedPieces");

                data.Append(index.ToString(CultureInfo.InvariantCulture)).Append(". Supply No: ").Append(supplyNo)
                    .Append(" | Date: ").Append(supplyDate)
                    .Append(" | Status: ").Append(supplyStatus)
                    .Append(" | Invoice No: ").Append(invoiceNo)
                    .Append(" | Items: ").Append(supplyItems.ToString(CultureInfo.InvariantCulture))
                    .Append(" | Supplied pieces: ").Append(supplyPieces.ToString(CultureInfo.InvariantCulture))
                    .AppendLine();

                reply.Append(index.ToString(CultureInfo.InvariantCulture)).Append(". Supply No: ").Append(supplyNo)
                    .Append(" — Date: ").Append(supplyDate)
                    .Append(" — Status: ").Append(supplyStatus)
                    .Append(" — Invoice No: ").Append(invoiceNo)
                    .Append(" — Items: ").Append(supplyItems.ToString(CultureInfo.InvariantCulture))
                    .Append(", Supplied pieces: ").Append(supplyPieces.ToString(CultureInfo.InvariantCulture))
                    .AppendLine();

                index++;
            }
        }

        /// <summary>
        /// Joins the indent's item rows with its vwIndentBalance rows (matched by DetailID). Items that
        /// have no balance row fall back to zero supplied and their full indent quantity as balance.
        /// </summary>
        private static List<IndentBalanceLine> BuildBalanceLines(DataTable details, DataTable balance)
        {
            var byDetail = new Dictionary<int, DataRow>();
            foreach (DataRow row in balance.Rows)
            {
                int id = IntCol(row, "DetailID");
                if (id > 0 && !byDetail.ContainsKey(id))
                    byDetail[id] = row;
            }

            var lines = new List<IndentBalanceLine>();
            foreach (DataRow row in details.Rows)
            {
                int detailId = IntCol(row, "DetailID");
                int sheets = IntCol(row, "SheetQty");
                int loose = IntCol(row, "PieceQty");
                int perSheet = IntCol(row, "PiecesPerSheet");
                int total = IntCol(row, "TotalPieces");

                int suppliedSheets = 0;
                int suppliedLoose = 0;
                int suppliedPieces = 0;
                int balanceSheets = sheets;
                int balanceLoose = loose;
                int balancePieces = total;

                if (byDetail.TryGetValue(detailId, out DataRow? balanceRow))
                {
                    suppliedSheets = IntCol(balanceRow, "SupplySheets");
                    suppliedLoose = IntCol(balanceRow, "SupplyLoosePieces");
                    suppliedPieces = IntCol(balanceRow, "SupplyTotalPieces");
                    balanceSheets = IntCol(balanceRow, "RemainingSheets");
                    balanceLoose = IntCol(balanceRow, "RemainingLoosePieces");
                    balancePieces = IntCol(balanceRow, "RemainingTotalPieces");
                }

                lines.Add(new IndentBalanceLine
                {
                    DetailID = detailId,
                    Category = Str(row, "Category"),
                    Denomination = FormatDenomination(row),
                    IndentSheets = sheets,
                    IndentLoosePieces = loose,
                    PiecesPerSheet = perSheet,
                    IndentPieces = total,
                    SuppliedSheets = suppliedSheets,
                    SuppliedLoosePieces = suppliedLoose,
                    SuppliedPieces = suppliedPieces,
                    BalanceSheets = balanceSheets,
                    BalanceLoosePieces = balanceLoose,
                    BalancePieces = balancePieces
                });
            }

            return lines;
        }

        private static int IntCol(DataRow row, string column)
        {
            if (!row.Table.Columns.Contains(column))
                return 0;

            return ToInt(row[column]);
        }

        private sealed class IndentBalanceLine
        {
            public int DetailID { get; init; }

            public string Category { get; init; } = string.Empty;

            public string Denomination { get; init; } = string.Empty;

            public int IndentSheets { get; init; }

            public int IndentLoosePieces { get; init; }

            public int PiecesPerSheet { get; init; }

            public int IndentPieces { get; init; }

            public int SuppliedSheets { get; init; }

            public int SuppliedLoosePieces { get; init; }

            public int SuppliedPieces { get; init; }

            public int BalanceSheets { get; init; }

            public int BalanceLoosePieces { get; init; }

            public int BalancePieces { get; init; }
        }

        private static AiToolOutcome BuildIndentListOutcome(
            string tool,
            DataTable rows,
            string? officeName,
            string scopeLabel,
            int totalMatches,
            int maxRows)
        {
            int total = Math.Max(totalMatches, rows.Rows.Count);
            int shown = Math.Min(rows.Rows.Count, maxRows);

            var data = new StringBuilder();
            data.AppendLine("TOOL DATA (read-only result from the Supply Branch database; these are the only live facts for this reply):");
            data.Append("Tool: ").AppendLine(tool);
            if (!string.IsNullOrWhiteSpace(officeName)) data.Append("Office: ").AppendLine(officeName);
            data.Append("Scope: ").AppendLine(scopeLabel);
            data.Append("Total matching indents: ").AppendLine(total.ToString(CultureInfo.InvariantCulture));
            data.Append("Showing (latest first): ").AppendLine(shown.ToString(CultureInfo.InvariantCulture));
            data.AppendLine("Rows (number. Indent No | Date | Office | Items | Remarks):");

            var reply = new StringBuilder();
            reply.Append("Latest indents ").Append(scopeLabel)
                .Append(" (read-only from the Indent register; showing ")
                .Append(shown.ToString(CultureInfo.InvariantCulture))
                .Append(" of ")
                .Append(total.ToString(CultureInfo.InvariantCulture))
                .AppendLine("):")
                .AppendLine();

            for (int i = 0; i < shown; i++)
            {
                DataRow row = rows.Rows[i];
                string indentNo = Str(row, "IndentNo");
                string rowOffice = Str(row, "OfficeName");
                DateTime? rowDate = Date(row, "IndentDate");
                int items = ToInt(row["TotalItems"]);
                string remarks = Str(row, "Remarks");
                if (remarks.Length > MaxRemarksLength) remarks = remarks[..MaxRemarksLength].TrimEnd() + "…";

                data.Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append(". ")
                    .Append(indentNo).Append(" | ").Append(FormatDate(rowDate))
                    .Append(" | ").Append(rowOffice)
                    .Append(" | Items: ").Append(items.ToString(CultureInfo.InvariantCulture))
                    .Append(" | Remarks: ").AppendLine(remarks.Length == 0 ? "(none)" : remarks);

                reply.Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append(". ")
                    .Append(indentNo).Append(" — ").Append(ShortDate(rowDate))
                    .Append(" — ").Append(rowOffice)
                    .Append(" — items: ").Append(items.ToString(CultureInfo.InvariantCulture));
                if (remarks.Length > 0)
                    reply.Append(" — remarks: ").Append(remarks);
                reply.AppendLine();
            }

            var source = new AiChatSource
            {
                Tool = tool,
                Label = IndentRegisterLabel,
                Detail = $"{scopeLabel} · showing {shown} of {total}",
                Rows = shown
            };

            return AiToolOutcome.WithData(tool, data.ToString(), reply.ToString().TrimEnd(), source);
        }

        // -----------------------------------------------------------------
        // Office name resolution (friendly to Roman Urdu wording and small typos)
        // -----------------------------------------------------------------

        private List<OfficeOption> LoadOffices()
        {
            DataTable table = _officeDal.GetByZone(0);
            var offices = new List<OfficeOption>();
            foreach (DataRow row in table.Rows)
            {
                if (row["OfficeID"] == DBNull.Value) continue;
                int id = ToInt(row["OfficeID"]);
                if (id <= 0) continue;

                string name = CleanText(Convert.ToString(row["OfficeName"], CultureInfo.InvariantCulture));
                if (name.Length == 0) continue;

                offices.Add(new OfficeOption
                {
                    OfficeID = id,
                    OfficeName = name,
                    Tokens = FilterTokens(RawTokens(name))
                });
            }

            return offices;
        }

        private static OfficeResolution ResolveOffice(string message, List<OfficeOption> offices)
        {
            List<string> queryTokens = FilterTokens(RawTokens(message));
            var resolution = new OfficeResolution { QueryTokens = queryTokens };
            if (queryTokens.Count == 0)
                return resolution;

            var scored = new List<(OfficeOption Office, int Score)>();
            foreach (OfficeOption office in offices)
            {
                int score = 0;
                foreach (string token in queryTokens)
                {
                    if (office.Tokens.Any(officeToken => TokensMatch(token, officeToken)))
                        score++;
                }

                if (score > 0)
                    scored.Add((office, score));
            }

            if (scored.Count == 0)
                return resolution;

            int best = scored.Max(item => item.Score);
            List<OfficeOption> top = scored
                .Where(item => item.Score == best)
                .Select(item => item.Office)
                .OrderBy(office => office.OfficeName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            // When two or more offices match ALL query words (for example "Karachi GPO" matches both
            // "Chief Postmaster KARACHI G.P.O" and "Chief Postmaster KARACHI CITY G.P.O"), prefer the
            // more exact office whose name has no extra distinguishing word such as "CITY".
            // A single-word query like "Karachi" (best == 1) is never narrowed here, so it still asks
            // the user to choose between all matching offices.
            if (best >= 2 && top.Count > 1)
            {
                List<OfficeOption> exact = top
                    .Where(candidate => !top.Any(other =>
                        !ReferenceEquals(other, candidate) &&
                        other.Tokens.Count < candidate.Tokens.Count &&
                        other.Tokens.All(token => candidate.Tokens.Contains(token, StringComparer.Ordinal))))
                    .ToList();
                if (exact.Count > 0)
                    top = exact;
            }

            if (top.Count == 1)
            {
                resolution.Kind = OfficeMatchKind.Unique;
                resolution.Office = top[0];
            }
            else
            {
                resolution.Kind = OfficeMatchKind.Ambiguous;
                resolution.Candidates = top.Take(MaxAmbiguousOffices).ToList();
                resolution.TotalCandidates = top.Count;
            }

            return resolution;
        }

        private static List<string> RawTokens(string? text)
        {
            var tokens = new List<string>();
            if (string.IsNullOrWhiteSpace(text))
                return tokens;

            foreach (Match match in WordRegex.Matches(text.ToLowerInvariant()))
            {
                string value = match.Value;
                if (value.Contains('.'))
                {
                    // "g.p.o" -> "gpo", "f.treasury" -> "ftreasury" plus the individual parts.
                    tokens.Add(value.Replace(".", string.Empty, StringComparison.Ordinal));
                    foreach (string part in value.Split('.'))
                        tokens.Add(part);
                }
                else
                {
                    tokens.Add(value);
                }
            }

            return tokens;
        }

        private static List<string> FilterTokens(IEnumerable<string> tokens)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string token in tokens)
            {
                if (token.Length < 2 || StopWords.Contains(token)) continue;
                if (seen.Add(token)) result.Add(token);
            }

            return result;
        }

        private static bool TokensMatch(string queryToken, string officeToken)
        {
            if (string.Equals(queryToken, officeToken, StringComparison.Ordinal))
                return true;

            if (queryToken.Length < 4 || officeToken.Length < 4)
                return false;

            int maxDistance = Math.Min(queryToken.Length, officeToken.Length) >= 7 ? 2 : 1;
            if (Math.Abs(queryToken.Length - officeToken.Length) > maxDistance)
                return false;

            return LevenshteinWithin(queryToken, officeToken, maxDistance);
        }

        private static bool LevenshteinWithin(string a, string b, int limit)
        {
            int[] previous = new int[b.Length + 1];
            int[] current = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++)
                previous[j] = j;

            for (int i = 1; i <= a.Length; i++)
            {
                current[0] = i;
                int rowMin = current[0];
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
                    if (current[j] < rowMin) rowMin = current[j];
                }

                if (rowMin > limit)
                    return false;

                (previous, current) = (current, previous);
            }

            return previous[b.Length] <= limit;
        }

        // -----------------------------------------------------------------
        // Indent number extraction and safe formatting helpers
        // -----------------------------------------------------------------

        private static string? ExtractIndentNumberCandidate(string message)
        {
            // 1. Quoted text that contains a digit, e.g. "LBD/PS-INDENT/2018".
            foreach (Match match in QuotedRegex.Matches(message))
            {
                if (match.Groups[1].Value.Any(char.IsDigit))
                {
                    string? quoted = CleanCandidate(match.Groups[1].Value);
                    if (quoted != null) return quoted;
                }
            }

            // 2. "indent no X", "indent number X", "indent #X", "indent id X".
            Match explicitMatch = ExplicitIndentNoRegex.Match(message);
            if (explicitMatch.Success && explicitMatch.Groups[1].Value.Any(char.IsDigit))
            {
                string? explicitValue = CleanCandidate(explicitMatch.Groups[1].Value);
                if (explicitValue != null) return explicitValue;
            }

            // 3. A token that looks like an indent number (contains "/" and at least two digits).
            string? best = null;
            string[] pieces = message.Split(
                new[] { ' ', '\t', '\r', '\n', ',', ';', '(', ')', '"', '“', '”' },
                StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawToken in pieces)
            {
                string token = rawToken.Trim(':', '.', '?', '!', '\'', '‘', '’');
                if (token.Length < 5 || !token.Contains('/')) continue;
                if (token.Count(char.IsDigit) < 2) continue;
                if (best == null || token.Length > best.Length) best = token;
            }

            return CleanCandidate(best);
        }

        private static string? CleanCandidate(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            var builder = new StringBuilder();
            foreach (char ch in raw.Trim())
            {
                if (char.IsControl(ch)) continue;
                if (ch is '%' or '_' or '[' or ']' or '*' or '\'' or '"') continue;
                builder.Append(ch);
            }

            string value = builder.ToString().Trim().Trim('.', ',', ';', ':', '-', '/', '\\');
            if (value.Length < 2 || !value.Any(char.IsDigit))
                return null;

            return value.Length > MaxCandidateLength ? value[..MaxCandidateLength] : value;
        }

        private static string Str(DataRow row, string column)
        {
            if (!row.Table.Columns.Contains(column) || row[column] == DBNull.Value)
                return string.Empty;

            return CleanText(Convert.ToString(row[column], CultureInfo.InvariantCulture));
        }

        private static string CleanText(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            return WhitespaceRegex.Replace(value, " ").Trim();
        }

        private static int ToInt(object? value)
        {
            if (value == null || value == DBNull.Value) return 0;
            try
            {
                return Convert.ToInt32(value, CultureInfo.InvariantCulture);
            }
            catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException)
            {
                return 0;
            }
        }

        private static DateTime? Date(DataRow row, string column)
        {
            if (!row.Table.Columns.Contains(column) || row[column] == DBNull.Value)
                return null;

            return row[column] is DateTime value ? value : null;
        }

        private static string FormatDenomination(DataRow row)
        {
            if (!row.Table.Columns.Contains("Denomination") || row["Denomination"] == DBNull.Value)
                return "Rs. (not set)";

            try
            {
                decimal value = Convert.ToDecimal(row["Denomination"], CultureInfo.InvariantCulture);
                return "Rs. " + value.ToString("0.##", CultureInfo.InvariantCulture);
            }
            catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException)
            {
                return "Rs. (not set)";
            }
        }

        private static string FormatDate(DateTime? date) =>
            date.HasValue
                ? date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " (" + ShortDate(date) + ")"
                : "(not set)";

        private static string ShortDate(DateTime? date) =>
            date.HasValue ? date.Value.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) : "(not set)";

        private void Audit(string tool, string outcome, int? officeId, int? indentId, int rows, long startedTimestamp)
        {
            long elapsedMs = (long)Stopwatch.GetElapsedTime(startedTimestamp).TotalMilliseconds;
            string user = _currentUser.UserName;
            if (string.IsNullOrWhiteSpace(user)) user = "(unknown)";

            _logger.LogInformation(
                "AI tool audit: user={User}, tool={Tool}, outcome={Outcome}, officeId={OfficeId}, indentId={IndentId}, rows={Rows}, durationMs={DurationMs}, timestampUtc={Timestamp:o}.",
                user, tool, outcome, officeId, indentId, rows, elapsedMs, DateTimeOffset.UtcNow);
        }

        private enum OfficeMatchKind
        {
            None,
            Unique,
            Ambiguous
        }

        private sealed class OfficeOption
        {
            public int OfficeID { get; init; }

            public string OfficeName { get; init; } = string.Empty;

            public List<string> Tokens { get; init; } = new();
        }

        private sealed class OfficeResolution
        {
            public OfficeMatchKind Kind { get; set; } = OfficeMatchKind.None;

            public OfficeOption? Office { get; set; }

            public List<string> QueryTokens { get; init; } = new();

            public List<OfficeOption> Candidates { get; set; } = new();

            public int TotalCandidates { get; set; }
        }
    }
}
