using SupplyBranchWeb.Services.AI;

namespace SupplyBranchWeb.Models
{
    public sealed class AiChatViewModel
    {
        public string ProviderName { get; init; } = string.Empty;

        public string ProviderDisplayName { get; init; } = string.Empty;

        public string Model { get; init; } = string.Empty;

        public string KeySettingName { get; init; } = string.Empty;

        public bool ProviderConfigured { get; init; }

        public bool IsAdmin { get; init; }

        public int MaxInputCharacters { get; init; }

        public int MaxHistoryMessages { get; init; }

        public int MaxMessagesPerMinute { get; init; }

        public int MaxMessagesPerDay { get; init; }

        public string UserDisplayName { get; init; } = string.Empty;

        public List<AiChatMessage> Messages { get; init; } = new();

        /// <summary>Unsaved indent draft waiting for explicit confirmation (Phase 5); null when none.</summary>
        public AiIndentDraft? PendingDraft { get; init; }

        /// <summary>Unsaved supply draft waiting for explicit confirmation (Phase 6); null when none.</summary>
        public AiSupplyDraft? PendingSupplyDraft { get; init; }

        /// <summary>Unsaved Phase 8 action draft (correction / stock / PS entry) waiting for confirmation; null when none.</summary>
        public AiPendingAction? PendingAction { get; init; }

        /// <summary>Unsaved Phase 11 AI agent draft (admin-only insert/update, confirm required); null when none.</summary>
        public AiAgentDraft? PendingAgentDraft { get; init; }

        /// <summary>True when rendered inside the floating assistant panel iframe (/AIChat?embed=1).</summary>
        public bool Embed { get; init; }

        /// <summary>Phase 12: true when the selected provider can read image / audio / PDF attachments (Gemini).</summary>
        public bool AttachmentsSupported { get; init; }

        public int MaxAttachmentsPerMessage { get; init; }

        public int MaxImageAttachmentBytes { get; init; }

        public int MaxAudioAttachmentBytes { get; init; }

        public int MaxPdfAttachmentBytes { get; init; }

        public int MaxTotalAttachmentBytes { get; init; }

        /// <summary>Value for the file picker's accept attribute.</summary>
        public string AttachmentAccept { get; init; } = string.Empty;
    }
}
