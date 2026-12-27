using Microsoft.AspNetCore.Mvc.Rendering;
using SupplyBranchWeb.Helpers;

namespace SupplyBranchWeb.Models
{
    // ---------------------------------------------------------------------
    // Add Supply Distribution (DistributionList.cs)
    // ---------------------------------------------------------------------

    /// <summary>Row enable/disable matrix copied from DistributionList.Designer.cs (1-based rows 1..26).</summary>
    public static class PSDistributionRules
    {
        public const int RowCount = 26;

        public static string Caption(int row) => row is >= 21 and <= 24 ? "Supply Receive" : "Supply Issue";

        /// <summary>drop_i_DisType exists and is enabled for rows 1-20 and 25 (absent for row 26, disabled for 21-24).</summary>
        public static bool DispatchEnabled(int row) => (row >= 1 && row <= 20) || row == 25;

        public static bool DispatchControlPresent(int row) => row <= 25;

        public static bool StampsEnabled(int row) => row <= 20 || row == 25 || row == 26;
        public static bool FdcEnabled(int row) => row <= 20 || row == 25 || row == 26;
        public static bool LeafletEnabled(int row) => row <= 20 || row == 25;
        public static bool FdccEnabled(int row) => row <= 20 || row == 24 || row == 25;
        public static bool PostmarkEnabled(int row) => (row >= 1 && row <= 19) || row == 26;

        /// <summary>Rows whose result TextBox is named text_i_TA and is recalculated: 1-19 and 25.</summary>
        public static bool TotalEnabled(int row) => (row >= 1 && row <= 19) || row == 25;

        /// <summary>Legacy opening StockPhilQuantity rows: 21 Stamp, 22 FDC &amp; Leaflet, 23 Postmark.</summary>
        public static bool IsOpeningQuantityRow(int row) => row is 21 or 22 or 23;

        public static int SupplyType(int row) => (row >= 1 && row <= 20) || row == 25 || row == 26 ? 2 : 1;
    }

    public sealed class PSDistributionRow
    {
        public int RowNo { get; set; }
        public string Caption { get; set; } = string.Empty;
        public int? BureauId { get; set; }
        public string BureauName { get; set; } = string.Empty;
        public int? DispatchTypeId { get; set; }
        public bool DispatchControlPresent { get; set; }
        public bool DispatchEnabled { get; set; }
        public int StampsQty { get; set; }
        public int FdcQty { get; set; }
        public int LeafletQty { get; set; }
        public int FdccQty { get; set; }
        public int PostmarkQty { get; set; }
        public bool StampsEnabled { get; set; }
        public bool FdcEnabled { get; set; }
        public bool LeafletEnabled { get; set; }
        public bool FdccEnabled { get; set; }
        public bool PostmarkEnabled { get; set; }
        public bool TotalEnabled { get; set; }
        public string TotalText { get; set; } = string.Empty;
    }

    public sealed class PSIssueDistributionViewModel
    {
        public bool IsAdmin { get; set; }
        public int? FileId { get; set; }
        public List<SelectListItem> Files { get; set; } = new();
        public List<SelectListItem> DispatchTypes { get; set; } = new();
        public List<PSDistributionRow> Rows { get; set; } = new();
        public decimal FdcPrice { get; set; }
        public decimal LeafletPrice { get; set; }
        public decimal PostmarkPrice { get; set; }
        public bool PriceFound { get; set; }
        /// <summary>Opening quantities loaded from StockPhilQuantity (legacy sfcQty / fQty / lQty / pmQty).</summary>
        public int OpeningStamp { get; set; }
        public int OpeningFdc { get; set; }
        public int OpeningLeaflet { get; set; }
        public int OpeningPostmark { get; set; }
    }

    /// <summary>Posted distribution row (only values of enabled controls arrive; server re-validates everything).</summary>
    public sealed class PSDistributionRowInput
    {
        public int RowNo { get; set; }
        public int? DispatchTypeId { get; set; }
        public int? StampsQty { get; set; }
        public int? FdcQty { get; set; }
        public int? LeafletQty { get; set; }
        public int? FdccQty { get; set; }
        public int? PostmarkQty { get; set; }
    }

