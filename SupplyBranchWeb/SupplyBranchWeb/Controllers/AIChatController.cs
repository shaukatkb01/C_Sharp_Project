using Microsoft.AspNetCore.Mvc;
using SupplyBranchWeb.Models;
using SupplyBranchWeb.Services;
using SupplyBranchWeb.Services.AI;

namespace SupplyBranchWeb.Controllers
{
    /// <summary>
    /// AI Assistant chat page. Available to every signed-in Supply Branch user; provider selection is
    /// the admin-only choice from Phase 2 (server default for everyone else). All POST actions are
    /// anti-forgery protected. Phase 4 adds predefined read-only indent lookups (permission-checked, no
    /// writes) whose provenance is returned as "source". Phase 5 adds a confirmation-gated indent
    /// draft: Send can only prepare a pending draft; ConfirmIndent / CancelIndent are the only actions
    /// that save or discard it (standard form POST + redirect, nothing is saved without Confirm).
    /// Phase 6 adds a confirmation-gated draft supply from an indent's remaining balance: Send can only
    /// prepare a pending supply draft; ConfirmSupply / CancelSupply save (draft only) or discard it.
    /// Phase 7 adds predefined read-only lookups (supply, stock, sale returns, Postal Stamp Branch) that
    /// reuse the existing DAL queries and module permissions. Phase 8 adds confirmation-gated action
    /// drafts (indent correction, stock in, stock adjustment, PS file add/update, PS commemorative issue
    /// add): Send can only prepare a pending action draft; ConfirmAction / CancelAction save (after
    /// fresh re-validation with the same rules as the matching screen) or discard it. The assistant
    /// never approves, issues or changes any supply/indent/invoice status.
    /// </summary>
    public sealed class AIChatController : BaseController
    {
        private readonly AiChatService _chat;
        private readonly AiIndentEntryService _entry;
        private readonly AiSupplyEntryService _supplyEntry;
        private readonly AiActionService _actions;
        private readonly AiAgentService _agent;
        private readonly ICurrentUserService _currentUser;
        private readonly ILogger<AIChatController> _logger;

        public AIChatController(
            PermissionService permissions,
            AiChatService chat,
            AiIndentEntryService entry,
            AiSupplyEntryService supplyEntry,
            AiActionService actions,
            AiAgentService agent,
            ICurrentUserService currentUser,
            ILogger<AIChatController> logger)
            : base(permissions)
        {
            _chat = chat;
            _entry = entry;
            _supplyEntry = supplyEntry;
            _actions = actions;
            _agent = agent;
            _currentUser = currentUser;
            _logger = logger;
        }

        [HttpGet]
        public IActionResult Index(string? embed = null)
        {
            IAiProvider provider = _chat.ResolveSelectedProvider();
            string fullName = _currentUser.FullName;

            var model = new AiChatViewModel
            {
                Embed = string.Equals(embed, "1", StringComparison.Ordinal) || string.Equals(embed, "true", StringComparison.OrdinalIgnoreCase),
                ProviderName = provider.Name,
                ProviderDisplayName = provider.DisplayName,
                Model = provider.Model,
                KeySettingName = provider.KeySettingName,
                ProviderConfigured = provider.IsConfigured,
                IsAdmin = Permissions.IsAdmin,
                MaxInputCharacters = _chat.MaxInputCharacters,
                MaxHistoryMessages = _chat.MaxHistoryMessages,
                MaxMessagesPerMinute = _chat.MaxMessagesPerMinute,
                MaxMessagesPerDay = _chat.MaxMessagesPerDay,
                UserDisplayName = string.IsNullOrWhiteSpace(fullName) ? _currentUser.UserName : fullName,
                Messages = _chat.GetHistory(),
                PendingDraft = Permissions.Can("IndentEntryer") ? _entry.GetPendingDraft() : null,
                PendingSupplyDraft = Permissions.Can("SupplySearch") ? _supplyEntry.GetPendingDraft() : null,
                PendingAction = _actions.GetPendingAction(),
                PendingAgentDraft = Permissions.IsAdmin ? _agent.GetPendingAgentDraft() : null,
                AttachmentsSupported = provider.SupportsAttachments,
                MaxAttachmentsPerMessage = AiAttachmentLimits.MaxFilesPerMessage,
                MaxImageAttachmentBytes = AiAttachmentLimits.MaxImageBytes,
                MaxAudioAttachmentBytes = AiAttachmentLimits.MaxAudioBytes,
                MaxPdfAttachmentBytes = AiAttachmentLimits.MaxPdfBytes,
                MaxTotalAttachmentBytes = AiAttachmentLimits.MaxTotalBytes,
                AttachmentAccept = AiAttachmentLimits.AcceptAttribute
            };

            return View(model);
        }

