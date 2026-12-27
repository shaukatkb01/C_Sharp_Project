using Microsoft.AspNetCore.Mvc.Rendering;
using SupplyBranchWeb.Helpers;

namespace SupplyBranchWeb.Models
{
    // ---------------------------------------------------------------------
    // Generate Invoice (InvoiceEntrycs.cs)
    // ---------------------------------------------------------------------

    public sealed class PSInvoiceEntryViewModel
    {
        public string LastInvoiceNo { get; set; } = "No Record";
        public DateTime Date { get; set; } = DateTime.Today;
        public int? FileId { get; set; }
        public int? BureauId { get; set; }
        public List<SelectListItem> Files { get; set; } = new();
        public List<SelectListItem> Bureaus { get; set; } = new();
        public decimal FdcPrice { get; set; }
        public decimal LeafletPrice { get; set; }
        public decimal PostmarkPrice { get; set; }
        public int StampsQty { get; set; }
        public int FdcQty { get; set; }
        public int LeafletQty { get; set; }
        public int FdccQty { get; set; }
        public int PostmarkQty { get; set; }
        public decimal TotalAmount { get; set; }
        public string? Remarks { get; set; }
        public PhilatelicBalance? Balance { get; set; }
    }

    /// <summary>Result of StockPrice lookup + StockManager balance for a file (EntryDetails JSON).</summary>
    public sealed record PSInvoiceFileDetails(
        decimal FdcPrice,
        decimal LeafletPrice,
        decimal PostmarkPrice,
        bool PriceFound,
        PhilatelicBalance Balance);

    public sealed record PSInvoiceSaveResult(string InvoiceNo, int InvoiceRegisterId);

    // ---------------------------------------------------------------------
    // Invoice Correction (InvoiceCorection.cs)
    // ---------------------------------------------------------------------

    public sealed class PSInvoiceCorrectionViewModel
    {
        public int? InvoiceId { get; set; }
        public List<SelectListItem> Invoices { get; set; } = new();
        public int FileId { get; set; }
        public string? FileNoDisplay { get; set; }
        public string? FileSubject { get; set; }
        public string? InvoiceNoDisplay { get; set; }
        public int? BureauId { get; set; }
        public List<SelectListItem> Bureaus { get; set; } = new();
        public DateTime IssueDate { get; set; } = DateTime.Today;
        public decimal FdcPrice { get; set; }
        public decimal LeafletPrice { get; set; }
        public decimal PostmarkPrice { get; set; }
        public int StampsQty { get; set; }
        public int FdcQty { get; set; }
        public int LeafletQty { get; set; }
        public int FdccQty { get; set; }
        public int PostmarkQty { get; set; }
        public decimal TotalAmount { get; set; }
        public string? Remarks { get; set; }
        public string? LoadError { get; set; }
        public bool HasInvoice => InvoiceId.HasValue;
    }

    // ---------------------------------------------------------------------
    // Acknowledge Invoice (InvoiceAcknowlodge.cs)
    // ---------------------------------------------------------------------

    public sealed class PSInvoiceAcknowledgeViewModel
    {
        public int Status { get; set; } = 2;
        public List<PSInvoiceAcknowledgeRow> Rows { get; set; } = new();
        public List<SelectListItem> InvoiceOptions { get; set; } = new();
        public int? SelectedInvoiceId { get; set; }
        public DateTime? ReceivingDate { get; set; }
        public int? PageNo { get; set; }
        public string? Remarks { get; set; }
        public bool IsAcceptedTab => Status == 1;
    }

    public sealed class PSInvoiceAcknowledgeRow
    {
        public int Id { get; set; }
        public string? FileNo { get; set; }
        public DateTime? IssueDate { get; set; }
        public string? InvoiceNo { get; set; }
        public string? PhilitelicBuearuName { get; set; }
        public decimal Totalamount { get; set; }
        public string? AcknowledgeType { get; set; }
        public DateTime? ReceivingDate { get; set; }
        public int? PageNoInFile { get; set; }
        public string? Remarks { get; set; }
    }

    // ---------------------------------------------------------------------
    // Print Invoice / Invoice Register (InvoicePrint.cs)
    // ---------------------------------------------------------------------

    public sealed class PSInvoicePrintViewModel
    {
        public int? InvoiceId { get; set; }
        public int? AcknowledgeTypeId { get; set; }
        public int? DispatchTypeId { get; set; }
        public DateTime FromDate { get; set; } = new DateTime(1947, 1, 14);
        public DateTime ToDate { get; set; } = DateTime.Today;
        public List<SelectListItem> Invoices { get; set; } = new();
        public List<SelectListItem> AcknowledgeTypes { get; set; } = new();
        public List<SelectListItem> DispatchTypes { get; set; } = new();
    }