    public sealed class PSIssueDistributionPostModel
    {
        public int? FileId { get; set; }
        public List<PSDistributionRowInput> Rows { get; set; } = new();
    }

    public sealed record PSDistributionFileDetails(
        bool PriceFound,
        decimal FdcPrice,
        decimal LeafletPrice,
        decimal PostmarkPrice,
        bool QuantityFound,
        int StampFcQty,
        int FdcQty,
        int LeafletQty,
        int PostmarkQty);

    public sealed record PSDistributionSaveRow(
        int RowNo,
        int BureauId,
        int? DispatchTypeId,
        int StampsQty,
        int FdcQty,
        int LeafletQty,
        int FdccQty,
        int PostmarkQty,
        decimal Amount);

    public sealed record PSDistributionSaveResult(int InvoicesCreated, int MailListRows, int SupplyRows);

    // ---------------------------------------------------------------------
    // Issue Printing Work (IssuePrinting.cs)
    // ---------------------------------------------------------------------

    public sealed record PSSignatureOption(int Id, string Authority, string? Name);

    public sealed class PSIssuePrintingViewModel
    {
        public List<SelectListItem> Issues { get; set; } = new();
        public List<SelectListItem> Signatures { get; set; } = new();
        public List<SelectListItem> BpsOptions { get; set; } = new();
        public int? IssueId { get; set; }
        public int? SignatureId { get; set; }
        public int? BpsId { get; set; }
        public string AddressOption { get; set; } = "WithNameAddress";
        public string DgRefer { get; set; } = PSIssueLegacy.DefaultDgReference;
        public string StampOption { get; set; } = string.Empty;
        public string SouvenirOption { get; set; } = string.Empty;
        public string Joborder { get; set; } = string.Empty;
        public string JoborderSouv { get; set; } = string.Empty;
        public string SalientText { get; set; } = PSIssueLegacy.DefaultSalientText;
        public DateTime DeliveryDate { get; set; } = new(2026, 1, 1);
        public bool DeliveryChecked { get; set; }
        public bool SouvenirEnabled { get; set; } = true;
    }

    /// <summary>
    /// Last submitted Issue Printing Work form values, stored in session so the form is still
    /// filled in when the user comes back from a printout or after a validation warning.
    /// </summary>
    public sealed class PSIssuePrintingState
    {
        public int? IssueId { get; set; }
        public int? SignatureId { get; set; }
        public int? BpsId { get; set; }
        public string? AddressOption { get; set; }
        public string? DgRefer { get; set; }
        public string? StampOption { get; set; }
        public string? SouvenirOption { get; set; }
        public string? Joborder { get; set; }
        public string? JoborderSouv { get; set; }
        public string? Salient { get; set; }
        public DateTime? DeliveryDate { get; set; }
        public bool DeliveryChecked { get; set; }
    }

    public sealed class PSIssuePrintingPostModel
    {
        public int? IssueId { get; set; }
        public int? SignatureId { get; set; }
        public int? BpsId { get; set; }
        public string? DgRefer { get; set; }
        public string? StampOption { get; set; }
        public string? SouvenirOption { get; set; }
        public string? Joborder { get; set; }
        public string? JoborderSouv { get; set; }
        public string? Salient { get; set; }
        public DateTime? DeliveryDate { get; set; }
        public bool DeliveryChecked { get; set; }
        public string? AddressOption { get; set; }
    }

    // ---- Report 1: Distribution List (rptSupply.rdlc, dataset dtSupply) ----
    public sealed class PSSupplyRow
    {
        public int FId { get; set; }
        public string? FileNo { get; set; }
        public string? FileSubject { get; set; }
        public string? BureauName { get; set; }
        public string? IssueNo { get; set; }
        public int StampsQty { get; set; }
        public int FdcQty { get; set; }
        public int LeafletQty { get; set; }
        public int FdccQty { get; set; }
        public int PostmarkQty { get; set; }
        public int SId { get; set; }
        public string? SupplyType { get; set; }
        public int? OrderNo { get; set; }
    }

