using Microsoft.Data.SqlClient;
using SupplyBranchWeb.Helpers;
using System.Data;

namespace SupplyBranchWeb.DataAccess
{
    public sealed record PSCommAddInput(
        int FileId,
        DateOnly DateOfIssue,
        decimal StampPrice,
        decimal SouvenirPrice,
        decimal FDCPrice,
        decimal LeafletPrice,
        decimal PostmarkPrice,
        int StampDesignNo,
        int SouvenirDesignNo,
        int StampQty,
        int SouvenirQty,
        int FDCQty,
        int StampFCQty,
        int LeafletQty,
        int PostmarkQty,
        string? Remarks);

    public sealed record PSCommCreateResult(int IssueId, string IssueNo);

    public sealed record PSCommEditInput(
        int IssueId,
        DateOnly DateOfIssue,
        decimal StampPrice,
        decimal SouvenirPrice,
        decimal FDCPrice,
        decimal LeafletPrice,
        decimal PostmarkPrice,
        int StampDesignNo,
        int SouvenirDesignNo,
        int StampQty,
        int SouvenirQty,
        int FDCQty,
        int StampFCQty,
        int LeafletQty,
        int PostmarkQty,
        string? Remarks,
        string FileSubject,
        string? StampImagePath,
        string? SouvenirImagePath,
        int FileId,
        string IssueNoText);

    /// <summary>
    /// Comm Details data access - converted from WinForms Form1.cs (Add),
    /// IssueCorrection.cs (Edit/Update) and SearchComm.cs (Search).
    /// Uses the existing SupplyDB database via DBHelper.
    /// </summary>
    public sealed class PSCommDAL
    {
        private readonly DBHelper _db;

        public PSCommDAL(DBHelper db)
        {
            _db = db;
        }

        // -----------------------------------------------------------------
        // Add (Form1)
        // -----------------------------------------------------------------

