using Microsoft.Data.SqlClient;
using SupplyBranchWeb.Helpers;
using SupplyBranchWeb.Models;
using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SupplyBranchWeb.DataAccess
{
    /// <summary>
    /// PS Branch > Invoice Work data access — converted from WinForms:
    /// InvoiceEntrycs.cs (Generate Invoice), InvoiceCorection.cs (Invoice Correction),
    /// InvoiceAcknowlodge.cs (Acknowledge Invoice), InvoicePrint.cs (Print Invoice / Register)
    /// and PendingInvoicePrint.cs (Pending Invoice reminder letter).
    /// Uses the existing SupplyDB database via DBHelper.
    /// </summary>
    public sealed class PSInvoiceDAL
    {
        private readonly DBHelper _db;
        private readonly PSPhilatelicDAL _philatelic;

        public PSInvoiceDAL(DBHelper db, PSPhilatelicDAL philatelic)
        {
            _db = db;
            _philatelic = philatelic;
        }

        // -----------------------------------------------------------------
        // Shared lookups
        // -----------------------------------------------------------------

        /// <summary>InvoiceEntrycs: SELECT TOP 1 InvoiceNo FROM InvoiceRegister ORDER BY Id DESC</summary>
        public string? GetLastInvoiceNo()
        {
            object? value = _db.ExecuteScalar("SELECT TOP 1 InvoiceNo FROM dbo.InvoiceRegister ORDER BY Id DESC");
            return value == null || value == DBNull.Value ? null : Convert.ToString(value);
        }

        public DataTable GetBureauAddresses()
        {
            return _db.ExecuteQuery("SELECT Id, Address FROM dbo.PhilitelicBuearu ORDER BY Id ASC");
        }

        public DataTable GetBureauNames()
        {
            return _db.ExecuteQuery("SELECT Id, PhilitelicBuearuName FROM dbo.PhilitelicBuearu ORDER BY Id ASC");
        }

        public bool BureauExists(int bureauId)
        {
            object? count = _db.ExecuteScalar(
                "SELECT COUNT(*) FROM dbo.PhilitelicBuearu WHERE Id = @Id",
                new[] { new SqlParameter("@Id", SqlDbType.Int) { Value = bureauId } });
            return count != null && count != DBNull.Value && Convert.ToInt32(count) > 0;
        }

        // -----------------------------------------------------------------
        // Generate Invoice (InvoiceEntrycs.cs)
        // -----------------------------------------------------------------

        public DataTable GetEntryFiles()
        {
            return _db.ExecuteQuery(@"
                SELECT F.Id, (F.FileNo + ' - ' + F.FileSubject) AS Filedetail
                FROM dbo.FileIndex F
                INNER JOIN dbo.CommStamp C ON F.Id = C.FileNo
                WHERE F.FileType IN (1, 2, 3, 4)
                GROUP BY F.Id, F.FileNo, F.FileSubject
                ORDER BY F.Id DESC");
        }

        public bool IsInvoiceFile(int fileId)
        {
            object? count = _db.ExecuteScalar(@"
                SELECT COUNT(*)
                FROM dbo.FileIndex F
                WHERE F.Id = @Id
                  AND F.FileType IN (1, 2, 3, 4)
                  AND EXISTS (SELECT 1 FROM dbo.CommStamp C WHERE C.FileNo = F.Id)",
                new[] { new SqlParameter("@Id", SqlDbType.Int) { Value = fileId } });
            return count != null && count != DBNull.Value && Convert.ToInt32(count) > 0;
        }

        /// <summary>
        /// InvoiceEntrycs price lookup (StockPrice) + StockManager.CalculateAndDisplayStock balance.
        /// </summary>
        public PSInvoiceFileDetails GetFileDetails(int fileId)
        {
            DataTable dt = _db.ExecuteQuery(
                "SELECT FDCPrice, LeafletPrice, PostmarkPrice FROM dbo.StockPrice WHERE FileNo = @fid",
                new[] { new SqlParameter("@fid", SqlDbType.Int) { Value = fileId } });

            decimal fdc = 0m, leaflet = 0m, postmark = 0m;
            bool priceFound = dt.Rows.Count > 0;
            if (priceFound)
            {
                DataRow row = dt.Rows[0];
                fdc = DecimalValue(row, "FDCPrice");
                leaflet = DecimalValue(row, "LeafletPrice");
                postmark = DecimalValue(row, "PostmarkPrice");
            }

            return new PSInvoiceFileDetails(fdc, leaflet, postmark, priceFound, _philatelic.GetPhilatelicBalance(fileId));
        }

        /// <summary>
        /// Transactional save of Generate Invoice: InvoiceRegister + PhilatelicSupply (InvoiceNo = new
        /// InvoiceRegister.Id) + PendingInvoice (status 2 = Pending), with the legacy invoice number
        /// generator "Ps.NNN/yyyy" executed under UPDLOCK, HOLDLOCK.
        /// </summary>
        public PSInvoiceSaveResult SaveEntry(
            int fileId,
            int bureauId,
            DateTime issueDate,
            int stampsQty,
            int fdcQty,
            int leafletQty,
            int fdccQty,
            int postmarkQty,
            decimal totalAmount,
            string? invoiceRemarks,
            string supplyRemark,
            string pendingRemark)
        {
            string invoiceNo = string.Empty;
            int invoiceId = 0;

            _db.ExecuteTransaction((con, tran) =>
            {
                invoiceNo = GetNextInvoiceNo(con, tran);
                DateTime date = issueDate.Date;

                using (SqlCommand cmd = new SqlCommand(@"
                    INSERT INTO dbo.InvoiceRegister
                        (FileNo, InvoiceNo, SupplyType, PhiliticBureauName, IssueDate, Totalamount, Remarks)
                    VALUES (@fno, @inv, @st, @pbn, @dt, @ta, @remarks);
                    SELECT CAST(SCOPE_IDENTITY() AS int);", con, tran))
                {
                    cmd.Parameters.Add("@fno", SqlDbType.Int).Value = fileId;
                    cmd.Parameters.Add("@inv", SqlDbType.NVarChar, 100).Value = invoiceNo;
                    cmd.Parameters.Add("@st", SqlDbType.TinyInt).Value = (byte)4;
                    cmd.Parameters.Add("@pbn", SqlDbType.TinyInt).Value = Convert.ToByte(bureauId);
                    cmd.Parameters.Add("@dt", SqlDbType.Date).Value = date;
                    SqlParameter total = cmd.Parameters.Add("@ta", SqlDbType.Decimal);
                    total.Precision = 9;
                    total.Scale = 2;
                    total.Value = decimal.Round(totalAmount, 2, MidpointRounding.AwayFromZero);
                    cmd.Parameters.Add("@remarks", SqlDbType.VarChar, 500).Value =
                        NullIfWhiteSpace(invoiceRemarks) ?? (object)DBNull.Value;

                    object? scalar = cmd.ExecuteScalar();
                    invoiceId = scalar == null || scalar == DBNull.Value ? 0 : Convert.ToInt32(scalar);
                }

                if (invoiceId <= 0)
                    throw new InvalidOperationException("InvoiceRegister insert did not return an identity.");

                using (SqlCommand cmd = new SqlCommand(@"
                    INSERT INTO dbo.PhilatelicSupply
                        (Address, FileNo, SupplyType, Supply_Date, StampsQty, FDCQty, LeafletQty, FDCCQty, PostmarkQty, Remark, InvoiceNo)
                    VALUES (@ad, @fn, @st, @sd, @sq, @fq, @lq, @fcq, @pmq, @remark, @in)", con, tran))
                {
                    cmd.Parameters.Add("@ad", SqlDbType.TinyInt).Value = Convert.ToByte(bureauId);
                    cmd.Parameters.Add("@fn", SqlDbType.Int).Value = fileId;
                    cmd.Parameters.Add("@st", SqlDbType.TinyInt).Value = (byte)4;
                    cmd.Parameters.Add("@sd", SqlDbType.Date).Value = date;
                    cmd.Parameters.Add("@sq", SqlDbType.SmallInt).Value = (short)stampsQty;
                    cmd.Parameters.Add("@fq", SqlDbType.SmallInt).Value = (short)fdcQty;
                    cmd.Parameters.Add("@lq", SqlDbType.SmallInt).Value = (short)leafletQty;
                    cmd.Parameters.Add("@fcq", SqlDbType.SmallInt).Value = (short)fdccQty;
                    cmd.Parameters.Add("@pmq", SqlDbType.SmallInt).Value = (short)postmarkQty;
                    cmd.Parameters.Add("@remark", SqlDbType.NVarChar, 500).Value = supplyRemark ?? string.Empty;
                    cmd.Parameters.Add("@in", SqlDbType.Int).Value = invoiceId;
                    cmd.ExecuteNonQuery();
                }

                using (SqlCommand cmd = new SqlCommand(@"
                    INSERT INTO dbo.PendingInvoice (InvoiceRegisterId, AcknowledgeStatus, Remarks)
                    VALUES (@invId, @ac, @rem)", con, tran))
                {
                    cmd.Parameters.Add("@invId", SqlDbType.Int).Value = invoiceId;
                    cmd.Parameters.Add("@ac", SqlDbType.TinyInt).Value = (byte)2;
                    cmd.Parameters.Add("@rem", SqlDbType.NVarChar, 100).Value = pendingRemark ?? string.Empty;
                    cmd.ExecuteNonQuery();
                }

                return true;
            });

            return new PSInvoiceSaveResult(invoiceNo, invoiceId);
        }

        /// <summary>
        /// Legacy generator: SELECT TOP 1 InvoiceNo ... LIKE '%/year' ORDER BY InvoiceNo DESC, then +1.
        /// Parsed numerically with a regex so a malformed row cannot break numbering.
        /// Runs inside the save transaction with UPDLOCK, HOLDLOCK.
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
        // Invoice Correction (InvoiceCorection.cs)
        // -----------------------------------------------------------------

        public DataTable GetInvoiceList()
        {
            return _db.ExecuteQuery("SELECT Id, InvoiceNo FROM dbo.InvoiceRegister ORDER BY Id DESC");
        }

        /// <summary>
        /// InvoiceCorection.com_InvoiceNo_SelectedIndexChanged_1 — explicit columns (legacy used IR.*, PS.*
        /// with ambiguous names); SupplyType filter (2, 4) preserved as in legacy.
        /// </summary>
        public DataRow? GetCorrectionDetails(int invoiceId)
        {
            DataTable dt = _db.ExecuteQuery(@"
                SELECT IR.Id, IR.FileNo, IR.InvoiceNo, IR.PhiliticBureauName, IR.IssueDate,
                       IR.Totalamount, IR.Remarks AS InvoiceRemarks,
                       PS.Address, PS.Supply_Date, PS.StampsQty, PS.FDCQty, PS.LeafletQty,
                       PS.FDCCQty, PS.PostmarkQty, PS.Remark AS SupplyRemark,
                       P.FDCPrice, P.LeafletPrice, P.PostmarkPrice,
                       F.FileNo AS FileNumber, F.FileSubject
                FROM dbo.InvoiceRegister IR
                LEFT JOIN dbo.PhilatelicSupply PS ON PS.InvoiceNo = IR.Id
                LEFT JOIN dbo.StockPrice P ON P.FileNo = IR.FileNo
                LEFT JOIN dbo.FileIndex F ON F.Id = IR.FileNo
                WHERE IR.Id = @id AND PS.SupplyType IN (2, 4)",
                new[] { new SqlParameter("@id", SqlDbType.Int) { Value = invoiceId } });

            return dt.Rows.Count > 0 ? dt.Rows[0] : null;
        }

        public bool InvoiceExists(int invoiceId)
        {
            object? count = _db.ExecuteScalar(
                "SELECT COUNT(*) FROM dbo.InvoiceRegister WHERE Id = @id",
                new[] { new SqlParameter("@id", SqlDbType.Int) { Value = invoiceId } });
            return count != null && count != DBNull.Value && Convert.ToInt32(count) > 0;
        }

        /// <summary>
        /// Transactional update of PhilatelicSupply (all rows with InvoiceNo = InvoiceRegister.Id) and
        /// InvoiceRegister. No change to FileNo / InvoiceNo / SupplyType.
        /// </summary>
        public int SaveCorrection(
            int invoiceId,
            int bureauId,
            DateTime issueDate,
            int stampsQty,
            int fdcQty,
            int leafletQty,
            int fdccQty,
            int postmarkQty,
            decimal totalAmount,
            string? remarks)
        {
            int irRows = 0;
            DateTime date = issueDate.Date;

            _db.ExecuteTransaction((con, tran) =>
            {
                using (SqlCommand cmd = new SqlCommand(@"
                    UPDATE dbo.PhilatelicSupply
                    SET Address = @ad, Supply_Date = @sd,
                        StampsQty = @sq, FDCQty = @fq, LeafletQty = @lq, FDCCQty = @fcq,
                        PostmarkQty = @pq, Remark = @remark
                    WHERE InvoiceNo = @in", con, tran))
                {
                    cmd.Parameters.Add("@in", SqlDbType.Int).Value = invoiceId;
                    cmd.Parameters.Add("@ad", SqlDbType.TinyInt).Value = Convert.ToByte(bureauId);
                    cmd.Parameters.Add("@sd", SqlDbType.Date).Value = date;
                    cmd.Parameters.Add("@sq", SqlDbType.SmallInt).Value = (short)stampsQty;
                    cmd.Parameters.Add("@fq", SqlDbType.SmallInt).Value = (short)fdcQty;
                    cmd.Parameters.Add("@lq", SqlDbType.SmallInt).Value = (short)leafletQty;
                    cmd.Parameters.Add("@fcq", SqlDbType.SmallInt).Value = (short)fdccQty;
                    cmd.Parameters.Add("@pq", SqlDbType.SmallInt).Value = (short)postmarkQty;
                    cmd.Parameters.Add("@remark", SqlDbType.NVarChar, 500).Value =
                        NullIfWhiteSpace(remarks) ?? (object)DBNull.Value;
                    int psRows = cmd.ExecuteNonQuery();
                    if (psRows == 0)
                        throw new InvalidOperationException("No PhilatelicSupply row found for the invoice.");
                }

                using (SqlCommand cmd = new SqlCommand(@"
                    UPDATE dbo.InvoiceRegister
                    SET PhiliticBureauName = @pn, IssueDate = @id,
                        Totalamount = @ta, Remarks = @remarks
                    WHERE Id = @in", con, tran))
                {
                    cmd.Parameters.Add("@in", SqlDbType.Int).Value = invoiceId;
                    cmd.Parameters.Add("@pn", SqlDbType.TinyInt).Value = Convert.ToByte(bureauId);
                    cmd.Parameters.Add("@id", SqlDbType.Date).Value = date;
                    SqlParameter total = cmd.Parameters.Add("@ta", SqlDbType.Decimal);
                    total.Precision = 9;
                    total.Scale = 2;
                    total.Value = decimal.Round(totalAmount, 2, MidpointRounding.AwayFromZero);
                    cmd.Parameters.Add("@remarks", SqlDbType.VarChar, 500).Value =
                        NullIfWhiteSpace(remarks) ?? (object)DBNull.Value;
                    irRows = cmd.ExecuteNonQuery();
                    if (irRows == 0)
                        throw new InvalidOperationException("InvoiceRegister row not found.");
                }

                return true;
            });

            return irRows;
        }

        // -----------------------------------------------------------------
        // Acknowledge Invoice (InvoiceAcknowlodge.cs)
        // -----------------------------------------------------------------

        /// <summary>
        /// Legacy LoadDataToGrid: invoices whose PendingInvoice.AcknowledgeStatus = @type
        /// (1 Accepted, 2 Pending; 3 All is never used by this form).
        /// </summary>
        public DataTable GetAcknowledgeGrid(int acknowledgeStatus)
        {
            return _db.ExecuteQuery(@"
                SELECT I.Id,
                       F.FileNo,
                       I.IssueDate,
                       I.InvoiceNo,
                       PB.PhilitelicBuearuName,
                       I.Totalamount,
                       A.AcknowledgeType,
                       PI.ReceivingDate,
                       PI.PageNoInFile,
                       PI.Remarks
                FROM dbo.InvoiceRegister I
                LEFT JOIN dbo.FileIndex F ON I.FileNo = F.Id
                LEFT JOIN dbo.PhilitelicBuearu PB ON I.PhiliticBureauName = PB.Id
                LEFT JOIN dbo.PendingInvoice PI ON I.Id = PI.InvoiceRegisterId
                LEFT JOIN dbo.AcknowldeType A ON PI.AcknowledgeStatus = A.ID
                WHERE A.ID = @type
                ORDER BY I.Id DESC",
                new[] { new SqlParameter("@type", SqlDbType.TinyInt) { Value = Convert.ToByte(acknowledgeStatus) } });
        }

        /// <summary>Legacy InvoiceToComboBox: invoices filtered by PendingInvoice.AcknowledgeStatus.</summary>
        public DataTable GetAcknowledgeInvoiceOptions(int acknowledgeStatus)
        {
            return _db.ExecuteQuery(@"
                SELECT I.Id, I.InvoiceNo, PI.InvoiceRegisterId, PI.AcknowledgeStatus
                FROM dbo.InvoiceRegister I
                INNER JOIN dbo.PendingInvoice PI ON PI.InvoiceRegisterId = I.Id
                WHERE PI.AcknowledgeStatus = @status
                ORDER BY I.Id DESC",
                new[] { new SqlParameter("@status", SqlDbType.TinyInt) { Value = Convert.ToByte(acknowledgeStatus) } });
        }

        /// <summary>cmb_InvoiceNo_SelectedIndexChanged: PendingInvoice detail for an invoice.</summary>
        public DataRow? GetAcknowledgeDetails(int invoiceId)
        {
            DataTable dt = _db.ExecuteQuery(
                "SELECT TOP 1 ReceivingDate, PageNoInFile, Remarks FROM dbo.PendingInvoice WHERE InvoiceRegisterId = @id ORDER BY Id DESC",
                new[] { new SqlParameter("@id", SqlDbType.Int) { Value = invoiceId } });
            return dt.Rows.Count > 0 ? dt.Rows[0] : null;
        }

        /// <summary>Legacy button1_Click (Save): acknowledge a pending invoice (status 1 = Accepted).</summary>
        public int AcknowledgeSave(int invoiceId, DateTime receivingDate, int? pageNo, string? remarks)
        {
            const string sql = @"
                UPDATE dbo.PendingInvoice
                SET ReceivingDate = @ackdate,
                    PageNoInFile = @pageno,
                    AcknowledgeStatus = @atype,
                    Remarks = @remark
                WHERE InvoiceRegisterId = @id";

            return _db.ExecuteNonQuery(sql, new[]
            {
                new SqlParameter("@id", SqlDbType.Int) { Value = invoiceId },
                new SqlParameter("@ackdate", SqlDbType.Date) { Value = receivingDate.Date },
                new SqlParameter("@pageno", SqlDbType.TinyInt) { Value = pageNo.HasValue ? (object)Convert.ToByte(pageNo.Value) : DBNull.Value },
                new SqlParameter("@atype", SqlDbType.TinyInt) { Value = (byte)1 },
                new SqlParameter("@remark", SqlDbType.NVarChar, 100) { Value = NullIfWhiteSpace(remarks) ?? (object)DBNull.Value }
            });
        }

        /// <summary>
        /// Legacy btn_update_Click — web rule (spec 04 §4.3 recommended): update the selected
        /// invoice's ReceivingDate / PageNoInFile / Remarks while keeping its current AcknowledgeStatus.
        /// </summary>
        public int AcknowledgeUpdate(int invoiceId, DateTime? receivingDate, int? pageNo, string? remarks, int acknowledgeStatus)
        {
            const string sql = @"
                UPDATE dbo.PendingInvoice
                SET ReceivingDate = @rd,
                    PageNoInFile = @pg,
                    AcknowledgeStatus = @as,
                    Remarks = @rmk
                WHERE InvoiceRegisterId = @id";

            return _db.ExecuteNonQuery(sql, new[]
            {
                new SqlParameter("@id", SqlDbType.Int) { Value = invoiceId },
                new SqlParameter("@rd", SqlDbType.Date) { Value = receivingDate.HasValue ? (object)receivingDate.Value.Date : DBNull.Value },
                new SqlParameter("@pg", SqlDbType.TinyInt) { Value = pageNo.HasValue ? (object)Convert.ToByte(pageNo.Value) : DBNull.Value },
                new SqlParameter("@as", SqlDbType.TinyInt) { Value = Convert.ToByte(acknowledgeStatus) },
                new SqlParameter("@rmk", SqlDbType.NVarChar, 100) { Value = NullIfWhiteSpace(remarks) ?? (object)DBNull.Value }
            });
        }

        // -----------------------------------------------------------------
        // Print Invoice / Invoice Register (InvoicePrint.cs)
        // -----------------------------------------------------------------

        public DataTable GetAcknowledgeTypes()
        {
            return _db.ExecuteQuery("SELECT ID, AcknowledgeType FROM dbo.AcknowldeType ORDER BY ID");
        }

        public DataTable GetDispatchTypes()
        {
            return _db.ExecuteQuery("SELECT ID, DispatchType FROM dbo.DispatchType ORDER BY ID");
        }

        public string? GetDispatchTypeName(int dispatchTypeId)
        {
            object? value = _db.ExecuteScalar(
                "SELECT DispatchType FROM dbo.DispatchType WHERE ID = @id",
                new[] { new SqlParameter("@id", SqlDbType.TinyInt) { Value = Convert.ToByte(dispatchTypeId) } });
            return value == null || value == DBNull.Value ? null : Convert.ToString(value);
        }

        /// <summary>
        /// InvoicePrint.exportBtn_Click "Print Single". Legacy bug fixes:
        /// - @dt now receives the selected DispatchType name (legacy passed the literal "ID");
        /// - PS.InvoiceNo = I.Id added so only the selected invoice's supply rows are returned.
        /// </summary>
        public DataTable GetSingleInvoiceRows(int invoiceId, string dispatchType)
        {
            return _db.ExecuteQuery(@"
                SELECT F.Id AS F_Id,
                       F.FileNo,
                       F.FileSubject,
                       P.Address AS BureauName,
                       I.InvoiceNo,
                       I.IssueDate,
                       @dt AS DispatchType,
                       I.Totalamount,
                       I.Remarks,
                       PR.FDCPrice,
                       PR.LeafletPrice,
                       PR.PostmarkPrice,
                       PS.StampsQty,
                       PS.FDCQty,
                       PS.LeafletQty,
                       PS.FDCCQty,
                       PS.PostmarkQty AS PostMarkQty
                FROM dbo.PhilatelicSupply PS
                INNER JOIN dbo.FileIndex F ON F.Id = PS.FileNo
                INNER JOIN dbo.StockPrice PR ON PR.FileNo = F.Id
                LEFT JOIN dbo.PhilitelicBuearu P ON P.Id = PS.Address
                INNER JOIN dbo.InvoiceRegister I ON I.FileNo = F.Id AND I.PhiliticBureauName = P.Id
                WHERE PS.SupplyType IN (2, 4)
                  AND I.Id = @id
                  AND PS.InvoiceNo = I.Id
                ORDER BY I.InvoiceNo ASC",
                new[]
                {
                    new SqlParameter("@id", SqlDbType.Int) { Value = invoiceId },
                    new SqlParameter("@dt", SqlDbType.NVarChar, 100) { Value = dispatchType }
                });
        }

        /// <summary>
        /// InvoicePrint.searchBtn_Click "Print Register". Legacy behaviour preserved:
        /// From/To are report header values only (no date filtering); status 3 = All (1 and 2).
        /// </summary>
        public DataTable GetInvoiceRegisterRows(int acknowledgeTypeId, DateTime fromDate, DateTime toDate)
        {
            return _db.ExecuteQuery(@"
                SELECT F.Id AS F_Id,
                       F.FileNo,
                       F.FileSubject,
                       P.Address,
                       I.InvoiceNo,
                       I.IssueDate,
                       I.Totalamount,
                       I.Remarks,
                       PI.AcknowledgeStatus,
                       A.AcknowledgeType,
                       @From AS FromDate,
                       @To AS ToDate
                FROM dbo.InvoiceRegister I
                INNER JOIN dbo.FileIndex F ON F.Id = I.FileNo
                LEFT JOIN dbo.PhilitelicBuearu P ON P.Id = I.PhiliticBureauName
                LEFT JOIN dbo.PendingInvoice PI ON PI.InvoiceRegisterId = I.Id
                LEFT JOIN dbo.AcknowldeType A ON PI.AcknowledgeStatus = A.ID
                WHERE (@id = 3 AND PI.AcknowledgeStatus IN (1, 2))
                   OR (PI.AcknowledgeStatus = @id)
                ORDER BY I.InvoiceNo ASC",
                new[]
                {
                    new SqlParameter("@id", SqlDbType.TinyInt) { Value = Convert.ToByte(acknowledgeTypeId) },
                    new SqlParameter("@From", SqlDbType.Date) { Value = fromDate.Date },
                    new SqlParameter("@To", SqlDbType.Date) { Value = toDate.Date }
                });
        }

        // -----------------------------------------------------------------
        // Pending Invoice / Reminder letter (PendingInvoicePrint.cs)
        // -----------------------------------------------------------------

        public DataTable GetReminderBureaus()
        {
            return _db.ExecuteQuery("SELECT Id, Address FROM dbo.PhilitelicBuearu WHERE Id <= 19 ORDER BY Id ASC");
        }

        public DataTable GetSignatureAuthorities()
        {
            return _db.ExecuteQuery("SELECT Id, SignatureAuthority FROM dbo.SignatureAuthority ORDER BY Id ASC");
        }

        public bool ReminderBureauExists(int bureauId)
        {
            object? count = _db.ExecuteScalar(
                "SELECT COUNT(*) FROM dbo.PhilitelicBuearu WHERE Id = @id AND Id <= 19",
                new[] { new SqlParameter("@id", SqlDbType.Int) { Value = bureauId } });
            return count != null && count != DBNull.Value && Convert.ToInt32(count) > 0;
        }

        public bool SignatureExists(int signatureId)
        {
            object? count = _db.ExecuteScalar(
                "SELECT COUNT(*) FROM dbo.SignatureAuthority WHERE Id = @id",
                new[] { new SqlParameter("@id", SqlDbType.Int) { Value = signatureId } });
            return count != null && count != DBNull.Value && Convert.ToInt32(count) > 0;
        }

        /// <summary>PendingInvoicePrint.btn_Print_Click: pending invoices (status 2) for one bureau.</summary>
        public DataTable GetPendingReminderRows(int bureauId)
        {
            return _db.ExecuteQuery(@"
                SELECT I.FileNo,
                       I.InvoiceNo,
                       I.PhiliticBureauName,
                       I.IssueDate,
                       I.Totalamount,
                       I.Remarks,
                       PI.InvoiceRegisterId,
                       P.Address,
                       F.FileNo AS FileDisplayNo,
                       F.FileSubject
                FROM dbo.InvoiceRegister I
                LEFT JOIN dbo.PendingInvoice PI ON I.Id = PI.InvoiceRegisterId
                LEFT JOIN dbo.PhilitelicBuearu P ON P.Id = I.PhiliticBureauName
                LEFT JOIN dbo.FileIndex F ON F.Id = I.FileNo
                WHERE I.PhiliticBureauName = @ad
                  AND PI.AcknowledgeStatus = 2
                ORDER BY I.InvoiceNo ASC",
                new[] { new SqlParameter("@ad", SqlDbType.TinyInt) { Value = Convert.ToByte(bureauId) } });
        }

        // -----------------------------------------------------------------
        // Helpers
        // -----------------------------------------------------------------

        private static string? NullIfWhiteSpace(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value;

        private static int IntValue(DataRow row, string column)
        {
            object value = row[column];
            return value == null || value == DBNull.Value ? 0 : Convert.ToInt32(value);
        }

        private static int? NullableIntValue(DataRow row, string column)
        {
            object value = row[column];
            return value == null || value == DBNull.Value ? null : Convert.ToInt32(value);
        }

        private static decimal DecimalValue(DataRow row, string column)
        {
            object value = row[column];
            return value == null || value == DBNull.Value ? 0m : Convert.ToDecimal(value);
        }

        private static string StringValue(DataRow row, string column)
        {
            object value = row[column];
            return value == null || value == DBNull.Value ? string.Empty : Convert.ToString(value) ?? string.Empty;
        }

        private static DateTime? NullableDateValue(DataRow row, string column)
        {
            object value = row[column];
            return value == null || value == DBNull.Value ? null : Convert.ToDateTime(value);
        }

        // -----------------------------------------------------------------
        // Row mappers used by the controller
        // -----------------------------------------------------------------

        public List<PSInvoiceAcknowledgeRow> MapAcknowledgeRows(DataTable dt)
        {
            var rows = new List<PSInvoiceAcknowledgeRow>();
            foreach (DataRow row in dt.Rows)
            {
                rows.Add(new PSInvoiceAcknowledgeRow
                {
                    Id = IntValue(row, "Id"),
                    FileNo = StringValue(row, "FileNo"),
                    IssueDate = NullableDateValue(row, "IssueDate"),
                    InvoiceNo = StringValue(row, "InvoiceNo"),
                    PhilitelicBuearuName = StringValue(row, "PhilitelicBuearuName"),
                    Totalamount = DecimalValue(row, "Totalamount"),
                    AcknowledgeType = StringValue(row, "AcknowledgeType"),
                    ReceivingDate = NullableDateValue(row, "ReceivingDate"),
                    PageNoInFile = NullableIntValue(row, "PageNoInFile"),
                    Remarks = StringValue(row, "Remarks")
                });
            }
            return rows;
        }

        public PSInvoiceSingleReportViewModel? MapSingleInvoiceReport(DataTable dt)
        {
            if (dt.Rows.Count == 0) return null;
            DataRow row = dt.Rows[0];
            return new PSInvoiceSingleReportViewModel
            {
                InvoiceRegisterId = IntValue(row, "F_Id"),
                FileId = IntValue(row, "F_Id"),
                FileNo = StringValue(row, "FileNo"),
                FileSubject = StringValue(row, "FileSubject"),
                BureauName = StringValue(row, "BureauName"),
                InvoiceNo = StringValue(row, "InvoiceNo"),
                IssueDate = NullableDateValue(row, "IssueDate") ?? DateTime.Today,
                DispatchType = StringValue(row, "DispatchType"),
                TotalAmount = DecimalValue(row, "Totalamount"),
                Remarks = StringValue(row, "Remarks"),
                FdcPrice = DecimalValue(row, "FDCPrice"),
                LeafletPrice = DecimalValue(row, "LeafletPrice"),
                PostmarkPrice = DecimalValue(row, "PostmarkPrice"),
                StampsQty = IntValue(row, "StampsQty"),
                FdcQty = IntValue(row, "FDCQty"),
                LeafletQty = IntValue(row, "LeafletQty"),
                FdccQty = IntValue(row, "FDCCQty"),
                PostmarkQty = IntValue(row, "PostmarkQty")
            };
        }

        public List<PSInvoiceRegisterRow> MapInvoiceRegisterRows(DataTable dt)
        {
            var rows = new List<PSInvoiceRegisterRow>();
            foreach (DataRow row in dt.Rows)
            {
                rows.Add(new PSInvoiceRegisterRow
                {
                    FId = IntValue(row, "F_Id"),
                    FileNo = StringValue(row, "FileNo"),
                    FileSubject = StringValue(row, "FileSubject"),
                    Address = StringValue(row, "Address"),
                    InvoiceNo = StringValue(row, "InvoiceNo"),
                    IssueDate = NullableDateValue(row, "IssueDate"),
                    Totalamount = DecimalValue(row, "Totalamount"),
                    Remarks = StringValue(row, "Remarks"),
                    AcknowledgeType = StringValue(row, "AcknowledgeType")
                });
            }
            return rows;
        }

        public List<PSInvoiceReminderRow> MapReminderRows(DataTable dt)
        {
            var rows = new List<PSInvoiceReminderRow>();
            foreach (DataRow row in dt.Rows)
            {
                rows.Add(new PSInvoiceReminderRow
                {
                    InvoiceNo = StringValue(row, "InvoiceNo"),
                    FileDisplayNo = StringValue(row, "FileDisplayNo"),
                    IssueDate = NullableDateValue(row, "IssueDate"),
                    FileSubject = StringValue(row, "FileSubject"),
                    Totalamount = DecimalValue(row, "Totalamount"),
                    Remarks = StringValue(row, "Remarks")
                });
            }
            return rows;
        }
    }
}