    public sealed class PSSupplyReportViewModel
    {
        public DateTime GeneratedAt { get; set; } = DateTime.Now;
        public List<PSSupplyRow> Rows { get; set; } = new();
        public string FileNo => Rows.Count > 0 ? Rows[0].FileNo ?? string.Empty : string.Empty;
        public string IssueNo => Rows.Count > 0 ? Rows[0].IssueNo ?? string.Empty : string.Empty;
        public string FileSubjectUpper => (Rows.Count > 0 ? Rows[0].FileSubject ?? string.Empty : string.Empty).ToUpperInvariant();

        private long Sum(bool supply, Func<PSSupplyRow, int> selector) =>
            Rows.Where(r => supply ? r.SId == 2 : r.SId == 1).Sum(r => (long)selector(r));

        public long TotalStamps => Sum(true, r => r.StampsQty);
        public long TotalFdc => Sum(true, r => r.FdcQty);
        public long TotalLeaflet => Sum(true, r => r.LeafletQty);
        public long TotalFdcc => Sum(true, r => r.FdccQty);
        public long TotalPostmark => Sum(true, r => r.PostmarkQty);

        public long BalanceStamps => Sum(false, r => r.StampsQty) - TotalStamps;
        public long BalanceFdc => Sum(false, r => r.FdcQty) - TotalFdc;
        public long BalanceLeaflet => Sum(false, r => r.LeafletQty) - TotalLeaflet;
        public long BalanceFdcc => Sum(false, r => r.FdccQty) - TotalFdcc;
        public long BalancePostmark => Sum(false, r => r.PostmarkQty) - TotalPostmark;
    }

    // ---- Reports 2-4: Print orders (rptPromtPPO / rptFoundtionPO / rptNSPCPrintOrder, dataset dtPrintOrder) ----
    public sealed class PSPrintOrderViewModel
    {
        public int FId { get; set; }
        public string? FileNo { get; set; }
        public string? FileSubject { get; set; }
        public int FileType { get; set; }
        public DateTime? DateOfIssue { get; set; }
        public string SignatureAuthority { get; set; } = string.Empty;
        public int StampQty { get; set; }
        public int SouvenirQty { get; set; }
        public decimal StampPrice { get; set; }
        public decimal SouvenirPrice { get; set; }
        public int FdcQty { get; set; }
        public int LeafletQty { get; set; }
        public int PostmarkQty { get; set; }
        public string DgReference { get; set; } = string.Empty;
        public string StampOption { get; set; } = string.Empty;
        public string JoborderNo { get; set; } = string.Empty;
        public string SouvenirOption { get; set; } = string.Empty;
        public string SouvenirJoborderNo { get; set; } = string.Empty;
        public string DeliveryDate { get; set; } = string.Empty;
        public DateTime GeneratedAt { get; set; } = DateTime.Now;

        public string FileSubjectUpper => (FileSubject ?? string.Empty).ToUpperInvariant();
        public string StampPriceInt => PSIssueLegacy.IntText(StampPrice);
        public string SouvenirPriceInt => PSIssueLegacy.IntText(SouvenirPrice);
        public string PostmarkQtyInt => PSIssueLegacy.IntText(PostmarkQty);
        public string PostmarkQtyWords => PSIssueLegacy.IntegerToWords(PostmarkQty, appendOnly: false);
        public string StampQtyWordsWithOnly => PSIssueLegacy.LakhAmountToWords(StampQty) + " Only";
        public string SouvenirQtyWordsWithOnly => PSIssueLegacy.LakhAmountToWords(SouvenirQty) + " Only";
        public string DateOfIssueShort => PSIssueLegacy.FormatDate(DateOfIssue, "dd-MM-yy");
        public string DateOfIssueFull => PSIssueLegacy.FormatDate(DateOfIssue, "dd-MM-yyyy");
        /// <summary>rptNSPCPrintOrder Textbox3 concatenates the Date value without Format(); VB CStr date = short date.</summary>
        public string DateOfIssueRaw => DateOfIssue.HasValue
            ? DateOfIssue.Value.ToString("d", System.Globalization.CultureInfo.InvariantCulture)
            : string.Empty;
        public string GeneratedDdMmmYyyy => PSIssueLegacy.FormatDate(GeneratedAt, "dd-MMM-yyyy");
        public string StampQtyText => StampQty.ToString("#,##0", System.Globalization.CultureInfo.InvariantCulture);
        public string SouvenirQtyText => SouvenirQty.ToString("#,##0", System.Globalization.CultureInfo.InvariantCulture);
        public string FDCQtyText => FdcQty.ToString("#,##0", System.Globalization.CultureInfo.InvariantCulture);
        public string LeafletQtyText => LeafletQty.ToString("#,##0", System.Globalization.CultureInfo.InvariantCulture);
    }