        public DataTable GetPendingFiles()
        {
            return _db.ExecuteQuery(@"
                SELECT Id, FileNo, FileSubject, FileType
                FROM dbo.FileIndex
                WHERE FileType IN (1, 2, 3, 4) AND Status = 2
                ORDER BY Id DESC");
        }

        public DataRow? GetPendingFile(int fileId)
        {
            DataTable dt = _db.ExecuteQuery(@"
                SELECT Id, FileNo, FileSubject, FileType
                FROM dbo.FileIndex
                WHERE Id = @Id AND FileType IN (1, 2, 3, 4) AND Status = 2",
                new[] { new SqlParameter("@Id", SqlDbType.Int) { Value = fileId } });
            return dt.Rows.Count > 0 ? dt.Rows[0] : null;
        }

        /// <summary>Port of dateOfIssuePicker_ValueChanged: COUNT(*) + 1 for the issue-date year.</summary>
        public string GetNextIssueNumber(int year)
        {
            object? count = _db.ExecuteScalar(
                "SELECT COUNT(*) + 1 FROM dbo.CommStamp WHERE YEAR(DateOfIssue) = @Year",
                new[] { new SqlParameter("@Year", SqlDbType.Int) { Value = year } });

            int next = count == null || count == DBNull.Value ? 1 : Convert.ToInt32(count);
            return next + "-" + year;
        }

        /// <summary>
        /// Port of Form1 save: inserts CommStamp, Design, StockPrice, StockPhilQuantity, StampImage
        /// and sets FileIndex.Status = 1 in one transaction. The issue number is recomputed
        /// inside the transaction (COUNT(*) + 1 for the year, same as the desktop form).
        /// </summary>
        public PSCommCreateResult CreateIssue(PSCommAddInput input)
        {
            PSCommCreateResult? result = null;

            _db.ExecuteTransaction((con, tx) =>
            {
                int next = 1;
                using (SqlCommand countCmd = new SqlCommand(
                    "SELECT COUNT(*) + 1 FROM dbo.CommStamp WITH (UPDLOCK, HOLDLOCK) WHERE YEAR(DateOfIssue) = @Year", con, tx))
                {
                    countCmd.Parameters.Add("@Year", SqlDbType.Int).Value = input.DateOfIssue.Year;
                    object? scalar = countCmd.ExecuteScalar();
                    next = scalar == null || scalar == DBNull.Value ? 1 : Convert.ToInt32(scalar);
                }

                string issueNo = next + "-" + input.DateOfIssue.Year;
                string remarks = input.Remarks ?? string.Empty;

                // 1) CommStamp (identity IssueId returned)
                int newIssueId;
                using (SqlCommand cmd = new SqlCommand(@"
                    INSERT INTO dbo.CommStamp (IssueNo, FileNo, DateOfIssue, Remarks)
                    OUTPUT INSERTED.IssueId
                    VALUES (@IssueNo, @FileNo, @DateOfIssue, @Remarks)", con, tx))
                {
                    cmd.Parameters.Add("@IssueNo", SqlDbType.NVarChar, 50).Value = issueNo;
                    cmd.Parameters.Add("@FileNo", SqlDbType.Int).Value = input.FileId;
                    cmd.Parameters.Add("@DateOfIssue", SqlDbType.Date).Value = input.DateOfIssue.ToDateTime(TimeOnly.MinValue);
                    cmd.Parameters.Add("@Remarks", SqlDbType.NVarChar, 1000).Value = Truncate(remarks, 1000);
                    newIssueId = Convert.ToInt32(cmd.ExecuteScalar());
                }

                // 2) Design (IssueNo stores CommStamp.IssueId)
                using (SqlCommand cmd = new SqlCommand(@"
                    INSERT INTO dbo.Design (IssueNo, StampDesignNo, SouvenirDesignNo, DesignRemark)
                    VALUES (@ino, @sd, @svd, @dremark)", con, tx))
                {
                    cmd.Parameters.Add("@ino", SqlDbType.Int).Value = newIssueId;
                    cmd.Parameters.Add("@sd", SqlDbType.TinyInt).Value = input.StampDesignNo;
                    cmd.Parameters.Add("@svd", SqlDbType.TinyInt).Value = input.SouvenirDesignNo;
                    cmd.Parameters.Add("@dremark", SqlDbType.NVarChar, 1000).Value = Truncate(remarks, 1000);
                    cmd.ExecuteNonQuery();
                }

                // 3) StockPrice
                using (SqlCommand cmd = new SqlCommand(@"
                    INSERT INTO dbo.StockPrice (FileNo, StampPrice, SouvenirPrice, FDCPrice, LeafletPrice, PostmarkPrice, Remark)
                    VALUES (@FileID, @SP, @SvP, @FP, @LP, @PP, @Rem)", con, tx))
                {
                    cmd.Parameters.Add("@FileID", SqlDbType.Int).Value = input.FileId;
                    cmd.Parameters.Add(Money("@SP", input.StampPrice));
                    cmd.Parameters.Add(Money("@SvP", input.SouvenirPrice));
                    cmd.Parameters.Add(Money("@FP", input.FDCPrice));
                    cmd.Parameters.Add(Money("@LP", input.LeafletPrice));
                    cmd.Parameters.Add(Money("@PP", input.PostmarkPrice));
                    cmd.Parameters.Add("@Rem", SqlDbType.NVarChar, 400).Value = Truncate(remarks, 400);
                    cmd.ExecuteNonQuery();
                }

                // 4) StockPhilQuantity
                using (SqlCommand cmd = new SqlCommand(@"
                    INSERT INTO dbo.StockPhilQuantity (FileNo, StampQty, SouvenirQty, FDCQty, StampFCQty, LeafletQty, PostMarkQty)
                    VALUES (@FileID, @SQ, @SvQ, @FQ, @SFCQ, @LQ, @PQ)", con, tx))
                {
                    cmd.Parameters.Add("@FileID", SqlDbType.Int).Value = input.FileId;
                    cmd.Parameters.Add("@SQ", SqlDbType.Int).Value = input.StampQty;
                    cmd.Parameters.Add("@SvQ", SqlDbType.Int).Value = input.SouvenirQty;
                    cmd.Parameters.Add("@FQ", SqlDbType.Int).Value = input.FDCQty;
                    cmd.Parameters.Add("@SFCQ", SqlDbType.Int).Value = input.StampFCQty;
                    cmd.Parameters.Add("@LQ", SqlDbType.Int).Value = input.LeafletQty;
                    cmd.Parameters.Add("@PQ", SqlDbType.Int).Value = input.PostmarkQty;
                    cmd.ExecuteNonQuery();
                }

                // 5) File becomes Issued
                using (SqlCommand cmd = new SqlCommand("UPDATE dbo.FileIndex SET Status = 1 WHERE Id = @Id", con, tx))
                {
                    cmd.Parameters.Add("@Id", SqlDbType.Int).Value = input.FileId;
                    cmd.ExecuteNonQuery();
                }

                // 6) StampImage placeholder row (keyed by issue number text)
                using (SqlCommand cmd = new SqlCommand("INSERT INTO dbo.StampImage (IssueNo) VALUES (@IssueNo)", con, tx))
                {
                    cmd.Parameters.Add("@IssueNo", SqlDbType.NVarChar, 100).Value = issueNo;
                    cmd.ExecuteNonQuery();
                }

                result = new PSCommCreateResult(newIssueId, issueNo);
                return true;
            });

            return result!;
        }

        // -----------------------------------------------------------------
        // Edit / Update (IssueCorrection)
        // -----------------------------------------------------------------

        public DataTable GetIssueList()
        {
            return _db.ExecuteQuery("SELECT IssueId, IssueNo FROM dbo.CommStamp ORDER BY IssueId DESC");
        }

        /// <summary>Joined detail query from IssueCorrection.issuNoCmb_SelectedIndexChanged.</summary>
        public DataRow? GetIssueDetails(int issueId)
        {
            DataTable dt = _db.ExecuteQuery(@"
                SELECT C.IssueId, C.FileNo, C.DateOfIssue, C.IssueNo, C.Remarks AS CommRemarks,
                       P.StampPrice, P.SouvenirPrice, P.FDCPrice, P.LeafletPrice, P.PostmarkPrice,
                       Q.StampQty, Q.SouvenirQty, Q.FDCQty, Q.StampFCQty, Q.LeafletQty, Q.PostMarkQty,
                       D.StampDesignNo, D.SouvenirDesignNo, F.FileType,
                       S.StampImagePath, S.SouvenirImagePath,
                       F.FileSubject, F.FileNo AS FileNumber
                FROM dbo.CommStamp C
                LEFT JOIN dbo.StockPrice P ON C.FileNo = P.FileNo
                LEFT JOIN dbo.StockPhilQuantity Q ON C.FileNo = Q.FileNo
                LEFT JOIN dbo.Design D ON C.IssueId = D.IssueNo
                LEFT JOIN dbo.FileIndex F ON C.FileNo = F.Id
                LEFT JOIN dbo.StampImage S ON C.IssueNo = S.IssueNo
                WHERE C.IssueId = @IssueId",
                new[] { new SqlParameter("@IssueId", SqlDbType.Int) { Value = issueId } });

            return dt.Rows.Count > 0 ? dt.Rows[0] : null;
        }

        public DataRow? GetIssueForUpdate(int issueId)
        {
            DataTable dt = _db.ExecuteQuery(
                "SELECT IssueId, IssueNo, FileNo FROM dbo.CommStamp WHERE IssueId = @IssueId",
                new[] { new SqlParameter("@IssueId", SqlDbType.Int) { Value = issueId } });
            return dt.Rows.Count > 0 ? dt.Rows[0] : null;
        }

        /// <summary>
        /// Port of IssueCorrection save: same six statements in the same order.
        /// Design, StockPrice, StockPhilQuantity and StampImage are upserted if missing so that
        /// the 44 legacy issues without a Design row can still be corrected (legacy silently
        /// reported success while updating 0 rows).
        /// </summary>
        public void UpdateIssue(PSCommEditInput input)
        {
            string remarks = input.Remarks ?? string.Empty;
            string fileSubject = input.FileSubject ?? string.Empty;

            _db.ExecuteTransaction((con, tx) =>
            {
                // 1) CommStamp (date + remarks only)
                using (SqlCommand cmd = new SqlCommand(
                    "UPDATE dbo.CommStamp SET DateOfIssue = @Dt, Remarks = @Rm WHERE IssueId = @IsID", con, tx))
                {
                    cmd.Parameters.Add("@Dt", SqlDbType.Date).Value = input.DateOfIssue.ToDateTime(TimeOnly.MinValue);
                    cmd.Parameters.Add("@Rm", SqlDbType.NVarChar, 1000).Value = Truncate(remarks, 1000);
                    cmd.Parameters.Add("@IsID", SqlDbType.Int).Value = input.IssueId;
                    cmd.ExecuteNonQuery();
                }

                // 2) Design (design numbers only; Design.IssueNo = CommStamp.IssueId)
                using (SqlCommand cmd = new SqlCommand(@"
                    IF EXISTS (SELECT 1 FROM dbo.Design WHERE IssueNo = @IsID)
                        UPDATE dbo.Design SET StampDesignNo = @SD, SouvenirDesignNo = @SvD WHERE IssueNo = @IsID
                    ELSE
                        INSERT INTO dbo.Design (IssueNo, StampDesignNo, SouvenirDesignNo, DesignRemark)
                        VALUES (@IsID, @SD, @SvD, NULL)", con, tx))
                {
                    cmd.Parameters.Add("@SD", SqlDbType.TinyInt).Value = input.StampDesignNo;
                    cmd.Parameters.Add("@SvD", SqlDbType.TinyInt).Value = input.SouvenirDesignNo;
                    cmd.Parameters.Add("@IsID", SqlDbType.Int).Value = input.IssueId;
                    cmd.ExecuteNonQuery();
                }

                // 3) StockPrice (prices only; Remark untouched)
                using (SqlCommand cmd = new SqlCommand(@"
                    IF EXISTS (SELECT 1 FROM dbo.StockPrice WHERE FileNo = @FID)
                        UPDATE dbo.StockPrice
                        SET StampPrice = @SP, SouvenirPrice = @SvP, FDCPrice = @FP,
                            LeafletPrice = @LP, PostmarkPrice = @PP
                        WHERE FileNo = @FID
                    ELSE
                        INSERT INTO dbo.StockPrice (FileNo, StampPrice, SouvenirPrice, FDCPrice, LeafletPrice, PostmarkPrice, Remark)
                        VALUES (@FID, @SP, @SvP, @FP, @LP, @PP, N'')", con, tx))
                {
                    cmd.Parameters.Add(Money("@SP", input.StampPrice));
                    cmd.Parameters.Add(Money("@SvP", input.SouvenirPrice));
                    cmd.Parameters.Add(Money("@FP", input.FDCPrice));
                    cmd.Parameters.Add(Money("@LP", input.LeafletPrice));
                    cmd.Parameters.Add(Money("@PP", input.PostmarkPrice));
                    cmd.Parameters.Add("@FID", SqlDbType.Int).Value = input.FileId;
                    cmd.ExecuteNonQuery();
                }

                // 4) StockPhilQuantity (quantities only)
                using (SqlCommand cmd = new SqlCommand(@"
                    IF EXISTS (SELECT 1 FROM dbo.StockPhilQuantity WHERE FileNo = @FID)
                        UPDATE dbo.StockPhilQuantity
                        SET StampQty = @SQ, SouvenirQty = @SvQ, FDCQty = @FQ, StampFCQty = @SFQ,
                            LeafletQty = @LQ, PostMarkQty = @PQ
                        WHERE FileNo = @FID
                    ELSE
                        INSERT INTO dbo.StockPhilQuantity (FileNo, StampQty, SouvenirQty, FDCQty, StampFCQty, LeafletQty, PostMarkQty)
                        VALUES (@FID, @SQ, @SvQ, @FQ, @SFQ, @LQ, @PQ)", con, tx))
                {
                    cmd.Parameters.Add("@SQ", SqlDbType.Int).Value = input.StampQty;
                    cmd.Parameters.Add("@SvQ", SqlDbType.Int).Value = input.SouvenirQty;
                    cmd.Parameters.Add("@FQ", SqlDbType.Int).Value = input.FDCQty;
                    cmd.Parameters.Add("@SFQ", SqlDbType.Int).Value = input.StampFCQty;
                    cmd.Parameters.Add("@LQ", SqlDbType.Int).Value = input.LeafletQty;
                    cmd.Parameters.Add("@PQ", SqlDbType.Int).Value = input.PostmarkQty;
                    cmd.Parameters.Add("@FID", SqlDbType.Int).Value = input.FileId;
                    cmd.ExecuteNonQuery();
                }

                // 5) StampImage (paths; keyed by issue number text)
                using (SqlCommand cmd = new SqlCommand(@"
                    IF EXISTS (SELECT 1 FROM dbo.StampImage WHERE IssueNo = @IsNo)
                        UPDATE dbo.StampImage SET StampImagePath = @stamppath, SouvenirImagePath = @souvenirpath
                        WHERE IssueNo = @IsNo
                    ELSE
                        INSERT INTO dbo.StampImage (IssueNo, StampImagePath, SouvenirImagePath)
                        VALUES (@IsNo, @stamppath, @souvenirpath)", con, tx))
                {
                    cmd.Parameters.Add("@stamppath", SqlDbType.NVarChar, 500).Value = (object?)input.StampImagePath ?? DBNull.Value;
                    cmd.Parameters.Add("@souvenirpath", SqlDbType.NVarChar, 500).Value = (object?)input.SouvenirImagePath ?? DBNull.Value;
                    cmd.Parameters.Add("@IsNo", SqlDbType.NVarChar, 100).Value = input.IssueNoText;
                    cmd.ExecuteNonQuery();
                }

                // 6) FileIndex (file subject only)
                using (SqlCommand cmd = new SqlCommand("UPDATE dbo.FileIndex SET FileSubject = @FS WHERE Id = @FID", con, tx))
                {
                    cmd.Parameters.Add("@FS", SqlDbType.NVarChar, 510).Value = Truncate(fileSubject, 510);
                    cmd.Parameters.Add("@FID", SqlDbType.Int).Value = input.FileId;
                    cmd.ExecuteNonQuery();
                }

                return true;
            });
        }

        // -----------------------------------------------------------------
        // Search (SearchComm)
        // -----------------------------------------------------------------

        /// <summary>
        /// Port of SearchComm.SearchData: text is matched against FileNo, FileSubject and IssueNo;
        /// the date range is inclusive of the To-date end of day.
        /// Deterministic ordering added (legacy SQL had no ORDER BY).
        /// </summary>
        public List<Models.PSCommSearchRow> SearchIssues(string? searchTerm, DateTime fromDate, DateTime toDate)
        {
            string pattern = "%" + (searchTerm ?? string.Empty) + "%";

            DataTable dt = _db.ExecuteQuery(@"
                SELECT c.IssueId, c.IssueNo, c.DateOfIssue,
                       f.FileNo AS FileNumber, t.FileType AS IssueType,
                       f.FileSubject, p.StampPrice, p.SouvenirPrice, c.Remarks,
                       s.StampImagePath, s.SouvenirImagePath
                FROM dbo.CommStamp c
                INNER JOIN dbo.FileIndex f ON c.FileNo = f.Id
                LEFT JOIN dbo.StockPrice p ON c.FileNo = p.FileNo
                LEFT JOIN dbo.FileType t ON f.FileType = t.Id
                LEFT JOIN dbo.StampImage s ON c.IssueNo = s.IssueNo
                WHERE (c.DateOfIssue BETWEEN @fromDate AND @toDate)
                  AND (f.FileNo LIKE @search OR f.FileSubject LIKE @search OR c.IssueNo LIKE @search)
                ORDER BY c.DateOfIssue DESC, c.IssueId DESC",
                new[]
                {
                    new SqlParameter("@search", SqlDbType.NVarChar, 300) { Value = pattern },
                    new SqlParameter("@fromDate", SqlDbType.DateTime) { Value = fromDate.Date },
                    new SqlParameter("@toDate", SqlDbType.DateTime) { Value = toDate.Date.AddDays(1).AddTicks(-1) }
                });

            var rows = new List<Models.PSCommSearchRow>(dt.Rows.Count);
            foreach (DataRow row in dt.Rows)
            {
                rows.Add(new Models.PSCommSearchRow
                {
                    IssueId = Convert.ToInt32(row["IssueId"]),
                    IssueNo = Convert.ToString(row["IssueNo"]) ?? string.Empty,
                    DateOfIssue = Convert.ToDateTime(row["DateOfIssue"]),
                    FileNumber = Convert.ToString(row["FileNumber"]) ?? string.Empty,
                    IssueType = row["IssueType"] == DBNull.Value ? null : Convert.ToString(row["IssueType"]),
                    FileSubject = Convert.ToString(row["FileSubject"]) ?? string.Empty,
                    StampPrice = row["StampPrice"] == DBNull.Value ? null : Convert.ToDecimal(row["StampPrice"]),
                    SouvenirPrice = row["SouvenirPrice"] == DBNull.Value ? null : Convert.ToDecimal(row["SouvenirPrice"]),
                    Remarks = row["Remarks"] == DBNull.Value ? null : Convert.ToString(row["Remarks"]),
                    StampImagePath = row["StampImagePath"] == DBNull.Value ? null : Convert.ToString(row["StampImagePath"]),
                    SouvenirImagePath = row["SouvenirImagePath"] == DBNull.Value ? null : Convert.ToString(row["SouvenirImagePath"])
                });
            }

            return rows;
        }

        /// <summary>
        /// Idempotent schema requirements for Comm Details (see Docs/ps-branch/schema-patches.sql):
        /// dbo.StampImage must exist (referenced by the legacy forms but missing from the DB)
        /// and Design.DesignRemark must be wide enough to hold the remarks box.
        /// </summary>
        public void EnsureSchema()
        {
            object? stampImage = _db.ExecuteScalar("SELECT OBJECT_ID(N'dbo.StampImage', N'U')");
            if (stampImage == null || stampImage == DBNull.Value)
            {
                _db.ExecuteNonQuery(@"
                    CREATE TABLE dbo.StampImage
                    (
                        IssueNo           nvarchar(100) NOT NULL,
                        StampImagePath    nvarchar(500) NULL,
                        SouvenirImagePath nvarchar(500) NULL,
                        CONSTRAINT PK_StampImage PRIMARY KEY (IssueNo)
                    )");
            }

            DataTable column = _db.ExecuteQuery(@"
                SELECT TYPE_NAME(system_type_id) AS TypeName, max_length
                FROM sys.columns
                WHERE object_id = OBJECT_ID(N'dbo.Design') AND name = N'DesignRemark'");

            if (column.Rows.Count > 0)
            {
                string typeName = Convert.ToString(column.Rows[0]["TypeName"]) ?? string.Empty;
                int maxLength = Convert.ToInt32(column.Rows[0]["max_length"]);
                if (!typeName.Equals("nvarchar", StringComparison.OrdinalIgnoreCase) || maxLength < 2000)
                    _db.ExecuteNonQuery("ALTER TABLE dbo.Design ALTER COLUMN DesignRemark nvarchar(1000) NULL");
            }
        }

        private static SqlParameter Money(string name, decimal value) => new SqlParameter(name, SqlDbType.Decimal)
        {
            Precision = 10,
            Scale = 2,
            Value = value
        };

        private static string Truncate(string value, int maxLength) =>
            value.Length <= maxLength ? value : value.Substring(0, maxLength);
    }
}
