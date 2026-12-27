using Microsoft.AspNetCore.Http;

namespace SupplyBranchWeb.Models
{
    /// <summary>Pending file option for PS Branch > Comm Details > Add (WinForms Form1 fileNoCmb).</summary>
    public sealed class PSCommFileOption
    {
        public int Id { get; set; }
        public string FileNo { get; set; } = string.Empty;
        public string FileSubject { get; set; } = string.Empty;
        public int FileType { get; set; }
        public string DisplayText => $"{FileNo} - {FileSubject}";
    }

    public sealed class PSCommIssueOption
    {
        public int IssueId { get; set; }
        public string IssueNo { get; set; } = string.Empty;
    }

    /// <summary>View model for PS Branch > Comm Details > Add New Comm Details (WinForms Form1).</summary>
    public sealed class PSCommAddViewModel
    {
        public int? FileId { get; set; }
        public List<PSCommFileOption> PendingFiles { get; set; } = new();
        public DateOnly DateOfIssue { get; set; } = DateOnly.FromDateTime(DateTime.Today);
        public string IssueNo { get; set; } = string.Empty;
        public int FileType { get; set; }
        public bool IsSouvenirType => FileType is 2 or 4;
        public bool IsSouvenirRequired => FileType == 2;

        public decimal StampPrice { get; set; }
        public decimal SouvenirPrice { get; set; }
        public decimal FDCPrice { get; set; }
        public decimal LeafletPrice { get; set; }
        public decimal PostmarkPrice { get; set; } = 1850m;

        public int StampDesignNo { get; set; }
        public int SouvenirDesignNo { get; set; }

        public int StampFCQty { get; set; }
        public int StampQty { get; set; }
        public int SouvenirQty { get; set; }
        public int FDCQty { get; set; }
        public int LeafletQty { get; set; }
        public int PostmarkQty { get; set; }

        public string? Remarks { get; set; }
    }

    /// <summary>View model for PS Branch > Comm Details > Edit / Update (WinForms IssueCorrection).</summary>
    public sealed class PSCommEditViewModel
    {
        public int? IssueId { get; set; }
        public List<PSCommIssueOption> IssueOptions { get; set; } = new();

        public int FileId { get; set; }
        public string FileNo { get; set; } = string.Empty;
        public string IssueNo { get; set; } = string.Empty;
        public string FileSubject { get; set; } = string.Empty;
        public DateOnly DateOfIssue { get; set; } = DateOnly.FromDateTime(DateTime.Today);
        public int FileType { get; set; }
        public bool IsSouvenirType => FileType is 2 or 4;

        public decimal StampPrice { get; set; }
        public decimal SouvenirPrice { get; set; }
        public decimal FDCPrice { get; set; }
        public decimal LeafletPrice { get; set; }
        public decimal PostmarkPrice { get; set; }

        public int StampDesignNo { get; set; }
        public int SouvenirDesignNo { get; set; }

        public int StampFCQty { get; set; }
        public int StampQty { get; set; }
        public int SouvenirQty { get; set; }
        public int FDCQty { get; set; }
        public int LeafletQty { get; set; }
        public int PostmarkQty { get; set; }

        public string? Remarks { get; set; }
        public string? StampImagePath { get; set; }
        public string? SouvenirImagePath { get; set; }
        public bool HasStampImage { get; set; }
        public bool HasSouvenirImage { get; set; }

        public IFormFile? StampImageFile { get; set; }
        public IFormFile? SouvenirImageFile { get; set; }
    }

    /// <summary>View model for PS Branch > Comm Details > Search (WinForms SearchComm).</summary>
    public sealed class PSCommSearchViewModel
    {
        public string? Q { get; set; }
        public DateOnly FromDate { get; set; } = new DateOnly(1947, 8, 14);
        public DateOnly ToDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);
        public bool SearchByDate { get; set; }
        public bool HasSearched { get; set; }
        public List<PSCommSearchRow> Rows { get; set; } = new();
        public string SearchCriteria => "Search Results for: " + (Q ?? string.Empty);
    }

    public sealed class PSCommSearchRow
    {
        public int IssueId { get; set; }
        public string IssueNo { get; set; } = string.Empty;
        public DateTime DateOfIssue { get; set; }
        public string FileNumber { get; set; } = string.Empty;
        public string? IssueType { get; set; }
        public string FileSubject { get; set; } = string.Empty;
        public decimal? StampPrice { get; set; }
        public decimal? SouvenirPrice { get; set; }
        public string? Remarks { get; set; }
        public string? StampImagePath { get; set; }
        public string? SouvenirImagePath { get; set; }
        public string? StampImageUrl { get; set; }
    }

    /// <summary>Print model for rptCommSearch.rdlc equivalent.</summary>
    public sealed class PSCommSearchReportViewModel
    {
        public string SearchCriteria { get; set; } = string.Empty;
        public string FromDate { get; set; } = string.Empty;
        public string ToDate { get; set; } = string.Empty;
        public List<PSCommSearchRow> Rows { get; set; } = new();
        public bool HasSearched { get; set; } = true;
    }
}
