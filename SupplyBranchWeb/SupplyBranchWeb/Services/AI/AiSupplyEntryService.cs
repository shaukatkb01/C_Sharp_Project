using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Helpers;
using SupplyBranchWeb.Models;

namespace SupplyBranchWeb.Services.AI
{
    /// <summary>
    /// Phase 6: confirmed supply-draft creation from an indent's remaining denomination balance.
    /// The provider only EXTRACTS optional header fields (indent number / office only when written in
    /// the message, supply date, supply type, dispatch mode, packing type, other packing, remarks).
    /// The app resolves the indent deterministically (explicit indent number, explicit office's latest
    /// indent, or the indent remembered from the last read-only lookup in this session), reads the FULL
    /// remaining balance from the existing SupplyDAL.GetIndentItems query (vwIndentBalance), validates
    /// everything with the same rules as the Supply entry screen (supply type default 2/1003, dispatch
    /// and packing lists, whole-case check, unit conversion, StockMaster row, automatic stock entry) and
    /// stores the result as a PENDING DRAFT in the session. Nothing is written to the database until the
    /// user clicks Confirm on the supply draft card. Confirming re-checks permission (Supply Search, same
    /// as making a new supply from an indent), re-reads the fresh remaining balance and creates a DRAFT
    /// only through the existing SupplyDAL.CreateSupplyDraft + EnsureValidInvoice. The assistant never
    /// approves, issues or changes any status, and stock is not deducted until issue on the Supply screen.
    /// Every step is audit-logged without message text or remarks.
    /// </summary>
    public sealed class AiSupplyEntryService
    {
        public const string SessionKey = "sb_ai_pending_supply";
        public const string SupplyDraftSourceLabel = "Supply draft (confirmed by you)";

        private const string ActionDraft = "supply_create_draft";
        private const string ActionConfirm = "supply_create_confirm";
        private const string ActionCancel = "supply_create_cancel";

        private const int MaxDraftAgeMinutes = 30;
        private const int MaxIndentNoLength = 150;
        private const int MaxRemarksLength = 250;
        private const int MaxOtherPackingLength = 100;
        private const int ExtractionMaxOutputTokens = 700;
        private const int ServiceCategoryId = 2;
        private const int DefaultPublicSupplyTypeId = 1003;
        private const int DefaultServiceSupplyTypeId = 2;

        private static readonly DateTime MinSupplyDate = new(2000, 1, 1);

        private static readonly string[] DispatchModes =
        {
            "By Post", "By Local Delivery", "By RMS", "By Courier", "By Hand", "Other"
        };

        private static readonly string[] PackingTypes =
        {
            "Bags", "Case", "Sheets", "Labels", "Packet", "Parcel", "Envelope", "Other"
        };

        private static readonly Dictionary<string, string> DispatchAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["post"] = "By Post",
            ["postal"] = "By Post",
            ["local"] = "By Local Delivery",
            ["local delivery"] = "By Local Delivery",
            ["delivery"] = "By Local Delivery",
            ["rms"] = "By RMS",
            ["courier"] = "By Courier",
            ["courier service"] = "By Courier",
            ["hand"] = "By Hand",
            ["in hand"] = "By Hand",
            ["haath"] = "By Hand",
            ["other"] = "Other"
        };

