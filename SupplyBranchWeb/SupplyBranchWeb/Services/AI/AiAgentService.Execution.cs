using System.Data;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using SupplyBranchWeb.Helpers;

namespace SupplyBranchWeb.Services.AI
{
    public sealed partial class AiAgentService
    {
        private const int CommandTimeoutSeconds = 10;
        private const int MaxDraftValues = 40;

        private static readonly Regex SafeIdentifierRegex = new(
            @"^[A-Za-z_][A-Za-z0-9_]*$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private sealed class DraftBuildResult
        {
            public AiAgentDraft? Draft { get; init; }
            public string ErrorCode { get; init; } = string.Empty;
            public string ErrorMessage { get; init; } = string.Empty;
        }

        private sealed class ConfirmExecutionResult
        {
            public string Outcome { get; init; } = "error";
            public string Message { get; init; } = string.Empty;
            public int Rows { get; init; }
        }

        private sealed class BoundValue
        {
            public AiDbColumn Column { get; init; } = null!;
            public object? Typed { get; init; }
            public bool IsNull { get; init; }
            public bool IsSecret { get; init; }
            public string StoredText { get; init; } = string.Empty;
        }

        private sealed class RowLookupResult
        {
            public string Outcome { get; init; } = "ok";
            public string Message { get; init; } = string.Empty;
            public List<AiAgentValue> OldValues { get; init; } = new();
        }

        // ------------------------------------------------------------------
        // Draft preparation: fresh database validation before showing the card
        // ------------------------------------------------------------------

        private DraftBuildResult BuildDraftFromPlan(AiDatabaseCatalog catalog, AiAgentPlanResult plan)
        {
            AiDbRelation relation = plan.Relation ?? throw new InvalidOperationException("Relation missing.");
            try
            {
                using SqlConnection con = _db.GetConnection();
                con.Open();

                var draftValues = new List<AiAgentValue>();
                foreach (AiAgentPlanValue value in plan.Values)
                {
                    draftValues.Add(new AiAgentValue
                    {
                        Column = value.Column.Name,
                        // A new password is hashed immediately; the card masks it and never shows the hash.
                        Value = value.IsNull ? "NULL" : value.StoredText,
                        IsSecret = value.IsSecret,
                        IsNull = value.IsNull
                    });
                }

                var draftKey = new List<AiAgentValue>();
                var oldValues = new List<AiAgentValue>();
                if (plan.Operation == "update")
                {
                    draftKey = plan.Key
                        .Select(k => new AiAgentValue
                        {
                            Column = k.Column.Name,
                            Value = k.IsNull ? "NULL" : k.StoredText,
                            IsNull = k.IsNull
                        })
                        .ToList();

                    var keyBound = plan.Key
                        .Select(k => new BoundValue
                        {
                            Column = k.Column,
                            Typed = k.TypedValue,
                            IsNull = k.IsNull,
                            StoredText = k.StoredText
                        })
                        .ToList();
                    var changeColumns = plan.Values.Select(v => v.Column).Where(c => !c.IsSensitive).ToList();

                    RowLookupResult lookup = CheckUpdateRow(con, null, relation, keyBound, changeColumns);
                    if (lookup.Outcome != "ok")
                        return new DraftBuildResult { ErrorCode = lookup.Outcome, ErrorMessage = lookup.Message };
                    oldValues = lookup.OldValues;
                }

                var valuesBound = plan.Values
                    .Select(v => new BoundValue
                    {
                        Column = v.Column,
                        Typed = v.TypedValue,
                        IsNull = v.IsNull,
                        IsSecret = v.IsSecret,
                        StoredText = v.StoredText
                    })
                    .ToList();

                string? fkError = CheckForeignKeys(con, null, catalog, relation, valuesBound);
                if (fkError != null)
                    return new DraftBuildResult { ErrorCode = "foreign_key_missing", ErrorMessage = fkError };

                var draft = new AiAgentDraft
                {
                    Operation = plan.Operation,
                    Table = relation.Name,
                    Summary = plan.Summary,
                    Values = draftValues,
                    Key = draftKey,
                    OldValues = oldValues
                };
                return new DraftBuildResult { Draft = draft };
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    "AI agent validation query failed for {Operation} {Table}: {Message}",
                    plan.Operation, relation.Name, ex.Message);
                return new DraftBuildResult { ErrorCode = "check_failed", ErrorMessage = CheckFailedReply };
            }
        }

