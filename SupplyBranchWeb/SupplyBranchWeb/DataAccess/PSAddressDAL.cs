using Microsoft.Data.SqlClient;
using SupplyBranchWeb.Helpers;
using System.Data;

namespace SupplyBranchWeb.DataAccess
{
    /// <summary>
    /// PS Branch Address Book data access - converted from WinForms Address.cs (PhilitelicBuearu / BPS),
    /// DispatchType.cs (dbo.DispatchType) and Signature.cs (dbo.SignatureAuthority).
    /// Uses the existing SupplyDB database via DBHelper only.
    /// </summary>
    public sealed class PSAddressDAL
    {
        private readonly DBHelper _db;

        public PSAddressDAL(DBHelper db)
        {
            _db = db;
        }

        // -----------------------------------------------------------------
        // Address Book (Address.cs)
        // -----------------------------------------------------------------

        /// <summary>Legacy grid query with the duplicate BPS column exposed as BPSValue.</summary>
        public DataTable GetAddresses()
        {
            return _db.ExecuteQuery(@"
                SELECT A.Id, A.Name, A.City, A.Address, A.BPS, B.BPS AS BPSValue
                FROM dbo.PhilitelicBuearu A
                LEFT JOIN dbo.BPS B ON A.BPS = B.BPSID
                ORDER BY A.Id DESC");
        }

        public DataRow? GetAddress(int id)
        {
            DataTable dt = _db.ExecuteQuery(@"
                SELECT Id, Name, City, Address, BPS
                FROM dbo.PhilitelicBuearu
                WHERE Id = @Id",
                new[] { new SqlParameter("@Id", SqlDbType.Int) { Value = id } });
            return dt.Rows.Count > 0 ? dt.Rows[0] : null;
        }

        /// <summary>BPS dropdown - legacy SQL ORDER BY BPSID DESC.</summary>
        public DataTable GetBpsOptions()
        {
            return _db.ExecuteQuery("SELECT BPSID, BPS FROM dbo.BPS ORDER BY BPSID DESC");
        }

        public bool BpsExists(byte bpsId)
        {
            object? count = _db.ExecuteScalar(
                "SELECT COUNT(*) FROM dbo.BPS WHERE BPSID = @BpsId",
                new[] { new SqlParameter("@BpsId", SqlDbType.TinyInt) { Value = bpsId } });
            return count != null && count != DBNull.Value && Convert.ToInt32(count) > 0;
        }

        public int InsertAddress(string name, string address, string city, byte bps)
        {
            return _db.ExecuteNonQuery(@"
                INSERT INTO dbo.PhilitelicBuearu (Name, Address, City, BPS)
                VALUES (@Name, @Address, @City, @Bps)",
                new[]
                {
                    new SqlParameter("@Name", SqlDbType.NVarChar, 500) { Value = name },
                    new SqlParameter("@Address", SqlDbType.NVarChar, -1) { Value = address },
                    new SqlParameter("@City", SqlDbType.NVarChar, 255) { Value = city },
                    new SqlParameter("@Bps", SqlDbType.TinyInt) { Value = bps }
                });
        }

        public int UpdateAddress(int id, string name, string address, string city, byte bps)
        {
            return _db.ExecuteNonQuery(@"
                UPDATE dbo.PhilitelicBuearu
                SET Name = @Name, Address = @Address, City = @City, BPS = @Bps
                WHERE Id = @Id",
                new[]
                {
                    new SqlParameter("@Id", SqlDbType.Int) { Value = id },
                    new SqlParameter("@Name", SqlDbType.NVarChar, 500) { Value = name },
                    new SqlParameter("@Address", SqlDbType.NVarChar, -1) { Value = address },
                    new SqlParameter("@City", SqlDbType.NVarChar, 255) { Value = city },
                    new SqlParameter("@Bps", SqlDbType.TinyInt) { Value = bps }
                });
        }

        // -----------------------------------------------------------------
        // Dispatch Type (DispatchType.cs)
        // -----------------------------------------------------------------

        public DataTable GetDispatchTypes()
        {
            return _db.ExecuteQuery("SELECT ID, DispatchType, Remarks FROM dbo.DispatchType ORDER BY ID");
        }

        public DataRow? GetDispatchType(byte id)
        {
            DataTable dt = _db.ExecuteQuery(
                "SELECT ID, DispatchType, Remarks FROM dbo.DispatchType WHERE ID = @Id",
                new[] { new SqlParameter("@Id", SqlDbType.TinyInt) { Value = id } });
            return dt.Rows.Count > 0 ? dt.Rows[0] : null;
        }

        /// <summary>
        /// SupplyDB dbo.DispatchType.ID is a tinyint PK without IDENTITY or a default.
        /// If the optional schema patch (schema-patches.sql 3a) is ever applied, detect it at runtime.
        /// </summary>
        public bool IsDispatchTypeIdentity()
        {
            object? count = _db.ExecuteScalar(@"
                SELECT COUNT(*)
                FROM sys.identity_columns
                WHERE object_id = OBJECT_ID(N'dbo.DispatchType') AND name = N'ID'");
            return count != null && count != DBNull.Value && Convert.ToInt32(count) > 0;
        }

        /// <summary>
        /// Legacy Add omitted ID and failed (SQL 515). Web allocates ID = MAX(ID)+1 inside a
        /// transaction with UPDLOCK/HOLDLOCK when the column is not identity; throws SqlException 51000
        /// when the tinyint range is exhausted.
        /// </summary>
        public int InsertDispatchType(string dispatchType, string? remarks)
        {
            var parameters = new[]
            {
                new SqlParameter("@Type", SqlDbType.NVarChar, 50) { Value = dispatchType },
                new SqlParameter("@Remark", SqlDbType.NVarChar, 500) { Value = (object?)remarks ?? DBNull.Value }
            };

            string sql = IsDispatchTypeIdentity()
                ? @"
                    INSERT INTO dbo.DispatchType (DispatchType, Remarks)
                    VALUES (@Type, @Remark);
                    SELECT CAST(SCOPE_IDENTITY() AS int);"
                : @"
                    SET XACT_ABORT ON;
                    BEGIN TRANSACTION;
                    DECLARE @NewId int;
                    SELECT @NewId = ISNULL(MAX(ID), 0) + 1 FROM dbo.DispatchType WITH (UPDLOCK, HOLDLOCK);
                    IF @NewId > 255
                    BEGIN
                        ROLLBACK TRANSACTION;
                        THROW 51000, N'DispatchType ID range is full.', 1;
                    END
                    INSERT INTO dbo.DispatchType (ID, DispatchType, Remarks)
                    VALUES (@NewId, @Type, @Remark);
                    COMMIT TRANSACTION;
                    SELECT @NewId;";

            object? result = _db.ExecuteScalar(sql, parameters);
            return result == null || result == DBNull.Value ? 0 : Convert.ToInt32(result);
        }

        public int UpdateDispatchType(byte id, string dispatchType, string? remarks)
        {
            return _db.ExecuteNonQuery(@"
                UPDATE dbo.DispatchType
                SET DispatchType = @Type, Remarks = @Remark
                WHERE ID = @Id",
                new[]
                {
                    new SqlParameter("@Id", SqlDbType.TinyInt) { Value = id },
                    new SqlParameter("@Type", SqlDbType.NVarChar, 50) { Value = dispatchType },
                    new SqlParameter("@Remark", SqlDbType.NVarChar, 500) { Value = (object?)remarks ?? DBNull.Value }
                });
        }

        public int DeleteDispatchType(byte id)
        {
            return _db.ExecuteNonQuery(
                "DELETE FROM dbo.DispatchType WHERE ID = @Id",
                new[] { new SqlParameter("@Id", SqlDbType.TinyInt) { Value = id } });
        }

        // -----------------------------------------------------------------
        // Signature Authority (Signature.cs)
        // -----------------------------------------------------------------

        /// <summary>
        /// SignatureAuthority columns are nchar(100), so RTRIM before display. DISTINCT keeps one
        /// logical row per Id even on databases where the legacy duplicate rows have not been
        /// deduplicated yet (see schema-patches.sql 3b).
        /// </summary>
        public DataTable GetSignatureAuthorities()
        {
            return _db.ExecuteQuery(@"
                SELECT DISTINCT
                    Id,
                    RTRIM(SignatureAuthority) AS SignatureAuthority,
                    RTRIM(ISNULL(Name, N'')) AS Name,
                    RTRIM(ISNULL(Remark, N'')) AS Remark
                FROM dbo.SignatureAuthority
                ORDER BY Id");
        }

        public DataRow? GetSignatureAuthority(byte id)
        {
            DataTable dt = _db.ExecuteQuery(@"
                SELECT TOP (1)
                    Id,
                    RTRIM(SignatureAuthority) AS SignatureAuthority,
                    RTRIM(ISNULL(Name, N'')) AS Name,
                    RTRIM(ISNULL(Remark, N'')) AS Remark
                FROM dbo.SignatureAuthority
                WHERE Id = @Id",
                new[] { new SqlParameter("@Id", SqlDbType.TinyInt) { Value = id } });
            return dt.Rows.Count > 0 ? dt.Rows[0] : null;
        }

        /// <summary>Blank Name/Remark are stored as NULL (legacy stored "" padded in nchar).</summary>
        public int InsertSignatureAuthority(string designation, string? name, string? remark)
        {
            return _db.ExecuteNonQuery(@"
                INSERT INTO dbo.SignatureAuthority (SignatureAuthority, Name, Remark)
                VALUES (@Designation, @Name, @Remark)",
                new[]
                {
                    new SqlParameter("@Designation", SqlDbType.NVarChar, 100) { Value = designation },
                    new SqlParameter("@Name", SqlDbType.NVarChar, 100) { Value = (object?)name ?? DBNull.Value },
                    new SqlParameter("@Remark", SqlDbType.NVarChar, 100) { Value = (object?)remark ?? DBNull.Value }
                });
        }

        public int UpdateSignatureAuthority(byte id, string designation, string? name, string? remark)
        {
            return _db.ExecuteNonQuery(@"
                UPDATE dbo.SignatureAuthority
                SET SignatureAuthority = @Designation, Name = @Name, Remark = @Remark
                WHERE Id = @Id",
                new[]
                {
                    new SqlParameter("@Id", SqlDbType.TinyInt) { Value = id },
                    new SqlParameter("@Designation", SqlDbType.NVarChar, 100) { Value = designation },
                    new SqlParameter("@Name", SqlDbType.NVarChar, 100) { Value = (object?)name ?? DBNull.Value },
                    new SqlParameter("@Remark", SqlDbType.NVarChar, 100) { Value = (object?)remark ?? DBNull.Value }
                });
        }

        public int DeleteSignatureAuthority(byte id)
        {
            return _db.ExecuteNonQuery(
                "DELETE FROM dbo.SignatureAuthority WHERE Id = @Id",
                new[] { new SqlParameter("@Id", SqlDbType.TinyInt) { Value = id } });
        }
    }
}
