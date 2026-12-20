using SupplyBranchWeb.Helpers;
using SupplyBranchWeb.Models;
using System;
using System.Collections.Generic;
using System.Data;
using Microsoft.Data.SqlClient;
using System.Text;
namespace SupplyBranchWeb.DataAccess
{
    public class ReportDAL
    {
        private DBHelper db = new DBHelper();


        public DataTable GetDenominations(int? categoryID)
        {
            string query = @"
                        SELECT
                            ST.DenominationID,
        CASE WHEN ISNULL(D.Denomination, 0) = 0 THEN '' ELSE 'Rs. ' + FORMAT(D.Denomination, '0') + '/-' END AS DisplayDenomination                           
                            
                        FROM StockMaster ST
                        INNER JOIN Denomination D
                            ON ST.DenominationID = D.DenominationID
                        WHERE (@CategoryID IS NULL OR ST.CategoryID = @CategoryID)
                        ORDER BY D.Denomination";

            SqlParameter[] parameters =
            {
        new SqlParameter("@CategoryID", (object?)categoryID ?? DBNull.Value)
    };

            return db.ExecuteQuery(query, parameters);
        }
        public DataTable GetCategories()
        {
            string query = @"
        SELECT
            0 AS CategoryID,
            'All Categories' AS Name,
            0 AS SortOrder

        UNION ALL

        SELECT
            CategoryID,
            Name,
            1 AS SortOrder
        FROM StampCategory

        ORDER BY SortOrder, Name";

            return db.GetDataTable(query);
        }

        //        public DataTable GetSupplyRegister(ReportFilter filter)
        //        {
        //            StringBuilder query = new StringBuilder();

        //            query.Append(@"
        //SELECT *
        //FROM vw_ReportSupply
        //WHERE 1=1");

        //            List<SqlParameter> parameters = new List<SqlParameter>();

        //            //--------------------------------------------------
        //            // Indent
        //            //--------------------------------------------------

        //            if (filter.IndentID.HasValue)
        //            {
        //                query.Append(" AND IndentID=@IndentID");

        //                parameters.Add(
        //                    new SqlParameter("@IndentID", filter.IndentID.Value));
        //            }

        //            //--------------------------------------------------
        //            // Supply
        //            //--------------------------------------------------

        //            if (filter.SupplyID.HasValue)
        //            {
        //                query.Append(" AND SupplyID=@SupplyID");

        //                parameters.Add(
        //                    new SqlParameter("@SupplyID", filter.SupplyID.Value));
        //            }

        //            //--------------------------------------------------
        //            // Office
        //            //--------------------------------------------------

        //            if (filter.OfficeID.HasValue)
        //            {
        //                query.Append(" AND OfficeID=@OfficeID");

        //                parameters.Add(
        //                    new SqlParameter("@OfficeID", filter.OfficeID.Value));
        //            }

        //            //--------------------------------------------------
        //            // Category
        //            //--------------------------------------------------

        //            if (filter.CategoryID.HasValue)
        //            {
        //                query.Append(" AND CategoryID=@CategoryID");

        //                parameters.Add(
        //                    new SqlParameter("@CategoryID", filter.CategoryID.Value));
        //            }

        //            //--------------------------------------------------
        //            // Supply Type
        //            //--------------------------------------------------

        //            if (filter.SupplyType.HasValue)
        //            {
        //                query.Append(" AND SupplyType=@SupplyType");

        //                parameters.Add(
        //                    new SqlParameter("@SupplyType", filter.SupplyType.Value));
        //            }

        //            //--------------------------------------------------
        //            // Status
        //            //--------------------------------------------------
        //            //============================
        //            // Supply Register
        //            //============================

        //            if (filter.SupplyRegisterOnly)
        //            {
        //                query.Append(" AND StatusID IN (2,3)");
        //            }


        //            else if (filter.StatusID.HasValue)
        //            {
        //                query.Append(" AND StatusID=@StatusID");

        //                parameters.Add(
        //                    new SqlParameter("@StatusID", filter.StatusID.Value));
        //            }

