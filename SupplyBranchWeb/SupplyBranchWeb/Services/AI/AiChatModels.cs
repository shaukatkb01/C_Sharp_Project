namespace SupplyBranchWeb.Services.AI
{
    /// <summary>Outcome of one chat turn (user message + optional assistant reply).</summary>
    public sealed class AiChatTurnResult
    {
        public bool Success { get; init; }

        public string Reply { get; init; } = string.Empty;

        public string Provider { get; init; } = string.Empty;

        public string DisplayName { get; init; } = string.Empty;

        public string Model { get; init; } = string.Empty;

        public string Category { get; init; } = "request_failed";

        /// <summary>Safe error message when Success is false. Never contains secrets.</summary>
        public string Message { get; init; } = string.Empty;

        public int? StatusCode { get; init; }

        public int? RetryAfterSeconds { get; init; }

        public long LatencyMs { get; init; }

        /// <summary>Messages the user can still send today according to the local app limiter.</summary>
        public int RemainingToday { get; init; } = -1;

        /// <summary>Read-only tool provenance when a predefined data lookup answered this turn (Phase 4).</summary>
        public AiChatSource? Source { get; init; }

        /// <summary>
        /// True when this turn prepared an unsaved indent draft that now waits for explicit confirmation
        /// on the draft card (Phase 5). Nothing has been written to the database for such a turn.
        /// </summary>
        public bool PendingDraft { get; init; }

        /// <summary>
        /// True when this turn prepared an unsaved supply draft (full remaining balance of an indent)
        /// that now waits for explicit confirmation on the supply draft card (Phase 6). Nothing has
        /// been written to the database for such a turn.
        /// </summary>
        public bool PendingSupplyDraft { get; init; }

        /// <summary>
        /// True when this turn prepared an unsaved Phase 8 action draft (indent correction, stock in,
        /// stock adjustment or a Postal Stamp Branch file/commemorative issue entry) that now waits for
        /// explicit confirmation on the action draft card. Nothing has been written for such a turn.
        /// </summary>
        public bool PendingActionDraft { get; init; }

        /// <summary>
        /// True when this turn prepared an unsaved Phase 11 AI agent draft (admin-only insert/update of
        /// one row, except delete/approve/issue) that now waits for explicit confirmation on the agent
        /// draft card. Nothing has been written for such a turn.
        /// </summary>
        public bool PendingAgentDraft { get; init; }
    }

    /// <summary>Chat history stored in the server-side session (per browser), bound to one user name.</summary>
    public sealed class AiChatSessionState
    {
        public string UserName { get; set; } = string.Empty;

        public List<AiChatMessage> Messages { get; set; } = new();
    }
}
