using System.Data;

namespace SupplyBranchWeb.Models
{
    public class DashboardViewModel
    {
        public int PendingTasks { get; set; }
        public int PendingIndents { get; set; }
        public int StockItems { get; set; }
        public int DraftSupplies { get; set; }
        public int ApprovedSupplies { get; set; }
        public string CurrentFinancialYear { get; set; } = string.Empty;
        public string LastFinancialYear { get; set; } = string.Empty;

        public DataTable Tasks { get; set; } = new();
        public DataTable CategorySupplyComparison { get; set; } = new();
    }
}
