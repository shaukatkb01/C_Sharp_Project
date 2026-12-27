using Microsoft.Data.SqlClient;
using SupplyBranchWeb.Helpers;
using SupplyBranchWeb.Models;
using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SupplyBranchWeb.DataAccess
{
    /// <summary>
    /// PS Branch > Issue Printing Work data access — converted from the WinForms forms:
    /// DistributionList.cs (Add Supply Distribution), IssuePrinting.cs (9 report buttons),
    /// IssueMaillist.cs (Issue Mail List), SingleMaillist.cs (Single Mail List) and
    /// WNS02.cs (WNS02 Form). Uses the existing SupplyDB database via DBHelper.
    /// </summary>
    public sealed class PSIssueDAL
    {
        private readonly DBHelper _db;

        public PSIssueDAL(DBHelper db)
        {
            _db = db;
        }

        // -----------------------------------------------------------------
        // Distribution List (DistributionList.cs)
        // -----------------------------------------------------------------

        /// <summary>DistributionList.FillFileDropdown() — verbatim SQL (F.Status = 1 is the legacy "Issued" literal).</summary>
        public DataTable GetDistributionFiles()
        {
            return _db.ExecuteQuery(@"
                SELECT F.Id, F.FileNo, C.IssueNo,
                       CONCAT(F.FileNo, ' - ', ISNULL(C.IssueNo, ''), ' - ', ISNULL(F.FileSubject, '')) AS Filedetail
                FROM dbo.FileIndex F
                INNER JOIN dbo.CommStamp C ON F.Id = C.FileNo
                WHERE F.FileType IN (1,2,3,4) AND F.Status = 1
                  AND NOT EXISTS (SELECT 1 FROM dbo.PhilatelicSupply P WHERE P.FileNo = F.Id)
                  AND NOT EXISTS (SELECT 1 FROM dbo.InvoiceRegister I WHERE I.FileNo = F.Id)
                  AND EXISTS (SELECT 1 FROM dbo.StockPrice PR WHERE PR.FileNo = F.Id)
                ORDER BY C.IssueId DESC");
        }

        /// <summary>Same filter as FillFileDropdown(): returns true when the file is currently an allowed distribution file.</summary>
        public bool IsDistributionFile(int fileId)
        {
            object? count = _db.ExecuteScalar(@"
                SELECT COUNT(*)
                FROM dbo.FileIndex F
                INNER JOIN dbo.CommStamp C ON F.Id = C.FileNo
                WHERE F.Id = @Id
                  AND F.FileType IN (1,2,3,4) AND F.Status = 1
                  AND NOT EXISTS (SELECT 1 FROM dbo.PhilatelicSupply P WHERE P.FileNo = F.Id)
                  AND NOT EXISTS (SELECT 1 FROM dbo.InvoiceRegister I WHERE I.FileNo = F.Id)
                  AND EXISTS (SELECT 1 FROM dbo.StockPrice PR WHERE PR.FileNo = F.Id)",
                new[] { new SqlParameter("@Id", SqlDbType.Int) { Value = fileId } });
            return count != null && count != DBNull.Value && Convert.ToInt32(count) > 0;
        }

        /// <summary>LoadAllDropdowns(): SELECT Id, PhilitelicBuearuName FROM PhilitelicBuearu (ordered by Id for deterministic index preselection).</summary>
        public DataTable GetBureauLookup()
        {
            return _db.ExecuteQuery("SELECT Id, PhilitelicBuearuName FROM dbo.PhilitelicBuearu ORDER BY Id ASC");
        }

        /// <summary>LoadAllDropdowns(): SELECT ID, DispatchType FROM DispatchType (ordered by ID).</summary>
        public DataTable GetDispatchTypes()
        {
            return _db.ExecuteQuery("SELECT ID, DispatchType FROM dbo.DispatchType ORDER BY ID ASC");
        }

        /// <summary>DistributionList file selection: StockPrice + StockPhilQuantity for the selected file.</summary>
        public PSDistributionFileDetails GetDistributionFileDetails(int fileId)
        {
            DataTable price = _db.ExecuteQuery(
                "SELECT FDCPrice, LeafletPrice, PostmarkPrice FROM dbo.StockPrice WHERE FileNo = @No",
                new[] { new SqlParameter("@No", SqlDbType.Int) { Value = fileId } });

            decimal fdc = 0m, leaflet = 0m, postmark = 0m;
            bool priceFound = price.Rows.Count > 0;
            if (priceFound)
            {
                DataRow r = price.Rows[0];
                fdc = DecimalValue(r, "FDCPrice");
                leaflet = DecimalValue(r, "LeafletPrice");
                postmark = DecimalValue(r, "PostmarkPrice");
            }

            DataTable qty = _db.ExecuteQuery(
                "SELECT StampFCQty, FDCQty, LeafletQty, PostMarkQty FROM dbo.StockPhilQuantity WHERE FileNo = @No",
                new[] { new SqlParameter("@No", SqlDbType.Int) { Value = fileId } });

            bool quantityFound = qty.Rows.Count > 0;
            int stampFc = 0, fdcQty = 0, leafletQty = 0, postmarkQty = 0;
            if (quantityFound)
            {
                DataRow r = qty.Rows[0];
                // Legacy quirk: StampFCQty (the "FDC cancelled" column) is used as the Stamp opening quantity.
                stampFc = IntValue(r, "StampFCQty");
                fdcQty = IntValue(r, "FDCQty");
                leafletQty = IntValue(r, "LeafletQty");
                postmarkQty = IntValue(r, "PostMarkQty");
            }

            return new PSDistributionFileDetails(
                priceFound, fdc, leaflet, postmark, quantityFound, stampFc, fdcQty, leafletQty, postmarkQty);
        }

        /// <summary>
        /// DistributionList.button1_Click transactional save:
        ///   TRUNCATE IssueMaleList;
        ///   rows 1..20: InvoiceRegister (amount &gt; 0) + PendingInvoice, IssueMaleList (all except row 2);
        ///   rows 1..26: PhilatelicSupply (InvoiceNo FK only rows 1..19 that got an invoice).
        /// Invoice numbers are generated inside the same transaction (Ps.NNN/yyyy, UPDLOCK, HOLDLOCK).
        /// </summary>
        public PSDistributionSaveResult SaveDistribution(int fileId, IReadOnlyList<PSDistributionSaveRow> rows)
        {
            int invoicesCreated = 0;
            int mailListRows = 0;
            int supplyRows = 0;

            _db.ExecuteTransaction((con, tran) =>
            {
                using (SqlCommand truncate = new SqlCommand("TRUNCATE TABLE dbo.IssueMaleList", con, tran))
                {
                    truncate.ExecuteNonQuery();
                }

                DateTime now = DateTime.Now.Date;
                var invoiceIdMap = new Dictionary<int, int>();

                // Loop 1: rows 1..20 (invoices, PendingInvoice, IssueMaleList)
                foreach (PSDistributionSaveRow row in rows.Where(r => r.RowNo >= 1 && r.RowNo <= 20).OrderBy(r => r.RowNo))
                {
                    if (row.BureauId <= 0) continue;

                    if (row.Amount > 0m)
                    {
                        string invoiceNo = GetNextInvoiceNo(con, tran);
                        int invoiceId;

                        using (SqlCommand cmd = new SqlCommand(@"
                            INSERT INTO dbo.InvoiceRegister
                                (FileNo, InvoiceNo, SupplyType, PhiliticBureauName, IssueDate, Totalamount)
                            VALUES (@file, @inv, 2, @phil, @date, @amount);
                            SELECT CAST(SCOPE_IDENTITY() AS int);", con, tran))
                        {
                            cmd.Parameters.Add("@file", SqlDbType.Int).Value = fileId;
                            cmd.Parameters.Add("@inv", SqlDbType.NVarChar, 100).Value = invoiceNo;
                            cmd.Parameters.Add("@phil", SqlDbType.TinyInt).Value = Convert.ToByte(row.BureauId);
                            cmd.Parameters.Add("@date", SqlDbType.Date).Value = now;
                            SqlParameter amount = cmd.Parameters.Add("@amount", SqlDbType.Decimal);
                            amount.Precision = 18;
                            amount.Scale = 2;
                            amount.Value = decimal.Round(row.Amount, 2, MidpointRounding.AwayFromZero);

                            object? scalar = cmd.ExecuteScalar();
                            invoiceId = scalar == null || scalar == DBNull.Value ? 0 : Convert.ToInt32(scalar);
                        }

                        if (invoiceId <= 0)
                            throw new InvalidOperationException("InvoiceRegister insert did not return an identity.");

                        invoiceIdMap[row.RowNo] = invoiceId;
                        invoicesCreated++;

                        using (SqlCommand cmd = new SqlCommand(
                            "INSERT INTO dbo.PendingInvoice (InvoiceRegisterId) VALUES (@id)", con, tran))
                        {
                            cmd.Parameters.Add("@id", SqlDbType.Int).Value = invoiceId;
                            cmd.ExecuteNonQuery();
                        }
                    }

                    if (row.RowNo != 2)
                    {
                        if (!row.DispatchTypeId.HasValue)
                            throw new InvalidOperationException($"Dispatch Type is required for row {row.RowNo}.");

                        using SqlCommand cmd = new SqlCommand(@"
                            INSERT INTO dbo.IssueMaleList (MaleListFileId, Address, DispatchType)
                            VALUES (@mf, @ad, @dt)", con, tran);
                        cmd.Parameters.Add("@mf", SqlDbType.Int).Value = fileId;
                        cmd.Parameters.Add("@ad", SqlDbType.TinyInt).Value = Convert.ToByte(row.BureauId);
                        cmd.Parameters.Add("@dt", SqlDbType.TinyInt).Value = Convert.ToByte(row.DispatchTypeId.Value);
                        cmd.ExecuteNonQuery();
                        mailListRows++;
                    }
                }

                // Loop 2: rows 1..26 (PhilatelicSupply)
                foreach (PSDistributionSaveRow row in rows.Where(r => r.RowNo >= 1 && r.RowNo <= 26).OrderBy(r => r.RowNo))
                {
                    if (row.BureauId <= 0) continue;

                    using SqlCommand cmd = new SqlCommand(@"
                        INSERT INTO dbo.PhilatelicSupply
                            (Address, FileNo, InvoiceNo, SupplyType, Supply_Date, StampsQty, FDCQty, LeafletQty, FDCCQty, PostmarkQty)
                        VALUES (@phil, @file, @inv, @rstype, @date, @sq, @fq, @lq, @fcq, @pmq)", con, tran);
                    cmd.Parameters.Add("@phil", SqlDbType.TinyInt).Value = Convert.ToByte(row.BureauId);
                    cmd.Parameters.Add("@file", SqlDbType.Int).Value = fileId;
                    cmd.Parameters.Add("@inv", SqlDbType.Int).Value =
                        (row.RowNo <= 19 && invoiceIdMap.TryGetValue(row.RowNo, out int invId)) ? invId : (object)DBNull.Value;
                    cmd.Parameters.Add("@rstype", SqlDbType.TinyInt).Value = (byte)PSDistributionRules.SupplyType(row.RowNo);
                    cmd.Parameters.Add("@date", SqlDbType.Date).Value = now;
                    cmd.Parameters.Add("@sq", SqlDbType.SmallInt).Value = (short)row.StampsQty;
                    cmd.Parameters.Add("@fq", SqlDbType.SmallInt).Value = (short)row.FdcQty;
                    cmd.Parameters.Add("@lq", SqlDbType.SmallInt).Value = (short)row.LeafletQty;
                    cmd.Parameters.Add("@fcq", SqlDbType.SmallInt).Value = (short)row.FdccQty;
                    cmd.Parameters.Add("@pmq", SqlDbType.SmallInt).Value = (short)row.PostmarkQty;
                    cmd.ExecuteNonQuery();
                    supplyRows++;
                }
            });

            return new PSDistributionSaveResult(invoicesCreated, mailListRows, supplyRows);
        }

        /// <summary>
        /// Invoice number generator shared with PSInvoiceDAL (Ps.NNN/yyyy, max numeric sequence for the
        /// current year). Runs inside the caller's transaction with UPDLOCK, HOLDLOCK.
        /// </summary>
        private static string GetNextInvoiceNo(SqlConnection con, SqlTransaction tran)
        {
            string year = DateTime.Now.Year.ToString(CultureInfo.InvariantCulture);
            var candidates = new List<string>();

            using (SqlCommand cmd = new SqlCommand(
                "SELECT InvoiceNo FROM dbo.InvoiceRegister WITH (UPDLOCK, HOLDLOCK) WHERE InvoiceNo LIKE @Pattern",
                con, tran))
            {
                cmd.Parameters.Add("@Pattern", SqlDbType.NVarChar, 100).Value = "%/" + year;
                using SqlDataReader rd = cmd.ExecuteReader();
                while (rd.Read())
                {
                    if (!rd.IsDBNull(0))
                        candidates.Add(Convert.ToString(rd.GetValue(0), CultureInfo.InvariantCulture) ?? string.Empty);
                }
            }

            int max = 0;
            var pattern = new Regex(@"^Ps\.(\d+)/" + year + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            foreach (string candidate in candidates)
            {
                Match match = pattern.Match(candidate.Trim());
                if (match.Success
                    && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                    && number > max)
                {
                    max = number;
                }
            }

            return "Ps." + (max + 1).ToString("D3", CultureInfo.InvariantCulture) + "/" + year;
        }

        // -----------------------------------------------------------------
        // Shared lookups (Issue Printing / Mail List / Single Mail / WNS02)
        // -----------------------------------------------------------------

        /// <summary>FormLoadingData.FillIssueNumbers — value is FileIndex.Id (not CommStamp.IssueId).</summary>
        public DataTable GetIssueNumbers()
        {
            return _db.ExecuteQuery(@"
                SELECT F.Id AS FileId, C.IssueId,
                       (C.IssueNo + ' - ' + F.FileSubject) AS IssueDetail
                FROM dbo.CommStamp C
                LEFT JOIN dbo.FileIndex F ON F.Id = C.FileNo
                ORDER BY C.IssueId DESC");
        }

        /// <summary>
        /// FormLoadingData.SignatureAuthority: SELECT Id, SignatureAuthority FROM SignatureAuthority
        /// ORDER BY Id ASC. SupplyDB has duplicate rows per Id and blank-padded nchar values:
        /// DISTINCT trims the padding and collapses the duplicates for the web combo.
        /// </summary>
        public DataTable GetSignatureAuthorities()
        {
            return _db.ExecuteQuery(@"
                SELECT DISTINCT Id, LTRIM(RTRIM(SignatureAuthority)) AS SignatureAuthority
                FROM dbo.SignatureAuthority
                ORDER BY Id ASC");
        }

        /// <summary>FormLoadingData.SignatureAuthority BPS combo: SELECT BPSID, BPS FROM BPS WHERE BPSID >= 17 AND BPSID <= 22 ORDER BY BPSID ASC.</summary>
        public DataTable GetBpsOptions()
        {
            return _db.ExecuteQuery(
                "SELECT BPSID, BPS FROM dbo.BPS WHERE BPSID >= 17 AND BPSID <= 22 ORDER BY BPSID ASC");
        }

        /// <summary>IssuePrinting.cmb_Issue_No_SelectedIndexChanged: SELECT FileType FROM FileIndex WHERE Id = @Id</summary>
        public int? GetFileType(int fileId)
        {
            object? value = _db.ExecuteScalar(
                "SELECT FileType FROM dbo.FileIndex WHERE Id = @Id",
                new[] { new SqlParameter("@Id", SqlDbType.Int) { Value = fileId } });
            return value == null || value == DBNull.Value ? null : Convert.ToInt32(value);
        }

        public bool FileExists(int fileId)
        {
            object? value = _db.ExecuteScalar(
                "SELECT COUNT(*) FROM dbo.FileIndex WHERE Id = @Id",
                new[] { new SqlParameter("@Id", SqlDbType.Int) { Value = fileId } });
            return value != null && value != DBNull.Value && Convert.ToInt32(value) > 0;
        }

        // -----------------------------------------------------------------
        // Issue Printing report queries (all read-only, legacy SQL)
        // -----------------------------------------------------------------

        /// <summary>
        /// btn_Distribution / rptSupply. SupplyDB rewrite: no dbo.SupplyType join;
        /// S_Id = PS.SupplyType, SupplyType text via PostalStampLegacy.SupplyTypeSql, filter PS.SupplyType IN (1,2).
        /// Legacy ORDER BY SortTable.OrderNo ASC preserved (unmatched bureaus sort first).
        /// </summary>
        public DataTable GetDistributionReport(int fileId)
        {
            string supplyTypeExpr = string.Format(CultureInfo.InvariantCulture, PostalStampLegacy.SupplyTypeSql, "PS.SupplyType");
            string sql = @"
                SELECT F.Id AS F_Id, F.FileNo, F.FileSubject,
                       P.PhilitelicBuearuName AS BureauName,
                       C.IssueNo,
                       PS.StampsQty, PS.FDCQty, PS.LeafletQty, PS.FDCCQty, PS.PostmarkQty,
                       PS.SupplyType AS S_Id, " + supplyTypeExpr + @" AS SupplyType,
                       SortTable.OrderNo
                FROM dbo.PhilatelicSupply PS
                LEFT JOIN dbo.PhilitelicBuearu P ON P.Id = PS.Address
                LEFT JOIN dbo.FileIndex F ON F.Id = PS.FileNo
                LEFT JOIN dbo.CommStamp C ON C.FileNo = PS.FileNo
                LEFT JOIN (
                    VALUES
                    ('Philatelic Branch, Karachi', 1, 1),
                    ('Philatelic Branch, Karachi', 2, 2),
                    ('M/S Pakistan Security Printing Corporation, Karachi', Null,  3),
                    ('M/S Promt Printer, Karachi', NULL, 4),
                    ('M/s Post Foundation Press, Karachi', NULL, 5),
                    ('Manager National Philatelic Bureau, Islamabad G.P.O.', NULL, 6),
                    ('Manager Philatelic Bureau, Karachi G.P.O.', NULL, 7),
                    ('Manager Philatelic Bureau, Lahore G.P.O.', NULL, 8),
                    ('Manager Philatelic Bureau, Rawalpindi G.P.O. ', NULL, 9),
                    ('Manager Philatelic Bureau, Peshawar G.P.O. ', NULL, 10),
                    ('Manager Philatelic Bureau, Quetta G.P.O.', NULL, 11),
                    ('Manager Philatelic Bureau, Khairpur G.P.O.', NULL, 12),
                    ('Manager Philatelic Bureau, Faisalabad G.P.O.', NULL, 13),
                    ('Manager Philatelic Bureau, Sialkot G.P.O.', NULL, 14),
                    ('Manager Philatelic Bureau, Sargodha G.P.O.', NULL, 15),
                    ('Manager Philatelic Bureau, Multan G.P.O.', NULL, 16),
                    ('Manager Philatelic Bureau, Hyderabad G.P.O.', NULL, 17),
                    ('Manager Philatelic Bureau, Gujranwala G.P.O.', NULL, 18),
                    ('Manager Philatelic Bureau, Gujrat G.P.O.', NULL, 19),
                    ('Manager Philatelic Bureau, Bahawalpur G.P.O.', NULL, 20),
                    ('Manager Philatelic Bureau, Murree G.P.O.', NULL, 21),
                    ('Manager Philatelic Bureau, Mardan G.P.O.', NULL, 22),
                    ('Manager Philatelic Bureau,Sukkur G.P.O.', NULL, 23),
                    ('Manager Post Mall Gulberg, Lahore.', NULL, 24),
                    ('The Asstt. Director (Phil), Dte-General Pakistan Post Islamabad', NULL, 25)
                ) AS SortTable(BName, SID, OrderNo)
                ON (P.PhilitelicBuearuName = SortTable.BName AND (SortTable.SID IS NULL OR PS.SupplyType = SortTable.SID))
                WHERE PS.FileNo = @id AND PS.SupplyType IN (1,2)
                ORDER BY SortTable.OrderNo ASC";

            return _db.ExecuteQuery(sql, new[] { new SqlParameter("@id", SqlDbType.Int) { Value = fileId } });
        }

        /// <summary>btn_Promtprinter / btn_Foundation / btn_Printorder (dtPrintOrder, rptPromtPPO / rptFoundtionPO / rptNSPCPrintOrder).</summary>
        public DataTable GetPrintOrder(
            int issueId,
            string signatureAuthority,
            string dgReference,
            string stampOption,
            string joborderNo,
            string souvenirOption,
            string souvenirJoborderNo,
            string deliveryDate)
        {
            const string sql = @"
                SELECT
                F.Id AS F_Id,
                F.FileNo,
                F.FileSubject,
                F.FileType,
                C.DateOfIssue,
                @sg AS SignatureAuthority,
                @rf AS DGReference,
                @so AS StampOption,
                @jo AS JoborderNo,
                @su AS SouvenirOption,
                @sjo AS SouvenirJoborderNo,
                @dd AS DeliveryDate,
                P.StampPrice,
                P.SouvenirPrice,
                Q.StampQty,
                Q.SouvenirQty,
                Q.FDCQty,
                Q.LeafletQty,
                Q.PostMarkQty
                FROM dbo.CommStamp C
                INNER JOIN dbo.FileIndex F ON F.Id = C.FileNo
                LEFT JOIN dbo.StockPrice P ON P.FileNo = C.FileNo
                LEFT JOIN dbo.StockPhilQuantity Q ON Q.FileNo = C.FileNo
                WHERE C.FileNo = @id AND F.FileType IN (1,2,3,4)";

            return _db.ExecuteQuery(sql, new[]
            {
                new SqlParameter("@id", SqlDbType.Int) { Value = issueId },
                new SqlParameter("@sg", SqlDbType.NVarChar, -1) { Value = signatureAuthority ?? string.Empty },
                new SqlParameter("@rf", SqlDbType.NVarChar, -1) { Value = dgReference ?? string.Empty },
                new SqlParameter("@so", SqlDbType.NVarChar, -1) { Value = stampOption ?? string.Empty },
                new SqlParameter("@jo", SqlDbType.NVarChar, -1) { Value = joborderNo ?? string.Empty },
                new SqlParameter("@su", SqlDbType.NVarChar, -1) { Value = souvenirOption ?? string.Empty },
                new SqlParameter("@sjo", SqlDbType.NVarChar, -1) { Value = souvenirJoborderNo ?? string.Empty },
                new SqlParameter("@dd", SqlDbType.NVarChar, -1) { Value = deliveryDate ?? string.Empty }
            });
        }

        /// <summary>
        /// Issue Printing Work "Salient Features" prefill: values that exist in SupplyDB for the
        /// selected issue (CommStamp.DateOfIssue, StockPrice stamp/souvenir price, the actual
        /// stamp quantity from StockPhilQuantity.StampQty, and the printers that received
        /// stamps). StockPhilQuantity.StampFCQty and the SupplyType = 1 receipt quantity are
        /// free-of-cost (FOC) stock, so they are not used for "Quantity of Stamp".
        /// Shape/color/paper etc. have no database columns and stay template defaults.
        /// </summary>
        public DataTable GetSalientFeatureInfo(int issueId)
        {
            const string sql = @"
                SELECT C.DateOfIssue,
                       SP.StampPrice,
                       SP.SouvenirPrice,
                       ISNULL(Q.StampQty, 0) AS StampQuantity,
                       ISNULL(STUFF((
                           SELECT DISTINCT ', ' + LTRIM(RTRIM(PB.PhilitelicBuearuName))
                           FROM dbo.PhilatelicSupply PS
                           INNER JOIN dbo.PhilitelicBuearu PB ON PB.Id = PS.Address
                           WHERE PS.FileNo = F.Id AND PS.SupplyType = 1 AND PS.StampsQty > 0
                             AND PB.PhilitelicBuearuName IS NOT NULL
                             AND LTRIM(RTRIM(PB.PhilitelicBuearuName)) <> ''
                           ORDER BY ', ' + LTRIM(RTRIM(PB.PhilitelicBuearuName))
                           FOR XML PATH(''), TYPE
                       ).value('.', 'nvarchar(max)'), 1, 2, ''), '') AS Printers
                FROM dbo.FileIndex F
                LEFT JOIN dbo.CommStamp C ON C.FileNo = F.Id
                LEFT JOIN dbo.StockPrice SP ON SP.FileNo = F.Id
                LEFT JOIN dbo.StockPhilQuantity Q ON Q.FileNo = F.Id
                WHERE F.Id = @id";

            return _db.ExecuteQuery(sql, new[]
            {
                new SqlParameter("@id", SqlDbType.Int) { Value = issueId }
            });
        }

        /// <summary>btn_DGCircular (dtDGCircular, rptDGCircular).</summary>
        public DataTable GetDgCircular(int issueId, string signatureAuthority)
        {
            const string sql = @"
                SELECT
                F.Id AS F_Id,
                F.FileNo,
                F.FileSubject,
                C.DateOfIssue,
                @sg AS SignatureAuthority,
                P.StampPrice,
                P.SouvenirPrice,
                P.FDCPrice,
                P.LeafletPrice
                FROM dbo.CommStamp C
                LEFT JOIN dbo.FileIndex F ON F.Id = C.FileNo
                LEFT JOIN dbo.StockPrice P ON P.FileNo = C.FileNo
                WHERE C.FileNo = @id";

            return _db.ExecuteQuery(sql, new[]
            {
                new SqlParameter("@id", SqlDbType.Int) { Value = issueId },
                new SqlParameter("@sg", SqlDbType.NVarChar, -1) { Value = signatureAuthority ?? string.Empty }
            });
        }

        /// <summary>btn_DGQty (dtDGQty, rptDGQty) — one row per PhilatelicSupply row (SupplyType=2, Address NOT IN (24,25)).</summary>
        public DataTable GetDgQty(int issueId, string signatureAuthority, string salientFeatures)
        {
            const string sql = @"
                SELECT
                F.Id AS F_Id,
                F.FileNo,
                F.FileSubject,
                C.DateOfIssue,
                @sg AS SignatureAuthority,
                @sl AS SalientFeatures,
                PB.PhilitelicBuearuName AS BureauName,
                PS.StampsQty,
                PS.FDCQty,
                PS.LeafletQty,
                PS.FDCCQty,
                P.StampPrice,
                P.SouvenirPrice,
                P.FDCPrice,
                P.LeafletPrice
                FROM dbo.PhilatelicSupply PS
                INNER JOIN dbo.CommStamp C ON C.FileNo = PS.FileNo
                INNER JOIN dbo.FileIndex F ON F.Id = C.FileNo
                LEFT JOIN dbo.StockPrice P ON P.FileNo = C.FileNo
                LEFT JOIN dbo.PhilitelicBuearu PB ON PB.Id = PS.Address
                WHERE C.FileNo = @id AND PS.SupplyType = 2
                AND PS.Address NOT IN (24,25)";

            return _db.ExecuteQuery(sql, new[]
            {
                new SqlParameter("@id", SqlDbType.Int) { Value = issueId },
                new SqlParameter("@sg", SqlDbType.NVarChar, -1) { Value = signatureAuthority ?? string.Empty },
                new SqlParameter("@sl", SqlDbType.NVarChar, -1) { Value = salientFeatures ?? string.Empty }
            });
        }

        /// <summary>btn_Tags (dtTag, rptTag) — legacy joins IssueMaleList by file only (rows multiply per mail-list row).</summary>
        public DataTable GetTags(int issueId, string signatureAuthority)
        {
            const string sql = @"
                SELECT
                F.Id AS F_Id,
                F.FileNo,
                PS.FileNo AS InvoiceFileNo,
                PS.InvoiceNo,
                PS.Address,
                @sg AS SignatureAuthority,
                P.PhilitelicBuearuName AS BureauName,
                D.ID AS D_Id,
                D.DispatchType AS D_DispatchType,
                M.DispatchType AS M_DispatchType
                FROM dbo.PhilatelicSupply PS
                LEFT JOIN dbo.FileIndex F ON F.Id = PS.FileNo
                LEFT JOIN dbo.PhilitelicBuearu P ON P.Id = PS.Address
                LEFT JOIN dbo.IssueMaleList M ON M.MaleListFileId = PS.FileNo
                LEFT JOIN dbo.DispatchType D ON D.ID = M.DispatchType
                WHERE PS.SupplyType IN (1, 2)
                AND PS.Address <= 20
                AND PS.FileNo = @id
                ORDER BY PS.Address ASC";

            return _db.ExecuteQuery(sql, new[]
            {
                new SqlParameter("@id", SqlDbType.Int) { Value = issueId },
                new SqlParameter("@sg", SqlDbType.NVarChar, -1) { Value = signatureAuthority ?? string.Empty }
            });
        }

        /// <summary>btn_Invoices (dtIssueInvoice, rptIssueInvoice) — legacy joins IssueMaleList by file only (rows multiply).</summary>
        public DataTable GetIssueInvoices(int issueId, string signatureAuthority)
        {
            const string sql = @"
                SELECT
                F.Id AS F_Id,
                F.FileNo,
                F.FileSubject,
                @sg AS SignatureAuthority,
                P.PhilitelicBuearuName AS BureauName,
                I.InvoiceNo,
                I.IssueDate,
                M.DispatchType,
                I.Totalamount,
                I.Remarks,
                D.ID AS D_Id,
                D.DispatchType AS D_DispatchType,
                PR.FDCPrice,
                PR.LeafletPrice,
                PR.PostmarkPrice,
                PS.StampsQty,
                PS.FDCQty,
                PS.LeafletQty,
                PS.FDCCQty,
                PS.PostmarkQty
                FROM dbo.PhilatelicSupply PS
                INNER JOIN dbo.FileIndex F ON F.Id = PS.FileNo
                LEFT JOIN dbo.StockPrice PR ON PR.FileNo = F.Id
                LEFT JOIN dbo.PhilitelicBuearu P ON P.Id = PS.Address
                LEFT JOIN dbo.InvoiceRegister I ON I.FileNo = F.Id AND I.PhiliticBureauName = P.Id
                INNER JOIN dbo.IssueMaleList M ON M.MaleListFileId = I.FileNo
                LEFT JOIN dbo.DispatchType D ON D.ID = M.DispatchType
                WHERE I.SupplyType IN (1, 2)
                AND PS.FileNo = @id
                ORDER BY I.InvoiceNo ASC";

            return _db.ExecuteQuery(sql, new[]
            {
                new SqlParameter("@id", SqlDbType.Int) { Value = issueId },
                new SqlParameter("@sg", SqlDbType.NVarChar, -1) { Value = signatureAuthority ?? string.Empty }
            });
        }

        /// <summary>btn_OffierAddres (dtOfficerAddress, rptOfficerAddress): SELECT P.Name, P.Address, B.BPS ... WHERE BPSID = @id.</summary>
        public DataTable GetOfficerAddress(int bpsId)
        {
            const string sql = @"
                SELECT
                P.Name,
                P.Address,
                B.BPS
                FROM dbo.PhilitelicBuearu P
                LEFT JOIN dbo.BPS B ON P.BPS = B.BPSID
                WHERE B.BPSID = @id";

            return _db.ExecuteQuery(sql, new[] { new SqlParameter("@id", SqlDbType.TinyInt) { Value = Convert.ToByte(bpsId) } });
        }

        // -----------------------------------------------------------------
        // Issue Mail List (IssueMaillist.cs)
        // -----------------------------------------------------------------

        /// <summary>
        /// FillDisTypeDropdowns preselect: legacy SELECT DispatchType FROM IssueMaleList WHERE Address = @add
        /// (any file, any row). Grouped here so the page can preload all bureaus in one query.
        /// </summary>
        public Dictionary<int, int> GetFirstDispatchTypesByAddress()
        {
            var map = new Dictionary<int, int>();
            DataTable dt = _db.ExecuteQuery(
                "SELECT Address, MIN(DispatchType) AS DispatchType FROM dbo.IssueMaleList GROUP BY Address");
            foreach (DataRow row in dt.Rows)
            {
                if (row["Address"] == DBNull.Value || row["DispatchType"] == DBNull.Value) continue;
                map[Convert.ToInt32(row["Address"])] = Convert.ToInt32(row["DispatchType"]);
            }
            return map;
        }

        /// <summary>
        /// IssueMaillist.btn_Save_Click_1 update, scoped by MaleListFileId AND Address so other issues'
        /// rows are never reassigned (deliberate legacy-bug fix, spec 02 §3.8).
        /// </summary>
        public int SaveMailList(int fileId, IReadOnlyList<PSMailListSaveRow> rows)
        {
            int affected = 0;

            _db.ExecuteTransaction((con, tran) =>
            {
                foreach (PSMailListSaveRow row in rows)
                {
                    if (row.BureauId <= 0) continue;
                    if (!row.DispatchTypeId.HasValue)
                        throw new InvalidOperationException($"Dispatch Type is required for row {row.RowNo}.");

                    using SqlCommand cmd = new SqlCommand(@"
                        UPDATE dbo.IssueMaleList
                        SET MaleListFileId = @fid,
                            K = @k,
                            G = @g,
                            DispatchType = @DT
                        WHERE Address = @ad AND MaleListFileId = @fid", con, tran);
                    cmd.Parameters.Add("@fid", SqlDbType.Int).Value = fileId;
                    cmd.Parameters.Add("@k", SqlDbType.TinyInt).Value = Convert.ToByte(row.K);
                    cmd.Parameters.Add("@g", SqlDbType.SmallInt).Value = Convert.ToInt16(row.G);
                    cmd.Parameters.Add("@DT", SqlDbType.TinyInt).Value = Convert.ToByte(row.DispatchTypeId.Value);
                    cmd.Parameters.Add("@ad", SqlDbType.TinyInt).Value = Convert.ToByte(row.BureauId);
                    affected += cmd.ExecuteNonQuery();
                }
                return true;
            });

            return affected;
        }

        /// <summary>
        /// IssueMaillist.button1_Click_1 print query. Legacy filters only by M.DispatchType (ignores the
        /// selected issue); when fileId is supplied the web version also scopes by MaleListFileId (spec §3.8).
        /// ORDER BY M.Id added for deterministic output.
        /// </summary>
        public DataTable GetMailListReport(int dispatchTypeId, int? fileId)
        {
            string sql = @"
                SELECT
                    M.Id AS M_Id,
                    M.MaleListFileId,
                    M.Address,
                    M.K,
                    M.G,
                    M.DispatchType AS M_DispatchType,
                    P.PhilitelicBuearuName AS BureauName,
                    D.ID,
                    D.DispatchType,
                    F.Id AS F_Id,
                    F.FileNo
                FROM dbo.IssueMaleList M
                LEFT JOIN dbo.PhilitelicBuearu P ON M.Address = P.Id
                LEFT JOIN dbo.DispatchType D ON M.DispatchType = D.ID
                LEFT JOIN dbo.FileIndex F ON M.MaleListFileId = F.Id
                WHERE M.DispatchType = @dtId" + (fileId.HasValue ? " AND M.MaleListFileId = @fid" : string.Empty) + @"
                ORDER BY M.Id ASC";

            var parameters = new List<SqlParameter>
            {
                new SqlParameter("@dtId", SqlDbType.TinyInt) { Value = Convert.ToByte(dispatchTypeId) }
            };
            if (fileId.HasValue)
                parameters.Add(new SqlParameter("@fid", SqlDbType.Int) { Value = fileId.Value });

            return _db.ExecuteQuery(sql, parameters.ToArray());
        }

        // -----------------------------------------------------------------
        // Single Mail List (SingleMaillist.cs)
        // -----------------------------------------------------------------

        /// <summary>SingleMaillist.ComboLoad file dropdown: SELECT Id, FileNo FROM FileIndex (ordered by Id).</summary>
        public DataTable GetSingleMailFiles()
        {
            return _db.ExecuteQuery("SELECT Id, FileNo FROM dbo.FileIndex ORDER BY Id ASC");
        }

        /// <summary>SingleMaillist.ComboLoad bureau dropdown: SELECT Id, Address FROM PhilitelicBuearu (ordered by Id).</summary>
        public DataTable GetBureauAddresses()
        {
            return _db.ExecuteQuery("SELECT Id, Address FROM dbo.PhilitelicBuearu ORDER BY Id ASC");
        }

        public bool DispatchTypeExists(int dispatchTypeId)
        {
            object? value = _db.ExecuteScalar(
                "SELECT COUNT(*) FROM dbo.DispatchType WHERE ID = @Id",
                new[] { new SqlParameter("@Id", SqlDbType.TinyInt) { Value = Convert.ToByte(dispatchTypeId) } });
            return value != null && value != DBNull.Value && Convert.ToInt32(value) > 0;
        }

        /// <summary>
        /// SingleMaillist.btn_Print_Click: TRUNCATE SinglMaleList + insert posted rows in ONE transaction
        /// (recommended fix; legacy truncated without a transaction and could leave the table empty on error).
        /// </summary>
        public int ReplaceSingleMail(int fileId, IReadOnlyList<PSMailListSaveRow> rows)
        {
            int inserted = 0;

            _db.ExecuteTransaction((con, tran) =>
            {
                using (SqlCommand truncate = new SqlCommand("TRUNCATE TABLE dbo.SinglMaleList", con, tran))
                {
                    truncate.ExecuteNonQuery();
                }

                foreach (PSMailListSaveRow row in rows)
                {
                    if (row.BureauId <= 0) continue;
                    if (!row.DispatchTypeId.HasValue)
                        throw new InvalidOperationException($"Dispatch Type is required for row {row.RowNo}.");

                    using SqlCommand cmd = new SqlCommand(@"
                        INSERT INTO dbo.SinglMaleList (MaleListFileId, Address, K, G, DispatchType)
                        VALUES (@fid, @ad, @k, @g, @DT)", con, tran);
                    cmd.Parameters.Add("@fid", SqlDbType.Int).Value = fileId;
                    cmd.Parameters.Add("@ad", SqlDbType.TinyInt).Value = Convert.ToByte(row.BureauId);
                    cmd.Parameters.Add("@k", SqlDbType.TinyInt).Value = Convert.ToByte(row.K);
                    cmd.Parameters.Add("@g", SqlDbType.SmallInt).Value = Convert.ToInt16(row.G);
                    cmd.Parameters.Add("@DT", SqlDbType.TinyInt).Value = Convert.ToByte(row.DispatchTypeId.Value);
                    cmd.ExecuteNonQuery();
                    inserted++;
                }
                return true;
            });

            return inserted;
        }

        /// <summary>SingleMaillist.LoadReportData — legacy query (no file filter, filters only by header dispatch type).</summary>
        public DataTable GetSingleMailReport(int dispatchTypeId)
        {
            const string sql = @"
                SELECT
                    M.Id AS M_Id,
                    M.MaleListFileId,
                    M.Address,
                    M.K,
                    M.G,
                    M.DispatchType AS M_DispatchType,
                    P.PhilitelicBuearuName AS BureauName,
                    D.DispatchType,
                    F.FileNo
                FROM dbo.SinglMaleList M
                LEFT JOIN dbo.PhilitelicBuearu P ON M.Address = P.Id
                LEFT JOIN dbo.DispatchType D ON M.DispatchType = D.ID
                LEFT JOIN dbo.FileIndex F ON M.MaleListFileId = F.Id
                WHERE M.DispatchType = @dtId
                ORDER BY M.Id ASC";

            return _db.ExecuteQuery(sql, new[]
            {
                new SqlParameter("@dtId", SqlDbType.TinyInt) { Value = Convert.ToByte(dispatchTypeId) }
            });
        }

        // -----------------------------------------------------------------
        // WNS02 Form (WNS02.cs)
        // -----------------------------------------------------------------

        /// <summary>
        /// WNS02_Load: SELECT SignatureAuthority, Name FROM SignatureAuthority (plus Id for the web
        /// combo). DISTINCT trims nchar padding and collapses SupplyDB's duplicate rows.
        /// </summary>
        public DataTable GetWnsSignatures()
        {
            return _db.ExecuteQuery(@"
                SELECT DISTINCT Id,
                       LTRIM(RTRIM(SignatureAuthority)) AS SignatureAuthority,
                       LTRIM(RTRIM(Name)) AS Name
                FROM dbo.SignatureAuthority
                ORDER BY Id ASC");
        }

        /// <summary>WNS02.btn_Open_Click query (dates inclusive, FileType 1,2,3, DateOfIssue ASC).</summary>
        public DataTable GetWns02Report(DateTime fromDate, DateTime toDate, string signature, string? name, string title)
        {
            const string sql = @"
                SELECT
                    C.DateOfIssue,
                    F.FileSubject,
                    P.StampPrice,
                    @Signature AS Signature,
                    @Name AS Name,
                    @title AS Title
                FROM dbo.CommStamp C
                INNER JOIN dbo.FileIndex F ON C.FileNo = F.Id
                LEFT JOIN dbo.StockPrice P ON F.Id = P.FileNo
                WHERE CAST(C.DateOfIssue AS DATE) >= @fd
                AND CAST(C.DateOfIssue AS DATE) <= @td
                AND F.FileType IN (1,2,3)
                ORDER BY C.DateOfIssue ASC";

            return _db.ExecuteQuery(sql, new[]
            {
                new SqlParameter("@fd", SqlDbType.Date) { Value = fromDate.Date },
                new SqlParameter("@td", SqlDbType.Date) { Value = toDate.Date },
                new SqlParameter("@Signature", SqlDbType.NVarChar, 200) { Value = signature ?? string.Empty },
                new SqlParameter("@Name", SqlDbType.NVarChar, 200) { Value = (object?)name ?? DBNull.Value },
                new SqlParameter("@title", SqlDbType.NVarChar, 10) { Value = title ?? string.Empty }
            });
        }

        // -----------------------------------------------------------------
        // Report mapping (DataTable -> view model)
        // -----------------------------------------------------------------

        public PSSupplyReportViewModel MapSupplyReport(DataTable dt)
        {
            var model = new PSSupplyReportViewModel { GeneratedAt = DateTime.Now };
            foreach (DataRow r in dt.Rows)
            {
                model.Rows.Add(new PSSupplyRow
                {
                    FId = IntValue(r, "F_Id"),
                    FileNo = StringValue(r, "FileNo"),
                    FileSubject = StringValue(r, "FileSubject"),
                    BureauName = StringValue(r, "BureauName"),
                    IssueNo = StringValue(r, "IssueNo"),
                    StampsQty = IntValue(r, "StampsQty"),
                    FdcQty = IntValue(r, "FDCQty"),
                    LeafletQty = IntValue(r, "LeafletQty"),
                    FdccQty = IntValue(r, "FDCCQty"),
                    PostmarkQty = IntValue(r, "PostmarkQty"),
                    SId = IntValue(r, "S_Id"),
                    SupplyType = StringValue(r, "SupplyType"),
                    OrderNo = NullableIntValue(r, "OrderNo")
                });
            }
            return model;
        }

        public PSPrintOrderViewModel MapPrintOrder(DataTable dt)
        {
            DataRow r = dt.Rows[0];
            return new PSPrintOrderViewModel
            {
                FId = IntValue(r, "F_Id"),
                FileNo = StringValue(r, "FileNo"),
                FileSubject = StringValue(r, "FileSubject"),
                FileType = IntValue(r, "FileType"),
                DateOfIssue = NullableDateValue(r, "DateOfIssue"),
                SignatureAuthority = (StringValue(r, "SignatureAuthority") ?? string.Empty).Trim(),
                StampQty = IntValue(r, "StampQty"),
                SouvenirQty = IntValue(r, "SouvenirQty"),
                StampPrice = DecimalValue(r, "StampPrice"),
                SouvenirPrice = DecimalValue(r, "SouvenirPrice"),
                FdcQty = IntValue(r, "FDCQty"),
                LeafletQty = IntValue(r, "LeafletQty"),
                PostmarkQty = IntValue(r, "PostMarkQty"),
                DgReference = StringValue(r, "DGReference") ?? string.Empty,
                StampOption = StringValue(r, "StampOption") ?? string.Empty,
                JoborderNo = StringValue(r, "JoborderNo") ?? string.Empty,
                SouvenirOption = StringValue(r, "SouvenirOption") ?? string.Empty,
                SouvenirJoborderNo = StringValue(r, "SouvenirJoborderNo") ?? string.Empty,
                DeliveryDate = StringValue(r, "DeliveryDate") ?? string.Empty,
                GeneratedAt = DateTime.Now
            };
        }

        public PSDgCircularReportViewModel MapDgCircular(DataTable dt)
        {
            DataRow r = dt.Rows[0];
            return new PSDgCircularReportViewModel
            {
                FId = IntValue(r, "F_Id"),
                FileNo = StringValue(r, "FileNo"),
                FileSubject = StringValue(r, "FileSubject"),
                DateOfIssue = NullableDateValue(r, "DateOfIssue"),
                SignatureAuthority = (StringValue(r, "SignatureAuthority") ?? string.Empty).Trim(),
                StampPrice = DecimalValue(r, "StampPrice"),
                SouvenirPrice = DecimalValue(r, "SouvenirPrice"),
                FdcPrice = DecimalValue(r, "FDCPrice"),
                LeafletPrice = DecimalValue(r, "LeafletPrice"),
                GeneratedAt = DateTime.Now
            };
        }

        public PSDgQtyReportViewModel MapDgQty(DataTable dt)
        {
            var model = new PSDgQtyReportViewModel { GeneratedAt = DateTime.Now };
            foreach (DataRow r in dt.Rows)
            {
                model.Rows.Add(new PSDgQtyRow
                {
                    FId = IntValue(r, "F_Id"),
                    FileNo = StringValue(r, "FileNo"),
                    FileSubject = StringValue(r, "FileSubject"),
                    DateOfIssue = NullableDateValue(r, "DateOfIssue"),
                    SignatureAuthority = (StringValue(r, "SignatureAuthority") ?? string.Empty).Trim(),
                    BureauName = StringValue(r, "BureauName"),
                    FdcQty = IntValue(r, "FDCQty"),
                    LeafletQty = IntValue(r, "LeafletQty"),
                    StampPrice = DecimalValue(r, "StampPrice"),
                    FdcPrice = DecimalValue(r, "FDCPrice"),
                    LeafletPrice = DecimalValue(r, "LeafletPrice"),
                    SalientFeatures = StringValue(r, "SalientFeatures")
                });
            }
            return model;
        }

        public PSTagReportViewModel MapTags(DataTable dt)
        {
            var model = new PSTagReportViewModel();
            foreach (DataRow r in dt.Rows)
            {
                model.Rows.Add(new PSTagRow
                {
                    FileNo = StringValue(r, "FileNo"),
                    DDispatchType = StringValue(r, "D_DispatchType")?.Trim(),
                    BureauName = StringValue(r, "BureauName")
                });
            }
            return model;
        }

        public PSIssueInvoicePrintViewModel MapIssueInvoices(DataTable dt)
        {
            var model = new PSIssueInvoicePrintViewModel { GeneratedAt = DateTime.Now };
            foreach (DataRow r in dt.Rows)
            {
                model.Rows.Add(new PSIssueInvoiceRow
                {
                    FId = IntValue(r, "F_Id"),
                    FileNo = StringValue(r, "FileNo"),
                    FileSubject = StringValue(r, "FileSubject"),
                    SignatureAuthority = (StringValue(r, "SignatureAuthority") ?? string.Empty).Trim(),
                    BureauName = StringValue(r, "BureauName"),
                    InvoiceNo = StringValue(r, "InvoiceNo"),
                    IssueDate = NullableDateValue(r, "IssueDate"),
                    Remarks = StringValue(r, "Remarks"),
                    Totalamount = DecimalValue(r, "Totalamount"),
                    FdcPrice = DecimalValue(r, "FDCPrice"),
                    LeafletPrice = DecimalValue(r, "LeafletPrice"),
                    PostmarkPrice = DecimalValue(r, "PostmarkPrice"),
                    FdcQty = IntValue(r, "FDCQty"),
                    LeafletQty = IntValue(r, "LeafletQty"),
                    FdccQty = IntValue(r, "FDCCQty"),
                    PostmarkQty = IntValue(r, "PostmarkQty"),
                    DDispatchType = StringValue(r, "D_DispatchType")?.Trim()
                });
            }
            return model;
        }

        public PSOfficerAddressReportViewModel MapOfficerAddress(DataTable dt, string printType)
        {
            var model = new PSOfficerAddressReportViewModel { PrintType = printType ?? string.Empty };
            foreach (DataRow r in dt.Rows)
            {
                model.Rows.Add(new PSOfficerAddressRow
                {
                    Name = (StringValue(r, "Name") ?? string.Empty).Trim(),
                    Address = (StringValue(r, "Address") ?? string.Empty).Trim(),
                    Bps = NullableIntValue(r, "BPS")
                });
            }
            return model;
        }

        public PSMailListReportViewModel MapMailList(DataTable dt, bool isSingle)
        {
            var model = new PSMailListReportViewModel { GeneratedAt = DateTime.Now, IsSingle = isSingle };
            foreach (DataRow r in dt.Rows)
            {
                model.Rows.Add(new PSMailListReportRow
                {
                    FileNo = StringValue(r, "FileNo"),
                    BureauName = StringValue(r, "BureauName"),
                    K = IntValue(r, "K"),
                    G = IntValue(r, "G"),
                    MDispatchType = NullableIntValue(r, "M_DispatchType")
                });
            }
            return model;
        }

        public PSWns02ReportViewModel MapWns02(DataTable dt)
        {
            var model = new PSWns02ReportViewModel { GeneratedAt = DateTime.Now };
            foreach (DataRow r in dt.Rows)
            {
                model.Rows.Add(new PSWns02Row
                {
                    DateOfIssue = NullableDateValue(r, "DateOfIssue"),
                    FileSubject = StringValue(r, "FileSubject"),
                    StampPrice = NullableDecimalValue(r, "StampPrice") ?? 0m,
                    Signature = (StringValue(r, "Signature") ?? string.Empty).Trim(),
                    Name = (StringValue(r, "Name") ?? string.Empty).Trim(),
                    Title = StringValue(r, "Title") ?? string.Empty
                });
            }
            return model;
        }

        // -----------------------------------------------------------------
        // DataRow helpers
        // -----------------------------------------------------------------

        private static string? StringValue(DataRow row, string column)
        {
            if (!row.Table.Columns.Contains(column)) return null;
            object value = row[column];
            return value == null || value == DBNull.Value ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static int IntValue(DataRow row, string column)
        {
            if (!row.Table.Columns.Contains(column)) return 0;
            object value = row[column];
            if (value == null || value == DBNull.Value) return 0;
            return Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }

        private static int? NullableIntValue(DataRow row, string column)
        {
            if (!row.Table.Columns.Contains(column)) return null;
            object value = row[column];
            return value == null || value == DBNull.Value ? null : Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }

        private static decimal DecimalValue(DataRow row, string column)
        {
            if (!row.Table.Columns.Contains(column)) return 0m;
            object value = row[column];
            if (value == null || value == DBNull.Value) return 0m;
            return Convert.ToDecimal(value, CultureInfo.InvariantCulture);
        }

        private static decimal? NullableDecimalValue(DataRow row, string column)
        {
            if (!row.Table.Columns.Contains(column)) return null;
            object value = row[column];
            return value == null || value == DBNull.Value ? null : Convert.ToDecimal(value, CultureInfo.InvariantCulture);
        }

        private static DateTime? NullableDateValue(DataRow row, string column)
        {
            if (!row.Table.Columns.Contains(column)) return null;
            object value = row[column];
            return value == null || value == DBNull.Value ? null : Convert.ToDateTime(value, CultureInfo.InvariantCulture);
        }
    }
}
