using System.Data;

namespace SupplyBranchWeb.Models
{
    /// <summary>
    /// One printable page of a supply document (one supply per page), matching
    /// the desktop RDLC reports (Demand / Dispatch / Memo / Invoice).
    /// </summary>
    public class SupplyDocumentPage
    {
        public DataRow Header { get; set; } = null!;

        public List<DataRow> Lines { get; set; } = new List<DataRow>();
    }
}