    /// <summary>Print model for Report/SingleInvoice.rdlc (dataset dtSingleInvoice).</summary>
    public sealed class PSInvoiceSingleReportViewModel
    {
        public int InvoiceRegisterId { get; set; }
        public int FileId { get; set; }
        public string FileNo { get; set; } = string.Empty;
        public string FileSubject { get; set; } = string.Empty;
        public string BureauName { get; set; } = string.Empty;
        public string InvoiceNo { get; set; } = string.Empty;
        public DateTime IssueDate { get; set; }
        public string DispatchType { get; set; } = string.Empty;
        public decimal TotalAmount { get; set; }
        public string? Remarks { get; set; }

        public decimal FdcPrice { get; set; }
        public decimal LeafletPrice { get; set; }
        public decimal PostmarkPrice { get; set; }

        public int StampsQty { get; set; }
        public int FdcQty { get; set; }
        public int LeafletQty { get; set; }
        public int FdccQty { get; set; }
        public int PostmarkQty { get; set; }

        // RDLC uses Int(qty * price) for the line values and sums those three lines for "Total:-".
        public long FdcValue => (long)Math.Truncate(FdcQty * FdcPrice);
        public long LeafletValue => (long)Math.Truncate(LeafletQty * LeafletPrice);
        public long PostmarkValue => (long)Math.Truncate(PostmarkQty * PostmarkPrice);
        public long ReportTotal => FdcValue + LeafletValue + PostmarkValue;

        public string AmountInWords => AmountToWords.Convert(TotalAmount);

        /// <summary>RDLC: Split(Fields!BureauName.Value, ",").GetValue(1)</summary>
        public string PostOfficeName
        {
            get
            {
                string[] parts = (BureauName ?? string.Empty).Split(',');
                return parts.Length > 1 ? parts[1].Trim() : string.Empty;
            }
        }
    }

    /// <summary>Print model for Report/rptInvoiceRegister.rdlc (dataset dtInvoiceRegister).</summary>
    public sealed class PSInvoiceRegisterReportViewModel
    {
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public List<PSInvoiceRegisterRow> Rows { get; set; } = new();
    }

    public sealed class PSInvoiceRegisterRow
    {
        public int FId { get; set; }
        public string FileNo { get; set; } = string.Empty;
        public string FileSubject { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string InvoiceNo { get; set; } = string.Empty;
        public DateTime? IssueDate { get; set; }
        public decimal Totalamount { get; set; }
        public string? Remarks { get; set; }
        public string AcknowledgeType { get; set; } = string.Empty;
    }

    // ---------------------------------------------------------------------
    // Pending Invoice / Reminder Letter (PendingInvoicePrint.cs)
    // ---------------------------------------------------------------------

    public sealed class PSInvoicePendingViewModel
    {
        public int? AddressId { get; set; }
        public int? SignatureId { get; set; }
        public int ReminderNo { get; set; } = 1;
        public DateTime? LastReminderDate { get; set; }
        public List<SelectListItem> Addresses { get; set; } = new();
        public List<SelectListItem> Signatures { get; set; } = new();
    }

    /// <summary>Print model for Report/rptPInvoiceReminder.rdlc (dataset dtPInvoiceReminder).</summary>
    public sealed class PSInvoiceReminderReportViewModel
    {
        public string BureauAddress { get; set; } = string.Empty;
        public string Signature { get; set; } = string.Empty;
        public string PmgsRefer { get; set; } = string.Empty;
        public string SubTop { get; set; } = string.Empty;
        public string SubBot { get; set; } = string.Empty;
        public string ReminderOrdinal { get; set; } = string.Empty;
        public DateTime LetterDate { get; set; } = DateTime.Now;
        public List<PSInvoiceReminderRow> Rows { get; set; } = new();
        public decimal GrandTotal => Rows.Sum(r => r.Totalamount);

        public string AddressLine1
        {
            get
            {
                string[] parts = (BureauAddress ?? string.Empty).Split(',');
                return parts.Length > 0 ? parts[0].Trim() : string.Empty;
            }
        }

        public string AddressLine2
        {
            get
            {
                string[] parts = (BureauAddress ?? string.Empty).Split(',');
                return parts.Length > 1 ? string.Join(",", parts.Skip(1)).Trim() : string.Empty;
            }
        }
    }

    public sealed class PSInvoiceReminderRow
    {
        public string InvoiceNo { get; set; } = string.Empty;
        public string FileDisplayNo { get; set; } = string.Empty;
        public DateTime? IssueDate { get; set; }
        public string FileSubject { get; set; } = string.Empty;
        public decimal Totalamount { get; set; }
        public string? Remarks { get; set; }
    }
}