        //            //--------------------------------------------------
        //            // Financial Year
        //            //--------------------------------------------------

        //            if (!string.IsNullOrWhiteSpace(filter.FinancialYear))
        //            {
        //                query.Append(" AND FinancialYear=@FinancialYear");

        //                parameters.Add(
        //                    new SqlParameter("@FinancialYear", filter.FinancialYear));
        //            }

        //            //--------------------------------------------------
        //            // Date From
        //            //--------------------------------------------------

        //            if (filter.FromDate.HasValue)
        //            {
        //                query.Append(" AND SupplyDate>=@FromDate");

        //                parameters.Add(
        //                    new SqlParameter("@FromDate", filter.FromDate.Value.Date));
        //            }

        //            //--------------------------------------------------
        //            // Date To
        //            //--------------------------------------------------

        //            if (filter.ToDate.HasValue)
        //            {
        //                query.Append(" AND SupplyDate<=@ToDate");

        //                parameters.Add(
        //                    new SqlParameter("@ToDate", filter.ToDate.Value.Date));
        //            }

        //            //--------------------------------------------------
        //            // Sorting
        //            //--------------------------------------------------

        //            query.Append(@"
        //ORDER BY
        //    SupplyDate,
        //    SupplyNo,
        //    CategoryID,
        //    Denomination");

        //            return db.ExecuteQuery(
        //                query.ToString(),
        //                parameters.ToArray());
        //        }

        public DataTable GetIndentCurrentBalanceReport(ReportFilter filter)
        {
            StringBuilder query = new StringBuilder();

            // Direct View Selection for Current Balance Only
            query.Append("SELECT * FROM vw_IndentCurrentBalance WHERE 1=1");

            List<SqlParameter> parameters = new List<SqlParameter>();

            // 1. Indent Filtering
            //if (filter.IndentID.HasValue)
            //{
            //    query.Append(" AND IndentID = @IndentID");
            //    parameters.Add(new SqlParameter("@IndentID", filter.IndentID.Value));
            //}

            // 2. Office Filtering
            if (filter.OfficeID.HasValue)
            {
                query.Append(" AND OfficeID = @OfficeID");
                parameters.Add(new SqlParameter("@OfficeID", filter.OfficeID.Value));
            }

            if (filter.ZoneID.HasValue)
            {
                query.Append(" AND OfficeID IN (SELECT OfficeID FROM Office WHERE ZoneID = @ZoneID)");
                parameters.Add(new SqlParameter("@ZoneID", filter.ZoneID.Value));
            }

            // 3. Category Filtering
            if (filter.CategoryID.HasValue)
            {
                query.Append(" AND CategoryID = @CategoryID");
                parameters.Add(new SqlParameter("@CategoryID", filter.CategoryID.Value));
            }
            // 4. Denomination Filtering
            if (filter.DenominationID.HasValue)
            {   
                query.Append(" AND DenominationID = @DenominationID");

                parameters.Add(
                    new SqlParameter("@DenominationID", filter.DenominationID.Value));
            }
            // 5. Date Filtering (IndentDate)
            if (filter.FromDate.HasValue)
            {
                query.Append(" AND IndentDate >= @FromDate");
                parameters.Add(new SqlParameter("@FromDate", filter.FromDate.Value.Date));
            }

            if (filter.ToDate.HasValue)
            {
                DateTime nextDay = filter.ToDate.Value.Date.AddDays(1);
                query.Append(" AND IndentDate < @ToDate");
                parameters.Add(new SqlParameter("@ToDate", nextDay));
            }

            // 6. Sorting
            query.Append(" ORDER BY OfficeName, IndentDate, IndentNo, CategoryID, Denomination");

            return db.ExecuteQuery(query.ToString(), parameters.ToArray());
        }



