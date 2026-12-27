using System.Data;

namespace SupplyBranchWeb.Models
{
    public sealed class PostalStampDashboardViewModel
    {
        public int FileIndexCount { get; set; }
        public int InvoiceCount { get; set; }
        public int CommStampCount { get; set; }
        public int PendingInvoiceCount { get; set; }
        public int PhilatelicSupplyCount { get; set; }
        public int StationeryTransactionCount { get; set; }
        public DataTable RecentFiles { get; set; } = new();
    }
}