        // ------------------------------------------------------------------
        // Explicit Confirm: re-validate everything with fresh data, then save
        // ------------------------------------------------------------------

        private ConfirmExecutionResult ExecuteConfirmed(AiDatabaseCatalog catalog, AiAgentDraft draft)
        {
            string operation = draft.IsUpdate ? "update" : "insert";
            if (!catalog.Relations.TryGetValue(draft.Table ?? string.Empty, out AiDbRelation? relation) ||
                relation.IsView)
            {
                return Fail("validation_failed", "The table in this draft is no longer writable. Nothing was saved.");
            }

            // ---------- re-bind and re-validate the draft values ----------
            var values = new List<BoundValue>();
            var valueNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (draft.Values.Count == 0 || draft.Values.Count > MaxDraftValues)
                return Fail("validation_failed", "The draft has no valid fields to save. Nothing was saved.");

            foreach (AiAgentValue item in draft.Values)
            {
                if (!TryBindDraftValue(relation, item, out BoundValue? bound, out string errorCode))
                    return Fail(errorCode, ValidationFailMessage(errorCode));
                if (!valueNames.Add(bound!.Column.Name))
                    return Fail("validation_failed", "The draft contains duplicate columns. Nothing was saved.");
                values.Add(bound);
            }

            var keys = new List<BoundValue>();
            if (operation == "update")
            {
                var keyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (AiAgentValue item in draft.Key)
                {
                    if (!TryBindKeyValue(relation, item, out BoundValue? bound, out string errorCode))
                        return Fail(errorCode, ValidationFailMessage(errorCode));
                    if (!keyNames.Add(bound!.Column.Name))
                        return Fail("validation_failed", "The draft contains duplicate key columns. Nothing was saved.");
                    keys.Add(bound);
                }
                if (keys.Count == 0)
                    return Fail("validation_failed", "The draft has no key to find the record. Nothing was saved.");
                if (relation.PrimaryKey.Count > 0 && relation.PrimaryKey.Any(pk => !keyNames.Contains(pk)))
                    return Fail("validation_failed", "The draft key is missing a primary key column. Nothing was saved.");
                foreach (BoundValue value in values)
                {
                    if (keyNames.Contains(value.Column.Name) ||
                        relation.PrimaryKey.Contains(value.Column.Name, StringComparer.OrdinalIgnoreCase))
                    {
                        return Fail("validation_failed", "The draft tries to change a key column. Nothing was saved.");
                    }
                }
            }
            else
            {
                foreach (AiDbColumn column in relation.Columns)
                {
                    if (column.IsIdentity || column.IsComputed || column.IsRowVersion || column.IsNullable || column.HasDefault)
                        continue;
                    if (column.IsSensitive && !AiAgentPlanBuilder.IsWritablePassword(relation, column))
                        return Fail("sensitive_column", "Restricted columns cannot be saved through the assistant. Nothing was saved.");
                    if (!valueNames.Contains(column.Name))
                        return Fail("missing_required", ValidationFailMessage("missing_required"));
                }
            }

            try
            {
                using SqlConnection con = _db.GetConnection();
                con.Open();
                using SqlTransaction tx = con.BeginTransaction(IsolationLevel.ReadCommitted);

                // Fresh foreign-key check inside the transaction.
                string? fkError = CheckForeignKeys(con, tx, catalog, relation, values);
                if (fkError != null)
                {
                    tx.Rollback();
                    return Fail("validation_failed", fkError);
                }

                if (operation == "update")
                {
                    RowLookupResult lookup = CheckUpdateRow(con, tx, relation, keys, Array.Empty<AiDbColumn>());
                    if (lookup.Outcome != "ok")
                    {
                        tx.Rollback();
                        return Fail("validation_failed", lookup.Message);
                    }

                    var sql = new StringBuilder();
                    sql.Append("UPDATE ").Append(Qualified(relation.Name)).Append(" SET ");
                    var cmd = new SqlCommand { Connection = con, Transaction = tx, CommandTimeout = CommandTimeoutSeconds };
                    for (int i = 0; i < values.Count; i++)
                    {
                        if (i > 0) sql.Append(", ");
                        string name = "@v" + i.ToString(CultureInfo.InvariantCulture);
                        sql.Append('[').Append(values[i].Column.Name).Append("] = ").Append(name);
                        AddTypedParameter(cmd, name, values[i].Column, values[i].Typed);
                    }
                    sql.Append(" WHERE ");
                    for (int i = 0; i < keys.Count; i++)
                    {
                        if (i > 0) sql.Append(" AND ");
                        string name = "@k" + i.ToString(CultureInfo.InvariantCulture);
                        sql.Append('[').Append(keys[i].Column.Name).Append("] = ").Append(name);
                        AddTypedParameter(cmd, name, keys[i].Column, keys[i].Typed);
                    }
                    sql.Append("; SELECT @@ROWCOUNT;");

                    using (cmd)
                    {
                        cmd.CommandText = sql.ToString();
                        object? affected = cmd.ExecuteScalar();
                        int affectedRows = affected == null || affected is DBNull
                            ? 0
                            : Convert.ToInt32(affected, CultureInfo.InvariantCulture);
                        if (affectedRows != 1)
                        {
                            tx.Rollback();
                            return affectedRows == 0
                                ? Fail("validation_failed", "The record to update was not found anymore. Nothing was saved.")
                                : Fail("validation_failed", "More than one record matched the draft key. Nothing was saved.");
                        }
                    }

                    tx.Commit();
                    return new ConfirmExecutionResult
                    {
                        Outcome = "ok",
                        Rows = 1,
                        Message = $"Record updated in {relation.Name} (1 row). Saved after your confirmation."
                    };
                }
                else
                {
                    var sql = new StringBuilder();
                    sql.Append("INSERT INTO ").Append(Qualified(relation.Name)).Append(" (");
                    for (int i = 0; i < values.Count; i++)
                    {
                        if (i > 0) sql.Append(", ");
                        sql.Append('[').Append(values[i].Column.Name).Append(']');
                    }
                    sql.Append(") VALUES (");
                    var cmd = new SqlCommand { Connection = con, Transaction = tx, CommandTimeout = CommandTimeoutSeconds };
                    for (int i = 0; i < values.Count; i++)
                    {
                        if (i > 0) sql.Append(", ");
                        string name = "@v" + i.ToString(CultureInfo.InvariantCulture);
                        sql.Append(name);
                        AddTypedParameter(cmd, name, values[i].Column, values[i].Typed);
                    }
                    sql.Append("); SELECT CAST(SCOPE_IDENTITY() AS bigint);");

                    long? newId = null;
                    using (cmd)
                    {
                        cmd.CommandText = sql.ToString();
                        object? scalar = cmd.ExecuteScalar();
                        if (scalar != null && scalar is not DBNull)
                        {
                            try { newId = Convert.ToInt64(scalar, CultureInfo.InvariantCulture); }
                            catch (Exception) { newId = null; }
                        }
                    }

                    tx.Commit();
                    string idText = newId.HasValue ? $" (new ID: {newId.Value.ToString(CultureInfo.InvariantCulture)})" : string.Empty;
                    return new ConfirmExecutionResult
                    {
                        Outcome = "ok",
                        Rows = 1,
                        Message = $"New record added to {relation.Name}{idText}. Saved after your confirmation."
                    };
                }
            }
            catch (SqlException ex)
            {
                _logger.LogWarning(
                    "AI agent draft save failed ({Operation} {Table}): sqlError={Number}.",
                    operation, relation.Name, ex.Number);
                return Fail("save_failed", "The database change could not be saved right now. Nothing was saved. The draft is still pending; you can try Confirm again.");
            }
        }

