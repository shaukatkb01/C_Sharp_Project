namespace SupplyBranchWeb.Services.AI
{
    /// <summary>One remaining-balance item row of a pending supply draft (Phase 6).</summary>
    public sealed class AiSupplyDraftItem
    {
        public int DetailID { get; set; }

        public int CategoryID { get; set; }

        public string CategoryName { get; set; } = string.Empty;

        public int DenominationID { get; set; }

        public decimal Denomination { get; set; }

        public int PiecesPerSheet { get; set; }

        public int SheetsPerCase { get; set; }

        /// <summary>Current remaining balance in pieces (IndentTotalPieces minus approved/issued supplies).</summary>
        public int BalancePieces { get; set; }

        /// <summary>Full remaining sheets = BalancePieces / PiecesPerSheet.</summary>
        public int SupplySheets { get; set; }

        /// <summary>Remaining loose pieces = BalancePieces % PiecesPerSheet.</summary>
        public int LoosePieces { get; set; }

        public int TotalPieces { get; set; }
    }

    /// <summary>
    /// A proposed new supply draft (header fields + full remaining-balance item rows) that is NOT saved
    /// yet. It is kept in the server-side session, bound to the user name, until the user explicitly
    /// clicks Confirm (or Cancel), or until it expires. Nothing is written to the database while pending.
    /// </summary>
    public sealed class AiSupplyDraft
    {
        public string DraftId { get; set; } = string.Empty;

        public string UserName { get; set; } = string.Empty;

        public DateTime CreatedUtc { get; set; }

        public int IndentID { get; set; }

        public string IndentNo { get; set; } = string.Empty;

        public DateTime IndentDate { get; set; }

        public int OfficeID { get; set; }

        public string OfficeName { get; set; } = string.Empty;

        public DateTime SupplyDate { get; set; }

        public int SupplyTypeID { get; set; }

        public string SupplyTypeName { get; set; } = string.Empty;

        public bool SupplyTypeDefaulted { get; set; }

        public string DispatchMode { get; set; } = string.Empty;

        public bool DispatchDefaulted { get; set; }

        public string PackingType { get; set; } = string.Empty;

        public bool PackingDefaulted { get; set; }

        public string OtherPackingType { get; set; } = string.Empty;

        public int PackingQty { get; set; }

        public string Remarks { get; set; } = string.Empty;

        public List<AiSupplyDraftItem> Items { get; set; } = new();

        public int TotalPieces { get; set; }
    }

    /// <summary>Outcome of one chat supply-draft request (extraction + deterministic validation).</summary>
    public sealed class AiSupplyEntryOutcome
    {
        /// <summary>
        /// draft_ready, permission_denied, extraction_failed, ambiguous, office_required, not_found,
        /// indent_required, closed, no_balance, existing_draft, validation_failed, provider_failed or error.
        /// </summary>
        public string Outcome { get; init; } = "error";

        /// <summary>Server-written reply stored in chat history.</summary>
        public string Reply { get; init; } = string.Empty;

        public AiSupplyDraft? Draft { get; init; }

        /// <summary>True when the provider call failed; the chat layer maps this to a standard failed turn (not stored).</summary>
        public bool ProviderFailed { get; init; }

        public string Category { get; init; } = string.Empty;

        public string Message { get; init; } = string.Empty;

        public int? StatusCode { get; init; }

        public int? RetryAfterSeconds { get; init; }

        public long LatencyMs { get; init; }
    }

    /// <summary>Outcome of Confirm/Cancel for a pending supply draft.</summary>
    public sealed class AiSupplyConfirmResult
    {
        /// <summary>ok, cancelled, none, stale, expired, permission_denied, validation_failed, save_failed.</summary>
        public string Outcome { get; init; } = "none";

        public string Message { get; init; } = string.Empty;

        public bool Saved { get; init; }

        public int? SupplyID { get; init; }

        public int? IndentID { get; init; }

        /// <summary>Provenance line for a saved supply draft (null for cancel / errors).</summary>
        public AiChatSource? Source { get; init; }
    }
}
