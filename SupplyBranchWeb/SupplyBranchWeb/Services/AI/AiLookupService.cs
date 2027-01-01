using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Helpers;

namespace SupplyBranchWeb.Services.AI
{
    /// <summary>
    /// Phase 7: predefined READ-ONLY lookups for the remaining Supply Branch modules. Every lookup is
    /// chosen deterministically from the user message (never by the model), is permission-checked with the
    /// same module codes as the normal screens and returns a server-written, verified summary (no model call,
    /// no provider tokens). Nothing here writes to the database or changes any status; approve/issue and all
    /// data changes stay on the normal screens. Audit line format matches Phase 4 ("AI tool audit: ...").
    /// </summary>
    public sealed class AiLookupService
    {
        public const string SupplyRegisterLabel = "Supply register (read-only)";
        public const string StockBalanceLabel = "Stock balance (read-only)";
        public const string SaleReturnsLabel = "Sale returns (read-only)";
        public const string PsFilesLabel = "PS files (read-only)";
        public const string PsIssuesLabel = "PS commemorative issues (read-only)";
        public const string PsInvoicesLabel = "PS invoices (read-only)";
        public const string PsPhilatelicLabel = "PS philatelic balances (read-only)";
        public const string PsSummaryLabel = "PS branch summary (read-only)";

        private const int MaxListRows = 10;
        private const int MaxStockRows = 25;

        private static readonly RegexOptions RegexFlags =
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        private static readonly Regex HowToRegex = new(
            @"\b(kaise|kesay|kese|how\s+to|how\s+do|how\s+can|how\s+does|explain|explanation|difference|differences|define|definition|meaning|matlab|versus|vs|what\s+is|what\s+are)\b",
            RegexFlags);

        // Approve / issue requests are never read-only lookups: they fall through to plain chat, where the
        // assistant never approves or issues anything (those actions stay manual on the normal screens).
        private static readonly Regex ApproveRequestRegex = new(
            @"\b(approve|approves|approved|approving|approval|manzoor|manzoori)\b",
            RegexFlags);
        private static readonly Regex IssueRequestRegex = new(
            @"\b(issue|issues)\s+(?:kar\w*|ker\w*|kr\w*|kij\w*|de\w*|do|dena|please)\b|\bjari\s+(?:kar\w*|kij\w*|do|dena|dein)\b",
            RegexFlags);

        private static readonly Regex IndentKeywordRegex = new(@"\bindents?\b|\u0627\u0646\u0688\u06CC\u0646\u0679", RegexFlags);
        private static readonly Regex SupplyKeywordRegex = new(@"\bsuppl(y|ies)\b|\u0633\u067E\u0644\u0627\u0626\u06CC", RegexFlags);
        private static readonly Regex SupplyNoRegex = new(
            @"\bsupply\s*(?:no\.?|number|#|id)\s*[:#\-]?\s*([A-Za-z0-9][A-Za-z0-9/\-.]{1,60})",
            RegexFlags);
        private static readonly Regex SupplyLookupSignalRegex = new(
            @"\b(last|latest|recent|newest|list|show|dikhao|dikha|batao|bata|search|find|check|details?|history|kitne|kitni|kitna|kaunse|kaunsi|view|see|status)\b",
            RegexFlags);
        private static readonly Regex DraftsRegex = new(@"\bdrafts?\b", RegexFlags);
        private static readonly Regex LastRegex = new(
            @"\b(last|latest|recent|newest|final|previous|pichla|pichhla|pichle|pichli|aakhri|akhri|aakhiri|aakhari)\b",
            RegexFlags);

        private static readonly Regex StockKeywordRegex = new(@"\bstock\b|\u0633\u0679\u0627\u06A9", RegexFlags);
        private static readonly Regex StockLookupSignalRegex = new(
            @"\b(balance|position|kitna|kitne|kitni|batao|bata|show|list|check|dikhao|available|report|summary|overall|total|details?|detail|mein\s+kya|me\s+kya|kya\s+mojood|mojood)\b",
            RegexFlags);

        private static readonly Regex SaleReturnRegex = new(@"\bsale\s*returns?\b", RegexFlags);
        private static readonly Regex SaleReturnNoRegex = new(
            @"\breturn\s*(?:no\.?|number|#)\s*[:#\-]?\s*([A-Za-z0-9][A-Za-z0-9/\-.]{1,60})",
            RegexFlags);

        private static readonly Regex PsSummaryRegex = new(
            @"\b(ps|postal\s*stamps?|stamp\s*branch)\b.{0,30}\b(summary|overview|report|status|dashboard)\b",
            RegexFlags);
        private static readonly Regex PsFileExplicitRegex = new(
            @"\b(ps\s*files?|ps\s+branch\s+files?|postal\s*stamp\s*branch\s*files?|stamp\s*files?|commemorative\s*files?|souvenir\s*files?|pending\s*files?|files?\s*(?:list|pending|status|search|index|dikhao|batao|show)\b|file\s*index|(?:list|show|dikhao|search|find|check)\s+files?|file\s*(?:no\.?|number|#|id)\b)",
            RegexFlags);
        private static readonly Regex PsFileQueryRegex = new(
            @"\b(?:file|ps\s*file)\s*(?:no\.?|number|#)\s*[:#\-]?\s*([A-Za-z0-9][A-Za-z0-9/\-.]{1,60})",
            RegexFlags);
        private static readonly Regex PsFileIdRegex = new(
            @"\bfile\s*id\s*[:#\-]?\s*(\d{1,9})\b",
            RegexFlags);
        private static readonly Regex PsFilesSearchTermRegex = new(
            @"\b(?:search|find|show|dikhao)\s+(?:ps\s*|postal\s*stamp\s*)?files?\s+(?:for\s+|with\s+|matching\s+|about\s+)?(.{2,80})$",
            RegexFlags);

        private static readonly Regex PsIssueKeywordRegex = new(@"\bissues?\b", RegexFlags);
        private static readonly Regex PsIssueSubjectRegex = new(
            @"\b(commemorative|comm\s*stamps?|souvenir|special\s+stamp|stamp\s+issue|ps\s+issue|issue\s+no\.?|issue\s+number)\b",
            RegexFlags);
        private static readonly Regex PsIssueSignalRegex = new(
            @"\b(list|show|last|latest|recent|newest|search|find|dikhao|batao|bata|kitne|kitni|kaunse|kaunsi|check|details?|history|view)\b",
            RegexFlags);
        private static readonly Regex PsIssueNoRegex = new(
            @"\bissue\s*(?:no\.?|number|#)\s*[:#\-]?\s*([A-Za-z0-9][A-Za-z0-9/\-.]{0,40})",
            RegexFlags);

        private static readonly Regex InvoiceKeywordRegex = new(@"\binvoices?\b|\bunpaid\b|\backnowledg\w*\b", RegexFlags);
        private static readonly Regex InvoiceSignalRegex = new(
            @"\b(pending|unacknowledged|unpaid|list|show|dikhao|batao|bata|kitne|kitni|kaunse|kaunsi|check|status|recent|last|latest|search|find|view|no\.?|number)\b",
            RegexFlags);
        private static readonly Regex PendingRegex = new(@"\b(pending|unacknowledged|unpaid)\b", RegexFlags);
        private static readonly Regex InvoiceNoRegex = new(
            @"\binvoice\s*(?:no\.?|number|#)\s*[:#\-]?\s*([A-Za-z0-9][A-Za-z0-9/\-.]{0,60})",
            RegexFlags);

        private static readonly Regex PhilatelicRegex = new(@"\b(philatelic|bureau)\b", RegexFlags);
        private static readonly Regex PhilatelicSignalRegex = new(
            @"\b(balance|balances|stock|supply|summary|list|show|dikhao|batao|bata|kitna|kitne|kitni|available|check|report)\b",
            RegexFlags);