        private static readonly Dictionary<string, string> PackingAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["bag"] = "Bags",
            ["bags"] = "Bags",
            ["bora"] = "Bags",
            ["bori"] = "Bags",
            ["case"] = "Case",
            ["cases"] = "Case",
            ["box"] = "Case",
            ["boxes"] = "Case",
            ["carton"] = "Case",
            ["sheet"] = "Sheets",
            ["sheets"] = "Sheets",
            ["ream"] = "Sheets",
            ["reams"] = "Sheets",
            ["label"] = "Labels",
            ["labels"] = "Labels",
            ["loose"] = "Labels",
            ["stamp"] = "Labels",
            ["stamps"] = "Labels",
            ["packet"] = "Packet",
            ["packets"] = "Packet",
            ["pack"] = "Packet",
            ["packs"] = "Packet",
            ["parcel"] = "Parcel",
            ["parcels"] = "Parcel",
            ["envelope"] = "Envelope",
            ["envelopes"] = "Envelope",
            ["other"] = "Other"
        };

        private static readonly RegexOptions RegexFlags =
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        // "supply", "supplies" or Urdu "سپلائی".
        private static readonly Regex SupplyKeywordRegex = new(@"\bsuppl(y|ies)\b|\u0633\u067E\u0644\u0627\u0626\u06CC", RegexFlags);

        // How-to / conceptual questions stay plain chat even when they contain a create verb
        // ("supply draft kaise bana do", "how to create a supply draft", "indent vs supply").
        private static readonly Regex HowToRegex = new(
            @"\b(kaise|kesay|kese|how\s+to|how\s+do|how\s+can|how\s+does|explain|explanation|difference|differences|define|definition|meaning|matlab|versus|vs|tarika|tareeqa|method|steps|process)\b|\bkya\s+(hai|hain|hoti|hota|hote)\b|\bwhat\s+(is|are)\b|\bbanane\s+ka\b",
            RegexFlags);

        // Create/add/save/generate intent words (English + Roman Urdu). "entry" alone is deliberately
        // not a verb here so "supply entry approve karo" or "supply entry settings" never starts a draft.
        private static readonly Regex EntryVerbRegex = new(
            @"\b(create|add|enter|save|generate|prepare|make|banayein|banayen|banaye|banao|banaen|bana\s*do|banade|daalo|daal\s*do|darj|likh\s*do)\b|\b(new|naya|nayi|naye)\s+(draft\s+)?suppl(y|ies)\b|\bnew\s+supply\s+entry\b",
            RegexFlags);

        private static readonly Regex DraftChahiyeRegex = new(
            @"\bdraft\b.*\b(chahiye|chahye|required|needed)\b|\b(chahiye|chahye)\b.*\bdraft\b",
            RegexFlags);

        private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly string[] DateFormats =
        {
            "yyyy-MM-dd", "yyyy/M/d", "yyyy/MM/dd", "d-M-yyyy", "dd-MM-yyyy", "d/M/yyyy", "dd/MM/yyyy",
            "d MMM yyyy", "dd MMM yyyy", "d MMMM yyyy", "dd MMMM yyyy", "MMM d, yyyy", "MMMM d, yyyy"
        };

        private const string PermissionDeniedReply =
            "Your account does not have permission to create supply drafts in Supply Branch. Saving a supply draft needs the Supply Search (Generate Draft) module, the same permission as making a new supply from an indent on the Supply entry screen. Please contact an administrator if you need this access.";

        private const string GuidanceReply =
            "I could not prepare a supply draft from that message, and nothing was saved. Please send your request in one message. If no indent was looked up in this chat, write the indent number or office name - for example: \"Draft supply for indent no ...\" or \"Treasury Office Quetta ka last indent ka draft supply bana do\". Date, supply type, dispatch mode and packing type are optional; the app uses the same defaults as the Supply entry screen, and the items always come from the indent's full current remaining balance.";

        private const string IndentRequiredReply =
            "Which indent should I prepare the supply draft for? First ask me for an indent lookup (for example \"Treasury Office Quetta ka last indent\"), or write the indent number in your request (for example \"Draft supply for indent no ...\"). Nothing was saved.";

        private const string DraftFailedReply =
            "The supply draft could not be prepared right now. Nothing was saved. Please try again, or use the Supply entry screen in the app.";

        public const string ExtractionPrompt =
            """
            You extract header fields for a NEW supply draft in the Supply Branch Management System. The user writes in English, Urdu or Roman Urdu. You do not save anything: the app reads the indent's remaining balance, shows a draft and the user must confirm it.

            Reply with ONE JSON object only. No Markdown, no code fences, no explanation.
            Schema:
            {"indentNo":"<indent number only if written in this message, else empty>","office":"<office name only if written in this message, else empty>","supplyDate":"<YYYY-MM-DD or empty>","supplyType":"<supply type name only if written in this message, else empty>","dispatchMode":"<dispatch mode only if written in this message, else empty>","packingType":"<packing type only if written in this message, else empty>","otherPackingType":"<other packing description or empty>","remarks":"<remarks or empty>"}

            Rules:
            - Copy the values exactly as the user wrote them. Never invent values; use "" when a value is not clearly stated in this message.
            - "indentNo" and "office" must come only from this message, not from earlier chat messages. If the user says "is indent" / "this indent" / "en denominations" without writing an indent number or office name, use "".
            - Do NOT extract items, denominations or quantities: the app always fills the indent's full current remaining balance.
            - "supplyDate" only if a date is stated. If the user says today / aaj, use {TODAY}. Otherwise use "".
            - "supplyType" only if a supply type is stated (for example Service, Public Postage Stamps & Stationery). Otherwise "".
            - "dispatchMode" only if stated: By Post, By Local Delivery, By RMS, By Courier, By Hand or Other.
            - "packingType" only if stated: Bags, Case, Sheets, Labels, Packet, Parcel, Envelope or Other.
            - "otherPackingType" only when packingType is Other and the user describes it; otherwise "".
            - "remarks" is the remarks text the user wants on the supply; otherwise "".
            """;

        private readonly PermissionService _permissions;
        private readonly ICurrentUserService _currentUser;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly IndentDAL _indentDal;
        private readonly SupplyDAL _supplyDal;
        private readonly StockDAL _stockDal;
        private readonly SupplyNumberGenerator _numberGenerator;
        private readonly AiDataToolService _tools;
        private readonly ILogger<AiSupplyEntryService> _logger;

        public AiSupplyEntryService(
            PermissionService permissions,
            ICurrentUserService currentUser,
            IHttpContextAccessor httpContextAccessor,
            IndentDAL indentDal,
            SupplyDAL supplyDal,
            StockDAL stockDal,
            SupplyNumberGenerator numberGenerator,
            AiDataToolService tools,
            ILogger<AiSupplyEntryService> logger)
        {
            _permissions = permissions;
            _currentUser = currentUser;
            _httpContextAccessor = httpContextAccessor;
            _indentDal = indentDal;
            _supplyDal = supplyDal;
            _stockDal = stockDal;
            _numberGenerator = numberGenerator;
            _tools = tools;
            _logger = logger;
        }

        /// <summary>True when the message asks to prepare/create a supply draft (not a how-to question).</summary>
        public static bool IsSupplyDraftIntent(string? message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return false;

            string trimmed = message.Trim();
            string lower = trimmed.ToLowerInvariant();

            if (!SupplyKeywordRegex.IsMatch(lower))
                return false;

            if (HowToRegex.IsMatch(lower))
                return false;

            return EntryVerbRegex.IsMatch(lower) || DraftChahiyeRegex.IsMatch(lower);
        }

        private string CurrentUser() => _currentUser.UserName ?? string.Empty;

        private bool HasSupplyAccess() => _permissions.IsAuthenticated && _permissions.Can("SupplySearch");

        // -----------------------------------------------------------------
        // Draft preparation (one provider call: extract header fields, then validate)
        // -----------------------------------------------------------------

        public async Task<AiSupplyEntryOutcome> PrepareDraftAsync(string message, IAiProvider provider, CancellationToken cancellationToken)
        {
            long started = Stopwatch.GetTimestamp();
            string user = CurrentUser();

            if (!HasSupplyAccess())
            {
                Audit(ActionDraft, "permission_denied", null, null, null, 0, started);
                return new AiSupplyEntryOutcome { Outcome = "permission_denied", Reply = PermissionDeniedReply };
            }

            var request = new AiChatRequest
            {
                SystemPrompt = ExtractionPrompt.Replace("{TODAY}", DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                Messages = new List<AiChatMessage> { new() { Role = "user", Content = message } },
                MaxOutputTokens = ExtractionMaxOutputTokens,
                Temperature = 0
            };

            AiChatResult result;
            try
            {
                result = await provider.GenerateAsync(request, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI supply draft extraction call failed for {User}.", user);
                Audit(ActionDraft, "provider_error", null, null, null, 0, started);
                return new AiSupplyEntryOutcome { Outcome = "error", Reply = DraftFailedReply };
            }

            if (!result.Success)
            {
                Audit(ActionDraft, "provider_failed", null, null, null, 0, started);
                return new AiSupplyEntryOutcome
                {
                    Outcome = "provider_failed",
                    ProviderFailed = true,
                    Category = AiResponseParsing.Category(result.ErrorKind),
                    Message = result.ErrorMessage,
                    StatusCode = result.StatusCode,
                    RetryAfterSeconds = result.RetryAfterSeconds,
                    LatencyMs = result.LatencyMs
                };
            }

            ExtractedSupply? parsed = ParseExtracted(result.Text);
            if (parsed == null)
            {
                Audit(ActionDraft, "extraction_failed", null, null, null, 0, started);
                return new AiSupplyEntryOutcome { Outcome = "extraction_failed", Reply = GuidanceReply, LatencyMs = result.LatencyMs };
            }

            int? resolvedIndentId = ResolveIndent(parsed, out string resolveOutcome, out string resolveReply);
            if (!resolvedIndentId.HasValue)
            {
                Audit(ActionDraft, resolveOutcome, null, CleanForAudit(parsed.IndentNo), null, 0, started);
                return new AiSupplyEntryOutcome { Outcome = resolveOutcome, Reply = resolveReply, LatencyMs = result.LatencyMs };
            }

            int indentId = resolvedIndentId.Value;
            DataRow? record;
            string indentNo = CleanSingleLine(parsed.IndentNo);
            try
            {
                record = _indentDal.GetIndentRecord(indentId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI supply draft could not read indent {IndentId} for {User}.", indentId, user);
                Audit(ActionDraft, "error", indentId, CleanForAudit(parsed.IndentNo), null, 0, started);
                return new AiSupplyEntryOutcome { Outcome = "error", Reply = DraftFailedReply };
            }

            if (record == null)
            {
                Audit(ActionDraft, "not_found", indentId, CleanForAudit(parsed.IndentNo), null, 0, started);
                return new AiSupplyEntryOutcome
                {
                    Outcome = "not_found",
                    Reply = "No indent record was found for that request. Nothing was saved. Check the indent number, or ask me for an indent lookup first.",
                    LatencyMs = result.LatencyMs
                };
            }

            indentNo = Str(record, "IndentNo");
            string officeName = Str(record, "OfficeName");
            int officeId = ToInt(record["OfficeID"]);
            int indentStatus = ToInt(record["IndentStatus"]);
            DateTime indentDate = Date(record, "IndentDate") ?? DateTime.Today;

            if (indentStatus == 7)
            {
                Audit(ActionDraft, "closed", indentId, indentNo, null, 0, started);
                return new AiSupplyEntryOutcome
                {
                    Outcome = "closed",
                    Reply = $"This indent ({indentNo}) is already closed. No further supply can be made for it. Nothing was saved.",
                    LatencyMs = result.LatencyMs
                };
            }

            int existingDraftId;
            DataTable items;
            try
            {
                existingDraftId = _supplyDal.GetExistingDraft(indentId);
                if (existingDraftId > 0)
                {
                    Audit(ActionDraft, "existing_draft", indentId, indentNo, null, 0, started);
                    return new AiSupplyEntryOutcome
                    {
                        Outcome = "existing_draft",
                        Reply = $"This indent already has a draft supply (Supply ID #{existingDraftId}). The assistant will not create another draft for the same indent. Open the existing draft in the Supply screen: /Supply/Edit/{existingDraftId}. Nothing was saved.",
                        LatencyMs = result.LatencyMs
                    };
                }

                items = _supplyDal.GetIndentItems(indentId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI supply draft could not read the remaining balance for indent {IndentId}, user {User}.", indentId, user);
                Audit(ActionDraft, "error", indentId, indentNo, null, 0, started);
                return new AiSupplyEntryOutcome { Outcome = "error", Reply = DraftFailedReply };
            }

            if (items.Rows.Count == 0)
            {
                Audit(ActionDraft, "no_balance", indentId, indentNo, null, 0, started);
                return new AiSupplyEntryOutcome
                {
                    Outcome = "no_balance",
                    Reply = $"This indent ({indentNo}) has no remaining balance to supply - no pending items were found. Nothing was saved.",
                    LatencyMs = result.LatencyMs
                };
            }

            AiSupplyDraft? draft;
            string? error;
            try
            {
                draft = ValidateAndBuildDraft(user, indentId, indentNo, officeId, officeName, indentDate, items, parsed, out error);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI supply draft validation failed for {User}, indentId={IndentId}.", user, indentId);
                Audit(ActionDraft, "error", indentId, indentNo, null, 0, started);
                return new AiSupplyEntryOutcome { Outcome = "error", Reply = DraftFailedReply };
            }

            if (draft == null)
            {
                Audit(ActionDraft, "validation_failed", indentId, indentNo, null, 0, started);
                return new AiSupplyEntryOutcome
                {
                    Outcome = "validation_failed",
                    Reply = "Draft supply not created and nothing was saved. " + (error ?? "The supply details are not valid."),
                    LatencyMs = result.LatencyMs
                };
            }

            HttpContext? context = _httpContextAccessor.HttpContext;
            if (context == null)
            {
                Audit(ActionDraft, "error", indentId, indentNo, null, 0, started);
                return new AiSupplyEntryOutcome { Outcome = "error", Reply = DraftFailedReply };
            }

            bool replaced = ReadPendingDraft(context) != null;
            try
            {
                context.Session.SetString(SessionKey, JsonSerializer.Serialize(draft));
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Could not save the pending AI supply draft in session: {Message}", ex.Message);
                Audit(ActionDraft, "error", indentId, indentNo, null, 0, started);
                return new AiSupplyEntryOutcome { Outcome = "error", Reply = DraftFailedReply };
            }

            Audit(ActionDraft, "draft_ready", indentId, indentNo, null, draft.Items.Count, started);
            return new AiSupplyEntryOutcome
            {
                Outcome = "draft_ready",
                Reply = BuildDraftReply(draft, replaced, provider.DisplayName),
                Draft = draft,
                LatencyMs = result.LatencyMs
            };
        }

        private int? ResolveIndent(ExtractedSupply parsed, out string auditOutcome, out string reply)
        {
            auditOutcome = "indent_required";
            reply = IndentRequiredReply;

            string rawIndentNo = CleanSingleLine(parsed.IndentNo);
            if (rawIndentNo.Length > 0)
            {
                string term = rawIndentNo.Length > MaxIndentNoLength ? rawIndentNo[..MaxIndentNoLength] : rawIndentNo;
                int? exact = _indentDal.GetIndentIDByNo(term);
                if (exact.HasValue)
                {
                    auditOutcome = "resolved";
                    return exact.Value;
                }

                DataTable matches = _indentDal.SearchIndent(null, null, null, null, term);
                if (matches.Rows.Count == 1)
                {
                    auditOutcome = "resolved";
                    return ToInt(matches.Rows[0]["IndentID"]);
                }

                if (matches.Rows.Count > 1)
                {
                    auditOutcome = "ambiguous";
                    var builder = new StringBuilder();
                    builder.Append("More than one indent matches \"").Append(term).Append("\". Please write the full indent number exactly as it appears in the Indent register and send the complete supply request again:");
                    int count = Math.Min(matches.Rows.Count, 5);
                    for (int i = 0; i < count; i++)
                    {
                        DataRow row = matches.Rows[i];
                        builder.Append('\n').Append(i + 1).Append(". ").Append(Str(row, "IndentNo"))
                            .Append(" - ").Append(Str(row, "OfficeName"))
                            .Append(" - ").Append(ShortDate(Date(row, "IndentDate")));
                    }
                    if (matches.Rows.Count > count)
                        builder.Append("\nand ").Append(matches.Rows.Count - count).Append(" more indents.");
                    builder.Append("\nNothing was saved.");
                    reply = builder.ToString();
                    return null;
                }

                auditOutcome = "not_found";
                reply = $"No indent was found matching \"{term}\". Check the indent number, or open the Indent screen to search. Nothing was saved.";
                return null;
            }

            string rawOffice = CleanSingleLine(parsed.Office);
            if (rawOffice.Length > 0)
            {
                AiOfficeMatch office = _tools.ResolveOfficeName(rawOffice);
                if (office.Kind == AiOfficeMatchKind.Ambiguous)
                {
                    auditOutcome = "ambiguous";
                    var builder = new StringBuilder();
                    builder.Append("More than one office matches that name. Please write the full office name and send the complete supply request again:");
                    int number = 1;
                    foreach (string candidate in office.Candidates)
                        builder.Append('\n').Append(number++).Append(". ").Append(candidate);
                    int remaining = office.TotalCandidates - office.Candidates.Count;
                    if (remaining > 0)
                        builder.Append("\n.and ").Append(remaining).Append(" more offices.");
                    builder.Append("\nNothing was saved.");
                    reply = builder.ToString();
                    return null;
                }

                if (office.Kind != AiOfficeMatchKind.Unique)
                {
                    auditOutcome = "office_required";
                    reply = $"Office '{rawOffice}' was not found in Supply Branch. Please write the full office name exactly as in the app and send the request again. Nothing was saved.";
                    return null;
                }

                DataRow? header = _indentDal.GetLastIndentByOffice(office.OfficeID);
                if (header == null)
                {
                    auditOutcome = "not_found";
                    reply = $"No indent record was found for {office.OfficeName} in the indent register. Nothing was saved.";
                    return null;
                }

                auditOutcome = "resolved";
                return ToInt(header["IndentID"]);
            }

            AiIndentContext? remembered = _tools.GetRememberedIndent();
            if (remembered != null)
            {
                auditOutcome = "resolved";
                return remembered.IndentID;
            }

            auditOutcome = "indent_required";
            reply = IndentRequiredReply;
            return null;
        }

        private AiSupplyDraft? ValidateAndBuildDraft(
            string user,
            int indentId,
            string indentNo,
            int officeId,
            string officeName,
            DateTime indentDate,
            DataTable items,
            ExtractedSupply parsed,
            out string? error)
        {
            error = null;

            if (!TryBuildLines(items, out List<SupplyLine> lines, out List<AiSupplyDraftItem> draftItems, out error))
                return null;

            string rawDate = CleanSingleLine(parsed.SupplyDate);
            DateTime supplyDate;
            if (rawDate.Length == 0)
            {
                supplyDate = DateTime.Today;
            }
            else if (!TryParseDate(rawDate, out supplyDate))
            {
                error = "The supply date could not be read. Please write it as YYYY-MM-DD (for example 2026-12-28).";
                return null;
            }

            if (supplyDate < MinSupplyDate || supplyDate > DateTime.Today.AddYears(1))
            {
                error = "The supply date is outside the allowed range (2000-01-01 to one year from today).";
                return null;
            }

            string remarks = CleanSingleLine(parsed.Remarks);
            if (remarks.Length > MaxRemarksLength)
            {
                error = $"Remarks are too long (maximum {MaxRemarksLength} characters).";
                return null;
            }

            DataTable supplyTypeTable = _supplyDal.GetSupplyTypes();
            var supplyTypes = new List<(int Id, string Name)>();
            foreach (DataRow row in supplyTypeTable.Rows)
                supplyTypes.Add((ToInt(row["SupplyTypeID"]), CleanSingleLine(Convert.ToString(row["SupplyTypeName"], CultureInfo.InvariantCulture))));

            int supplyTypeId = 0;
            string supplyTypeName = string.Empty;
            bool supplyTypeDefaulted = false;
            string rawSupplyType = CleanSingleLine(parsed.SupplyType);
            if (rawSupplyType.Length == 0)
            {
                int preferred = draftItems.Any(item => item.CategoryID == ServiceCategoryId)
                    ? DefaultServiceSupplyTypeId
                    : DefaultPublicSupplyTypeId;
                (int Id, string Name)? preferredType = supplyTypes.Where(t => t.Id == preferred).Select(t => ((int, string)?)t).FirstOrDefault();
                if (preferredType == null)
                {
                    error = "Supply type is not set and the default supply type is not configured. Please write the supply type (for example Service) and send the request again.";
                    return null;
                }

                supplyTypeId = preferredType.Value.Id;
                supplyTypeName = preferredType.Value.Name;
                supplyTypeDefaulted = true;
            }
            else if (!TryResolveSupplyType(supplyTypes, rawSupplyType, out supplyTypeId, out supplyTypeName))
            {
                string available = string.Join(", ", supplyTypes.Select(t => t.Name).Where(n => n.Length > 0));
                error = $"Supply type '{rawSupplyType}' was not found. Available supply types: {available}.";
                return null;
            }

            string rawDispatch = CleanSingleLine(parsed.DispatchMode);
            if (!TryResolveOption(rawDispatch, DispatchModes, DispatchAliases, out string dispatchMode))
            {
                error = $"Dispatch mode '{rawDispatch}' is not available. Allowed dispatch modes: {string.Join(", ", DispatchModes)}.";
                return null;
            }

            bool dispatchDefaulted = dispatchMode.Length == 0;
            if (dispatchDefaulted)
                dispatchMode = "By Post";

            string rawPacking = CleanSingleLine(parsed.PackingType);
            if (!TryResolveOption(rawPacking, PackingTypes, PackingAliases, out string packingType))
            {
                error = $"Packing type '{rawPacking}' is not available. Allowed packing types: {string.Join(", ", PackingTypes)}.";
                return null;
            }

            bool packingDefaulted = packingType.Length == 0;
            if (packingDefaulted)
                packingType = draftItems.Any(item => item.SupplySheets > 0) ? "Sheets" : "Labels";

            string otherPackingType = string.Empty;
            if (string.Equals(packingType, "Other", StringComparison.OrdinalIgnoreCase))
            {
                otherPackingType = CleanSingleLine(parsed.OtherPackingType);
                if (otherPackingType.Length == 0)
                {
                    error = "Other packing is selected, but the other packing type is missing. Please write what packing type is used and send the request again.";
                    return null;
                }

                if (otherPackingType.Length > MaxOtherPackingLength)
                {
                    error = $"Other packing type is too long (maximum {MaxOtherPackingLength} characters).";
                    return null;
                }
            }

            int packingQty = 0;
            if (string.Equals(packingType, "Case", StringComparison.OrdinalIgnoreCase))
            {
                string? caseError = ComputeCasePackingQty(draftItems, out packingQty);
                if (caseError != null)
                {
                    error = caseError;
                    return null;
                }
            }

            List<StockLine> stock = BuildAutoStockLines(lines);
            string? stockPackingError = ValidateStockPacking(packingType, lines, stock);
            if (stockPackingError != null)
            {
                error = stockPackingError;
                return null;
            }

            string? missingStockError = FindMissingStockMasterError(lines, draftItems);
            if (missingStockError != null)
            {
                error = missingStockError;
                return null;
            }

            long totalPieces = draftItems.Sum(item => (long)item.TotalPieces);
            if (totalPieces > int.MaxValue)
            {
                error = "The total pieces are too large for one supply draft.";
                return null;
            }

            return new AiSupplyDraft
            {
                DraftId = Guid.NewGuid().ToString("N"),
                UserName = user,
                CreatedUtc = DateTime.UtcNow,
                IndentID = indentId,
                IndentNo = indentNo,
                IndentDate = indentDate,
                OfficeID = officeId,
                OfficeName = officeName,
                SupplyDate = supplyDate,
                SupplyTypeID = supplyTypeId,
                SupplyTypeName = supplyTypeName,
                SupplyTypeDefaulted = supplyTypeDefaulted,
                DispatchMode = dispatchMode,
                DispatchDefaulted = dispatchDefaulted,
                PackingType = packingType,
                PackingDefaulted = packingDefaulted,
                OtherPackingType = otherPackingType,
                PackingQty = packingQty,
                Remarks = remarks,
                Items = draftItems,
                TotalPieces = (int)totalPieces
            };
        }

        private static bool TryBuildLines(
            DataTable items,
            out List<SupplyLine> lines,
            out List<AiSupplyDraftItem> draftItems,
            out string? error)
        {
            lines = new List<SupplyLine>();
            draftItems = new List<AiSupplyDraftItem>();
            error = null;
            long grandTotal = 0;

            foreach (DataRow row in items.Rows)
            {
                int remaining = ToInt(row["RemainingTotalPieces"]);
                if (remaining <= 0)
                    continue;

                int detailId = ToInt(row["DetailID"]);
                int categoryId = ToInt(row["CategoryID"]);
                string categoryName = Str(row, "CategoryName");
                if (categoryName.Length == 0) categoryName = "Category " + categoryId.ToString(CultureInfo.InvariantCulture);
                int denominationId = ToInt(row["DenominationID"]);
                decimal denomination = ToDecimal(row["Denomination"]);
                string denomText = FormatAmount(denomination);
                int piecesPerSheet = ToInt(row["PiecesPerSheet"]);
                if (piecesPerSheet <= 0)
                {
                    error = $"Pieces per sheet is not configured for {categoryName} Rs. {denomText}. Nothing was saved.";
                    return false;
                }

                int sheets = remaining / piecesPerSheet;
                int loose = remaining % piecesPerSheet;
                long total = (long)sheets * piecesPerSheet + loose;
                if (total <= 0 || total > int.MaxValue)
                {
                    error = $"The remaining balance for {categoryName} Rs. {denomText} is not valid. Nothing was saved.";
                    return false;
                }

                int sheetsPerCase = row.Table.Columns.Contains("SheetsPerCase") ? ToInt(row["SheetsPerCase"]) : 0;
                if (sheetsPerCase < 0) sheetsPerCase = 0;

                lines.Add(new SupplyLine
                {
                    IndentDetailID = detailId,
                    CategoryID = categoryId,
                    DenominationID = denominationId,
                    SupplySheets = sheets,
                    PiecesPerSheet = piecesPerSheet,
                    LoosePieces = loose,
                    TotalPieces = (int)total,
                    LedgerFolio = string.Empty,
                    CaseNoFrom = string.Empty,
                    CaseNoTo = string.Empty,
                    CaseCode = string.Empty
                });

                draftItems.Add(new AiSupplyDraftItem
                {
                    DetailID = detailId,
                    CategoryID = categoryId,
                    CategoryName = categoryName,
                    DenominationID = denominationId,
                    Denomination = denomination,
                    PiecesPerSheet = piecesPerSheet,
                    SheetsPerCase = sheetsPerCase,
                    BalancePieces = remaining,
                    SupplySheets = sheets,
                    LoosePieces = loose,
                    TotalPieces = (int)total
                });

                grandTotal += total;
            }

            if (draftItems.Count == 0)
            {
                error = "This indent has no remaining balance to supply. Nothing was saved.";
                return false;
            }

            if (grandTotal > int.MaxValue)
            {
                error = "The total pieces are too large for one supply draft. Nothing was saved.";
                return false;
            }

            return true;
        }

        private static List<StockLine> BuildAutoStockLines(List<SupplyLine> lines)
        {
            var stock = new List<StockLine>();
            foreach (SupplyLine line in lines)
            {
                StockLine? existing = stock.FirstOrDefault(s =>
                    s.CategoryID == line.CategoryID && s.DenominationID == line.DenominationID);

                if (existing != null)
                {
                    existing.SheetQty += line.SupplySheets;
                    existing.StampQty += line.LoosePieces;
                }
                else
                {
                    stock.Add(new StockLine
                    {
                        CategoryID = line.CategoryID,
                        DenominationID = line.DenominationID,
                        BoxQty = 0,
                        PacketQty = 0,
                        SheetQty = line.SupplySheets,
                        StampQty = line.LoosePieces
                    });
                }
            }

            return stock;
        }

        private static string? ComputeCasePackingQty(List<AiSupplyDraftItem> draftItems, out int packingQty)
        {
            packingQty = 0;
            decimal cases = 0;
            foreach (AiSupplyDraftItem item in draftItems)
            {
                if (item.SheetsPerCase > 0 && item.SupplySheets > 0)
                    cases += (decimal)item.SupplySheets / item.SheetsPerCase;
            }

            if (cases % 1 != 0)
                return $"Case quantity {cases.ToString("0.##", CultureInfo.InvariantCulture)} is not a whole number. Adjust the supply quantities so that complete cases are supplied.";

            if (cases < 0 || cases > int.MaxValue)
                return "The case quantity is too large for one supply draft.";

            packingQty = (int)cases;
            return null;
        }

        // Mirrors SupplyController.ValidateStockPacking for the automatic stock entry
        // (Box = 0, Packet = 0, Sheet = supply sheets, Stamp = loose pieces).
        private static string? ValidateStockPacking(string packingType, List<SupplyLine> lines, List<StockLine> stock)
        {
            bool hasBox = stock.Any(s => s.BoxQty > 0);
            bool hasPacket = stock.Any(s => s.PacketQty > 0);
            bool hasSheet = stock.Any(s => s.SheetQty > 0) || lines.Any(l => l.SupplySheets > 0);
            bool hasStamp = stock.Any(s => s.StampQty > 0) || lines.Any(l => l.LoosePieces > 0);

            if (string.Equals(packingType, "Case", StringComparison.OrdinalIgnoreCase))
                return null;

            if (string.Equals(packingType, "Packet", StringComparison.OrdinalIgnoreCase))
            {
                if (!hasPacket)
                    return "Packet packing needs Packet Qty in the Stock Entry, but the assistant uses automatic stock entry (Sheet = supply sheets, Stamp = loose pieces) and cannot fill Packet Qty. Please use the Supply entry screen or ask for Sheets, Labels, Case, Bags, Parcel, Envelope or Other packing.";
                if (hasBox)
                    return "Case quantity cannot be entered together with Packet packing.";
                return null;
            }

            if (string.Equals(packingType, "Sheets", StringComparison.OrdinalIgnoreCase))
            {
                if (!hasSheet)
                    return "Sheets packing is selected, but this indent's remaining balance has no full sheets to supply. Please ask for Labels packing or use the Supply entry screen.";
                if (hasBox)
                    return "Case quantity cannot be entered together with Sheets packing.";
                return null;
            }

            if (string.Equals(packingType, "Labels", StringComparison.OrdinalIgnoreCase))
            {
                if (!hasStamp)
                    return "Labels packing is selected, but this indent's remaining balance has no loose pieces. Please ask for Sheets packing or use the Supply entry screen.";
                if (hasBox)
                    return "Case quantity cannot be entered together with Labels packing.";
                return null;
            }

            if (hasBox)
                return "Case quantity can only be entered with Case packing.";
            if (!hasPacket && !hasSheet && !hasStamp)
                return "Please enter at least one Packet, Sheet or Stamp quantity in the Stock Entry.";

            return null;
        }

        private string? FindMissingStockMasterError(List<SupplyLine> lines, List<AiSupplyDraftItem> draftItems)
        {
            foreach (SupplyLine line in lines)
            {
                if (_stockDal.GetStockMasterRow(line.CategoryID, line.DenominationID) != null)
                    continue;

                AiSupplyDraftItem? item = draftItems.FirstOrDefault(i =>
                    i.CategoryID == line.CategoryID && i.DenominationID == line.DenominationID);
                string label = item != null
                    ? $"{item.CategoryName} Rs. {FormatAmount(item.Denomination)} (category {line.CategoryID} / denomination {line.DenominationID})"
                    : $"category {line.CategoryID} / denomination {line.DenominationID}";
                return $"No StockMaster record was found for {label}. The Supply entry screen needs a stock master record for every supplied item before a draft can be saved, so no supply draft was prepared. Please ask an administrator to add the stock master record, or use the Supply entry screen after it is added.";
            }

            return null;
        }

        private static bool TryResolveSupplyType(List<(int Id, string Name)> types, string raw, out int id, out string name)
        {
            id = 0;
            name = string.Empty;
            string normalized = NormalizeChoice(raw);
            if (normalized.Length == 0)
                return false;

            foreach ((int Id, string Name) type in types)
            {
                if (NormalizeChoice(type.Name) == normalized)
                {
                    id = type.Id;
                    name = type.Name;
                    return true;
                }
            }

            if (int.TryParse(normalized, NumberStyles.Integer, CultureInfo.InvariantCulture, out int wantedId))
            {
                foreach ((int Id, string Name) type in types)
                {
                    if (type.Id == wantedId)
                    {
                        id = type.Id;
                        name = type.Name;
                        return true;
                    }
                }
            }

            var partial = types.Where(type =>
            {
                string option = NormalizeChoice(type.Name);
                return option.Length > 0 && (option.StartsWith(normalized, StringComparison.OrdinalIgnoreCase) || normalized.StartsWith(option, StringComparison.OrdinalIgnoreCase));
            }).ToList();

            if (partial.Count == 1)
            {
                id = partial[0].Id;
                name = partial[0].Name;
                return true;
            }

            return false;
        }

        private static bool TryResolveOption(string raw, string[] options, Dictionary<string, string> aliases, out string value)
        {
            value = string.Empty;
            string key = NormalizeChoice(raw);
            if (key.Length == 0)
                return true;

            foreach (string option in options)
            {
                if (NormalizeChoice(option) == key)
                {
                    value = option;
                    return true;
                }
            }

            if (aliases.TryGetValue(key, out string? mapped))
            {
                string? match = options.FirstOrDefault(option => string.Equals(option, mapped, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    value = match;
                    return true;
                }
            }

            return false;
        }

        private static string NormalizeChoice(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            string cleaned = CleanSingleLine(value).ToLowerInvariant().Replace("&", " and ", StringComparison.Ordinal);
            var builder = new StringBuilder(cleaned.Length);
            foreach (char ch in cleaned)
            {
                if (char.IsLetterOrDigit(ch)) builder.Append(ch);
                else if (char.IsWhiteSpace(ch) || ch == '-' || ch == '_' || ch == '/' || ch == '.') builder.Append(' ');
            }

            return WhitespaceRegex.Replace(builder.ToString(), " ").Trim();
        }

        // -----------------------------------------------------------------
        // Pending draft in the server-side session
        // -----------------------------------------------------------------

        /// <summary>Pending supply draft for the signed-in user, or null when none / expired / another user's.</summary>
        public AiSupplyDraft? GetPendingDraft()
        {
            HttpContext? context = _httpContextAccessor.HttpContext;
            if (context == null)
                return null;

            AiSupplyDraft? draft = ReadPendingDraft(context);
            if (draft == null)
                return null;

            string user = CurrentUser();
            if (user.Length == 0 ||
                !string.Equals(draft.UserName, user, StringComparison.OrdinalIgnoreCase) ||
                IsExpired(draft))
            {
                context.Session.Remove(SessionKey);
                return null;
            }

            return draft;
        }

        /// <summary>Removes any pending supply draft (used by "Clear chat").</summary>
        public void ClearPendingDraft()
        {
            _httpContextAccessor.HttpContext?.Session.Remove(SessionKey);
        }

        private static AiSupplyDraft? ReadPendingDraft(HttpContext context)
        {
            string? raw = context.Session.GetString(SessionKey);
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            try
            {
                return JsonSerializer.Deserialize<AiSupplyDraft>(raw);
            }
            catch (JsonException)
            {
                context.Session.Remove(SessionKey);
                return null;
            }
        }

        private static bool IsExpired(AiSupplyDraft draft) =>
            draft.CreatedUtc == default ||
            DateTime.UtcNow - draft.CreatedUtc > TimeSpan.FromMinutes(MaxDraftAgeMinutes);

        // -----------------------------------------------------------------
        // Confirm / Cancel (explicit user action on the draft card)
        // -----------------------------------------------------------------

        public AiSupplyConfirmResult ConfirmPendingDraft(string? draftId)
        {
            long started = Stopwatch.GetTimestamp();
            string user = CurrentUser();
            HttpContext? context = _httpContextAccessor.HttpContext;
            if (context == null || user.Length == 0)
                return new AiSupplyConfirmResult { Outcome = "none", Message = "Please sign in again to confirm a supply draft. Nothing was saved." };

            AiSupplyDraft? draft = ReadPendingDraft(context);
            if (draft == null || !string.Equals(draft.UserName, user, StringComparison.OrdinalIgnoreCase))
            {
                Audit(ActionConfirm, "none", null, null, null, 0, started);
                return new AiSupplyConfirmResult { Outcome = "none", Message = "There is no pending supply draft to confirm. Nothing was saved." };
            }

            if (IsExpired(draft))
            {
                context.Session.Remove(SessionKey);
                Audit(ActionConfirm, "expired", draft.IndentID, draft.IndentNo, null, 0, started);
                return new AiSupplyConfirmResult { Outcome = "expired", Message = "The pending supply draft expired (drafts are valid for 30 minutes). Nothing was saved. Please ask again to prepare a new supply draft." };
            }

            if (!string.IsNullOrWhiteSpace(draftId) && !string.Equals(draftId, draft.DraftId, StringComparison.Ordinal))
            {
                Audit(ActionConfirm, "stale", draft.IndentID, draft.IndentNo, null, 0, started);
                return new AiSupplyConfirmResult { Outcome = "stale", Message = "That draft is no longer the current draft. Nothing was saved. Please review the latest supply draft card on this page." };
            }

            if (!HasSupplyAccess())
            {
                context.Session.Remove(SessionKey);
                Audit(ActionConfirm, "permission_denied", draft.IndentID, draft.IndentNo, null, 0, started);
                return new AiSupplyConfirmResult { Outcome = "permission_denied", Message = PermissionDeniedReply };
            }

            string? error;
            List<SupplyLine> lines = new();
            List<StockLine> stock = new();
            int indentStatusId = 7;
            int packingQty = 0;
            string supplyTypeName = draft.SupplyTypeName;
            try
            {
                error = RevalidateDraftForSave(draft, out lines, out stock, out indentStatusId, out packingQty, out supplyTypeName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI supply draft re-validation failed for {User}, indentId={IndentId}.", user, draft.IndentID);
                error = "The draft could not be checked right now. Please try again.";
                lines = new List<SupplyLine>();
                stock = new List<StockLine>();
            }

            if (error != null || lines.Count == 0 || stock.Count == 0)
            {
                context.Session.Remove(SessionKey);
                Audit(ActionConfirm, "validation_failed", draft.IndentID, draft.IndentNo, null, 0, started);
                return new AiSupplyConfirmResult
                {
                    Outcome = "validation_failed",
                    Message = "Supply draft NOT saved. " + (error ?? "The draft is no longer valid. Please ask again to prepare a new supply draft.")
                };
            }

            int newId = 0;
            SupplyNumberInfo? info = null;
            try
            {
                info = _numberGenerator.GenerateSupplyNumber(draft.IndentID);
                newId = _supplyDal.CreateSupplyDraft(
                    info,
                    draft.IndentID,
                    draft.SupplyTypeID,
                    draft.DispatchMode,
                    draft.PackingType,
                    draft.OtherPackingType ?? string.Empty,
                    packingQty,
                    draft.Remarks ?? string.Empty,
                    indentStatusId,
                    draft.SupplyDate,
                    lines,
                    stock);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI supply draft save failed for {User}, indentId={IndentId}, indentNo={IndentNo}.", user, draft.IndentID, draft.IndentNo);
                Audit(ActionConfirm, "save_failed", draft.IndentID, draft.IndentNo, null, 0, started);
                return new AiSupplyConfirmResult
                {
                    Outcome = "save_failed",
                    Message = "The supply draft could not be saved right now. Nothing was saved (the database transaction was rolled back). Your draft is still pending - you can click Confirm and save supply draft again."
                };
            }

            string invoiceNo = string.Empty;
            bool invoiceOk = true;
            try
            {
                invoiceNo = _supplyDal.EnsureValidInvoice(newId, true) ?? string.Empty;
            }
            catch (Exception ex)
            {
                invoiceOk = false;
                _logger.LogWarning(ex, "AI supply draft {SupplyId} was created but EnsureValidInvoice failed.", newId);
            }

            string supplyNo = info?.SupplyNo ?? string.Empty;
            string supplyStatus = "Draft";
            try
            {
                DataTable header = _supplyDal.GetDraftHeader(newId);
                if (header.Rows.Count > 0)
                {
                    DataRow h = header.Rows[0];
                    string savedSupplyNo = Str(h, "SupplyNo");
                    if (savedSupplyNo.Length > 0) supplyNo = savedSupplyNo;
                    string savedInvoiceNo = Str(h, "InvoiceNo");
                    if (savedInvoiceNo.Length > 0) invoiceNo = savedInvoiceNo;
                    string savedStatus = Str(h, "SupplyStatus");
                    if (savedStatus.Length > 0) supplyStatus = savedStatus;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not read back the new supply draft header for SupplyID {SupplyId}.", newId);
            }

            context.Session.Remove(SessionKey);
            Audit(ActionConfirm, "ok", draft.IndentID, draft.IndentNo, newId, lines.Count, started);

            long totalPieces = lines.Sum(line => (long)line.TotalPieces);
            var reply = new StringBuilder();
            reply.AppendLine("Supply draft saved successfully (confirmed by you).");
            reply.Append("Supply ID: ").AppendLine("#" + newId.ToString(CultureInfo.InvariantCulture));
            reply.Append("Supply No: ").AppendLine(supplyNo.Length > 0 ? supplyNo : "(will be generated on the Supply screen)");
            reply.Append("Invoice No: ").AppendLine(invoiceNo.Length > 0 ? invoiceNo : (invoiceOk ? "(pending)" : "(could not be generated yet - open the draft in the Supply screen)"));
            reply.Append("Status: ").AppendLine(supplyStatus + " (not approved, not issued)");
            reply.Append("Office: ").AppendLine(draft.OfficeName);
            reply.Append("Indent No: ").AppendLine(draft.IndentNo);
            reply.Append("Indent ID: ").AppendLine("#" + draft.IndentID.ToString(CultureInfo.InvariantCulture));
            reply.Append("Supply Date: ").AppendLine(FormatDate(draft.SupplyDate));
            reply.Append("Supply Type: ").AppendLine(supplyTypeName);
            reply.Append("Dispatch Mode: ").AppendLine(draft.DispatchMode);
            reply.Append("Packing Type: ").AppendLine(draft.PackingType);
            if (!string.IsNullOrWhiteSpace(draft.OtherPackingType))
                reply.Append("Other Packing Type: ").AppendLine(draft.OtherPackingType);
            reply.Append("Packing Qty: ").AppendLine(packingQty.ToString(CultureInfo.InvariantCulture));
            reply.Append("Remarks: ").AppendLine(string.IsNullOrWhiteSpace(draft.Remarks) ? "(none)" : draft.Remarks);
            reply.Append("Items: ").AppendLine(lines.Count.ToString(CultureInfo.InvariantCulture));
            reply.Append("Total pieces (all items): ").AppendLine(totalPieces.ToString(CultureInfo.InvariantCulture));
            reply.AppendLine("Saved with the same rules as the Supply entry screen (Supply Search permission, current remaining balance, unit conversion, case quantity and stock master checks; automatic stock entry: Sheet = supply sheets, Stamp = loose pieces). The saved supply is a DRAFT only - the assistant did not approve, issue or change any supply status, and stock is NOT deducted until the supply is approved and issued on the Supply screen.");
            reply.Append("Open Supply Draft: /Supply/Edit/").Append(newId.ToString(CultureInfo.InvariantCulture));

            return new AiSupplyConfirmResult
            {
                Outcome = "ok",
                Message = reply.ToString().TrimEnd(),
                Saved = true,
                SupplyID = newId,
                IndentID = draft.IndentID,
                Source = new AiChatSource
                {
                    Tool = "supply_create",
                    Label = SupplyDraftSourceLabel,
                    Detail = $"{draft.OfficeName} \u2014 Indent No: {draft.IndentNo} \u00b7 Supply No: {supplyNo} \u00b7 {lines.Count} item(s)",
                    Rows = lines.Count
                }
            };
        }

        public AiSupplyConfirmResult CancelPendingDraft(string? draftId)
        {
            long started = Stopwatch.GetTimestamp();
            string user = CurrentUser();
            HttpContext? context = _httpContextAccessor.HttpContext;
            if (context == null || user.Length == 0)
                return new AiSupplyConfirmResult { Outcome = "none", Message = "Please sign in again to cancel a supply draft. Nothing was saved." };

            AiSupplyDraft? draft = ReadPendingDraft(context);
            if (draft == null || !string.Equals(draft.UserName, user, StringComparison.OrdinalIgnoreCase))
            {
                Audit(ActionCancel, "none", null, null, null, 0, started);
                return new AiSupplyConfirmResult { Outcome = "none", Message = "There is no pending supply draft to cancel. Nothing was saved." };
            }

            if (!string.IsNullOrWhiteSpace(draftId) && !string.Equals(draftId, draft.DraftId, StringComparison.Ordinal))
            {
                Audit(ActionCancel, "stale", draft.IndentID, draft.IndentNo, null, 0, started);
                return new AiSupplyConfirmResult { Outcome = "stale", Message = "That draft is no longer the current draft. Nothing was cancelled. Please use the latest supply draft card on this page." };
            }

            context.Session.Remove(SessionKey);
            Audit(ActionCancel, "cancelled", draft.IndentID, draft.IndentNo, null, 0, started);
            return new AiSupplyConfirmResult { Outcome = "cancelled", Message = "Draft supply cancelled. Nothing was saved." };
        }

        private string? RevalidateDraftForSave(
            AiSupplyDraft draft,
            out List<SupplyLine> lines,
            out List<StockLine> stock,
            out int indentStatusId,
            out int packingQty,
            out string supplyTypeName)
        {
            lines = new List<SupplyLine>();
            stock = new List<StockLine>();
            indentStatusId = 7;
            packingQty = 0;
            supplyTypeName = draft.SupplyTypeName;

            if (draft.IndentID <= 0 || string.IsNullOrWhiteSpace(draft.IndentNo) || draft.Items == null || draft.Items.Count == 0)
                return "The draft is no longer valid. Please ask again to prepare a new supply draft.";

            if (draft.SupplyDate < MinSupplyDate || draft.SupplyDate > DateTime.Today.AddYears(1))
                return "The supply date is outside the allowed range. Please ask again to prepare a new supply draft.";

            if (!string.IsNullOrEmpty(draft.Remarks) && draft.Remarks.Length > MaxRemarksLength)
                return "Remarks are too long. Please ask again to prepare a new supply draft.";

            DataRow? record = _indentDal.GetIndentRecord(draft.IndentID);
            if (record == null)
                return "The indent no longer exists. Please ask again to prepare a new supply draft.";

            if (ToInt(record["IndentStatus"]) == 7)
                return "This indent is already closed. No further supply can be made.";

            int existingDraftId = _supplyDal.GetExistingDraft(draft.IndentID);
            if (existingDraftId > 0)
                return $"This indent already has a draft supply (Supply ID #{existingDraftId}). The assistant will not create another draft for the same indent. Open the existing draft in the Supply screen: /Supply/Edit/{existingDraftId}.";

            DataTable items = _supplyDal.GetIndentItems(draft.IndentID);
            if (!TryBuildLines(items, out lines, out List<AiSupplyDraftItem> freshItems, out string? lineError))
                return lineError ?? "The indent has no remaining balance to supply.";

            if (!SameBalanceItems(draft.Items, freshItems))
                return "The indent's remaining balance has changed since this supply draft was prepared. Please ask again to prepare a new supply draft.";

            DataTable supplyTypeTable = _supplyDal.GetSupplyTypes();
            bool typeFound = false;
            foreach (DataRow row in supplyTypeTable.Rows)
            {
                if (ToInt(row["SupplyTypeID"]) == draft.SupplyTypeID)
                {
                    typeFound = true;
                    string freshName = CleanSingleLine(Convert.ToString(row["SupplyTypeName"], CultureInfo.InvariantCulture));
                    if (freshName.Length > 0) supplyTypeName = freshName;
                    break;
                }
            }

            if (!typeFound)
                return "The selected supply type is no longer available. Please ask again to prepare a new supply draft.";

            if (!DispatchModes.Any(mode => string.Equals(mode, draft.DispatchMode, StringComparison.OrdinalIgnoreCase)))
                return "The selected dispatch mode is not available. Please ask again to prepare a new supply draft.";

            string? packingMatch = PackingTypes.FirstOrDefault(type => string.Equals(type, draft.PackingType, StringComparison.OrdinalIgnoreCase));
            if (packingMatch == null)
                return "The selected packing type is not available. Please ask again to prepare a new supply draft.";

            if (string.Equals(packingMatch, "Other", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(draft.OtherPackingType) || draft.OtherPackingType.Length > MaxOtherPackingLength)
                    return "The other packing type is missing or too long. Please ask again to prepare a new supply draft.";
            }

            stock = BuildAutoStockLines(lines);

            if (string.Equals(packingMatch, "Case", StringComparison.OrdinalIgnoreCase))
            {
                string? caseError = ComputeCasePackingQty(freshItems, out packingQty);
                if (caseError != null)
                    return caseError;
            }

            string? stockPackingError = ValidateStockPacking(packingMatch, lines, stock);
            if (stockPackingError != null)
                return stockPackingError;

            string? missingStockError = FindMissingStockMasterError(lines, freshItems);
            if (missingStockError != null)
                return missingStockError;

            var allowedByDetail = freshItems.ToDictionary(item => item.DetailID, item => item.BalancePieces);
            var suppliedByDetail = lines
                .GroupBy(line => line.IndentDetailID)
                .ToDictionary(group => group.Key, group => group.Sum(line => line.TotalPieces));

            long stillPending = 0;
            foreach (KeyValuePair<int, int> pair in allowedByDetail)
            {
                suppliedByDetail.TryGetValue(pair.Key, out int supplied);
                int left = pair.Value - supplied;
                if (left > 0) stillPending += left;
            }

            indentStatusId = stillPending <= 0 ? 7 : 6;
            return null;
        }

        private static bool SameBalanceItems(List<AiSupplyDraftItem> draftItems, List<AiSupplyDraftItem> freshItems)
        {
            if (draftItems.Count != freshItems.Count)
                return false;

            var draftByDetail = new Dictionary<int, AiSupplyDraftItem>();
            foreach (AiSupplyDraftItem item in draftItems)
            {
                if (!draftByDetail.TryAdd(item.DetailID, item))
                    return false;
            }

            foreach (AiSupplyDraftItem fresh in freshItems)
            {
                if (!draftByDetail.TryGetValue(fresh.DetailID, out AiSupplyDraftItem? old))
                    return false;

                if (old.CategoryID != fresh.CategoryID ||
                    old.DenominationID != fresh.DenominationID ||
                    old.PiecesPerSheet != fresh.PiecesPerSheet ||
                    old.SheetsPerCase != fresh.SheetsPerCase ||
                    old.BalancePieces != fresh.BalancePieces ||
                    old.SupplySheets != fresh.SupplySheets ||
                    old.LoosePieces != fresh.LoosePieces ||
                    old.TotalPieces != fresh.TotalPieces)
                {
                    return false;
                }
            }

            return true;
        }

        // -----------------------------------------------------------------
        // Replies
        // -----------------------------------------------------------------

        private static string BuildDraftReply(AiSupplyDraft draft, bool replaced, string providerDisplayName)
        {
            var reply = new StringBuilder();
            reply.AppendLine("Draft supply ready - NOT saved yet.");
            if (replaced)
                reply.AppendLine("This replaces your previous unsaved supply draft (the old draft was not saved).");
            reply.AppendLine("Check the supply draft card below and click \"Confirm and save supply draft\" to save it. Nothing is written to the Supply register until you confirm. The draft expires in 30 minutes or when you clear the chat.");
            reply.AppendLine();

            reply.Append("Office: ").AppendLine(draft.OfficeName);
            reply.Append("Indent No: ").AppendLine(draft.IndentNo);
            reply.Append("Supply Date: ").AppendLine(FormatDate(draft.SupplyDate));
            reply.Append("Supply Type: ").AppendLine(WithDefault(draft.SupplyTypeName, draft.SupplyTypeDefaulted));
            reply.Append("Dispatch Mode: ").AppendLine(WithDefault(draft.DispatchMode, draft.DispatchDefaulted));
            reply.Append("Packing Type: ").AppendLine(WithDefault(draft.PackingType, draft.PackingDefaulted));
            if (!string.IsNullOrWhiteSpace(draft.OtherPackingType))
                reply.Append("Other Packing Type: ").AppendLine(draft.OtherPackingType);
            reply.Append("Packing Qty: ").AppendLine(draft.PackingQty.ToString(CultureInfo.InvariantCulture));
            reply.Append("Remarks: ").AppendLine(string.IsNullOrWhiteSpace(draft.Remarks) ? "(none)" : draft.Remarks);
            reply.AppendLine("Items (full remaining balance):");
            int index = 1;
            foreach (AiSupplyDraftItem item in draft.Items)
            {
                reply.Append(index.ToString(CultureInfo.InvariantCulture)).Append(". ")
                    .Append(item.CategoryName).Append(" - Rs. ").Append(FormatAmount(item.Denomination))
                    .Append(" - Balance pieces: ").Append(item.BalancePieces.ToString(CultureInfo.InvariantCulture))
                    .Append(", Supply sheets: ").Append(item.SupplySheets.ToString(CultureInfo.InvariantCulture))
                    .Append(", Loose pieces: ").Append(item.LoosePieces.ToString(CultureInfo.InvariantCulture))
                    .Append(", Pieces per sheet: ").Append(item.PiecesPerSheet.ToString(CultureInfo.InvariantCulture))
                    .Append(", Total pieces: ").Append(item.TotalPieces.ToString(CultureInfo.InvariantCulture))
                    .AppendLine();
                index++;
            }
            reply.Append("Total supply pieces (all items): ").AppendLine(draft.TotalPieces.ToString(CultureInfo.InvariantCulture));
            reply.Append("Prepared from your message using ").Append(providerDisplayName)
                .AppendLine(" and checked against the indent's current remaining balance, supply types, unit conversion and stock master tables. Saving this draft needs the Supply Search permission and uses the same rules as the Supply entry screen. The assistant does not approve or issue the supply and does not deduct stock.");
            return reply.ToString().TrimEnd();
        }

        private static string WithDefault(string value, bool isDefault) =>
            isDefault ? value + " (default)" : value;

        // -----------------------------------------------------------------
        // Extraction parsing
        // -----------------------------------------------------------------

        private static ExtractedSupply? ParseExtracted(string? reply)
        {
            if (string.IsNullOrWhiteSpace(reply))
                return null;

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
                return null;

            string json = text[start..(end + 1)];
            try
            {
                using JsonDocument doc = JsonDocument.Parse(json);
                JsonElement root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    return null;

                return new ExtractedSupply
                {
                    IndentNo = ReadText(root, "indentNo"),
                    Office = ReadText(root, "office"),
                    SupplyDate = ReadText(root, "supplyDate"),
                    SupplyType = ReadText(root, "supplyType"),
                    DispatchMode = ReadText(root, "dispatchMode"),
                    PackingType = ReadText(root, "packingType"),
                    OtherPackingType = ReadText(root, "otherPackingType"),
                    Remarks = ReadText(root, "remarks")
                };
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static bool TryGetProperty(JsonElement obj, string name, out JsonElement value)
        {
            foreach (JsonProperty property in obj.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }

            value = default;
            return false;
        }

        private static string? ReadText(JsonElement obj, string name)
        {
            if (!TryGetProperty(obj, name, out JsonElement value))
                return null;

            return value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Number => value.GetRawText(),
                _ => null
            };
        }

        private sealed class ExtractedSupply
        {
            public string? IndentNo { get; set; }

            public string? Office { get; set; }

            public string? SupplyDate { get; set; }

            public string? SupplyType { get; set; }

            public string? DispatchMode { get; set; }

            public string? PackingType { get; set; }

            public string? OtherPackingType { get; set; }

            public string? Remarks { get; set; }
        }

        // -----------------------------------------------------------------
        // Formatting / validation helpers
        // -----------------------------------------------------------------

        private static bool TryParseDate(string raw, out DateTime date)
        {
            if (DateTime.TryParseExact(raw, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out DateTime exact))
            {
                date = exact.Date;
                return true;
            }

            if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out DateTime parsed))
            {
                date = parsed.Date;
                return true;
            }

            date = default;
            return false;
        }

        private static string CleanSingleLine(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            var builder = new StringBuilder(value.Length);
            foreach (char ch in value.Trim())
            {
                if (char.IsControl(ch))
                    builder.Append(' ');
                else
                    builder.Append(ch);
            }

            return WhitespaceRegex.Replace(builder.ToString(), " ").Trim();
        }

        private static string CleanForAudit(string? value)
        {
            string cleaned = CleanSingleLine(value);
            return cleaned.Length > MaxIndentNoLength ? cleaned[..MaxIndentNoLength] : cleaned;
        }

        private static string FormatAmount(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        private static string FormatDate(DateTime date) =>
            date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " (" + date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) + ")";

        private static string ShortDate(DateTime? date) =>
            date.HasValue ? date.Value.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) : "(not set)";

        private static string Str(DataRow row, string column)
        {
            if (!row.Table.Columns.Contains(column) || row[column] == DBNull.Value)
                return string.Empty;

            return CleanSingleLine(Convert.ToString(row[column], CultureInfo.InvariantCulture));
        }

        private static DateTime? Date(DataRow row, string column)
        {
            if (!row.Table.Columns.Contains(column) || row[column] == DBNull.Value)
                return null;

            return row[column] is DateTime value ? value : null;
        }

        private static int ToInt(object? value)
        {
            if (value == null || value == DBNull.Value) return 0;
            try { return Convert.ToInt32(value, CultureInfo.InvariantCulture); }
            catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException) { return 0; }
        }

        private static decimal ToDecimal(object? value)
        {
            if (value == null || value == DBNull.Value) return 0m;
            try { return Convert.ToDecimal(value, CultureInfo.InvariantCulture); }
            catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException) { return 0m; }
        }

        private void Audit(string action, string outcome, int? indentId, string? indentNo, int? supplyId, int items, long startedTimestamp)
        {
            long elapsedMs = (long)Stopwatch.GetElapsedTime(startedTimestamp).TotalMilliseconds;
            string user = CurrentUser();
            if (user.Length == 0) user = "(unknown)";
            string? safeIndentNo = string.IsNullOrWhiteSpace(indentNo) ? null : CleanForAudit(indentNo);

            _logger.LogInformation(
                "AI data entry audit: user={User}, action={Action}, outcome={Outcome}, indentId={IndentId}, indentNo={IndentNo}, supplyId={SupplyId}, items={Items}, durationMs={DurationMs}, timestampUtc={Timestamp:o}.",
                user, action, outcome, indentId, safeIndentNo, supplyId, items, elapsedMs, DateTimeOffset.UtcNow);
        }
    }
}
