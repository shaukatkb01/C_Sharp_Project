using Microsoft.Data.SqlClient;
using SupplyBranchWeb.Helpers;
using System.Data;

namespace SupplyBranchWeb.DataAccess
{
    /// <summary>
    /// File Index data access - converted from WinForms AddFileNo.cs, FileCorrection.cs and searchFile.cs.
    /// Uses the existing SupplyDB database (FileIndex, FileType) via DBHelper.
    /// </summary>
    public sealed class PSFileDAL
    {
        private const string FileNumberPrefix = "Ps.3-";
        private readonly DBHelper _db;

        public PSFileDAL(DBHelper db)
        {
            _db = db;
        }

        public DataTable GetFileTypes()
        {
            return _db.ExecuteQuery("SELECT Id, FileType FROM dbo.FileType ORDER BY Id");
        }

        public bool FileTypeExists(int fileType)
        {
            object? count = _db.ExecuteScalar(
                "SELECT COUNT(*) FROM dbo.FileType WHERE Id = @Id",
                new[] { new SqlParameter("@Id", fileType) });
            return count != null && count != DBNull.Value && Convert.ToInt32(count) > 0;
        }

        /// <summary>
        /// Port of AddFileNo.GenerateNewFileNumber():
        /// latest "Ps.3-n/yyyy" file number among FileType 1..4; same year => n+1, new year => 01.
        /// </summary>
        public string GenerateNewFileNumber()
        {
            string currentYear = DateTime.Now.Year.ToString();

            object? result = _db.ExecuteScalar(@"
                SELECT TOP 1 FileNo
                FROM dbo.FileIndex
                WHERE FileType IN (1, 2, 3, 4)
                  AND FileNo LIKE 'Ps.3-%'
                ORDER BY Id DESC");

            string? lastFileNo = result == null || result == DBNull.Value ? null : result.ToString();
            if (!string.IsNullOrWhiteSpace(lastFileNo))
            {
                string[] parts = lastFileNo.Split('/');
                if (parts.Length >= 2
                    && int.TryParse(parts[1], out int lastYear)
                    && parts[0].StartsWith(FileNumberPrefix, StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(parts[0].Substring(FileNumberPrefix.Length), out int lastCount))
                {
                    if (lastYear == DateTime.Now.Year)
                        return FileNumberPrefix + (lastCount + 1) + "/" + currentYear;

                    return FileNumberPrefix + "01/" + currentYear;
                }
            }

            return FileNumberPrefix + "01/" + currentYear;
        }

        public bool InsertFile(int fileType, string fileNo, string fileSubject, DateTime dateOfCreation, string? remark, int status)
        {
            const string query = @"
                INSERT INTO dbo.FileIndex (FileType, FileNo, FileSubject, DateOfCreation, Remark, Status)
                VALUES (@type, @no, @subject, @date, @remark, @status)";

            SqlParameter[] parameters =
            {
                new SqlParameter("@type", SqlDbType.TinyInt) { Value = fileType },
                new SqlParameter("@no", SqlDbType.NVarChar, 150) { Value = fileNo },
                new SqlParameter("@subject", SqlDbType.NVarChar, 255) { Value = fileSubject },
                new SqlParameter("@date", SqlDbType.DateTime2) { Value = dateOfCreation },
                new SqlParameter("@remark", SqlDbType.NVarChar, 255) { Value = (object?)remark ?? DBNull.Value },
                new SqlParameter("@status", SqlDbType.TinyInt) { Value = status }
            };

            return _db.ExecuteNonQuery(query, parameters) > 0;
        }

        /// <summary>Dropdown source for FileCorrection: SELECT Id, FileNo FROM FileIndex ORDER BY Id DESC.</summary>
        public DataTable GetFileList()
        {
            return _db.ExecuteQuery("SELECT Id, FileNo FROM dbo.FileIndex ORDER BY Id DESC");
        }

        public DataRow? GetFileById(int id)
        {
            DataTable dt = _db.ExecuteQuery(
                "SELECT Id, FileNo, FileSubject, Remark, FileType, Status, DateOfCreation FROM dbo.FileIndex WHERE Id = @id",
                new[] { new SqlParameter("@id", id) });
            return dt.Rows.Count > 0 ? dt.Rows[0] : null;
        }

        /// <summary>
        /// Port of FileCorrection.saveCorrectionBtn_Click. SupplyDB FileIndex has no Location column
        /// (the desktop INSERT/UPDATE referenced one that does not exist in PSDB either).
        /// </summary>
        public bool UpdateFile(int id, int fileType, string fileNo, string fileSubject, string? remark)
        {
            const string query = @"
                UPDATE dbo.FileIndex
                SET FileNo = @fno,
                    FileSubject = @subject,
                    FileType = @filetype,
                    Remark = @remark
                WHERE Id = @id";

            SqlParameter[] parameters =
            {
                new SqlParameter("@fno", SqlDbType.NVarChar, 150) { Value = fileNo },
                new SqlParameter("@subject", SqlDbType.NVarChar, 255) { Value = fileSubject },
                new SqlParameter("@filetype", SqlDbType.TinyInt) { Value = fileType },
                new SqlParameter("@remark", SqlDbType.NVarChar, 255) { Value = (object?)remark ?? DBNull.Value },
                new SqlParameter("@id", id)
            };

            return _db.ExecuteNonQuery(query, parameters) > 0;
        }

        /// <summary>
        /// Port of searchFile.gridload / SearchData. When query is empty this returns all files
        /// (optionally filtered by legacy status); otherwise it searches FileNo, FileSubject,
        /// Remark, FileType name and legacy status name - same fields as the desktop grid search.
        /// </summary>
        public DataTable SearchFiles(string? query, int? status)
        {
            const string baseSelect = @"
                SELECT
                    f.Id,
                    f.FileNo,
                    f.FileSubject,
                    t.FileType,
                    f.DateOfCreation,
                    " + PostalStampLegacy.FileStatusSql + @" AS Status,
                    f.Remark
                FROM dbo.FileIndex f
                LEFT JOIN dbo.FileType t ON f.FileType = t.Id
                WHERE (@st IS NULL OR f.Status = @st)";

            if (string.IsNullOrWhiteSpace(query))
            {
                string sql = baseSelect + @"
                ORDER BY f.Id DESC";
                return _db.ExecuteQuery(sql, new[] { new SqlParameter("@st", SqlDbType.Int) { Value = (object?)status ?? DBNull.Value } });
            }

            string pattern = "%" + query.Trim() + "%";
            string searchSql = baseSelect + @"
                  AND (
                        f.FileNo LIKE @search
                     OR f.FileSubject LIKE @search
                     OR ISNULL(f.Remark, '') LIKE @search
                     OR ISNULL(t.FileType, '') LIKE @search
                     OR " + PostalStampLegacy.FileStatusSql + @" LIKE @search
                  )
                ORDER BY f.Id DESC";

            return _db.ExecuteQuery(searchSql, new[]
            {
                new SqlParameter("@st", SqlDbType.Int) { Value = (object?)status ?? DBNull.Value },
                new SqlParameter("@search", SqlDbType.NVarChar, 300) { Value = pattern }
            });
        }
    }
}