    // ---- Report 5: DG Circular (rptDGCircular.rdlc, dataset dtDGCircular) ----
    public sealed class PSDgCircularReportViewModel
    {
        public int FId { get; set; }
        public string? FileNo { get; set; }
        public string? FileSubject { get; set; }
        public DateTime? DateOfIssue { get; set; }
        public string SignatureAuthority { get; set; } = string.Empty;
        public decimal StampPrice { get; set; }
        public decimal SouvenirPrice { get; set; }
        public decimal FdcPrice { get; set; }
        public decimal LeafletPrice { get; set; }
        public DateTime GeneratedAt { get; set; } = DateTime.Now;
        public int NowYear => GeneratedAt.Year;

        public string FileSubjectUpper => (FileSubject ?? string.Empty).ToUpperInvariant();
        public string TrimmedSubject => PSIssueLegacy.TrimSubjectPrefixes(FileSubject);
        public string StampPriceInt => PSIssueLegacy.IntText(StampPrice);
        public string FdcPriceInt => PSIssueLegacy.IntText(FdcPrice);
        public string LeafletPriceInt => PSIssueLegacy.IntText(LeafletPrice);
        public string DateOfIssueDdMmYyyy => PSIssueLegacy.FormatDate(DateOfIssue, "dd/MM/yyyy");
        public string GeneratedDdMmmmYyyy => PSIssueLegacy.FormatDate(GeneratedAt, "dd-MMMM-yyyy");
    }

    // ---- Report 6: DG Quantity Circular / Postal Notice (rptDGQty.rdlc, dataset dtDGQty) ----
    public sealed class PSDgQtyRow
    {
        public int FId { get; set; }
        public string? FileNo { get; set; }
        public string? FileSubject { get; set; }
        public DateTime? DateOfIssue { get; set; }
        public string SignatureAuthority { get; set; } = string.Empty;
        public string? BureauName { get; set; }
        public int FdcQty { get; set; }
        public int LeafletQty { get; set; }
        public decimal StampPrice { get; set; }
        public decimal FdcPrice { get; set; }
        public decimal LeafletPrice { get; set; }
        public string? SalientFeatures { get; set; }

        public string FileSubjectUpper => (FileSubject ?? string.Empty).ToUpperInvariant();
        public string TrimmedSubject => PSIssueLegacy.TrimSubjectPrefixes(FileSubject);
        public string StampPriceInt => PSIssueLegacy.IntText(StampPrice);
        public string FdcPriceInt => PSIssueLegacy.IntText(FdcPrice);
        public string LeafletPriceInt => PSIssueLegacy.IntText(LeafletPrice);
        public string DateOfIssueDdMmYyyy => PSIssueLegacy.FormatDate(DateOfIssue, "dd-MM-yyyy");
        public string BureauLine1 => PSIssueLegacy.BureauLine1(BureauName);
        public string BureauLine2 => PSIssueLegacy.BureauLine2(BureauName, fallbackToWhole: true);
    }

    public sealed class PSDgQtyReportViewModel
    {
        public DateTime GeneratedAt { get; set; } = DateTime.Now;
        public int NowYear => GeneratedAt.Year;
        public string GeneratedDdMmmmYyyy => PSIssueLegacy.FormatDate(GeneratedAt, "dd-MMMM-yyyy");
        public List<PSDgQtyRow> Rows { get; set; } = new();
    }

    // ---- Report 7: Tags (rptTag.rdlc, dataset dtTag) ----
    public sealed class PSTagRow
    {
        public string? FileNo { get; set; }
        public string? DDispatchType { get; set; }
        public string? BureauName { get; set; }
        public string BureauLine1 => PSIssueLegacy.BureauLine1(BureauName);
        public string BureauLine2 => PSIssueLegacy.BureauLine2(BureauName, fallbackToWhole: false);
    }

