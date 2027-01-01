namespace SupplyBranchWeb.Services.AI
{
    /// <summary>
    /// Non-secret provenance for a chat reply: which read-only tool ran and what it matched.
    /// Safe to show in the UI and return in JSON (no SQL, no API keys, no internal ids).
    /// </summary>
    public sealed class AiChatSource
    {
        public string Tool { get; init; } = string.Empty;

        /// <summary>Human label such as "Indent register (read-only)".</summary>
        public string Label { get; init; } = string.Empty;

        /// <summary>Short description of the matched record(s), e.g. office + indent number + row count.</summary>
        public string Detail { get; init; } = string.Empty;

        public int Rows { get; init; }

        /// <summary>
        /// True when the reply text is the server-written summary (no-data outcome, or the model reply
        /// was replaced because it contained figures that were not in the tool data).
        /// </summary>
        public bool VerifiedSummary { get; init; }
    }

    public enum AiOfficeMatchKind
    {
        None,
        Unique,
        Ambiguous
    }

    /// <summary>
    /// The indent that was last viewed through a successful read-only lookup (last indent of an office
    /// or a single indent-number search). Stored in the server-side session, bound to the user name, and
    /// used by Phase 6 supply drafts when the user says "is indent ka" without repeating the number.
    /// </summary>
    public sealed class AiIndentContext
    {
        public string UserName { get; set; } = string.Empty;

        public int IndentID { get; set; }

        public int OfficeID { get; set; }

        public DateTime SetUtc { get; set; }
    }

    /// <summary>Office-name resolution result shared by read-only tools (Phase 4) and draft entry (Phases 5-6).</summary>
    public sealed class AiOfficeMatch
    {
        public AiOfficeMatchKind Kind { get; init; }

        public int OfficeID { get; init; }

        public string OfficeName { get; init; } = string.Empty;

        public List<string> Candidates { get; init; } = new();

        public int TotalCandidates { get; init; }
    }

    /// <summary>
    /// Result of one predefined read-only tool run by <see cref="AiDataToolService"/>.
    /// The app (not the model) decides which tool runs and supplies the data; the model only phrases
    /// the final answer from <see cref="DataText"/>.
    /// </summary>
    public sealed class AiToolOutcome
    {
        public string ToolName { get; init; } = string.Empty;

        /// <summary>ok, no_data, ambiguous, office_required, permission_denied, invalid_query or error.</summary>
        public string Outcome { get; init; } = "ok";

        /// <summary>Read-only facts for the model. Empty when no record data is available.</summary>
        public string DataText { get; init; } = string.Empty;

        /// <summary>Server-written plain-text answer when no model call is needed (or as a grounding fallback).</summary>
        public string DeterministicReply { get; init; } = string.Empty;

        public AiChatSource? Source { get; init; }

        public bool HasData => string.Equals(Outcome, "ok", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(DataText);

        public static AiToolOutcome Deterministic(string toolName, string outcome, string reply) => new()
        {
            ToolName = toolName,
            Outcome = outcome,
            DeterministicReply = reply ?? string.Empty
        };

        public static AiToolOutcome DeterministicWithSource(string toolName, string outcome, string reply, AiChatSource source) => new()
        {
            ToolName = toolName,
            Outcome = outcome,
            DeterministicReply = reply ?? string.Empty,
            Source = source
        };

        public static AiToolOutcome WithData(string toolName, string dataText, string fallbackReply, AiChatSource source) => new()
        {
            ToolName = toolName,
            Outcome = "ok",
            DataText = dataText ?? string.Empty,
            DeterministicReply = fallbackReply ?? string.Empty,
            Source = source
        };
    }
}
