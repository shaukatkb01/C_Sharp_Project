using System.Data;

namespace SupplyBranchWeb.Models
{
    /// <summary>View model for PS Branch > File Index > Add New File (WinForms AddFileNo).</summary>
    public sealed class PSFileAddViewModel
    {
        public int? FileType { get; set; }
        public string FileNo { get; set; } = string.Empty;
        public string FileSubject { get; set; } = string.Empty;
        public DateTime DateOfCreation { get; set; } = DateTime.Today;
        public string? Remark { get; set; }
        public DataTable FileTypes { get; set; } = new();

        public bool IsAutoNumbered => Helpers.PostalStampLegacy.IsAutoNumberedType(FileType);
    }

    /// <summary>View model for PS Branch > File Index > Edit/Update File (WinForms FileCorrection).</summary>
    public sealed class PSFileEditViewModel
    {
        public int Id { get; set; }
        public int? FileType { get; set; }
        public string FileNo { get; set; } = string.Empty;
        public string FileSubject { get; set; } = string.Empty;
        public string? Remark { get; set; }
        public DateTime? DateOfCreation { get; set; }
        public bool IsRestricted { get; set; }
        public DataTable Files { get; set; } = new();
        public DataTable FileTypes { get; set; } = new();
    }

    /// <summary>View model for PS Branch > File Index > Search File (WinForms searchFile).</summary>
    public sealed class PSFileSearchViewModel
    {
        public string? Query { get; set; }
        public int? Status { get; set; }
        public DataTable Results { get; set; } = new();
        public string Heading { get; set; } = "Search Results";
    }
}
