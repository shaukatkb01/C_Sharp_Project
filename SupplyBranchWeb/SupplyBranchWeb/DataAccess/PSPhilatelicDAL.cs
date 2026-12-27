using Microsoft.Data.SqlClient;
using SupplyBranchWeb.Helpers;
using SupplyBranchWeb.Models;
using System.Data;

namespace SupplyBranchWeb.DataAccess
{
    /// <summary>
    /// Philatelic Supply &amp; Stationery data access - converted from WinForms:
    /// PhilatelicSupply.cs, PhilatelicSupplyDetail.cs, AddStationeryItems.cs,
    /// StationeryTransactionscs.cs and StockManager.cs.
    /// Uses the existing SupplyDB database via DBHelper.
    /// Note: SupplyDB.dbo.SupplyType belongs to the Supply Branch module and is never queried here;
    /// the legacy PS supply-type lookup lives in PostalStampLegacy.
    /// </summary>
    public sealed class PSPhilatelicDAL
    {
        private readonly DBHelper _db;

        public PSPhilatelicDAL(DBHelper db)
        {
            _db = db;
        }

        // -----------------------------------------------------------------
        // Lookups
        // -----------------------------------------------------------------

        public DataTable GetBureauAddresses()
        {
            return _db.ExecuteQuery("SELECT Id, Address FROM dbo.PhilitelicBuearu ORDER BY Id ASC");
        }