    public sealed class PSTagReportViewModel
    {
        public List<PSTagRow> Rows { get; set; } = new();
    }

    // ---- Report 8: Issue Invoices (rptIssueInvoice.rdlc, dataset dtIssueInvoice) ----
    public sealed class PSIssueInvoiceRow
    {
        public int FId { get; set; }
        public string? FileNo { get; set; }
        public string? FileSubject { get; set; }
        public string SignatureAuthority { get; set; } = string.Empty;
        public string? BureauName { get; set; }
        public string? InvoiceNo { get; set; }
        public DateTime? IssueDate { get; set; }
        public string? Remarks { get; set; }
        public decimal Totalamount { get; set; }
        public decimal FdcPrice { get; set; }
        public decimal LeafletPrice { get; set; }
        public decimal PostmarkPrice { get; set; }
        public int FdcQty { get; set; }
        public int LeafletQty { get; set; }
        public int FdccQty { get; set; }
        public int PostmarkQty { get; set; }
        public string? DDispatchType { get; set; }

        public string BureauLine2 => PSIssueLegacy.BureauLine2(BureauName, fallbackToWhole: false);
        public string IssueDateDdMmmmYyyy => PSIssueLegacy.FormatDate(IssueDate, "dd-MMMM-yyyy");
        public string FdcPriceText => FdcPrice.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        public string LeafletPriceText => LeafletPrice.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        public string PostmarkPriceText => PostmarkPrice.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        public long FdcValueInt => PSIssueLegacy.Truncate(FdcQty * FdcPrice);
        public long LeafletValueInt => PSIssueLegacy.Truncate(LeafletQty * LeafletPrice);
        public long PostmarkValueInt => PSIssueLegacy.Truncate(PostmarkQty * PostmarkPrice);
        public long TotalInt => PSIssueLegacy.Truncate(Totalamount);
        public string TotalInWords => PSIssueLegacy.IntegerToWords(Totalamount, appendOnly: true);
    }

    public sealed class PSIssueInvoicePrintViewModel
    {
        public DateTime GeneratedAt { get; set; } = DateTime.Now;
        public List<PSIssueInvoiceRow> Rows { get; set; } = new();
    }

    // ---- Report 9: Officer Address (rptOfficerAddress.rdlc, dataset dtOfficerAddress, param p_PrintType) ----
    public sealed class PSOfficerAddressRow
    {
        public string? Name { get; set; }
        public string? Address { get; set; }
        public int? Bps { get; set; }
    }

    public sealed class PSOfficerAddressReportViewModel
    {
        public string PrintType { get; set; } = string.Empty;
        public List<PSOfficerAddressRow> Rows { get; set; } = new();
        /// <summary>Name is hidden when p_PrintType is "OnlyAddress" or "Tag".</summary>
        public bool ShowName => PrintType != "OnlyAddress" && PrintType != "Tag";
    }

    // ---- Reports 10-11: Issue Mail List / Single Mail List (dtIssueMaleList / dtISinglMaleList) ----
    public sealed class PSMailListReportRow
    {
        public string? FileNo { get; set; }
        public string? BureauName { get; set; }
        public int K { get; set; }
        public int G { get; set; }
        public int? MDispatchType { get; set; }
    }

    public sealed class PSMailListReportViewModel
    {
        public DateTime GeneratedAt { get; set; } = DateTime.Now;
        public bool IsSingle { get; set; }
        public List<PSMailListReportRow> Rows { get; set; } = new();
        public int Count => Rows.Count;
        public string CountInWords => PSIssueLegacy.MailListIntegerToWords(Rows.Count);
        public string GeneratedDdMmmmYyyy => PSIssueLegacy.FormatDate(GeneratedAt, "dd-MMMM-yyyy");
    }

    // ---- Report 12: WNS 02 (rptWNS02.rdlc, dataset dtWNS02) ----
    public sealed class PSWns02Row
    {
        public DateTime? DateOfIssue { get; set; }
        public string? FileSubject { get; set; }
        public decimal? StampPrice { get; set; }
        public string? Signature { get; set; }
        public string? Name { get; set; }
        public string? Title { get; set; }