        // ------------------------------------------------------------------
        // Shared validation helpers
        // ------------------------------------------------------------------

        private static bool TryBindDraftValue(AiDbRelation relation, AiAgentValue item, out BoundValue? bound, out string errorCode)
        {
            bound = null;
            errorCode = "invalid_value";
            if (item == null || string.IsNullOrWhiteSpace(item.Column))
                return false;
            AiDbColumn? column = relation.Columns.FirstOrDefault(c => string.Equals(c.Name, item.Column, StringComparison.OrdinalIgnoreCase));
            if (column == null)
            {
                errorCode = AiDatabaseCatalog.IsSensitiveName(item.Column) ? "sensitive_column" : "unknown_column";
                return false;
            }
            if (column.IsComputed || column.IsRowVersion || column.IsIdentity)
            {
                errorCode = "not_writable";
                return false;
            }
            if (column.IsSensitive)
            {
                if (!AiAgentPlanBuilder.IsWritablePassword(relation, column))
                {
                    errorCode = "sensitive_column";
                    return false;
                }
                if (!item.IsSecret || item.IsNull || !PasswordCredential.IsHashed(item.Value ?? string.Empty))
                {
                    errorCode = "invalid_value";
                    return false;
                }
                bound = new BoundValue { Column = column, Typed = item.Value, IsSecret = true, StoredText = "(hidden)" };
                return true;
            }
            if (item.IsSecret)
            {
                errorCode = "sensitive_column";
                return false;
            }
            if (!AiAgentPlanBuilder.TryParseStoredValue(column, item, out object? typed))
                return false;
            if (AiAgentPlanBuilder.IsStatusColumn(relation, column) &&
                AiAgentPlanBuilder.IsBlockedStatusValue(relation, column, typed, item.Value))
            {
                errorCode = "approval_status_blocked";
                return false;
            }
            bound = new BoundValue
            {
                Column = column,
                Typed = typed,
                IsNull = item.IsNull,
                StoredText = item.IsNull ? "NULL" : (item.Value ?? string.Empty)
            };
            return true;
        }

