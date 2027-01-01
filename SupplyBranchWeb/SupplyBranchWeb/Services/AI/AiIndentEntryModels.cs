namespace SupplyBranchWeb.Services.AI
{
    /// <summary>One validated item row of a pending indent draft (Phase 5).</summary>
    public sealed class AiIndentDraftItem
    {
        public int CategoryID { get; set; }

        public string CategoryName { get; set; } = string.Empty;

        public int DenominationID { get; set; }

        public decimal Denomination { get; set; }

        public int SheetQty { get; set; }

        public int PieceQty { get; set; }

        public int PiecesPerSheet { get; set; }

        public int TotalPieces { get; set; }
    }

    /// <summary>
    /// A proposed new indent (master fields + item rows) that is NOT saved yet. It is kept in the
    /// server-side session, bound to the user name, until the user explicitly clicks Confirm (or
    /// Cancel), or until it expires. Nothing is written to the database while it is pending.
    /// </summary>
    public sealed class AiIndentDraft
    {
        public string DraftId { get; set; } = string.Empty;

        public string UserName { get; set; } = string.Empty;

        public DateTime CreatedUtc { get; set; }

        public int OfficeID { get; set; }

        public string OfficeName { get; set; } = string.Empty;

        public string IndentNo { get; set; } = string.Empty;

        public DateTime IndentDate { get; set; }

        public string Remarks { get; set; } = string.Empty;

        public List<AiIndentDraftItem> Items { get; set; } = new();

        public int TotalPieces { get; set; }
    }

    /// <summary>Outcome of one chat indent-draft request (extraction + validation).</summary>
    public sealed class AiEntryOutcome
    {
        /// <summary>draft_ready, permission_denied, office_required, ambiguous, validation_failed, extraction_failed, provider_failed or error.</summary>
        public string Outcome { get; init; } = "error";

        /// <summary>Server-written reply stored in chat history.</summary>
        public string Reply { get; init; } = string.Empty;

        public AiIndentDraft? Draft { get; init; }

        /// <summary>True when the provider call failed; the chat layer maps this to a standard failed turn (not stored).</summary>
        public bool ProviderFailed { get; init; }

        public string Category { get; init; } = string.Empty;

        public string Message { get; init; } = string.Empty;

        public int? StatusCode { get; init; }

        public int? RetryAfterSeconds { get; init; }

        public long LatencyMs { get; init; }
    }

    /// <summary>Outcome of Confirm/Cancel for a pending indent draft.</summary>
    public sealed class AiEntryConfirmResult
    {
        /// <summary>ok, cancelled, none, stale, expired, permission_denied, validation_failed, save_failed.</summary>
        public string Outcome { get; init; } = "none";

        public string Message { get; init; } = string.Empty;

        public bool Saved { get; init; }

        public int? IndentID { get; init; }

        /// <summary>Provenance line for a saved indent (null for cancel / errors).</summary>
        public AiChatSource? Source { get; init; }
    }
}