        public string DateOfIssueDdMmYyyy => PSIssueLegacy.FormatDate(DateOfIssue, "dd-MM-yyyy");
        public string SubjectTitle => PSIssueLegacy.WnsSubjectTitle(FileSubject);
        public string StampPriceInt => PSIssueLegacy.IntText(StampPrice ?? 0m);
        // RDLC: Mr. compares trimmed Title; Mrs. / Ms. compare the raw value.
        public bool IsMr => (Title ?? string.Empty).Trim() == "Mr.";
        public bool IsMrs => Title == "Mrs.";
        public bool IsMs => Title == "Ms.";
    }

    public sealed class PSWns02ReportViewModel
    {
        public DateTime GeneratedAt { get; set; } = DateTime.Now;
        public List<PSWns02Row> Rows { get; set; } = new();
        public string GeneratedDdMmmmYyyy => PSIssueLegacy.FormatDate(GeneratedAt, "dd-MMMM-yyyy");
    }

    // ---------------------------------------------------------------------
    // Issue Mail List (IssueMaillist.cs)
    // ---------------------------------------------------------------------

    public sealed class PSMailListRowViewModel
    {
        public int RowNo { get; set; }
        public int? BureauId { get; set; }
        public string BureauName { get; set; } = string.Empty;
        public int? K { get; set; }
        public int? G { get; set; }
        public int? DispatchTypeId { get; set; }
    }

    public sealed class PSIssueMailListViewModel
    {
        public int? FileId { get; set; }
        public int? HeaderDispatchTypeId { get; set; }
        public List<SelectListItem> Issues { get; set; } = new();
        public List<SelectListItem> DispatchTypes { get; set; } = new();
        public List<PSMailListRowViewModel> Rows { get; set; } = new();
    }

    public sealed class PSMailListSaveModel
    {
        public int? FileId { get; set; }
        public int? HeaderDispatchTypeId { get; set; }
        public List<PSMailListRowInput> Rows { get; set; } = new();
    }

    public sealed class PSMailListRowInput
    {
        public int RowNo { get; set; }
        public int? K { get; set; }
        public int? G { get; set; }
        public int? DispatchTypeId { get; set; }
    }

    public sealed class PSMailListPrintModel
    {
        public int? IssueId { get; set; }
        public int? DispatchTypeId { get; set; }
    }

    public sealed record PSMailListSaveRow(int RowNo, int BureauId, int K, int G, int? DispatchTypeId);

    // ---------------------------------------------------------------------
    // Single Mail List (SingleMaillist.cs)
    // ---------------------------------------------------------------------

    public sealed class PSSingleMailRowInput
    {
        public int? BureauId { get; set; }
        public int? K { get; set; }
        public int? G { get; set; }
        public int? DispatchTypeId { get; set; }
    }

    public sealed class PSSingleMailViewModel
    {
        public int? FileId { get; set; }
        public int? FilterDispatchTypeId { get; set; }
        public List<SelectListItem> Files { get; set; } = new();
        public List<SelectListItem> DispatchTypes { get; set; } = new();
        public List<SelectListItem> Bureaus { get; set; } = new();
        public List<PSSingleMailRowInput> Rows { get; set; } = new();
    }

    public sealed class PSSingleMailPostModel
    {
        public int? FileId { get; set; }
        public int? FilterDispatchTypeId { get; set; }
        public List<PSSingleMailRowInput> Rows { get; set; } = new();
    }

    // ---------------------------------------------------------------------
    // WNS02 Form (WNS02.cs)
    // ---------------------------------------------------------------------

    public sealed class PSWns02ViewModel
    {
        public int? SignatureId { get; set; }
        public string Title { get; set; } = "Mr.";
        public DateTime FromDate { get; set; } = DateTime.Today;
        public DateTime ToDate { get; set; } = DateTime.Today;
        public List<SelectListItem> Signatures { get; set; } = new();
    }

    public sealed class PSWns02PostModel
    {
        public int? SignatureId { get; set; }
        public string? Title { get; set; }
        public DateTime? FromDate { get; set; }
        public DateTime? ToDate { get; set; }
    }
}