        private static bool TryBindKeyValue(AiDbRelation relation, AiAgentValue item, out BoundValue? bound, out string errorCode)
        {
            bound = null;
            errorCode = "invalid_key";
            if (item == null || string.IsNullOrWhiteSpace(item.Column))
                return false;
            AiDbColumn? column = relation.Columns.FirstOrDefault(c => string.Equals(c.Name, item.Column, StringComparison.OrdinalIgnoreCase));
            if (column == null)
            {
                errorCode = AiDatabaseCatalog.IsSensitiveName(item.Column) ? "sensitive_column" : "invalid_key";
                return false;
            }
            if (column.IsSensitive)
            {
                errorCode = "sensitive_column";
                return false;
            }
            if (column.IsComputed || column.IsRowVersion || item.IsNull || item.IsSecret)
            {
                errorCode = "invalid_key";
                return false;
            }
            if (!AiAgentPlanBuilder.TryParseStoredValue(column, item, out object? typed))
                return false;
            bound = new BoundValue { Column = column, Typed = typed, StoredText = item.Value ?? string.Empty };
            return true;
        }

        private RowLookupResult CheckUpdateRow(
            SqlConnection con,
            SqlTransaction? tx,
            AiDbRelation relation,
            IReadOnlyList<BoundValue> key,
            IReadOnlyList<AiDbColumn> changeColumns)
        {
            var selectColumns = new List<AiDbColumn>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (BoundValue k in key)
            {
                if (seen.Add(k.Column.Name))
                    selectColumns.Add(k.Column);
            }
            foreach (AiDbColumn c in changeColumns)
            {
                if (!c.IsSensitive && seen.Add(c.Name))
                    selectColumns.Add(c);
            }

            var sql = new StringBuilder();
            sql.Append("SELECT TOP 3 ");
            sql.Append(string.Join(", ", selectColumns.Select(c => '[' + c.Name + ']')));
            sql.Append(" FROM ").Append(Qualified(relation.Name)).Append(" WHERE ");
            var cmd = new SqlCommand { Connection = con, Transaction = tx, CommandTimeout = CommandTimeoutSeconds };
            for (int i = 0; i < key.Count; i++)
            {
                if (i > 0) sql.Append(" AND ");
                string name = "@k" + i.ToString(CultureInfo.InvariantCulture);
                sql.Append('[').Append(key[i].Column.Name).Append("] = ").Append(name);
                AddTypedParameter(cmd, name, key[i].Column, key[i].Typed);
            }

            using (cmd)
            {
                cmd.CommandText = sql.ToString();
                using SqlDataReader reader = cmd.ExecuteReader();
                int rows = 0;
                var oldValues = new List<AiAgentValue>();
                while (reader.Read())
                {
                    rows++;
                    if (rows == 1)
                    {
                        for (int i = 0; i < changeColumns.Count; i++)
                        {
                            AiDbColumn col = changeColumns[i];
                            if (col.IsSensitive)
                                continue;
                            int ordinal = selectColumns.FindIndex(c => string.Equals(c.Name, col.Name, StringComparison.OrdinalIgnoreCase));
                            if (ordinal < 0)
                                continue;
                            bool isNull = reader.IsDBNull(ordinal);
                            oldValues.Add(new AiAgentValue
                            {
                                Column = col.Name,
                                Value = isNull ? "NULL" : FormatDisplayValue(reader.GetValue(ordinal)),
                                IsNull = isNull
                            });
                        }
                    }
                }
                reader.Close();

                if (rows == 0)
                {
                    return new RowLookupResult
                    {
                        Outcome = "row_not_found",
                        Message = $"No matching record was found in {relation.Name} for the given key. Nothing was saved. Check the key value (read-only explorer can help) and ask again."
                    };
                }
                if (rows > 1)
                {
                    return new RowLookupResult
                    {
                        Outcome = "row_ambiguous",
                        Message = $"More than one record in {relation.Name} matches the given key, so nothing was saved. Please provide a more specific key."
                    };
                }
                return new RowLookupResult { Outcome = "ok", OldValues = oldValues };
            }
        }

