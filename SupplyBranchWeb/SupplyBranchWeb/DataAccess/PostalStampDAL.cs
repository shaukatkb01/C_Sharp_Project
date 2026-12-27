using Microsoft.Data.SqlClient;
using SupplyBranchWeb.Helpers;
using System.Data;

namespace SupplyBranchWeb.DataAccess
{
    public sealed class PostalStampDAL
    {
        private readonly DBHelper _db;

        public PostalStampDAL(DBHelper db)
        {
            _db = db;
        }

        public int CountTable(string tableName)
        {
            string[] allowedTables =
            {
                "FileIndex", "InvoiceRegister", "CommStamp",
                "PendingInvoice", "PhilatelicSupply", "StationeryTransactions"
            };

            if (!allowedTables.Contains(tableName, StringComparer.OrdinalIgnoreCase))
                throw new ArgumentOutOfRangeException(nameof(tableName));

            object? value = _db.ExecuteScalar($"SELECT COUNT(*) FROM dbo.[{tableName}]");
            return value == null || value == DBNull.Value ? 0 : Convert.ToInt32(value);
        }

        public DataTable GetRecentFiles()
        {
            return _db.ExecuteQuery(@"
                SELECT TOP 100
                    f.Id,
                    f.FileNo,
                    f.FileSubject,
                    f.DateOfCreation,
                    f.Status,
                    ISNULL(ft.FileType, '') AS FileTypeName,
                    " + PostalStampLegacy.FileStatusSql + @" AS StatusName,
                    f.Remark
                FROM dbo.FileIndex f
                LEFT JOIN dbo.FileType ft ON ft.Id = f.FileType
                ORDER BY f.Id DESC");
        }

        public DataTable SearchFiles(string? query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return GetRecentFiles();

            string pattern = $"%{query.Trim()}%";
            return _db.ExecuteQuery(@"
                SELECT TOP 100
                    f.Id,
                    f.FileNo,
                    f.FileSubject,
                    f.DateOfCreation,
                    f.Status,
                    ISNULL(ft.FileType, '') AS FileTypeName,
                    " + PostalStampLegacy.FileStatusSql + @" AS StatusName,
                    f.Remark
                FROM dbo.FileIndex f
                LEFT JOIN dbo.FileType ft ON ft.Id = f.FileType
                WHERE f.FileNo LIKE @Pattern
                   OR f.FileSubject LIKE @Pattern
                   OR ISNULL(f.Remark, '') LIKE @Pattern
                   OR ISNULL(ft.FileType, '') LIKE @Pattern
                   OR " + PostalStampLegacy.FileStatusSql + @" LIKE @Pattern
                ORDER BY f.Id DESC",
                new[] { new SqlParameter("@Pattern", pattern) });
        }

        public DataTable GetFileTypes()
        {
            return _db.ExecuteQuery(@"
                SELECT Id, FileType
                FROM dbo.FileType
                WHERE ISNULL(FileType, '') <> ''
                ORDER BY FileType");
        }
    }
}
