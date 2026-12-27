using Microsoft.AspNetCore.Mvc.Rendering;
using SupplyBranchWeb.Helpers;

namespace SupplyBranchWeb.Models
{
    /// <summary>Derived stock position (port of StockManager.CalculateAndDisplayStock).</summary>
    public sealed record PhilatelicBalance(int Stamp, int Fdc, int Leaflet, int Fdcc, int Postmark)
    {
        public static readonly PhilatelicBalance Zero = new(0, 0, 0, 0, 0);
    }

    /// <summary>PS Branch > Philatelic Supply > Stamp Phil Supply (WinForms PhilatelicSupply).</summary>
    public sealed class PSPhilatelicSupplyViewModel
    {
        public int? AddressId { get; set; }
        public int? FileNo { get; set; }
        public int? SupplyType { get; set; }
        public DateTime SupplyDate { get; set; } = DateTime.Today;
        public int StampsQty { get; set; }
        public int FDCQty { get; set; }
        public int LeafletQty { get; set; }
        public int FDCCQty { get; set; }
        public int PostmarkQty { get; set; }
        public string? Remark { get; set; }

        public List<SelectListItem> Addresses { get; set; } = new();
        public List<SelectListItem> Files { get; set; } = new();
        public IReadOnlyList<PostalStampLegacy.SupplyTypeOption> SupplyTypes { get; set; } =
            PostalStampLegacy.SupplyTypeChoices(3, 4);
        public PhilatelicBalance? Balance { get; set; }
    }

    /// <summary>PS Branch > Philatelic Supply > Change Phil Supply (WinForms PhilatelicSupplyDetail).</summary>
    public sealed class PSPhilatelicSupplyDetailViewModel
    {
        public int? FileId { get; set; }
        public List<SelectListItem> Files { get; set; } = new();
        public List<SelectListItem> Addresses { get; set; } = new();
        public IReadOnlyList<PostalStampLegacy.SupplyTypeOption> SupplyTypes { get; set; } =
            PostalStampLegacy.SupplyTypeOptions;
        public PhilatelicBalance? Balance { get; set; }
        public List<PSPhilatelicSupplyRow> Rows { get; set; } = new();
        public string FileSubject { get; set; } = string.Empty;
    }

    public sealed class PSPhilatelicSupplyRow
    {
        public int Id { get; set; }
        public int FileId { get; set; }
        public string FileNumber { get; set; } = string.Empty;
        public string FileSubject { get; set; } = string.Empty;
        public string BureauName { get; set; } = string.Empty;
        public int AddressId { get; set; }
        public int SupplyTypeId { get; set; }
        public string SupplyTypeName { get; set; } = string.Empty;
        public DateTime SupplyDate { get; set; } = DateTime.Today;
        public int StampsQty { get; set; }
        public int FDCQty { get; set; }
        public int LeafletQty { get; set; }
        public int FDCCQty { get; set; }
        public int PostmarkQty { get; set; }
        public string? Remark { get; set; }
    }

    /// <summary>Print model for rptPhildetail.rdlc ("Stock Position of ...").</summary>
    public sealed class PSPhilDetailReportViewModel
    {
        public string Subject { get; set; } = string.Empty;
        public PhilatelicBalance Balance { get; set; } = PhilatelicBalance.Zero;
        public List<PSPhilatelicSupplyRow> Rows { get; set; } = new();
    }

    /// <summary>PS Branch > Philatelic Supply > Add Stationery Items (WinForms AddStationeryItems).</summary>
    public sealed class PSStationeryItemsViewModel
    {
        public List<PSStationeryItemRow> Items { get; set; } = new();
        public int? EditItemId { get; set; }
        public string? ItemName { get; set; }
        public string? Remarks { get; set; }
        public bool IsEditMode => EditItemId.HasValue;
    }

    public sealed record PSStationeryItemRow(int ItemId, string ItemName, string? Remarks);

    /// <summary>PS Branch > Philatelic Supply > Stationery Issue (WinForms StationeryTransactionscs).</summary>
    public sealed class PSStationeryIssueViewModel
    {
        public int? SelectedItemId { get; set; }
        public int? Balance { get; set; }
        public List<SelectListItem> Items { get; set; } = new();
        public List<SelectListItem> Addresses { get; set; } = new();
        public IReadOnlyList<PostalStampLegacy.SupplyTypeOption> SupplyTypes { get; set; } =
            PostalStampLegacy.SupplyTypeChoices(3, 4);
        public List<PSStationeryTransactionRow> Rows { get; set; } = new();
        public PSStationeryTransactionInputModel Form { get; set; } = new();
    }

    public sealed class PSStationeryTransactionInputModel
    {
        public int TransId { get; set; }
        public int? ItemId { get; set; }
        public DateTime TransDate { get; set; } = DateTime.Today;
        public int? AddressId { get; set; }
        public int? SupplyTypeId { get; set; }
        public int Qty { get; set; }
        public string? Remarks { get; set; }
        public int? FilterItemId { get; set; }
    }

    public sealed class PSStationeryTransactionRow
    {
        public int TransId { get; set; }
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public int AddressId { get; set; }
        public string Address { get; set; } = string.Empty;
        public DateTime? TransDate { get; set; }
        public int Qty { get; set; }
        public int SupplyTypeId { get; set; }
        public string SupplyType { get; set; } = string.Empty;
        public string Remarks { get; set; } = string.Empty;
    }

    /// <summary>Print model for rptStationery.rdlc ("Stationery Movement Report").</summary>
    public sealed class PSStationeryReportViewModel
    {
        public string ItemName { get; set; } = string.Empty;
        public int Balance { get; set; }
        public List<PSStationeryTransactionRow> Rows { get; set; } = new();
        public DateTime GeneratedAt { get; set; } = DateTime.Now;
    }
}
