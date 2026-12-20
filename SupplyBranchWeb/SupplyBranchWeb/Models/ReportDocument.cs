using System.Data;

namespace SupplyBranchWeb.Models
{
    /// <summary>
    /// Describes one column of an RDLC-style report table.
    /// </summary>
    public class ReportColumn
    {
        public string Header { get; set; } = string.Empty;
        public string Field { get; set; } = string.Empty;

        /// <summary>Column width in inches, taken from the RDLC definition.</summary>
        public double Width { get; set; }

        /// <summary>left, center or right.</summary>
        public string Align { get; set; } = "left";

        /// <summary>
        /// text | int | money | denom | date:dd-MM-yyyy | packing | case
        /// </summary>
        public string Format { get; set; } = "text";
    }

    /// <summary>
    /// One grouping level of an RDLC report (Office, Indent, Supply, Category ...).
    /// </summary>
    public class ReportGroup
    {
        public string Label { get; set; } = string.Empty;
        public string Field { get; set; } = string.Empty;

        /// <summary>Optional field used to detect group changes when it differs from the displayed field.</summary>
        public string? KeyField { get; set; }

        /// <summary>
        /// text | date:dd-MM-yy | cod | packing
        /// </summary>
        public string Format { get; set; } = "text";
    }

    public class ReportTotal
    {
        public string Label { get; set; } = string.Empty;
        public int LabelSpan { get; set; } = 1;
        public List<string> Values { get; set; } = new();
        public int TailSpan { get; set; }
    }

    public class ReportDefinition
    {
        public string ReportType { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;
        public bool Landscape { get; set; }
        public string Summary { get; set; } = string.Empty;
        public List<ReportColumn> Columns { get; set; } = new();
        public List<ReportGroup> Groups { get; set; } = new();
        public List<ReportTotal> Totals { get; set; } = new();

        /// <summary>When true the report prints one uppercase category header row (Current Stock).</summary>
        public bool CategoryHeader { get; set; }
        public string CategoryField { get; set; } = "CategoryName";

        /// <summary>Fields used to order the source rows before grouping (RDLC SortExpression).</summary>
        public List<string> SortFields { get; set; } = new();
    }

    public class ReportRenderRow
    {
        /// <summary>group | category | detail | total</summary>
        public string Kind { get; set; } = "detail";
        public int Level { get; set; }
        public string Label { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
        public List<string> Cells { get; set; } = new();
        public ReportTotal? Total { get; set; }
        public int Span { get; set; }
    }

    public class ReportPageModel
    {
        public ReportDefinition Definition { get; set; } = new();
        public List<ReportRenderRow> Rows { get; set; } = new();
        public int TotalRecords { get; set; }
        public string FilterSummary { get; set; } = string.Empty;
        public string EmptyMessage { get; set; } = "No records found for the selected filters.";
    }
}