        public DataTable GetCommFiles()
        {
            return _db.ExecuteQuery(@"
                SELECT fi.Id, fi.FileNo
                FROM dbo.FileIndex fi
                INNER JOIN dbo.CommStamp cs ON fi.Id = cs.FileNo
                ORDER BY fi.Id DESC");
        }

        public bool IsCommFile(int fileId)
        {
            object? count = _db.ExecuteScalar(@"
                SELECT COUNT(*)
                FROM dbo.FileIndex fi
                INNER JOIN dbo.CommStamp cs ON fi.Id = cs.FileNo
                WHERE fi.Id = @Id",
                new[] { new SqlParameter("@Id", SqlDbType.Int) { Value = fileId } });
            return count != null && count != DBNull.Value && Convert.ToInt32(count) > 0;
        }

        public bool BureauExists(int bureauId)
        {
            object? count = _db.ExecuteScalar(
                "SELECT COUNT(*) FROM dbo.PhilitelicBuearu WHERE Id = @Id",
                new[] { new SqlParameter("@Id", SqlDbType.Int) { Value = bureauId } });
            return count != null && count != DBNull.Value && Convert.ToInt32(count) > 0;
        }

        public string? GetFileSubject(int fileId)
        {
            object? value = _db.ExecuteScalar(
                "SELECT FileSubject FROM dbo.FileIndex WHERE Id = @fn",
                new[] { new SqlParameter("@fn", SqlDbType.Int) { Value = fileId } });
            return value == null || value == DBNull.Value ? null : Convert.ToString(value);
        }

        // -----------------------------------------------------------------
        // StockManager port
        // -----------------------------------------------------------------

        /// <summary>
        /// Port of StockManager.CalculateAndDisplayStock:
        /// sum PhilatelicSupply types 1,3 minus types 2,4 for the file; if the file has NO
        /// PhilatelicSupply rows, fall back to StockPhilQuantity (StampFCQty mapped to Stamp,
        /// FDCC = 0) - legacy behaviour preserved.
        /// </summary>
        public PhilatelicBalance GetPhilatelicBalance(int fileId)
        {
            DataTable dt = _db.ExecuteQuery(@"
                SELECT StampsQty, FDCQty, LeafletQty, FDCCQty, PostmarkQty, SupplyType
                FROM dbo.PhilatelicSupply
                WHERE FileNo = @fid AND SupplyType IN (1, 2, 3, 4)",
                new[] { new SqlParameter("@fid", SqlDbType.Int) { Value = fileId } });

            if (dt.Rows.Count > 0)
            {
                int stamp = 0, fdc = 0, leaflet = 0, fdcc = 0, postmark = 0;

                foreach (DataRow row in dt.Rows)
                {
                    int supplyType = row["SupplyType"] == DBNull.Value ? 0 : Convert.ToInt32(row["SupplyType"]);
                    int sign = supplyType is 1 or 3 ? 1 : -1;

                    stamp += sign * IntValue(row, "StampsQty");
                    fdc += sign * IntValue(row, "FDCQty");
                    leaflet += sign * IntValue(row, "LeafletQty");
                    fdcc += sign * IntValue(row, "FDCCQty");
                    postmark += sign * IntValue(row, "PostmarkQty");
                }

                return new PhilatelicBalance(stamp, fdc, leaflet, fdcc, postmark);
            }

            DataTable fallback = _db.ExecuteQuery(@"
                SELECT StampFCQty, FDCQty, LeafletQty, PostmarkQty
                FROM dbo.StockPhilQuantity
                WHERE FileNo = @fid",
                new[] { new SqlParameter("@fid", SqlDbType.Int) { Value = fileId } });

            int fStamp = 0, fFdc = 0, fLeaflet = 0, fPostmark = 0;
            foreach (DataRow row in fallback.Rows)
            {
                fStamp += IntValue(row, "StampFCQty");
                fFdc += IntValue(row, "FDCQty");
                fLeaflet += IntValue(row, "LeafletQty");
                fPostmark += IntValue(row, "PostmarkQty");
            }

            return new PhilatelicBalance(fStamp, fFdc, fLeaflet, 0, fPostmark);
        }

        // -----------------------------------------------------------------
        // Stamp Phil Supply / Change Phil Supply
        // -----------------------------------------------------------------

        public int InsertPhilatelicSupply(
            byte addressId, int fileNo, byte supplyType, DateTime supplyDate,
            short stampsQty, short fdcQty, short leafletQty, short fdccQty, short postmarkQty, string? remark)
        {
            const string sql = @"
                INSERT INTO dbo.PhilatelicSupply
                    (Address, FileNo, SupplyType, Supply_Date, StampsQty, FDCQty, LeafletQty, FDCCQty, PostmarkQty, Remark)
                VALUES (@ad, @fn, @st, @sd, @sq, @fq, @lq, @fcq, @pm, @remark)";

            SqlParameter[] parameters =
            {
                new SqlParameter("@ad", SqlDbType.TinyInt) { Value = addressId },
                new SqlParameter("@fn", SqlDbType.Int) { Value = fileNo },
                new SqlParameter("@st", SqlDbType.TinyInt) { Value = supplyType },
                new SqlParameter("@sd", SqlDbType.Date) { Value = supplyDate.Date },
                new SqlParameter("@sq", SqlDbType.SmallInt) { Value = stampsQty },
                new SqlParameter("@fq", SqlDbType.SmallInt) { Value = fdcQty },
                new SqlParameter("@lq", SqlDbType.SmallInt) { Value = leafletQty },
                new SqlParameter("@fcq", SqlDbType.SmallInt) { Value = fdccQty },
                new SqlParameter("@pm", SqlDbType.SmallInt) { Value = postmarkQty },
                new SqlParameter("@remark", SqlDbType.NVarChar, 500) { Value = NullIfWhiteSpace(remark) }
            };

            return _db.ExecuteNonQuery(sql, parameters);
        }

        public int UpdatePhilatelicSupply(PSPhilatelicSupplyRow row)
        {
            const string sql = @"
                UPDATE dbo.PhilatelicSupply
                SET Address = @address,
                    SupplyType = @stype,
                    Supply_Date = @sdate,
                    StampsQty = @stamps,
                    FDCQty = @fdc,
                    LeafletQty = @leaflet,
                    FDCCQty = @fdcc,
                    PostmarkQty = @pm,
                    Remark = @remark
                WHERE Id = @id";

            SqlParameter[] parameters =
            {
                new SqlParameter("@id", SqlDbType.Int) { Value = row.Id },
                new SqlParameter("@address", SqlDbType.TinyInt) { Value = (byte)row.AddressId },
                new SqlParameter("@stype", SqlDbType.TinyInt) { Value = (byte)row.SupplyTypeId },
                new SqlParameter("@sdate", SqlDbType.Date) { Value = row.SupplyDate.Date },
                new SqlParameter("@stamps", SqlDbType.SmallInt) { Value = (short)row.StampsQty },
                new SqlParameter("@fdc", SqlDbType.SmallInt) { Value = (short)row.FDCQty },
                new SqlParameter("@leaflet", SqlDbType.SmallInt) { Value = (short)row.LeafletQty },
                new SqlParameter("@fdcc", SqlDbType.SmallInt) { Value = (short)row.FDCCQty },
                new SqlParameter("@pm", SqlDbType.SmallInt) { Value = (short)row.PostmarkQty },
                new SqlParameter("@remark", SqlDbType.NVarChar, 500) { Value = NullIfWhiteSpace(row.Remark) }
            };

            return _db.ExecuteNonQuery(sql, parameters);
        }

        /// <summary>Grid rows for Change Phil Supply (SupplyDB rewrite without dbo.SupplyType join).</summary>
        public List<PSPhilatelicSupplyRow> GetPhilatelicSupplyRows(int fileId)
        {
            string supplyTypeExpression = string.Format(PostalStampLegacy.SupplyTypeSql, "P.SupplyType");
            string sql = @"
                SELECT
                    F.FileNo AS [FileNumber],
                    F.FileSubject AS [FileSubject],
                    A.PhilitelicBuearuName AS [BureauName],
                    " + supplyTypeExpression + @" AS [Type],
                    P.Id,
                    P.Address,
                    P.SupplyType AS [ST_ID],
                    P.Supply_Date,
                    P.StampsQty,
                    P.FDCQty,
                    P.LeafletQty,
                    P.FDCCQty,
                    P.PostmarkQty,
                    P.Remark
                FROM dbo.PhilatelicSupply P
                LEFT JOIN dbo.FileIndex F ON P.FileNo = F.Id
                LEFT JOIN dbo.PhilitelicBuearu A ON P.Address = A.Id
                WHERE P.FileNo = @fn
                ORDER BY P.Id";

            DataTable dt = _db.ExecuteQuery(sql, new[] { new SqlParameter("@fn", SqlDbType.Int) { Value = fileId } });
            var rows = new List<PSPhilatelicSupplyRow>(dt.Rows.Count);

            foreach (DataRow row in dt.Rows)
            {
                rows.Add(new PSPHilatelicSupplyRowMapper(fileId).Map(row)); // maps to PSPhilatelicSupplyRow
            }

            return rows;
        }

        // -----------------------------------------------------------------
        // Stationery Items (AddStationeryItems)
        // -----------------------------------------------------------------

        public DataTable GetStationeryItems()
        {
            return _db.ExecuteQuery("SELECT ItemId, ItemName, Remarks FROM dbo.StationeryItems ORDER BY ItemId ASC");
        }

        public bool StationeryItemExists(int itemId)
        {
            object? count = _db.ExecuteScalar(
                "SELECT COUNT(*) FROM dbo.StationeryItems WHERE ItemId = @Id",
                new[] { new SqlParameter("@Id", SqlDbType.Int) { Value = itemId } });
            return count != null && count != DBNull.Value && Convert.ToInt32(count) > 0;
        }

        public string? GetStationeryItemName(int itemId)
        {
            object? value = _db.ExecuteScalar(
                "SELECT ItemName FROM dbo.StationeryItems WHERE ItemId = @Id",
                new[] { new SqlParameter("@Id", SqlDbType.Int) { Value = itemId } });
            return value == null || value == DBNull.Value ? null : Convert.ToString(value);
        }

        public bool StationeryItemNameExists(string name, int? excludeItemId = null)
        {
            object? count = _db.ExecuteScalar(@"
                SELECT COUNT(*) FROM dbo.StationeryItems
                WHERE ItemName = @name AND (@exclude IS NULL OR ItemId <> @exclude)",
                new[]
                {
                    new SqlParameter("@name", SqlDbType.NVarChar, 100) { Value = name },
                    new SqlParameter("@exclude", SqlDbType.Int) { Value = (object?)excludeItemId ?? DBNull.Value }
                });
            return count != null && count != DBNull.Value && Convert.ToInt32(count) > 0;
        }

        public int InsertStationeryItem(string name, string? remarks)
        {
            return _db.ExecuteNonQuery(
                "INSERT INTO dbo.StationeryItems (ItemName, Remarks) VALUES (@itemname, @remarks)",
                new[]
                {
                    new SqlParameter("@itemname", SqlDbType.NVarChar, 100) { Value = name },
                    new SqlParameter("@remarks", SqlDbType.NVarChar, 255) { Value = NullIfWhiteSpace(remarks) }
                });
        }

        public int UpdateStationeryItem(int itemId, string name, string? remarks)
        {
            return _db.ExecuteNonQuery(
                "UPDATE dbo.StationeryItems SET ItemName = @itemname, Remarks = @remarks WHERE ItemId = @itemid",
                new[]
                {
                    new SqlParameter("@itemname", SqlDbType.NVarChar, 100) { Value = name },
                    new SqlParameter("@remarks", SqlDbType.NVarChar, 255) { Value = NullIfWhiteSpace(remarks) },
                    new SqlParameter("@itemid", SqlDbType.Int) { Value = itemId }
                });
        }

        // -----------------------------------------------------------------
        // Stationery Issue (StationeryTransactionscs)
        // -----------------------------------------------------------------

        public DataTable GetStationeryAddresses()
        {
            return _db.ExecuteQuery(@"
                SELECT Id, (ISNULL(Name, 'No Name') + ' - ' + ISNULL(Address, 'No Address')) AS Addressdetail
                FROM dbo.PhilitelicBuearu
                ORDER BY Id");
        }

        /// <summary>Derived balance = SUM(SupplyTypeId = 3) - SUM(SupplyTypeId = 4) for the item.</summary>
        public int GetStationeryBalance(int itemId)
        {
            DataTable dt = _db.ExecuteQuery(@"
                SELECT
                    ISNULL(SUM(CASE WHEN SupplyTypeId = 3 THEN Qty ELSE 0 END), 0) AS StockIn,
                    ISNULL(SUM(CASE WHEN SupplyTypeId = 4 THEN Qty ELSE 0 END), 0) AS StockOut
                FROM dbo.StationeryTransactions
                WHERE ItemId = @itemId",
                new[] { new SqlParameter("@itemId", SqlDbType.Int) { Value = itemId } });

            if (dt.Rows.Count == 0) return 0;
            int stockIn = IntValue(dt.Rows[0], "StockIn");
            int stockOut = IntValue(dt.Rows[0], "StockOut");
            return stockIn - stockOut;
        }

        /// <summary>Grid rows for Stationery Issue (SupplyDB rewrite without dbo.SupplyType join).</summary>
        public List<PSStationeryTransactionRow> GetStationeryTransactions(int? itemId)
        {
            string supplyTypeExpression = string.Format(PostalStampLegacy.SupplyTypeSql, "S.SupplyTypeID");
            supplyTypeExpression = supplyTypeExpression.Replace("ELSE CONVERT(varchar(20), S.SupplyTypeID) END", "ELSE 'Standard' END");

            string sql = @"
                SELECT
                    S.TransId,
                    ISNULL(I.ItemName, 'N/A') AS ItemName,
                    ISNULL(A.Address, 'No Address') AS Address,
                    S.TransDate,
                    S.ItemId AS ItemID,
                    ISNULL(S.Qty, 0) AS Qty,
                    S.AddressId AS AddressID,
                    S.SupplyTypeID AS STID,
                    " + supplyTypeExpression + @" AS SupplyType,
                    ISNULL(S.Remarks, '') AS Remarks
                FROM dbo.StationeryTransactions S
                LEFT JOIN dbo.StationeryItems I ON S.ItemId = I.ItemID
                LEFT JOIN dbo.PhilitelicBuearu A ON S.AddressId = A.Id
                WHERE (@id = 0 OR S.ItemId = @id)
                ORDER BY S.TransDate, S.TransId";

            DataTable dt = _db.ExecuteQuery(sql, new[]
            {
                new SqlParameter("@id", SqlDbType.Int) { Value = itemId ?? 0 }
            });

            var rows = new List<PSStationeryTransactionRow>(dt.Rows.Count);
            foreach (DataRow row in dt.Rows)
            {
                rows.Add(new PSStationeryTransactionRow
                {
                    TransId = Convert.ToInt32(row["TransId"]),
                    ItemId = row["ItemID"] == DBNull.Value ? 0 : Convert.ToInt32(row["ItemID"]),
                    ItemName = Convert.ToString(row["ItemName"]) ?? string.Empty,
                    AddressId = row["AddressID"] == DBNull.Value ? 0 : Convert.ToInt32(row["AddressID"]),
                    Address = Convert.ToString(row["Address"]) ?? string.Empty,
                    TransDate = row["TransDate"] == DBNull.Value ? null : Convert.ToDateTime(row["TransDate"]),
                    Qty = IntValue(row, "Qty"),
                    SupplyTypeId = row["STID"] == DBNull.Value ? 0 : Convert.ToInt32(row["STID"]),
                    SupplyType = Convert.ToString(row["SupplyType"]) ?? string.Empty,
                    Remarks = Convert.ToString(row["Remarks"]) ?? string.Empty
                });
            }

            return rows;
        }

        public int InsertStationeryTransaction(
            int itemId, DateTime transDate, int addressId, byte supplyTypeId, int qty, string? remarks)
        {
            const string sql = @"
                INSERT INTO dbo.StationeryTransactions (ItemId, TransDate, AddressId, SupplyTypeId, Qty, Remarks)
                VALUES (@itemId, @dt, @ad, @stid, @qty, @remark)";

            SqlParameter[] parameters =
            {
                new SqlParameter("@itemId", SqlDbType.Int) { Value = itemId },
                new SqlParameter("@dt", SqlDbType.DateTime) { Value = transDate.Date },
                new SqlParameter("@ad", SqlDbType.Int) { Value = addressId },
                new SqlParameter("@stid", SqlDbType.TinyInt) { Value = supplyTypeId },
                new SqlParameter("@qty", SqlDbType.Int) { Value = qty },
                new SqlParameter("@remark", SqlDbType.NVarChar, 255) { Value = NullIfWhiteSpace(remarks) }
            };

            return _db.ExecuteNonQuery(sql, parameters);
        }

        public int UpdateStationeryTransaction(
            int transId, int itemId, DateTime transDate, int addressId, byte supplyTypeId, int qty, string? remarks)
        {
            const string sql = @"
                UPDATE dbo.StationeryTransactions
                SET ItemId = @itid, TransDate = @sd, AddressId = @aid,
                    SupplyTypeId = @sid, Qty = @q, Remarks = @remark
                WHERE TransId = @tid";

            SqlParameter[] parameters =
            {
                new SqlParameter("@itid", SqlDbType.Int) { Value = itemId },
                new SqlParameter("@sd", SqlDbType.DateTime) { Value = transDate.Date },
                new SqlParameter("@aid", SqlDbType.Int) { Value = addressId },
                new SqlParameter("@sid", SqlDbType.TinyInt) { Value = supplyTypeId },
                new SqlParameter("@q", SqlDbType.Int) { Value = qty },
                new SqlParameter("@remark", SqlDbType.NVarChar, 255) { Value = NullIfWhiteSpace(remarks) },
                new SqlParameter("@tid", SqlDbType.Int) { Value = transId }
            };

            return _db.ExecuteNonQuery(sql, parameters);
        }

        // -----------------------------------------------------------------
        // Helpers
        // -----------------------------------------------------------------

        private static int IntValue(DataRow row, string column)
        {
            object value = row[column];
            return value == null || value == DBNull.Value ? 0 : Convert.ToInt32(value);
        }

        private static short ShortValue(DataRow row, string column)
        {
            object value = row[column];
            return value == null || value == DBNull.Value ? (short)0 : Convert.ToInt16(value);
        }

        private static object NullIfWhiteSpace(string? value) =>
            string.IsNullOrWhiteSpace(value) ? DBNull.Value : value;

        /// <summary>Maps a grid row of GetPhilatelicSupplyRows into the row model.</summary>
        private sealed class PSPHilatelicSupplyRowMapper
        {
            private readonly int _fileId;

            public PSPHilatelicSupplyRowMapper(int fileId)
            {
                _fileId = fileId;
            }

            public PSPhilatelicSupplyRow Map(DataRow row)
            {
                return new PSPhilatelicSupplyRow
                {
                    Id = Convert.ToInt32(row["Id"]),
                    FileId = _fileId,
                    FileNumber = row["FileNumber"] == DBNull.Value ? string.Empty : Convert.ToString(row["FileNumber"]) ?? string.Empty,
                    FileSubject = row["FileSubject"] == DBNull.Value ? string.Empty : Convert.ToString(row["FileSubject"]) ?? string.Empty,
                    BureauName = row["BureauName"] == DBNull.Value ? string.Empty : Convert.ToString(row["BureauName"]) ?? string.Empty,
                    AddressId = row["Address"] == DBNull.Value ? 0 : Convert.ToInt32(row["Address"]),
                    SupplyTypeId = row["ST_ID"] == DBNull.Value ? 0 : Convert.ToInt32(row["ST_ID"]),
                    SupplyTypeName = Convert.ToString(row["Type"]) ?? string.Empty,
                    SupplyDate = row["Supply_Date"] == DBNull.Value ? DateTime.Today : Convert.ToDateTime(row["Supply_Date"]),
                    StampsQty = ShortValue(row, "StampsQty"),
                    FDCQty = ShortValue(row, "FDCQty"),
                    LeafletQty = ShortValue(row, "LeafletQty"),
                    FDCCQty = ShortValue(row, "FDCCQty"),
                    PostmarkQty = ShortValue(row, "PostmarkQty"),
                    Remark = row["Remark"] == DBNull.Value ? null : Convert.ToString(row["Remark"])
                };
            }
        }
    }
}