        private static readonly Regex WordRegex = new(@"[a-z0-9]+(?:\.[a-z0-9]+)*", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex NumberRegex = new(@"\d+(?:\.\d+)?", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex FileNoTokenRegex = new(@"\bps\.?\s*[0-9a-z]+\s*[-/]\s*[0-9a-z]+(?:\s*/\s*[0-9a-z]+)?", RegexFlags);

        // Words that carry no office-name signal inside a supply / stock question (stripped before office resolution).
        private static readonly Regex OfficeQueryNoiseRegex = new(
            @"\b(suppl(y|ies)|draft|drafts|stock|balance|sale|return|returns|invoice|invoices|file|files|issue|issues|list|last|latest|recent|newest|show|dikhao|batao|bata|check|search|find|details?|history|status|kitne|kitni|kitna|kaunse|kaunsi|view|see|print|sheet|sheets|piece|pieces|box|boxes|packet|packets|stamp|stamps|rs|rupees)\b",
            RegexFlags);

        private static readonly (int CategoryId, string[] Aliases)[] StockCategoryAliases =
        {
            (1, new[] { "public postage stamps", "public postage", "public" }),
            (2, new[] { "service postage", "service" }),
            (3, new[] { "acknowledgment due card", "acknowledgement due card", "ack due card", "acknowledgment", "acknowledgement", "ack", "adc" }),
            (4, new[] { "inland envelopes", "inland envelope", "envelopes", "envelope" }),
            (5, new[] { "post cards", "post card", "postcards", "postcard" })
        };

        private readonly PermissionService _permissions;
        private readonly ICurrentUserService _currentUser;
        private readonly AiDataToolService _tools;
        private readonly SupplyDAL _supplyDal;
        private readonly StockDAL _stockDal;
        private readonly SaleReturnDAL _saleReturnDal;
        private readonly PSFileDAL _fileDal;
        private readonly PSCommDAL _commDal;
        private readonly PSInvoiceDAL _invoiceDal;
        private readonly PSPhilatelicDAL _philatelicDal;
        private readonly ILogger<AiLookupService> _logger;

        public AiLookupService(
            PermissionService permissions,
            ICurrentUserService currentUser,
            AiDataToolService tools,
            SupplyDAL supplyDal,
            StockDAL stockDal,
            SaleReturnDAL saleReturnDal,
            PSFileDAL fileDal,
            PSCommDAL commDal,
            PSInvoiceDAL invoiceDal,
            PSPhilatelicDAL philatelicDal,
            ILogger<AiLookupService> logger)
        {
            _permissions = permissions;
            _currentUser = currentUser;
            _tools = tools;
            _supplyDal = supplyDal;
            _stockDal = stockDal;
            _saleReturnDal = saleReturnDal;
            _fileDal = fileDal;
            _commDal = commDal;
            _invoiceDal = invoiceDal;
            _philatelicDal = philatelicDal;
            _logger = logger;
        }

        /// <summary>
        /// Returns null when the message is not one of the Phase 7 read-only lookup requests (plain chat or a
        /// Phase 4/5/6/8 request). Never throws for lookup failures.
        /// </summary>
        public AiToolOutcome? TryRun(string? message)
        {
            AiToolOutcome? outcome = TryRunCore(message);
            return outcome == null ? null : EnsureSource(outcome);
        }

        private AiToolOutcome? TryRunCore(string? message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return null;

            string trimmed = message.Trim();
            string lower = trimmed.ToLowerInvariant();

            if (HowToRegex.IsMatch(lower))
                return null;

            // Approve / issue requests fall through to plain chat (never a lookup, never an action).
            if (ApproveRequestRegex.IsMatch(lower) || IssueRequestRegex.IsMatch(lower))
                return null;

            // Indent questions belong to the Phase 4 indent tools (unless a PS branch keyword is present).
            if (IndentKeywordRegex.IsMatch(lower) && !PsSummaryRegex.IsMatch(lower) && !InvoiceKeywordRegex.IsMatch(lower))
                return null;

            // ---- Postal Stamp Branch ----
            if (PsSummaryRegex.IsMatch(lower))
                return RunPsSummary();

            if (PsFileExplicitRegex.IsMatch(lower) && !InvoiceKeywordRegex.IsMatch(lower))
                return RunPsFiles(trimmed);

            if (PsIssueKeywordRegex.IsMatch(lower) && !SupplyKeywordRegex.IsMatch(lower) &&
                (PsIssueSubjectRegex.IsMatch(lower) || PsIssueSignalRegex.IsMatch(lower) || PsIssueNoRegex.IsMatch(lower)) &&
                !InvoiceKeywordRegex.IsMatch(lower))
                return RunPsIssues(trimmed);

            if (InvoiceKeywordRegex.IsMatch(lower) && InvoiceSignalRegex.IsMatch(lower) && !SupplyKeywordRegex.IsMatch(lower))
                return RunPsInvoices(trimmed);

            if (PhilatelicRegex.IsMatch(lower) && PhilatelicSignalRegex.IsMatch(lower))
                return RunPsPhilatelic(trimmed);

            // ---- Sale returns ----
            if (SaleReturnRegex.IsMatch(lower))
                return RunSaleReturns(trimmed);

            // ---- Stock balance ----
            if (StockKeywordRegex.IsMatch(lower) && StockLookupSignalRegex.IsMatch(lower) && !SaleReturnRegex.IsMatch(lower))
                return RunStockBalance(trimmed);

            // ---- Supply register ----
            if (SupplyKeywordRegex.IsMatch(lower) &&
                (SupplyNoRegex.IsMatch(lower) || DraftsRegex.IsMatch(lower) || SupplyLookupSignalRegex.IsMatch(lower)))
                return RunSupply(trimmed);

            return null;
        }

        // -----------------------------------------------------------------
        // Supply register (read-only)
        // -----------------------------------------------------------------

        private bool HasSupplyLookupAccess() => _permissions.IsAuthenticated && _permissions.CanAny("SupplySearch", "DraftSearch", "IndentEntryer");

        private AiToolOutcome RunSupply(string message)
        {
            long started = Stopwatch.GetTimestamp();
            string lower = message.ToLowerInvariant();
            bool hasNumber = SupplyNoRegex.IsMatch(message);
            bool wantsDrafts = DraftsRegex.IsMatch(lower) &&
                (SupplyLookupSignalRegex.IsMatch(lower) || LastRegex.IsMatch(lower) || lower.Contains("draft supply") || lower.Contains("draft supplies"));

            try
            {
                if (!hasNumber && wantsDrafts)
                {
                    string draftOfficeText = StripOfficeNoise(message);
                    AiOfficeMatch draftOffice = draftOfficeText.Length > 0
                        ? _tools.ResolveOfficeName(draftOfficeText)
                        : new AiOfficeMatch { Kind = AiOfficeMatchKind.None };
                    if (draftOffice.Kind == AiOfficeMatchKind.None)
                    {
                        // A pure drafts list needs DraftSearch (same as Supply > Drafts screen).
                        if (!(_permissions.IsAuthenticated && _permissions.Can("DraftSearch")))
                            return Denied("supply_drafts", "draft supplies", started);
                        return SupplyDraftList(started, draftOffice);
                    }

                    if (!HasSupplyLookupAccess())
                        return Denied("supply_lookup", "the supply register", started);
                    return SupplyDraftList(started, draftOffice);
                }

                if (!HasSupplyLookupAccess())
                    return Denied("supply_lookup", "the supply register", started);

                if (hasNumber)
                    return SupplyByNumber(message, started);

                bool listAll = Regex.IsMatch(lower, @"\ball\b|\blist\b|\bevery\b");
                if (LastRegex.IsMatch(lower) && !listAll)
                    return SupplyLast(message, started);

                return SupplyListByOffice(message, started);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Read-only AI lookup supply failed.");
                Audit("supply_lookup", "error", null, null, 0, started);
                return LookupFailed("supply_lookup", "The read-only supply lookup could not be completed right now. Please try again later, or open the Supply screen in the app.");
            }
        }

        private AiToolOutcome SupplyDraftList(long started, AiOfficeMatch office)
        {
            const string tool = "supply_drafts";
            if (office.Kind == AiOfficeMatchKind.Ambiguous)
                return OfficeClarification(tool, office, started);

            int officeId = office.Kind == AiOfficeMatchKind.Unique ? office.OfficeID : 0;
            string officeName = office.Kind == AiOfficeMatchKind.Unique ? office.OfficeName : string.Empty;
            DataTable rows = _supplyDal.GetDraftSupply(officeId, 1, null, null, string.Empty);
            if (rows.Rows.Count == 0)
            {
                Audit(tool, "no_data", officeId > 0 ? officeId : null, null, 0, started);
                string where = officeName.Length > 0 ? $" for {officeName}" : string.Empty;
                return AiToolOutcome.Deterministic(tool, "no_data", $"No draft supplies were found{where} in the supply register.");
            }

            var sb = new StringBuilder();
            int shown = Math.Min(rows.Rows.Count, MaxListRows);
            sb.Append("Draft supplies (read-only)");
            if (officeName.Length > 0) sb.Append(" for ").Append(officeName);
            sb.Append(" - showing ").Append(shown).Append(" of ").Append(rows.Rows.Count).AppendLine(" draft(s):");
            AppendSupplyList(sb, rows, shown);
            Audit(tool, "ok", officeId > 0 ? officeId : null, null, shown, started);
            return WithSource(tool, "ok", sb.ToString().TrimEnd(), "Supply register (read-only)",
                $"Draft supplies{(officeName.Length > 0 ? " for " + officeName : string.Empty)} \u00b7 showing {shown} of {rows.Rows.Count}", shown);
        }

        private AiToolOutcome SupplyLast(string message, long started)
        {
            const string tool = "supply_last";
            string officeText = StripOfficeNoise(message);
            if (officeText.Length == 0)
            {
                // "last supply" with no office words at all: latest supply in the whole register.
                DataTable latestAll = _supplyDal.GetDraftSupply(0, 0, null, null, string.Empty);
                if (latestAll.Rows.Count == 0)
                {
                    Audit(tool, "no_data", null, null, 0, started);
                    return AiToolOutcome.Deterministic(tool, "no_data", "No supply records were found in the supply register.");
                }

                string replyAll = BuildSupplyDetail(tool, latestAll.Rows[0], "Latest supply in the whole register (read-only):", out int rowsAll);
                Audit(tool, "ok", null, null, Math.Max(rowsAll, 1), started);
                return WithSource(tool, "ok", replyAll, "Supply register (read-only)",
                    $"Latest supply overall \u00b7 Supply No: {Str(latestAll.Rows[0], "SupplyNo")}", Math.Max(rowsAll, 1));
            }

            AiOfficeMatch office = _tools.ResolveOfficeName(officeText);
            if (office.Kind == AiOfficeMatchKind.Ambiguous)
                return OfficeClarification(tool, office, started);
            if (office.Kind == AiOfficeMatchKind.None)
            {
                Audit(tool, "office_required", null, null, 0, started);
                return AiToolOutcome.Deterministic(tool, "office_required",
                    "Please write the office name for the supply lookup \u2014 for example: \"Treasury Office Quetta ka last supply\".");
            }

            DataTable rows = _supplyDal.GetDraftSupply(office.OfficeID, 0, null, null, string.Empty);
            if (rows.Rows.Count == 0)
            {
                Audit(tool, "no_data", office.OfficeID, null, 0, started);
                return AiToolOutcome.Deterministic(tool, "no_data",
                    $"No supply record was found for {office.OfficeName} in the supply register. Open the Supply screen to check, or ask about another office.");
            }

            string reply = BuildSupplyDetail(tool, rows.Rows[0], $"Last supply of {office.OfficeName} (read-only):", out int itemRows);
            Audit(tool, "ok", office.OfficeID, null, Math.Max(itemRows, 1), started);
            return WithSource(tool, "ok", reply, "Supply register (read-only)",
                $"{office.OfficeName} \u00b7 latest supply \u00b7 Supply No: {Str(rows.Rows[0], "SupplyNo")}", Math.Max(itemRows, 1));
        }

        private AiToolOutcome SupplyListByOffice(string message, long started)
        {
            const string tool = "supply_list";
            string officeText = StripOfficeNoise(message);
            AiOfficeMatch office = officeText.Length > 0
                ? _tools.ResolveOfficeName(officeText)
                : new AiOfficeMatch { Kind = AiOfficeMatchKind.None };
            if (office.Kind == AiOfficeMatchKind.Ambiguous)
                return OfficeClarification(tool, office, started);
            if (office.Kind == AiOfficeMatchKind.None && officeText.Length > 0)
            {
                Audit(tool, "office_required", null, null, 0, started);
                return AiToolOutcome.Deterministic(tool, "office_required",
                    "Please write the office name for the supply list \u2014 for example: \"Treasury Office Quetta ki supply list\".");
            }

            int officeId = office.Kind == AiOfficeMatchKind.Unique ? office.OfficeID : 0;
            string officeName = office.Kind == AiOfficeMatchKind.Unique ? office.OfficeName : string.Empty;
            DataTable rows = _supplyDal.GetDraftSupply(officeId, 0, null, null, string.Empty);
            if (rows.Rows.Count == 0)
            {
                Audit(tool, "no_data", officeId > 0 ? officeId : null, null, 0, started);
                string where = officeName.Length > 0 ? $" for {officeName}" : string.Empty;
                return AiToolOutcome.Deterministic(tool, "no_data", $"No supply records were found{where} in the supply register.");
            }

            int shown = Math.Min(rows.Rows.Count, MaxListRows);
            var sb = new StringBuilder();
            string scope = officeName.Length > 0 ? $"for {officeName}" : "in all offices";
            sb.Append("Supply register (read-only) - ").Append(scope).Append(", showing ").Append(shown).Append(" of ").Append(rows.Rows.Count).AppendLine(" supply(s):");
            AppendSupplyList(sb, rows, shown);
            Audit(tool, "ok", officeId > 0 ? officeId : null, null, shown, started);
            return WithSource(tool, "ok", sb.ToString().TrimEnd(), "Supply register (read-only)",
                $"{scope} \u00b7 showing {shown} of {rows.Rows.Count}", shown);
        }

        private AiToolOutcome SupplyByNumber(string message, long started)
        {
            const string tool = "supply_search";
            Match match = SupplyNoRegex.Match(message);
            string term = CleanCandidate(match.Groups[1].Value);
            if (term.Length == 0)
            {
                Audit(tool, "no_data", null, null, 0, started);
                return AiToolOutcome.Deterministic(tool, "no_data", "Please write the supply number, for example: supply no P-0225/MPK-0011/26-27.");
            }

            DataTable matches = _supplyDal.GetDraftSupply(0, 0, null, null, term);
            if (matches.Rows.Count == 0)
            {
                Audit(tool, "no_data", null, null, 0, started);
                return AiToolOutcome.Deterministic(tool, "no_data",
                    $"No supply was found matching \"{term}\". Check the supply number, or open the Supply screen to search.");
            }

            if (matches.Rows.Count == 1)
            {
                string reply = BuildSupplyDetail(tool, matches.Rows[0], $"Supply \"{term}\" (read-only):", out int itemRows);
                Audit(tool, "ok", null, null, Math.Max(itemRows, 1), started);
                return WithSource(tool, "ok", reply, "Supply register (read-only)",
                    $"Supply No: {Str(matches.Rows[0], "SupplyNo")} \u00b7 {itemRows} item(s)", Math.Max(itemRows, 1));
            }

            int shown = Math.Min(matches.Rows.Count, 5);
            var sb = new StringBuilder();
            sb.Append("Supply register (read-only) - matching \"").Append(term).Append("\", showing ").Append(shown).Append(" of ").Append(matches.Rows.Count).AppendLine(" supply(s):");
            AppendSupplyList(sb, matches, shown);
            Audit(tool, "ok", null, null, shown, started);
            return WithSource(tool, "ok", sb.ToString().TrimEnd(), "Supply register (read-only)",
                $"Matching \"{term}\" \u00b7 showing {shown} of {matches.Rows.Count}", shown);
        }

        private static void AppendSupplyList(StringBuilder sb, DataTable rows, int shown)
        {
            for (int i = 0; i < shown; i++)
            {
                DataRow row = rows.Rows[i];
                sb.Append(i + 1).Append(". Supply No: ").Append(Str(row, "SupplyNo"))
                    .Append(" | Supply Date: ").Append(FormatDate(Date(row, "SupplyDate")))
                    .Append(" | Office: ").Append(Str(row, "OfficeName"))
                    .Append(" | Status: ").Append(Str(row, "StatusName"));
                string invoice = Str(row, "InvoiceNo");
                if (invoice.Length > 0)
                    sb.Append(" | Invoice No: ").Append(invoice);
                sb.AppendLine();
            }
        }

        private string BuildSupplyDetail(string tool, DataRow supplyRow, string heading, out int itemRows)
        {
            itemRows = 0;
            int supplyId = ToInt(supplyRow["SupplyID"]);
            DataTable headerTable = _supplyDal.GetSupplyHeader(supplyId);
            DataTable details = _supplyDal.GetSupplyDetails(supplyId);
            itemRows = details.Rows.Count;

            var sb = new StringBuilder();
            sb.AppendLine(heading);
            sb.Append("Supply ID: #").Append(supplyId.ToString(CultureInfo.InvariantCulture)).AppendLine();
            sb.Append("Supply No: ").AppendLine(Str(supplyRow, "SupplyNo"));
            string invoiceNo = Str(supplyRow, "InvoiceNo");
            sb.Append("Invoice No: ").AppendLine(invoiceNo.Length > 0 ? invoiceNo : "(none)");
            sb.Append("Status: ").AppendLine(Str(supplyRow, "StatusName"));
            sb.Append("Office: ").AppendLine(Str(supplyRow, "OfficeName"));
            sb.Append("Supply Date: ").AppendLine(FormatDate(Date(supplyRow, "SupplyDate")));
            if (headerTable.Rows.Count > 0)
            {
                DataRow h = headerTable.Rows[0];
                string fy = Str(h, "FinancialYear");
                if (fy.Length > 0) sb.Append("Financial Year: ").AppendLine(fy);
                string indentNo = Str(h, "IndentNo");
                if (indentNo.Length > 0) sb.Append("Indent No: ").AppendLine(indentNo);
                DateTime? indentDate = Date(h, "IndentDate");
                if (indentDate.HasValue) sb.Append("Indent Date: ").AppendLine(FormatDate(indentDate));
                string dispatch = Str(h, "DispatchMode");
                if (dispatch.Length > 0) sb.Append("Dispatch Mode: ").AppendLine(dispatch);
                string packing = Str(h, "PackingType");
                if (packing.Length > 0) sb.Append("Packing Type: ").AppendLine(packing);
                string remarks = Str(h, "Remarks");
                if (remarks.Length > 0) sb.Append("Remarks: ").AppendLine(remarks);
            }

            sb.Append("Items: ").Append(details.Rows.Count.ToString(CultureInfo.InvariantCulture)).AppendLine();
            int n = 1;
            long totalPieces = 0;
            foreach (DataRow d in details.Rows)
            {
                int pieces = ToInt(d["SupplyTotalPieces"]);
                totalPieces += pieces;
                sb.Append(n++).Append(". ").Append(CleanName(Str(d, "CategoryName")))
                    .Append(" | ").Append(FormatDenomValue(d["Denomination"]))
                    .Append(" | Sheets: ").Append(ToInt(d["SupplySheets"]).ToString(CultureInfo.InvariantCulture))
                    .Append(" | Loose pieces: ").Append(ToInt(d["SupplyPieces"]).ToString(CultureInfo.InvariantCulture))
                    .Append(" | Pieces per sheet: ").Append(ToInt(d["PiecesPerSheet"]).ToString(CultureInfo.InvariantCulture))
                    .Append(" | Total pieces: ").Append(pieces.ToString(CultureInfo.InvariantCulture))
                    .AppendLine();
            }

            if (details.Rows.Count > 0)
                sb.Append("Total supply pieces (all items): ").AppendLine(totalPieces.ToString(CultureInfo.InvariantCulture));
            return sb.ToString().TrimEnd();
        }

        private string StripOfficeNoise(string message)
        {
            string cleaned = OfficeQueryNoiseRegex.Replace(message ?? string.Empty, " ");
            return WhitespaceRegex.Replace(cleaned, " ").Trim();
        }

        // -----------------------------------------------------------------
        // Stock balance (read-only)
        // -----------------------------------------------------------------

        private AiToolOutcome RunStockBalance(string message)
        {
            const string tool = "stock_balance";
            long started = Stopwatch.GetTimestamp();

            if (!(_permissions.IsAuthenticated && _permissions.Can("StockBalance")))
                return Denied(tool, "stock balance", started);

            try
            {
                DataTable rows = _stockDal.GetStockBalance();
                if (rows.Rows.Count == 0)
                {
                    Audit(tool, "no_data", null, null, 0, started);
                    return AiToolOutcome.Deterministic(tool, "no_data", "No stock balance records were found in the stock register.");
                }

                string lower = message.ToLowerInvariant();
                List<int> categories = MatchStockCategories(lower);
                if (categories.Count > 1)
                {
                    Audit(tool, "ambiguous", null, null, 0, started);
                    return AiToolOutcome.Deterministic(tool, "ambiguous",
                        "Your message mentions more than one stock category. Please ask about one category at a time: Public Postage, Service Postage, Acknowledgment Due Card, Inland Envelopes or Post Card.");
                }

                int? categoryId = categories.Count == 1 ? categories[0] : null;
                var denomNumbers = new HashSet<decimal>();
                foreach (Match m in NumberRegex.Matches(lower))
                {
                    if (decimal.TryParse(m.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value))
                        denomNumbers.Add(value);
                }

                var filtered = new List<DataRow>();
                foreach (DataRow row in rows.Rows)
                {
                    if (categoryId.HasValue && ToInt(row["StockID"]) > 0)
                    {
                        string catKey = CleanName(Str(row, "Category")).ToLowerInvariant();
                        bool matchesCategory = StockCategoryAliases.Any(a => a.CategoryId == categoryId.Value &&
                            a.Aliases.Any(alias => string.Equals(alias, catKey, StringComparison.OrdinalIgnoreCase) ||
                                catKey.StartsWith(alias, StringComparison.Ordinal) || alias.StartsWith(catKey, StringComparison.Ordinal)));
                        // The balance query does not return CategoryID; match by category display name tokens.
                        if (!matchesCategory)
                        {
                            matchesCategory = categoryId.Value switch
                            {
                                1 => catKey.Contains("public"),
                                2 => catKey.Contains("service"),
                                3 => catKey.Contains("acknowledg"),
                                4 => catKey.Contains("envelope"),
                                5 => catKey.Contains("post card") || catKey.Contains("postcard"),
                                _ => false
                            };
                        }

                        if (!matchesCategory)
                            continue;
                    }

                    filtered.Add(row);
                }

                if (denomNumbers.Count > 0)
                {
                    List<DataRow> byDenom = filtered
                        .Where(row => DenomNumberOf(row) is decimal d && denomNumbers.Contains(d))
                        .ToList();
                    if (byDenom.Count > 0)
                        filtered = byDenom;
                    else if (categoryId.HasValue || denomNumbers.Count > 0)
                    {
                        // Numbers may have been part of something else (e.g. "top 5"); only treat as a
                        // denomination filter miss when a category was named or the message mentions Rs/rupees.
                        bool explicitMoney = Regex.IsMatch(lower, @"\brs\b|\brupees?\b|\bdenomination\b");
                        if (explicitMoney)
                        {
                            Audit(tool, "no_data", null, null, 0, started);
                            return AiToolOutcome.Deterministic(tool, "no_data",
                                "No stock balance row was found for that category / denomination. Open the Stock Balance screen to check the current stock.");
                        }
                    }
                }

                if (filtered.Count == 0)
                {
                    Audit(tool, "no_data", null, null, 0, started);
                    return AiToolOutcome.Deterministic(tool, "no_data",
                        "No stock balance row was found for that request. Open the Stock Balance screen to check the current stock.");
                }

                var sb = new StringBuilder();
                int shown = Math.Min(filtered.Count, MaxStockRows);
                var scopeParts = new List<string>();
                if (categoryId.HasValue) scopeParts.Add(StockCategoryDisplay(categoryId.Value));
                if (denomNumbers.Count > 0 && filtered.Count < rows.Rows.Count) scopeParts.Add("Rs. " + string.Join("/", denomNumbers.Select(v => v.ToString("0.##", CultureInfo.InvariantCulture))));
                string scope = scopeParts.Count > 0 ? " - " + string.Join(", ", scopeParts) : string.Empty;
                sb.Append("Stock balance (read-only)").Append(scope).Append(" - showing ").Append(shown).Append(" of ").Append(rows.Rows.Count).AppendLine(" row(s) in the stock register:");
                for (int i = 0; i < shown; i++)
                {
                    DataRow row = filtered[i];
                    sb.Append(i + 1).Append(". ").Append(CleanName(Str(row, "Category")))
                        .Append(" | ").Append(FormatStockDenomination(Str(row, "Denomination")))
                        .Append(" | Box: ").Append(ToInt(row["BoxQty"]).ToString(CultureInfo.InvariantCulture))
                        .Append(" | Packet: ").Append(ToInt(row["PacketQty"]).ToString(CultureInfo.InvariantCulture))
                        .Append(" | Sheet: ").Append(ToInt(row["SheetQty"]).ToString(CultureInfo.InvariantCulture))
                        .Append(" | Stamp: ").Append(ToInt(row["StampQty"]).ToString(CultureInfo.InvariantCulture))
                        .AppendLine();
                }

                Audit(tool, "ok", null, null, shown, started);
                return WithSource(tool, "ok", sb.ToString().TrimEnd(), "Stock balance (read-only)",
                    $"Showing {shown} of {rows.Rows.Count} row(s){scope}", shown);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Read-only AI lookup stock balance failed.");
                Audit(tool, "error", null, null, 0, started);
                return LookupFailed(tool, "The read-only stock balance lookup could not be completed right now. Please try again later, or open the Stock Balance screen in the app.");
            }
        }

        private static List<int> MatchStockCategories(string lower)
        {
            var ids = new List<int>();
            foreach (var entry in StockCategoryAliases)
            {
                if (entry.Aliases.Any(alias => Regex.IsMatch(lower, @"(?<![a-z0-9])" + Regex.Escape(alias) + @"(?![a-z0-9])")))
                    ids.Add(entry.CategoryId);
            }

            return ids;
        }

        private static string StockCategoryDisplay(int categoryId) => categoryId switch
        {
            1 => "Public Postage",
            2 => "Service Postage",
            3 => "Acknowledgment Due Card",
            4 => "Inland Envelopes",
            5 => "Post Card",
            _ => "Category"
        };

        private static decimal? DenomNumberOf(DataRow row)
        {
            string text = Str(row, "Denomination");
            if (text.Length == 0) return null;
            Match m = NumberRegex.Match(text);
            return m.Success && decimal.TryParse(m.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value) ? value : null;
        }

        private static string FormatStockDenomination(string raw)
        {
            string text = CleanName(raw);
            if (text.Length == 0) return "(no denomination)";
            return text.StartsWith("Rs", StringComparison.OrdinalIgnoreCase) ? text.Replace("Rs.", "Rs. ", StringComparison.OrdinalIgnoreCase) : "Rs. " + text;
        }

        // -----------------------------------------------------------------
        // Sale returns (read-only)
        // -----------------------------------------------------------------

        private AiToolOutcome RunSaleReturns(string message)
        {
            const string tool = "sale_returns";
            long started = Stopwatch.GetTimestamp();

            if (!(_permissions.IsAuthenticated && _permissions.Can("SaleReturn")))
                return Denied(tool, "sale returns", started);

            try
            {
                DateTime toDate = DateTime.Today;
                DateTime fromDate = toDate.AddMonths(-1);
                string? returnNo = null;
                Match noMatch = SaleReturnNoRegex.Match(message);
                if (noMatch.Success)
                {
                    returnNo = CleanCandidate(noMatch.Groups[1].Value);
                    fromDate = toDate.AddYears(-3);
                }

                DataTable rows = _saleReturnDal.GetSaleReturns(returnNo ?? string.Empty, "All", fromDate, toDate);
                if (rows.Rows.Count == 0)
                {
                    Audit(tool, "no_data", null, null, 0, started);
                    string filter = returnNo != null ? $" matching Return No \"{returnNo}\"" : string.Empty;
                    return AiToolOutcome.Deterministic(tool, "no_data",
                        $"No sale returns were found{filter} between {FormatDate(fromDate)} and {FormatDate(toDate)}.");
                }

                int shown = Math.Min(rows.Rows.Count, MaxListRows);
                var sb = new StringBuilder();
                sb.Append("Sale returns (read-only) - showing ").Append(shown).Append(" of ").Append(rows.Rows.Count)
                    .Append(" return(s) between ").Append(FormatDate(fromDate)).Append(" and ").Append(FormatDate(toDate)).AppendLine(":");
                for (int i = 0; i < shown; i++)
                {
                    DataRow row = rows.Rows[i];
                    sb.Append(i + 1).Append(". Return No: ").Append(Str(row, "ReturnNo"))
                        .Append(" | Return Date: ").Append(FormatDate(Date(row, "ReturnDate")))
                        .Append(" | Supply No: ").Append(Str(row, "SupplyNo"))
                        .Append(" | Invoice No: ").Append(Str(row, "InvoiceNo"))
                        .Append(" | Office: ").Append(Str(row, "OfficeName"))
                        .Append(" | Sheets: ").Append(ToInt(row["TotalSheets"]).ToString(CultureInfo.InvariantCulture))
                        .Append(" | Pieces: ").Append(ToInt(row["TotalPieces"]).ToString(CultureInfo.InvariantCulture))
                        .Append(" | Status: ").Append(Str(row, "StatusName"))
                        .AppendLine();
                }

                Audit(tool, "ok", null, null, shown, started);
                return WithSource(tool, "ok", sb.ToString().TrimEnd(), "Sale returns (read-only)",
                    $"Showing {shown} of {rows.Rows.Count} return(s) \u00b7 {FormatDate(fromDate)} to {FormatDate(toDate)}", shown);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Read-only AI lookup sale returns failed.");
                Audit(tool, "error", null, null, 0, started);
                return LookupFailed(tool, "The read-only sale returns lookup could not be completed right now. Please try again later, or open the Sale Return screen in the app.");
            }
        }

        // -----------------------------------------------------------------
        // Postal Stamp Branch (read-only, POSTALSTAMP permission)
        // -----------------------------------------------------------------

        private AiToolOutcome RunPsSummary()
        {
            const string tool = "ps_summary";
            long started = Stopwatch.GetTimestamp();
            if (!HasPsAccess())
                return Denied(tool, "Postal Stamp Branch summary", started);

            try
            {
                int totalFiles = _fileDal.GetFileList().Rows.Count;
                int pendingFiles = _commDal.GetPendingFiles().Rows.Count;
                int totalIssues = _commDal.GetIssueList().Rows.Count;
                int totalInvoices = _invoiceDal.GetInvoiceList().Rows.Count;
                int pendingInvoices = _invoiceDal.GetAcknowledgeGrid(2).Rows.Count;
                int commFiles = _philatelicDal.GetCommFiles().Rows.Count;

                var sb = new StringBuilder();
                sb.AppendLine("Postal Stamp Branch summary (read-only):");
                sb.Append("- Files in File Index: ").AppendLine(totalFiles.ToString(CultureInfo.InvariantCulture));
                sb.Append("- Pending commemorative files (ready for an issue): ").AppendLine(pendingFiles.ToString(CultureInfo.InvariantCulture));
                sb.Append("- Commemorative issues (CommStamp): ").AppendLine(totalIssues.ToString(CultureInfo.InvariantCulture));
                sb.Append("- Invoices: ").Append(totalInvoices.ToString(CultureInfo.InvariantCulture))
                    .Append(" total, ").Append(pendingInvoices.ToString(CultureInfo.InvariantCulture)).AppendLine(" pending acknowledgement");
                sb.Append("- Commemorative files with philatelic supply: ").Append(commFiles.ToString(CultureInfo.InvariantCulture));

                Audit(tool, "ok", null, null, 5, started);
                return WithSource(tool, "ok", sb.ToString().TrimEnd(), "PS branch summary (read-only)",
                    $"{totalFiles} file(s) \u00b7 {pendingFiles} pending file(s) \u00b7 {totalIssues} issue(s) \u00b7 {pendingInvoices} pending invoice(s)", 5);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Read-only AI lookup PS summary failed.");
                Audit(tool, "error", null, null, 0, started);
                return LookupFailed(tool, "The read-only Postal Stamp Branch summary could not be completed right now. Please try again later, or open the Postal Stamp Branch screens in the app.");
            }
        }

        private bool HasPsAccess() => _permissions.IsAuthenticated && _permissions.Can("POSTALSTAMP");

        private AiToolOutcome RunPsFiles(string message)
        {
            const string tool = "ps_files";
            long started = Stopwatch.GetTimestamp();
            if (!HasPsAccess())
                return Denied(tool, "Postal Stamp Branch files", started);

            try
            {
                string lower = message.ToLowerInvariant();

                // Single file by File ID.
                Match idMatch = PsFileIdRegex.Match(message);
                if (idMatch.Success && int.TryParse(idMatch.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int fileId) && fileId > 0)
                {
                    DataRow? file = _fileDal.GetFileById(fileId);
                    if (file == null)
                    {
                        Audit(tool, "no_data", null, null, 0, started);
                        return AiToolOutcome.Deterministic(tool, "no_data", $"No Postal Stamp Branch file was found with File ID #{fileId}.");
                    }

                    string reply = BuildPsFileDetail(file);
                    Audit(tool, "ok", null, null, 1, started);
                    return WithSource(tool, "ok", reply, "PS files (read-only)", $"File ID #{fileId} \u00b7 File No: {Str(file, "FileNo")}", 1);
                }

                int? status = null;
                if (Regex.IsMatch(lower, @"\bpending\b")) status = 2;
                else if (Regex.IsMatch(lower, @"\bissued\b")) status = 1;
                else if (Regex.IsMatch(lower, @"\bnot\s+relating\b|\bgeneral\b")) status = 3;

                string query = string.Empty;
                Match noMatch = PsFileQueryRegex.Match(message);
                if (noMatch.Success)
                {
                    query = CleanCandidate(noMatch.Groups[1].Value);
                }
                else
                {
                    Match termMatch = PsFilesSearchTermRegex.Match(message.Trim());
                    if (termMatch.Success)
                    {
                        query = termMatch.Groups[1].Value.Trim().TrimEnd('.', '?', '!');
                        query = Regex.Replace(query, @"\b(pending|issued|list|show|dikhao|batao|please|plz)\b", string.Empty, RegexOptions.IgnoreCase).Trim();
                    }
                }

                if (query.Length > 0 && !Regex.IsMatch(lower, @"\b(pending|issued|not\s+relating)\b"))
                    status = null;

                DataTable rows = _fileDal.SearchFiles(query.Length > 0 ? query : null, status);
                if (rows.Rows.Count == 0)
                {
                    Audit(tool, "no_data", null, null, 0, started);
                    string what = query.Length > 0 ? $" matching \"{query}\"" : string.Empty;
                    string statusText = status.HasValue ? $" with status {PostalStampLegacy.StatusName(status)}" : string.Empty;
                    return AiToolOutcome.Deterministic(tool, "no_data", $"No Postal Stamp Branch files were found{what}{statusText}.");
                }

                int shown = Math.Min(rows.Rows.Count, MaxListRows);
                var sb = new StringBuilder();
                string scope = (query.Length > 0 ? $" matching \"{query}\"" : string.Empty) + (status.HasValue ? $" ({PostalStampLegacy.StatusName(status)})" : string.Empty);
                sb.Append("Postal Stamp Branch files (read-only)").Append(scope).Append(" - showing ").Append(shown).Append(" of ").Append(rows.Rows.Count).AppendLine(" file(s):");
                for (int i = 0; i < shown; i++)
                {
                    DataRow row = rows.Rows[i];
                    sb.Append(i + 1).Append(". File No: ").Append(Str(row, "FileNo"))
                        .Append(" | Type: ").Append(Str(row, "FileType"))
                        .Append(" | Subject: ").Append(Truncate(Str(row, "FileSubject"), 90))
                        .Append(" | Status: ").Append(Str(row, "Status"))
                        .Append(" | Created: ").Append(FormatDate(Date(row, "DateOfCreation")))
                        .AppendLine();
                }

                Audit(tool, "ok", null, null, shown, started);
                return WithSource(tool, "ok", sb.ToString().TrimEnd(), "PS files (read-only)",
                    $"Showing {shown} of {rows.Rows.Count} file(s){scope}", shown);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Read-only AI lookup PS files failed.");
                Audit(tool, "error", null, null, 0, started);
                return LookupFailed(tool, "The read-only Postal Stamp Branch files lookup could not be completed right now. Please try again later, or open the PS Files screen in the app.");
            }
        }

        private string BuildPsFileDetail(DataRow file)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Postal Stamp Branch file (read-only):");
            sb.Append("File ID: #").AppendLine(ToInt(file["Id"]).ToString(CultureInfo.InvariantCulture));
            sb.Append("File No: ").AppendLine(Str(file, "FileNo"));
            sb.Append("File Type: ").AppendLine(FileTypeName(ToInt(file["FileType"])));
            sb.Append("File Subject: ").AppendLine(Str(file, "FileSubject"));
            sb.Append("Status: ").AppendLine(PostalStampLegacy.StatusName(ToInt(file["Status"])));
            sb.Append("Date of Creation: ").AppendLine(FormatDate(Date(file, "DateOfCreation")));
            string remark = Str(file, "Remark");
            sb.Append("Remark: ").Append(remark.Length > 0 ? remark : "(none)");
            return sb.ToString();
        }

        private string FileTypeName(int fileTypeId)
        {
            try
            {
                DataTable types = _fileDal.GetFileTypes();
                foreach (DataRow row in types.Rows)
                {
                    if (ToInt(row["Id"]) == fileTypeId)
                        return Str(row, "FileType");
                }
            }
            catch (Exception)
            {
                // Fall through to the numeric id.
            }

            return "#" + fileTypeId.ToString(CultureInfo.InvariantCulture);
        }

        private AiToolOutcome RunPsIssues(string message)
        {
            const string tool = "ps_issues";
            long started = Stopwatch.GetTimestamp();
            if (!HasPsAccess())
                return Denied(tool, "commemorative issues", started);

            try
            {
                string lower = message.ToLowerInvariant();
                string term = string.Empty;
                Match noMatch = PsIssueNoRegex.Match(message);
                if (noMatch.Success)
                    term = CleanCandidate(noMatch.Groups[1].Value);

                // All issues since 1947 (the PS search screen default lower bound), newest first.
                List<Models.PSCommSearchRow> rows = _commDal.SearchIssues(term.Length > 0 ? term : null,
                    new DateTime(1947, 8, 14), DateTime.Today);
                if (rows.Count == 0)
                {
                    Audit(tool, "no_data", null, null, 0, started);
                    string what = term.Length > 0 ? $" matching \"{term}\"" : string.Empty;
                    return AiToolOutcome.Deterministic(tool, "no_data", $"No commemorative issues were found{what}.");
                }

                int shown = Math.Min(rows.Count, MaxListRows);
                var sb = new StringBuilder();
                sb.Append("Commemorative issues (read-only)");
                if (term.Length > 0) sb.Append(" matching \"").Append(term).Append('"');
                sb.Append(" - showing ").Append(shown).Append(" of ").Append(rows.Count).AppendLine(" issue(s):");
                for (int i = 0; i < shown; i++)
                {
                    Models.PSCommSearchRow row = rows[i];
                    sb.Append(i + 1).Append(". Issue No: ").Append(row.IssueNo)
                        .Append(" | Date of Issue: ").Append(FormatDate(row.DateOfIssue))
                        .Append(" | File No: ").Append(row.FileNumber)
                        .Append(" | Type: ").Append(string.IsNullOrWhiteSpace(row.IssueType) ? "(not set)" : row.IssueType)
                        .Append(" | Subject: ").Append(Truncate(CleanName(row.FileSubject), 80));
                    if (row.StampPrice.HasValue)
                        sb.Append(" | Stamp Price: Rs. ").Append(row.StampPrice.Value.ToString("0.##", CultureInfo.InvariantCulture));
                    sb.AppendLine();
                }

                Audit(tool, "ok", null, null, shown, started);
                return WithSource(tool, "ok", sb.ToString().TrimEnd(), "PS commemorative issues (read-only)",
                    $"Showing {shown} of {rows.Count} issue(s)" + (term.Length > 0 ? $" matching \"{term}\"" : string.Empty), shown);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Read-only AI lookup PS issues failed.");
                Audit(tool, "error", null, null, 0, started);
                return LookupFailed(tool, "The read-only commemorative issues lookup could not be completed right now. Please try again later, or open the PS Comm Search screen in the app.");
            }
        }

        private AiToolOutcome RunPsInvoices(string message)
        {
            const string tool = "ps_invoices";
            long started = Stopwatch.GetTimestamp();
            if (!HasPsAccess())
                return Denied(tool, "Postal Stamp Branch invoices", started);

            try
            {
                string lower = message.ToLowerInvariant();
                bool pendingOnly = PendingRegex.IsMatch(lower) && !Regex.IsMatch(lower, @"\ball\s+invoices\b|\binvoice\s+list\b|\blist\s+of\s+invoices\b");
                if (Regex.IsMatch(lower, @"\bpending\b|\bunacknowledged\b|\bunpaid\b") && !Regex.IsMatch(lower, @"\ball\s+invoices\b"))
                    pendingOnly = true;

                int status = pendingOnly ? 2 : 3;
                DataTable rows = _invoiceDal.GetAcknowledgeGrid(status);
                string? invoiceNo = null;
                Match noMatch = InvoiceNoRegex.Match(message);
                if (noMatch.Success)
                    invoiceNo = CleanCandidate(noMatch.Groups[1].Value);

                var filtered = new List<DataRow>();
                foreach (DataRow row in rows.Rows)
                {
                    if (invoiceNo != null)
                    {
                        string no = Str(row, "InvoiceNo");
                        if (no.IndexOf(invoiceNo, StringComparison.OrdinalIgnoreCase) < 0 &&
                            Str(row, "Id") != invoiceNo)
                            continue;
                    }

                    filtered.Add(row);
                }

                if (filtered.Count == 0)
                {
                    Audit(tool, "no_data", null, null, 0, started);
                    string what = pendingOnly ? "pending " : string.Empty;
                    string filter = invoiceNo != null ? $" matching \"{invoiceNo}\"" : string.Empty;
                    return AiToolOutcome.Deterministic(tool, "no_data", $"No {what}invoices were found{filter} in the Postal Stamp Branch invoice register.");
                }

                int shown = Math.Min(filtered.Count, MaxListRows);
                var sb = new StringBuilder();
                sb.Append(pendingOnly ? "Pending invoices (read-only)" : "Postal Stamp Branch invoices (read-only)");
                if (invoiceNo != null) sb.Append(" matching \"").Append(invoiceNo).Append('"');
                sb.Append(" - showing ").Append(shown).Append(" of ").Append(filtered.Count).AppendLine(" invoice(s):");
                for (int i = 0; i < shown; i++)
                {
                    DataRow row = filtered[i];
                    sb.Append(i + 1).Append(". Invoice No: ").Append(Str(row, "InvoiceNo"))
                        .Append(" | Issue Date: ").Append(FormatDate(Date(row, "IssueDate")))
                        .Append(" | Bureau: ").Append(Str(row, "PhilitelicBuearuName"))
                        .Append(" | File No: ").Append(Str(row, "FileNo"));
                    if (row.Table.Columns.Contains("Totalamount") && row["Totalamount"] != DBNull.Value)
                        sb.Append(" | Amount: Rs. ").Append(ToDecimal(row["Totalamount"]).ToString("0.##", CultureInfo.InvariantCulture));
                    string ack = Str(row, "AcknowledgeType");
                    sb.Append(" | Acknowledge: ").Append(string.IsNullOrWhiteSpace(ack) ? "(not set)" : ack);
                    sb.AppendLine();
                }

                Audit(tool, "ok", null, null, shown, started);
                string scope = (pendingOnly ? "Pending invoices" : "All invoices") + (invoiceNo != null ? $" matching \"{invoiceNo}\"" : string.Empty);
                return WithSource(tool, "ok", sb.ToString().TrimEnd(), "PS invoices (read-only)",
                    $"{scope} \u00b7 showing {shown} of {filtered.Count}", shown);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Read-only AI lookup PS invoices failed.");
                Audit(tool, "error", null, null, 0, started);
                return LookupFailed(tool, "The read-only invoice lookup could not be completed right now. Please try again later, or open the PS Invoice Acknowledge screen in the app.");
            }
        }

        private AiToolOutcome RunPsPhilatelic(string message)
        {
            const string tool = "ps_philatelic_balance";
            long started = Stopwatch.GetTimestamp();
            if (!HasPsAccess())
                return Denied(tool, "philatelic balances", started);

            try
            {
                DataTable files = _philatelicDal.GetCommFiles();
                if (files.Rows.Count == 0)
                {
                    Audit(tool, "no_data", null, null, 0, started);
                    return AiToolOutcome.Deterministic(tool, "no_data", "No commemorative files with philatelic supply were found.");
                }

                // Optional File No filter from the message (for example "Ps.3-5/2026").
                List<DataRow> selected = new();
                Match token = FileNoTokenRegex.Match(message);
                string filterText = string.Empty;
                if (token.Success)
                {
                    filterText = Regex.Replace(token.Value, @"\s+", string.Empty).ToLowerInvariant();
                    foreach (DataRow row in files.Rows)
                    {
                        string fileNo = Regex.Replace(Str(row, "FileNo"), @"\s+", string.Empty).ToLowerInvariant();
                        if (fileNo.Length > 0 && (fileNo == filterText || fileNo.Contains(filterText) || filterText.Contains(fileNo)))
                            selected.Add(row);
                    }

                    if (selected.Count == 0)
                    {
                        Audit(tool, "no_data", null, null, 0, started);
                        return AiToolOutcome.Deterministic(tool, "no_data", $"No commemorative file with philatelic supply was found matching \"{token.Value.Trim()}\".");
                    }
                }

                if (selected.Count == 0)
                {
                    int take = Math.Min(files.Rows.Count, MaxListRows);
                    for (int i = 0; i < take; i++)
                        selected.Add(files.Rows[i]);
                }
                else if (selected.Count > MaxListRows)
                {
                    selected = selected.Take(MaxListRows).ToList();
                }

                var sb = new StringBuilder();
                sb.Append("Philatelic balances (read-only)");
                if (filterText.Length > 0) sb.Append(" matching \"").Append(token.Value.Trim()).Append('"');
                sb.Append(" - latest ").Append(selected.Count).Append(" of ").Append(files.Rows.Count).AppendLine(" commemorative file(s):");
                int n = 1;
                foreach (DataRow file in selected)
                {
                    int fileId = ToInt(file["Id"]);
                    Models.PhilatelicBalance balance = _philatelicDal.GetPhilatelicBalance(fileId);
                    sb.Append(n++).Append(". File No: ").Append(Str(file, "FileNo"))
                        .Append(" | Stamps: ").Append(balance.Stamp.ToString(CultureInfo.InvariantCulture))
                        .Append(" | FDC: ").Append(balance.Fdc.ToString(CultureInfo.InvariantCulture))
                        .Append(" | Leaflet: ").Append(balance.Leaflet.ToString(CultureInfo.InvariantCulture))
                        .Append(" | FDCC: ").Append(balance.Fdcc.ToString(CultureInfo.InvariantCulture))
                        .Append(" | Postmark: ").Append(balance.Postmark.ToString(CultureInfo.InvariantCulture))
                        .AppendLine();
                }

                Audit(tool, "ok", null, null, selected.Count, started);
                string scope = filterText.Length > 0 ? $"Matching \"{token.Value.Trim()}\"" : $"Latest {selected.Count} of {files.Rows.Count} file(s)";
                return WithSource(tool, "ok", sb.ToString().TrimEnd(), "PS philatelic balances (read-only)", scope, selected.Count);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Read-only AI lookup PS philatelic balances failed.");
                Audit(tool, "error", null, null, 0, started);
                return LookupFailed(tool, "The read-only philatelic balances lookup could not be completed right now. Please try again later, or open the PS Philatelic Supply screen in the app.");
            }
        }

        // -----------------------------------------------------------------
        // Shared helpers
        // -----------------------------------------------------------------

        private AiToolOutcome OfficeClarification(string tool, AiOfficeMatch match, long started)
        {
            var sb = new StringBuilder();
            sb.Append("More than one office matches that name. Please write the full office name:");
            int number = 1;
            foreach (string candidate in match.Candidates)
                sb.Append('\n').Append(number++).Append(". ").Append(candidate);

            int remaining = match.TotalCandidates - match.Candidates.Count;
            if (remaining > 0)
                sb.Append("\n\u2026and ").Append(remaining).Append(" more offices.");

            Audit(tool, "ambiguous", null, null, match.Candidates.Count, started);
            return AiToolOutcome.Deterministic(tool, "ambiguous", sb.ToString());
        }

        private AiToolOutcome Denied(string tool, string what, long started)
        {
            Audit(tool, "permission_denied", null, null, 0, started);
            return AiToolOutcome.Deterministic(tool, "permission_denied",
                $"Your account does not have permission to view {what} in Supply Branch. This read-only lookup uses the same permission as the matching screen in the app. Please contact an administrator if you need this access.");
        }

        private AiToolOutcome LookupFailed(string tool, string reply)
        {
            return AiToolOutcome.Deterministic(tool, "error", reply);
        }

        private static AiToolOutcome WithSource(string tool, string outcome, string reply, string label, string detail, int rows) => new()
        {
            ToolName = tool,
            Outcome = outcome,
            DeterministicReply = reply ?? string.Empty,
            Source = new AiChatSource
            {
                Tool = tool,
                Label = label,
                Detail = detail ?? string.Empty,
                Rows = rows,
                // Every Phase 7 lookup reply is server-written from verified data (no provider call).
                VerifiedSummary = true
            }
        };

        /// <summary>
        /// Every Phase 7 lookup turn (including no-data, ambiguity, office-required, permission-denied and
        /// error replies, which are server-written without a provider call) carries a non-secret source line
        /// so the chat shows which read-only lookup answered. HasData stays false (no DataText).
        /// </summary>
        private static AiToolOutcome EnsureSource(AiToolOutcome outcome)
        {
            if (outcome.Source != null)
                return outcome;

            string label = outcome.ToolName switch
            {
                "supply_drafts" or "supply_last" or "supply_list" or "supply_search" or "supply_lookup" => SupplyRegisterLabel,
                "stock_balance" => StockBalanceLabel,
                "sale_returns" => SaleReturnsLabel,
                "ps_files" => PsFilesLabel,
                "ps_issues" => PsIssuesLabel,
                "ps_invoices" => PsInvoicesLabel,
                "ps_philatelic_balance" => PsPhilatelicLabel,
                "ps_summary" => PsSummaryLabel,
                _ => "Supply Branch lookup (read-only)"
            };
            string detail = outcome.Outcome switch
            {
                "no_data" => "No matching records",
                "ambiguous" => "More than one match - clarification needed",
                "office_required" => "Full office name needed",
                "permission_denied" => "Permission required",
                "error" => "Lookup failed",
                _ => outcome.Outcome
            };

            return new AiToolOutcome
            {
                ToolName = outcome.ToolName,
                Outcome = outcome.Outcome,
                DeterministicReply = outcome.DeterministicReply,
                Source = new AiChatSource
                {
                    Tool = outcome.ToolName,
                    Label = label,
                    Detail = detail,
                    Rows = 0,
                    VerifiedSummary = true
                }
            };
        }

        private void Audit(string tool, string outcome, int? officeId, int? indentId, int rows, long startedTimestamp)
        {
            long elapsedMs = (long)Stopwatch.GetElapsedTime(startedTimestamp).TotalMilliseconds;
            string user = _currentUser.UserName;
            if (string.IsNullOrWhiteSpace(user)) user = "(unknown)";

            _logger.LogInformation(
                "AI tool audit: user={User}, tool={Tool}, outcome={Outcome}, officeId={OfficeId}, indentId={IndentId}, rows={Rows}, durationMs={DurationMs}, timestampUtc={Timestamp:o}.",
                user, tool, outcome, officeId, indentId, rows, elapsedMs, DateTimeOffset.UtcNow);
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

        private static string CleanName(string? value)
        {
            string text = CleanText(value);
            while (text.EndsWith('.')) text = text[..^1].TrimEnd();
            return text;
        }

        private static string CleanCandidate(string? raw)
        {
            string value = CleanText(raw).Trim('.', ',', ';', ':', '-', '/', '\\', '?', '!');
            return value.Length > 80 ? value[..80] : value;
        }

        private static string Truncate(string value, int max)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= max) return value ?? string.Empty;
            return value[..max].TrimEnd() + "\u2026";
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

        private static DateTime? Date(DataRow row, string column)
        {
            if (!row.Table.Columns.Contains(column) || row[column] == DBNull.Value)
                return null;
            return row[column] is DateTime value ? value : null;
        }

        private static string FormatDate(DateTime? date) =>
            date.HasValue
                ? date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " (" + date.Value.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) + ")"
                : "(not set)";

        private static string FormatDenomValue(object? value)
        {
            if (value == null || value == DBNull.Value) return "Rs. (not set)";
            try
            {
                decimal d = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
                return "Rs. " + d.ToString("0.##", CultureInfo.InvariantCulture);
            }
            catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException)
            {
                return "Rs. (not set)";
            }
        }
    }
}