        /// <summary>
        /// Sends one chat message. Phase 12: optional image / audio / PDF files (form field "attachments",
        /// up to 3 files, 16 MB request cap) are validated here by signature and size, kept in memory
        /// for this request only and forwarded to Google Gemini as inline data. Rejected files never
        /// reach the AI provider and never consume the local rate limit.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(AiAttachmentLimits.MaxRequestBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = AiAttachmentLimits.MaxRequestBytes)]
        public async Task<IActionResult> Send(string? message, List<IFormFile>? attachments, CancellationToken cancellationToken)
        {
            try
            {
                AiAttachmentReadResult attachmentRead = await AiAttachmentReader.ReadAsync(attachments, cancellationToken);
                if (!attachmentRead.Success)
                {
                    _logger.LogInformation(
                        "AI chat attachment rejected for {User}: category={Category}, files={FileCount}.",
                        User.Identity?.Name, attachmentRead.Category, attachments?.Count ?? 0);
                    return StatusCode(StatusCodes.Status400BadRequest, new
                    {
                        success = false,
                        reply = string.Empty,
                        provider = string.Empty,
                        displayName = string.Empty,
                        model = string.Empty,
                        category = attachmentRead.Category,
                        message = attachmentRead.Message
                    });
                }

                AiChatTurnResult result = await _chat.SendAsync(message, attachmentRead.Attachments, cancellationToken);
                int status = result.Category is "empty_message" or "message_too_long" or "attachments_unsupported"
                    ? StatusCodes.Status400BadRequest
                    : StatusCodes.Status200OK;

                return StatusCode(status, new
                {
                    success = result.Success,
                    reply = result.Reply,
                    provider = result.Provider,
                    displayName = result.DisplayName,
                    model = result.Model,
                    category = result.Category,
                    message = result.Message,
                    statusCode = result.StatusCode,
                    latencyMs = result.LatencyMs,
                    retryAfterSeconds = result.RetryAfterSeconds,
                    remainingToday = result.RemainingToday,
                    source = result.Source,
                    pendingDraft = result.PendingDraft,
                    pendingSupplyDraft = result.PendingSupplyDraft,
                    pendingActionDraft = result.PendingActionDraft,
                    pendingAgentDraft = result.PendingAgentDraft
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error while handling an AI chat message for {User}.", User.Identity?.Name);
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    success = false,
                    category = "request_failed",
                    message = "Unexpected error while sending the message. Please try again."
                });
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Clear()
        {
            _chat.Clear();
            _logger.LogInformation("AI chat history cleared by {User} (pending indent/supply/action drafts and remembered indent discarded).", User.Identity?.Name);
            return Json(new { success = true });
        }

        /// <summary>
        /// Explicit confirmation of the pending indent draft (draft card "Confirm and save" button).
        /// This is the only AI path that saves an indent; it re-checks permission and all rules and
        /// calls the existing IndentDAL.SaveIndent. Always redirects back to the chat page.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult ConfirmIndent(string? draftId, string? embed = null)
        {
            AiEntryConfirmResult result = _entry.ConfirmPendingDraft(draftId);
            _logger.LogInformation(
                "AI indent draft confirmation by {User}: outcome={Outcome}, saved={Saved}.",
                User.Identity?.Name, result.Outcome, result.Saved);
            _chat.AppendAssistantNotice(result.Message, result.Source);
            return RedirectToChat(embed);
        }

        /// <summary>Discards the pending indent draft. Nothing is saved. Kept as an endpoint for compatibility; the draft card no longer shows a Cancel draft button.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult CancelIndent(string? draftId, string? embed = null)
        {
            AiEntryConfirmResult result = _entry.CancelPendingDraft(draftId);
            _logger.LogInformation(
                "AI indent draft cancellation by {User}: outcome={Outcome}.",
                User.Identity?.Name, result.Outcome);
            _chat.AppendAssistantNotice(result.Message);
            return RedirectToChat(embed);
        }

        /// <summary>
        /// Explicit confirmation of the pending supply draft (draft card "Confirm and save supply draft"
        /// button). This is the only AI path that saves a supply; it re-checks permission (Supply Search),
        /// the fresh remaining balance and all Supply entry rules, and calls the existing
        /// SupplyDAL.CreateSupplyDraft + EnsureValidInvoice as a DRAFT only (StatusID = 1). The assistant
        /// never approves or issues it. Always redirects back to the chat page.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult ConfirmSupply(string? draftId, string? embed = null)
        {
            AiSupplyConfirmResult result = _supplyEntry.ConfirmPendingDraft(draftId);
            _logger.LogInformation(
                "AI supply draft confirmation by {User}: outcome={Outcome}, saved={Saved}, supplyId={SupplyId}.",
                User.Identity?.Name, result.Outcome, result.Saved, result.SupplyID);
            _chat.AppendAssistantNotice(result.Message, result.Source);
            return RedirectToChat(embed);
        }

        /// <summary>Discards the pending supply draft. Nothing is saved. Kept as an endpoint for compatibility; the draft card no longer shows a Cancel draft button.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult CancelSupply(string? draftId, string? embed = null)
        {
            AiSupplyConfirmResult result = _supplyEntry.CancelPendingDraft(draftId);
            _logger.LogInformation(
                "AI supply draft cancellation by {User}: outcome={Outcome}.",
                User.Identity?.Name, result.Outcome);
            _chat.AppendAssistantNotice(result.Message);
            return RedirectToChat(embed);
        }

        /// <summary>
        /// Explicit confirmation of the pending Phase 8 action draft (action draft card Confirm button).
        /// This is the only AI path that saves an indent correction, stock in, stock adjustment, PS file
        /// add/update or PS commemorative issue add. It re-checks the user, expiry, draft id, module
        /// permission and every rule with fresh database data, then calls the same DAL method as the
        /// matching screen. The assistant never approves, issues or changes any supply/indent/invoice
        /// status. Always redirects back to the chat page.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult ConfirmAction(string? draftId, string? embed = null)
        {
            AiActionConfirmResult result = _actions.ConfirmPendingAction(draftId);
            _logger.LogInformation(
                "AI action confirmation by {User}: action={Action}, outcome={Outcome}, saved={Saved}.",
                User.Identity?.Name, result.ActionType, result.Outcome, result.Saved);
            _chat.AppendAssistantNotice(result.Message, result.Source);
            return RedirectToChat(embed);
        }

        /// <summary>Discards the pending Phase 8 action draft. Nothing is saved. Kept as an endpoint for compatibility; the draft card no longer shows a Cancel draft button.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult CancelAction(string? draftId, string? embed = null)
        {
            AiActionConfirmResult result = _actions.CancelPendingAction(draftId);
            _logger.LogInformation(
                "AI action draft cancellation by {User}: action={Action}, outcome={Outcome}.",
                User.Identity?.Name, result.ActionType, result.Outcome);
            _chat.AppendAssistantNotice(result.Message);
            return RedirectToChat(embed);
        }

        /// <summary>
        /// Explicit confirmation of the pending Phase 11 AI agent draft (agent draft card Confirm button).
        /// Admin-only. This is the only AI path that saves an agent insert/update; it re-checks the admin
        /// permission, expiry, draft id, schema, keys, foreign keys, approval-status guard and password
        /// hashing with fresh data, then runs one parameterized INSERT or UPDATE. Delete, approve and
        /// issue are never available. Always redirects back to the chat page.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult ConfirmAgent(string? draftId, string? embed = null)
        {
            AiAgentConfirmResult result = _agent.ConfirmPendingDraft(draftId);
            _logger.LogInformation(
                "AI agent draft confirmation by {User}: operation={Operation}, table={Table}, outcome={Outcome}, saved={Saved}.",
                User.Identity?.Name, result.Operation, result.Table, result.Outcome, result.Saved);
            _chat.AppendAssistantNotice(result.Message, result.Source);
            return RedirectToChat(embed);
        }

        /// <summary>Discards the pending Phase 11 AI agent draft. Nothing is saved. Kept as an endpoint for compatibility; the draft card no longer shows a Cancel draft button.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult CancelAgent(string? draftId, string? embed = null)
        {
            AiAgentConfirmResult result = _agent.CancelPendingDraft(draftId);
            _logger.LogInformation(
                "AI agent draft cancellation by {User}: operation={Operation}, table={Table}, outcome={Outcome}.",
                User.Identity?.Name, result.Operation, result.Table, result.Outcome);
            _chat.AppendAssistantNotice(result.Message);
            return RedirectToChat(embed);
        }

        /// <summary>Redirects back to the chat page, keeping the floating-panel embed mode when it was used.</summary>
        private IActionResult RedirectToChat(string? embed)
        {
            return string.Equals(embed, "1", StringComparison.Ordinal)
                ? RedirectToAction(nameof(Index), new { embed = "1" })
                : RedirectToAction(nameof(Index));
        }
    }
}
