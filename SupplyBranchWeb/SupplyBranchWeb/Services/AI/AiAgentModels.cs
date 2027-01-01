namespace SupplyBranchWeb.Services.AI
{
    /// <summary>One column/value pair shown on an AI agent draft card (never contains a plaintext password).</summary>
    public sealed class AiAgentValue
    {
        public string Column { get; set; } = string.Empty;

        /// <summary>Normalized value text, or the already-hashed password when <see cref="IsSecret"/> is true.</summary>
        public string Value { get; set; } = string.Empty;

        public bool IsSecret { get; set; }

        public bool IsNull { get; set; }
    }

    /// <summary>
    /// Phase 11: unsaved insert/update draft prepared by the admin-only AI agent from a validated plan.
    /// Stored in the server-side session bound to the user; saved only after an explicit Confirm click.
    /// There is no delete operation anywhere in this type or service.
    /// </summary>
    public sealed class AiAgentDraft
    {
        public string DraftId { get; set; } = string.Empty;

        public string UserName { get; set; } = string.Empty;

        /// <summary>insert or update.</summary>
        public string Operation { get; set; } = "insert";

        public string Table { get; set; } = string.Empty;

        public string Summary { get; set; } = string.Empty;

        public List<AiAgentValue> Values { get; set; } = new();

        public List<AiAgentValue> Key { get; set; } = new();

        public List<AiAgentValue> OldValues { get; set; } = new();

        public DateTime CreatedUtc { get; set; }

        public bool IsUpdate => string.Equals(Operation, "update", StringComparison.OrdinalIgnoreCase);

        public string OperationLabel => IsUpdate ? "Update existing record" : "Add new record";
    }

    public sealed class AiAgentConfirmResult
    {
        public string Outcome { get; init; } = string.Empty;

        public bool Saved { get; init; }

        public string Message { get; init; } = string.Empty;

        public string Operation { get; init; } = string.Empty;

        public string Table { get; init; } = string.Empty;

        public AiChatSource? Source { get; init; }
    }

    /// <summary>One prepared agent turn: deterministic tool outcome, a pending draft, or a provider failure.</summary>
    public sealed class AiAgentTurnResult
    {
        public AiToolOutcome? Tool { get; init; }

        public AiAgentDraft? Draft { get; init; }

        public string Reply { get; init; } = string.Empty;

        public AiChatSource? Source { get; init; }

        public string Outcome { get; init; } = string.Empty;

        public bool ProviderFailed { get; init; }

        public string Category { get; init; } = string.Empty;

        public string Message { get; init; } = string.Empty;

        public int? StatusCode { get; init; }

        public int? RetryAfterSeconds { get; init; }

        public long LatencyMs { get; init; }
    }
}