        public DataTable GetStockTransaction(int categoryID, int denominationID, string transactionType,
            DateTime? fromDate = null, DateTime? toDate = null)
        {
            StringBuilder query = new StringBuilder();

            query.Append(@"
        SELECT 
            ST.TransactionID,
            ST.TransactionType,
            ST.BoxQty,
            ST.PacketQty,
            ST.SheetQty,
            ST.StampQty,
            ST.TransactionDate,
            ST.ReferenceType,
            ST.ReferenceID,
            ST.Remarks,
            SM.CategoryID,
            SM.DenominationID,
            SC.Name AS StampCategory,
            CASE WHEN ISNULL(D.Denomination, 0) = 0 THEN '' ELSE 'Rs. ' + FORMAT(D.Denomination, '0') + '/-' END AS Denomination,
            COALESCE(OFC.OfficeName, SROFC.OfficeName, '') AS OfficeName,
            CASE
                WHEN ST.ReferenceType = 'Supply' THEN 'Supply'
                WHEN ST.ReferenceType = 'SaleReturn' THEN 'Return'
                WHEN ST.ReferenceType = 'Stock IN' THEN 'Opening'
                WHEN ST.ReferenceType IS NULL OR ST.ReferenceType = '' THEN '-'
                ELSE ST.ReferenceType
            END AS ReferenceSource,
            CASE
                WHEN ST.ReferenceType = 'Supply' AND SUP.SupplyNo IS NOT NULL THEN SUP.SupplyNo
                WHEN ST.ReferenceType = 'SaleReturn' AND SR.ReturnNo IS NOT NULL THEN SR.ReturnNo
                WHEN ST.ReferenceType = 'Stock IN' THEN 'Opening Balance'
                ELSE ''
            END AS ReferenceNo
        FROM StockTransaction ST
        INNER JOIN StockMaster SM ON SM.StockID = ST.StockID
        INNER JOIN StampCategory SC ON SC.CategoryID = SM.CategoryID
        INNER JOIN Denomination D ON D.DenominationID = SM.DenominationID
        LEFT JOIN SupplyMaster SUP ON SUP.SupplyID = ST.ReferenceID AND ST.ReferenceType = 'Supply'
        LEFT JOIN IndentMaster IM ON IM.IndentID = SUP.IndentID
        LEFT JOIN Office OFC ON OFC.OfficeID = IM.OfficeID
        LEFT JOIN SaleReturnMaster SR ON SR.ReturnID = ST.ReferenceID AND ST.ReferenceType = 'SaleReturn'
        LEFT JOIN SupplyMaster SRSUP ON SRSUP.SupplyID = SR.SupplyID
        LEFT JOIN IndentMaster SRIM ON SRIM.IndentID = SRSUP.IndentID
        LEFT JOIN Office SROFC ON SROFC.OfficeID = SRIM.OfficeID
        WHERE 1=1 ");

            List<SqlParameter> parameters = new List<SqlParameter>();

            // 1. Category Filter
            if (categoryID > 0)
            {
                query.Append(" AND SM.CategoryID = @CategoryID");
                parameters.Add(new SqlParameter("@CategoryID", SqlDbType.Int) { Value = categoryID });
            }

            // 2. Denomination Filter
            if (denominationID > 0)
            {
                query.Append(" AND SM.DenominationID = @DenominationID");
                parameters.Add(new SqlParameter("@DenominationID", SqlDbType.Int) { Value = denominationID });
            }

            // 3. Transaction Type Filter
            if (!string.IsNullOrEmpty(transactionType) && transactionType != "All")
            {
                query.Append(" AND ST.TransactionType = @TransactionType");
                parameters.Add(new SqlParameter("@TransactionType", SqlDbType.VarChar) { Value = transactionType });
            }

            // 4. Date Filter
            if (fromDate.HasValue)
            {
                query.Append(" AND ST.TransactionDate >= @FromDate");
                parameters.Add(new SqlParameter("@FromDate", SqlDbType.DateTime) { Value = fromDate.Value.Date });
            }

            if (toDate.HasValue)
            {
                query.Append(" AND ST.TransactionDate < @ToDate");
                parameters.Add(new SqlParameter("@ToDate", SqlDbType.DateTime) { Value = toDate.Value.Date.AddDays(1) });
            }

            // 5. Sorting
            query.Append(" ORDER BY ST.TransactionDate DESC, ST.TransactionID DESC");

            return db.ExecuteQuery(query.ToString(), parameters.ToArray());
        }

        public DataTable GetCurrentStockReport(int categoryID, int denominationID)
        {
            StringBuilder query = new StringBuilder();

            // Base query from View + unit conversion (used for packing break-up
            // and for the "Total Stamps" / stock value columns of the report)
            query.Append(@"
SELECT
    v.StockID,
    v.CategoryID,
    LTRIM(RTRIM(REPLACE(REPLACE(v.CategoryName, CHAR(13), ''), CHAR(10), ''))) AS CategoryName,
    v.DenominationID,
    v.DenominationValue,
    v.BalanceBoxQty,
    v.BalancePacketQty,
    v.BalanceSheetQty,
    v.BalanceStampQty,
    CASE WHEN u.ConversionID IS NULL THEN NULL ELSE u.PacketsPerBox END AS PacketsPerBox,
    CASE WHEN u.ConversionID IS NULL THEN NULL ELSE u.SheetsPerPacket END AS SheetsPerPacket,
    CASE WHEN u.ConversionID IS NULL THEN NULL ELSE u.PiecesPerSheet END AS PiecesPerSheet,
    CASE WHEN u.ConversionID IS NULL THEN NULL
         ELSE CAST(v.BalanceBoxQty AS bigint) * u.PacketsPerBox * u.SheetsPerPacket * u.PiecesPerSheet
            + CAST(v.BalancePacketQty AS bigint) * u.SheetsPerPacket * u.PiecesPerSheet
            + CAST(v.BalanceSheetQty AS bigint) * u.PiecesPerSheet
            + v.BalanceStampQty
    END AS TotalStamps,
    v.ModifiedDate
FROM vw_CurrentStockPosition v
LEFT JOIN UnitConversionMaster u
       ON u.CategoryID = v.CategoryID
      AND u.DenominationID = v.DenominationID
WHERE 1=1");

            List<SqlParameter> parameters = new List<SqlParameter>();

            // 1. Category ID Check
            if (categoryID > 0)
            {
                query.Append(" AND v.CategoryID = @CategoryID");
                parameters.Add(new SqlParameter("@CategoryID", SqlDbType.Int) { Value = categoryID });
            }

            // 2. Denomination ID Check
            if (denominationID > 0)
            {
                query.Append(" AND v.DenominationID = @DenominationID");
                parameters.Add(new SqlParameter("@DenominationID", SqlDbType.Int) { Value = denominationID });
            }

            // 3. Sorting
            query.Append(" ORDER BY v.CategoryName, v.DenominationValue");

            return db.ExecuteQuery(query.ToString(), parameters.ToArray());
        }

        public DataTable GetSupplyRegister(ReportFilter filter)
        {
            StringBuilder query = new StringBuilder();

            //--------------------------------------------------
            // Select View (Spaces Added correctly)
            //--------------------------------------------------
            if (filter.CurrentBalanceOnly)
            {
                query.Append("SELECT * FROM vw_IndentCurrentBalance WHERE 1=1");
            }
            else
            {
                query.Append("SELECT * FROM vw_ReportSupply WHERE 1=1");
            }

            List<SqlParameter> parameters = new List<SqlParameter>();

            //--------------------------------------------------
            // Indent
            //--------------------------------------------------
            if (filter.IndentID.HasValue)
            {
                query.Append(" AND IndentID = @IndentID");
                parameters.Add(new SqlParameter("@IndentID", filter.IndentID.Value));
            }

            //--------------------------------------------------
            // Office
            //--------------------------------------------------
            if (filter.OfficeID.HasValue)
            {
                query.Append(" AND OfficeID = @OfficeID");
                parameters.Add(new SqlParameter("@OfficeID", filter.OfficeID.Value));
            }

            if (filter.ZoneID.HasValue)
            {
                query.Append(" AND OfficeID IN (SELECT OfficeID FROM Office WHERE ZoneID = @ZoneID)");
                parameters.Add(new SqlParameter("@ZoneID", filter.ZoneID.Value));
            }

            //--------------------------------------------------
            // Category
            //--------------------------------------------------
            if (filter.CategoryID.HasValue)
            {
                query.Append(" AND CategoryID = @CategoryID");
                parameters.Add(new SqlParameter("@CategoryID", filter.CategoryID.Value));
            }
            if (filter.DenominationID.HasValue)
            {
                query.Append(" AND DenominationID = @DenominationID");

                parameters.Add(
                    new SqlParameter("@DenominationID", filter.DenominationID.Value));
            }

            //--------------------------------------------------
            // CURRENT BALANCE REPORT
            //--------------------------------------------------
            if (filter.CurrentBalanceOnly)
            {
                // Current Balance report mein sirf indent-level filtering use hogi.
                if (filter.FromDate.HasValue)
                {
                    query.Append(" AND IndentDate >= @FromDate");
                    parameters.Add(new SqlParameter("@FromDate", filter.FromDate.Value.Date));
                }

                if (filter.ToDate.HasValue)
                {
                    DateTime nextDay = filter.ToDate.Value.Date.AddDays(1);
                    query.Append(" AND IndentDate < @ToDate");
                    parameters.Add(new SqlParameter("@ToDate", nextDay));
                }

                // Space added before ORDER BY
                query.Append(" ORDER BY OfficeName, IndentDate, IndentNo, CategoryID, Denomination");

                return db.ExecuteQuery(query.ToString(), parameters.ToArray());
            }

            //--------------------------------------------------
            // NORMAL SUPPLY REGISTER
            //--------------------------------------------------

            // Supply
            if (filter.SupplyID.HasValue)
            {
                query.Append(" AND SupplyID = @SupplyID");
                parameters.Add(new SqlParameter("@SupplyID", filter.SupplyID.Value));
            }

            // Supply Type
            if (filter.SupplyType.HasValue)
            {
                query.Append(" AND SupplyType = @SupplyType");
                parameters.Add(new SqlParameter("@SupplyType", filter.SupplyType.Value));
            }

            // Status
            if (filter.SupplyRegisterOnly)
            {
                query.Append(" AND StatusID IN (2,3)");
            }
            else if (filter.StatusID.HasValue)
            {
                query.Append(" AND StatusID = @StatusID");
                parameters.Add(new SqlParameter("@StatusID", filter.StatusID.Value));
            }

            // Financial Year
            if (!string.IsNullOrWhiteSpace(filter.FinancialYear))
            {
                query.Append(" AND FinancialYear = @FinancialYear");
                parameters.Add(new SqlParameter("@FinancialYear", filter.FinancialYear));
            }

            // Supply Date From
            if (filter.FromDate.HasValue)
            {
                query.Append(" AND SupplyDate >= @FromDate");
                parameters.Add(new SqlParameter("@FromDate", filter.FromDate.Value.Date));
            }

            // Supply Date To
            if (filter.ToDate.HasValue)
            {
                DateTime nextDay = filter.ToDate.Value.Date.AddDays(1);
                query.Append(" AND SupplyDate < @ToDate");
                parameters.Add(new SqlParameter("@ToDate", nextDay));
            }

            // Sorting (Space added before ORDER BY)
            query.Append(" ORDER BY SupplyDate, SupplyNo, CategoryID, Denomination");

            return db.ExecuteQuery(query.ToString(), parameters.ToArray());
        }

        public DataTable GetIndentRegister(ReportFilter filter)
        {
            StringBuilder query = new StringBuilder();

            query.Append(@"
SELECT *
FROM vw_ReportIndent
WHERE 1=1");

            List<SqlParameter> parameters = new List<SqlParameter>();

            //--------------------------------------------------
            // Indent
            //--------------------------------------------------

            if (filter.IndentID.HasValue)
            {
                query.Append(" AND IndentID=@IndentID");

                parameters.Add(
                    new SqlParameter("@IndentID", filter.IndentID.Value));
            }

            //--------------------------------------------------
            // Office
            //--------------------------------------------------

            if (filter.OfficeID.HasValue)
            {
                query.Append(" AND OfficeID=@OfficeID");

                parameters.Add(
                    new SqlParameter("@OfficeID", filter.OfficeID.Value));
            }

            if (filter.ZoneID.HasValue)
            {
                query.Append(" AND OfficeID IN (SELECT OfficeID FROM Office WHERE ZoneID=@ZoneID)");

                parameters.Add(
                    new SqlParameter("@ZoneID", filter.ZoneID.Value));
            }

            //--------------------------------------------------
            // Category
            //--------------------------------------------------

            if (filter.CategoryID.HasValue)
            {
                query.Append(" AND CategoryID=@CategoryID");

                parameters.Add(
                    new SqlParameter("@CategoryID", filter.CategoryID.Value));
            }

            //--------------------------------------------------
            // Denomination
            //--------------------------------------------------

            if (filter.DenominationID.HasValue)
            {
                query.Append(" AND DenominationID=@DenominationID");

                parameters.Add(
                    new SqlParameter("@DenominationID", filter.DenominationID.Value));
            }

            //--------------------------------------------------
            // Status
            //--------------------------------------------------

            if (filter.StatusID.HasValue)
            {
                query.Append(" AND StatusID=@StatusID");

                parameters.Add(
                    new SqlParameter("@StatusID", filter.StatusID.Value));
            }

            //--------------------------------------------------
            // Financial Year
            //--------------------------------------------------

            if (!string.IsNullOrWhiteSpace(filter.FinancialYear))
            {
                query.Append(" AND FinancialYear=@FinancialYear");

                parameters.Add(
                    new SqlParameter("@FinancialYear", filter.FinancialYear));
            }

            //--------------------------------------------------
            // Date From
            //--------------------------------------------------

            if (filter.FromDate.HasValue)
            {
                query.Append(" AND IndentDate>=@FromDate");

                parameters.Add(
                    new SqlParameter("@FromDate", filter.FromDate.Value.Date));
            }

            //--------------------------------------------------
            // Date To
            //--------------------------------------------------

            if (filter.ToDate.HasValue)
            {
                query.Append(" AND IndentDate<=@ToDate");

                parameters.Add(
                    new SqlParameter("@ToDate", filter.ToDate.Value.Date));
            }

            //--------------------------------------------------
            // Sorting
            //--------------------------------------------------

            query.Append(@" ORDER BY 
    IndentDate,
    IndentNo,
    CategoryID,
    Denomination");

            return db.ExecuteQuery(
                query.ToString(),
                parameters.ToArray());
        }

        // 2. GetOfficeList Method
        public DataTable GetOfficeList()
        {
            // 1. SQL Query (OfficeTable ki jagah apne database ke table ka asli naam likhein)
            string query = "SELECT OfficeID, OfficeName FROM Office";

            // 2. DBHelper ke zariye query chala kar DataTable hasil karein
            DataTable dt = db.GetDataTable(query);

            // 3. Result return kar dein
            return dt;
        }

        public DataTable GetSupplyMasterByDate(DateTime fromDate, DateTime toDate)
        {
            string query = @"
        SELECT
            SM.SupplyID,
            SM.SupplyNo,
            SM.SupplyDate,
            ISNULL(O.OfficeName, '') AS OfficeName,

            CASE SM.StatusID
                WHEN 1 THEN 'Draft'
                WHEN 2 THEN 'Approved'
                WHEN 3 THEN 'Issued'
                ELSE 'Unknown'
            END AS StatusName,

            SM.Remarks,
            SM.InvoiceNo,
            SM.DispatchMode,
            SM.PackingType,
            SM.PackingQty
        FROM SupplyMaster SM
        LEFT JOIN IndentMaster IM ON SM.IndentID = IM.IndentID
        LEFT JOIN Office O ON IM.OfficeID = O.OfficeID
        WHERE SM.SupplyDate >= @FromDate
          AND SM.SupplyDate < @ToDate
          AND SM.StatusID IN (2, 3) -- Only Approved and Issued
        ORDER BY SM.SupplyNo DESC";

            SqlParameter[] parameters =
            {
        new SqlParameter("@FromDate", fromDate.Date),
        new SqlParameter("@ToDate", toDate.Date.AddDays(1))
    };

            return db.ExecuteQuery(query, parameters);
        }

        /// <summary>
        /// Sale return register lines (one row per returned detail), used for the
        /// "Sale Return Register" RDLC-style report in the web Reports page.
        /// </summary>
        public DataTable GetSaleReturnRegister(ReportFilter filter)
        {
            StringBuilder query = new StringBuilder();
            query.Append(@"
        SELECT
            M.ReturnID,
            M.ReturnNo,
            M.ReturnDate,
            M.FinancialYear,
            CASE WHEN M.StatusID = 3 THEN 'Posted' ELSE 'Draft' END AS StatusName,
            M.StatusID,
            SM.SupplyNo,
            O.OfficeID,
            ISNULL(O.OfficeName, '') AS OfficeName,
            D.CategoryID,
            SC.Name AS CategoryName,
            D.DenominationID,
            DN.Denomination,
            D.ReturnSheets,
            D.ReturnPieces AS ReturnLoosePieces,
            D.TotalPieces AS ReturnTotalPieces,
            ISNULL(D.Remarks, '') AS Remarks
        FROM SaleReturnMaster M
        INNER JOIN SaleReturnDetail D ON D.ReturnID = M.ReturnID
        INNER JOIN SupplyMaster SM ON SM.SupplyID = M.SupplyID
        INNER JOIN IndentMaster IM ON IM.IndentID = SM.IndentID
        INNER JOIN Office O ON O.OfficeID = IM.OfficeID
        INNER JOIN StampCategory SC ON SC.CategoryID = D.CategoryID
        INNER JOIN Denomination DN ON DN.DenominationID = D.DenominationID
        WHERE 1=1");

            List<SqlParameter> parameters = new List<SqlParameter>();

            if (filter.OfficeID.HasValue)
            {
                query.Append(" AND O.OfficeID = @OfficeID");
                parameters.Add(new SqlParameter("@OfficeID", filter.OfficeID.Value));
            }

            if (filter.ZoneID.HasValue)
            {
                query.Append(" AND O.OfficeID IN (SELECT OfficeID FROM Office WHERE ZoneID = @ZoneID)");
                parameters.Add(new SqlParameter("@ZoneID", filter.ZoneID.Value));
            }

            if (filter.CategoryID.HasValue)
            {
                query.Append(" AND D.CategoryID = @CategoryID");
                parameters.Add(new SqlParameter("@CategoryID", filter.CategoryID.Value));
            }

            if (filter.DenominationID.HasValue)
            {
                query.Append(" AND D.DenominationID = @DenominationID");
                parameters.Add(new SqlParameter("@DenominationID", filter.DenominationID.Value));
            }

            if (filter.StatusID.HasValue)
            {
                query.Append(" AND M.StatusID = @StatusID");
                parameters.Add(new SqlParameter("@StatusID", filter.StatusID.Value));
            }

            if (!string.IsNullOrWhiteSpace(filter.FinancialYear))
            {
                query.Append(" AND M.FinancialYear = @FinancialYear");
                parameters.Add(new SqlParameter("@FinancialYear", filter.FinancialYear));
            }

            if (filter.FromDate.HasValue)
            {
                query.Append(" AND M.ReturnDate >= @FromDate");
                parameters.Add(new SqlParameter("@FromDate", filter.FromDate.Value.Date));
            }

            if (filter.ToDate.HasValue)
            {
                DateTime nextDay = filter.ToDate.Value.Date.AddDays(1);
                query.Append(" AND M.ReturnDate < @ToDate");
                parameters.Add(new SqlParameter("@ToDate", nextDay));
            }

            query.Append(" ORDER BY M.ReturnDate, M.ReturnNo, SC.Name, DN.Denomination");

            return db.ExecuteQuery(query.ToString(), parameters.ToArray());
        }
    }
}
