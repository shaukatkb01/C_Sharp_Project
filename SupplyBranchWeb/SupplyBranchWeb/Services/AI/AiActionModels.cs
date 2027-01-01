namespace SupplyBranchWeb.Services.AI
{
    /// <summary>One label/value line shown on a Phase 8 action draft card.</summary>
    public sealed class AiActionField
    {
        public string Label { get; set; } = string.Empty;

        public string Value { get; set; } = string.Empty;

        /// <summary>True for the line that describes the change itself (for example "Current → New").</summary>
        public bool Emphasize { get; set; }
    }

    /// <summary>Optional small before/after table shown on a Phase 8 action draft card.</summary>
    public sealed class AiActionTable
    {
        public List<string> Columns { get; set; } = new();

        public List<List<string>> Rows { get; set; } = new();
    }

    /// <summary>
    /// A proposed confirmed action (correction / stock / postal stamp branch entry) that is NOT saved yet.
    /// It is kept in the server-side session (one pending action per session), bound to the user name,
    /// until the user explicitly clicks Confirm (or Cancel) on the action draft card, or until it expires.
    /// Nothing is written to the database while pending.
    /// </summary>
    public sealed class AiPendingAction
    {
        public string DraftId { get; set; } = string.Empty;

        public string UserName { get; set; } = string.Empty;

        public DateTime CreatedUtc { get; set; }

        /// <summary>indent_update, stock_in, stock_adjustment, ps_file_add, ps_file_update or ps_comm_add.</summary>
        public string ActionType { get; set; } = string.Empty;

        /// <summary>Human label such as "Indent correction".</summary>
        public string ActionLabel { get; set; } = string.Empty;

        /// <summary>Heading shown at the top of the action draft card.</summary>
        public string Title { get; set; } = string.Empty;

        /// <summary>Text of the primary (Confirm) button.</summary>
        public string ConfirmLabel { get; set; } = "Confirm and save";

        /// <summary>Short rule/permission note shown under the card.</summary>
        public string Warning { get; set; } = string.Empty;

        public List<AiActionField> Fields { get; set; } = new();

        public AiActionTable? Table { get; set; }

        /// <summary>Action-specific validated values (JSON). Only used again after explicit Confirm.</summary>
        public string PayloadJson { get; set; } = string.Empty;

        /// <summary>Non-secret reference used only in audit logs (for example "indentId=123", "fileId=1988").</summary>
        public string Reference { get; set; } = string.Empty;
    }

    /// <summary>Outcome of one chat action request (extraction + deterministic validation).</summary>
    public sealed class AiActionOutcome
    {
        /// <summary>
        /// draft_ready, permission_denied, extraction_failed, ambiguous, office_required, indent_required,
        /// not_found, has_supply, file_required, validation_failed, provider_failed or error.
        /// </summary>
        public string Outcome { get; init; } = "error";

        /// <summary>Server-written reply stored in chat history.</summary>
        public string Reply { get; init; } = string.Empty;

        public AiPendingAction? Draft { get; init; }

        /// <summary>True when the provider call failed; the chat layer maps this to a standard failed turn (not stored).</summary>
        public bool ProviderFailed { get; init; }

        public string Category { get; init; } = string.Empty;

        public string Message { get; init; } = string.Empty;

        public int? StatusCode { get; init; }

        public int? RetryAfterSeconds { get; init; }

        public long LatencyMs { get; init; }
    }

    /// <summary>Outcome of Confirm/Cancel for a pending action draft.</summary>
    public sealed class AiActionConfirmResult
    {
        /// <summary>ok, cancelled, none, stale, expired, permission_denied, validation_failed, save_failed.</summary>
        public string Outcome { get; init; } = "none";

        public string Message { get; init; } = string.Empty;

        public bool Saved { get; init; }

        /// <summary>Action type of the pending draft (for the controller log line).</summary>
        public string ActionType { get; init; } = string.Empty;

        /// <summary>Provenance line for a saved change (null for cancel / errors).</summary>
        public AiChatSource? Source { get; init; }
    }
}