        private static string? CheckForeignKeys(
            SqlConnection con,
            SqlTransaction? tx,
            AiDatabaseCatalog catalog,
            AiDbRelation relation,
            IReadOnlyList<BoundValue> values)
        {
            foreach (BoundValue value in values)
            {
                if (value.IsNull || value.IsSecret)
                    continue;
                foreach (AiDbForeignKey fk in catalog.ForeignKeys)
                {
                    if (!string.Equals(fk.ParentTable, relation.Name, StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(fk.ParentColumn, value.Column.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (!catalog.Relations.TryGetValue(fk.ReferencedTable, out AiDbRelation? refRelation))
                        continue;
                    AiDbColumn? refColumn = refRelation.Columns.FirstOrDefault(c => string.Equals(c.Name, fk.ReferencedColumn, StringComparison.OrdinalIgnoreCase));
                    if (refColumn == null)
                        continue;

                    using var cmd = new SqlCommand
                    {
                        Connection = con,
                        Transaction = tx,
                        CommandTimeout = CommandTimeoutSeconds,
                        CommandText = $"SELECT COUNT(*) FROM {Qualified(refRelation.Name)} WHERE [{refColumn.Name}] = @v"
                    };
                    AddTypedParameter(cmd, "@v", refColumn, value.Typed);
                    object? scalar = cmd.ExecuteScalar();
                    int count = scalar == null || scalar is DBNull ? 0 : Convert.ToInt32(scalar, CultureInfo.InvariantCulture);
                    if (count == 0)
                    {
                        return $"Foreign key check failed: the {value.Column.Name} value was not found in {refRelation.Name}. Please use an existing value. Nothing was saved.";
                    }
                }
            }
            return null;
        }

        private static void AddTypedParameter(SqlCommand cmd, string name, AiDbColumn column, object? typed)
        {
            if (typed == null)
            {
                SqlParameter p = CreateEmptyParameter(cmd, name, column);
                p.Value = DBNull.Value;
                cmd.Parameters.Add(p);
                return;
            }

            switch (column.DataType.ToLowerInvariant())
            {
                case "nvarchar":
                case "nchar":
                case "ntext":
                case "varchar":
                case "char":
                case "text":
                    {
                        int size = column.MaxLength ?? -1;
                        if (size == 0) size = -1;
                        SqlParameter p = cmd.Parameters.Add(name, SqlDbType.NVarChar, size);
                        p.Value = Convert.ToString(typed, CultureInfo.InvariantCulture) ?? string.Empty;
                        return;
                    }
                case "bit":
                    cmd.Parameters.Add(name, SqlDbType.Bit).Value = Convert.ToBoolean(typed, CultureInfo.InvariantCulture);
                    return;
                case "tinyint":
                    cmd.Parameters.Add(name, SqlDbType.TinyInt).Value = Convert.ToByte(typed, CultureInfo.InvariantCulture);
                    return;
                case "smallint":
                    cmd.Parameters.Add(name, SqlDbType.SmallInt).Value = Convert.ToInt16(typed, CultureInfo.InvariantCulture);
                    return;
                case "int":
                    cmd.Parameters.Add(name, SqlDbType.Int).Value = Convert.ToInt32(typed, CultureInfo.InvariantCulture);
                    return;
                case "bigint":
                    cmd.Parameters.Add(name, SqlDbType.BigInt).Value = Convert.ToInt64(typed, CultureInfo.InvariantCulture);
                    return;
                case "decimal":
                case "numeric":
                    cmd.Parameters.Add(name, SqlDbType.Decimal).Value = Convert.ToDecimal(typed, CultureInfo.InvariantCulture);
                    return;
                case "money":
                    cmd.Parameters.Add(name, SqlDbType.Money).Value = Convert.ToDecimal(typed, CultureInfo.InvariantCulture);
                    return;
                case "smallmoney":
                    cmd.Parameters.Add(name, SqlDbType.SmallMoney).Value = Convert.ToDecimal(typed, CultureInfo.InvariantCulture);
                    return;
                case "float":
                    cmd.Parameters.Add(name, SqlDbType.Float).Value = Convert.ToDouble(typed, CultureInfo.InvariantCulture);
                    return;
                case "real":
                    cmd.Parameters.Add(name, SqlDbType.Real).Value = Convert.ToSingle(typed, CultureInfo.InvariantCulture);
                    return;
                case "date":
                    cmd.Parameters.Add(name, SqlDbType.Date).Value = Convert.ToDateTime(typed, CultureInfo.InvariantCulture);
                    return;
                case "datetime":
                    cmd.Parameters.Add(name, SqlDbType.DateTime).Value = Convert.ToDateTime(typed, CultureInfo.InvariantCulture);
                    return;
                case "smalldatetime":
                    cmd.Parameters.Add(name, SqlDbType.SmallDateTime).Value = Convert.ToDateTime(typed, CultureInfo.InvariantCulture);
                    return;
                case "datetime2":
                    cmd.Parameters.Add(name, SqlDbType.DateTime2).Value = Convert.ToDateTime(typed, CultureInfo.InvariantCulture);
                    return;
                default:
                    cmd.Parameters.AddWithValue(name, typed);
                    return;
            }
        }

        private static SqlParameter CreateEmptyParameter(SqlCommand cmd, string name, AiDbColumn column)
        {
            switch (column.DataType.ToLowerInvariant())
            {
                case "nvarchar":
                case "nchar":
                case "ntext":
                case "varchar":
                case "char":
                case "text":
                    {
                        int size = column.MaxLength ?? -1;
                        if (size == 0) size = -1;
                        return cmd.Parameters.Add(name, SqlDbType.NVarChar, size);
                    }
                case "bit": return cmd.Parameters.Add(name, SqlDbType.Bit);
                case "tinyint": return cmd.Parameters.Add(name, SqlDbType.TinyInt);
                case "smallint": return cmd.Parameters.Add(name, SqlDbType.SmallInt);
                case "int": return cmd.Parameters.Add(name, SqlDbType.Int);
                case "bigint": return cmd.Parameters.Add(name, SqlDbType.BigInt);
                case "decimal":
                case "numeric": return cmd.Parameters.Add(name, SqlDbType.Decimal);
                case "money": return cmd.Parameters.Add(name, SqlDbType.Money);
                case "smallmoney": return cmd.Parameters.Add(name, SqlDbType.SmallMoney);
                case "float": return cmd.Parameters.Add(name, SqlDbType.Float);
                case "real": return cmd.Parameters.Add(name, SqlDbType.Real);
                case "date": return cmd.Parameters.Add(name, SqlDbType.Date);
                case "datetime": return cmd.Parameters.Add(name, SqlDbType.DateTime);
                case "smalldatetime": return cmd.Parameters.Add(name, SqlDbType.SmallDateTime);
                case "datetime2": return cmd.Parameters.Add(name, SqlDbType.DateTime2);
                default:
                    {
                        SqlParameter p = cmd.Parameters.Add(name, SqlDbType.NVarChar, -1);
                        return p;
                    }
            }
        }

        private static string Qualified(string tableName)
        {
            if (!SafeIdentifierRegex.IsMatch(tableName))
                throw new InvalidOperationException("Unsafe table identifier.");
            return "[dbo].[" + tableName + "]";
        }

        private static string FormatDisplayValue(object value)
        {
            switch (value)
            {
                case DateTime dt:
                    return dt.TimeOfDay == TimeSpan.Zero
                        ? dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                        : dt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                case DateTimeOffset dto:
                    return dto.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                case bool b:
                    return b ? "Yes" : "No";
                case decimal d:
                    return d.ToString(CultureInfo.InvariantCulture);
                default:
                    return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
            }
        }

        private static string ValidationFailMessage(string code) => code switch
        {
            "row_not_found" => "The record to update was not found. Nothing was saved.",
            "row_ambiguous" => "More than one record matched the draft key. Nothing was saved.",
            "approval_status_blocked" =>
                "The assistant never approves or issues records, so it cannot set a status to Approved or Issued. Nothing was saved.",
            "sensitive_column" =>
                "Restricted columns such as passwords, tokens, secrets and hashes cannot be saved through the assistant. Nothing was saved.",
            "missing_required" =>
                "Some required columns for this new record are missing. Nothing was saved. Please ask again with every required field.",
            "not_writable" =>
                "A generated or identity column cannot be changed. Nothing was saved.",
            "unknown_column" =>
                "The draft refers to a column that does not exist. Nothing was saved.",
            "invalid_key" =>
                "The draft key is not valid. Nothing was saved.",
            _ => "The draft did not pass validation. Nothing was saved."
        };

        private static ConfirmExecutionResult Fail(string outcome, string message) => new()
        {
            Outcome = outcome,
            Message = message
        };
    }
}
