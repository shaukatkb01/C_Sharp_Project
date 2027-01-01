using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using SupplyBranchWeb.Helpers;

namespace SupplyBranchWeb.Services.AI
{
    public enum AiAgentPlanStatus
    {
        Ok,
        Invalid,
        BlockedSensitive,
        BlockedOperation
    }

    public sealed class AiAgentPlanValue
    {
        public AiDbRelation Relation { get; init; } = null!;
        public AiDbColumn Column { get; init; } = null!;
        public object? TypedValue { get; init; }
        public string StoredText { get; init; } = string.Empty;
        public bool IsSecret { get; init; }
        public bool IsNull { get; init; }
    }

    public sealed class AiAgentPlanResult
    {
        public AiAgentPlanStatus Status { get; init; }
        public string FailureCode { get; init; } = string.Empty;
        public AiDbRelation? Relation { get; init; }
        public string Operation { get; init; } = string.Empty;
        public List<AiAgentPlanValue> Values { get; init; } = new();
        public List<AiAgentPlanValue> Key { get; init; } = new();
        public string Summary { get; init; } = string.Empty;
    }

    /// <summary>
    /// Validates a structured insert/update plan from the write-agent planner against the live schema.
    /// The model never supplies SQL or raw identifiers: table/columns come from the catalogue, values are
    /// type/length checked, required fields and primary-key locators are enforced, approval/issue status
    /// values are refused, and UsersInfo.Password is hashed immediately (never stored or shown in clear).
    /// </summary>
    public static class AiAgentPlanBuilder
    {
        private const int MaxColumns = 40;
        private const int MaxStringLength = 4000;

        private static readonly Regex ColumnNameRegex = new(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static AiAgentPlanResult Build(AiDatabaseCatalog catalog, JsonElement plan)
        {
            AiAgentPlanResult result = BuildCore(catalog, plan);
            return WithContext(catalog, plan, result);
        }

        /// <summary>
        /// Attaches the sanitized operation name and a known relation name to early rejections so the
        /// audit log and UI detail can still say which table/operation was refused (never user text or values).
        /// </summary>
        private static AiAgentPlanResult WithContext(AiDatabaseCatalog catalog, JsonElement plan, AiAgentPlanResult result)
        {
            if (plan.ValueKind != JsonValueKind.Object || (result.Relation != null && result.Operation.Length > 0))
                return result;

            string operation = result.Operation;
            if (operation.Length == 0 && TryGetString(plan, "operation", out string opToken))
            {
                string op = opToken.Trim().ToLowerInvariant();
                operation = op switch
                {
                    "insert" => "insert",
                    "update" => "update",
                    "delete" or "remove" or "drop" or "truncate" => "delete",
                    "approve" => "approve",
                    "issue" => "issue",
                    _ => string.Empty
                };
            }

            AiDbRelation? relation = result.Relation;
            if (relation == null && TryGetString(plan, "table", out string tableToken))
            {
                string cleaned = CleanIdentifier(tableToken);
                if (cleaned.Length > 0 && cleaned.Length <= 128 &&
                    catalog.Relations.TryGetValue(cleaned, out AiDbRelation? known))
                {
                    relation = known;
                }
            }

            if (operation == result.Operation && ReferenceEquals(relation, result.Relation))
                return result;

            return new AiAgentPlanResult
            {
                Status = result.Status,
                FailureCode = result.FailureCode,
                Relation = relation,
                Operation = operation,
                Values = result.Values,
                Key = result.Key,
                Summary = result.Summary
            };
        }

        private static AiAgentPlanResult BuildCore(AiDatabaseCatalog catalog, JsonElement plan)
        {
            if (plan.ValueKind != JsonValueKind.Object)
                return Invalid("plan_not_object");

            if (!TryGetString(plan, "operation", out string operationToken) || !TryGetString(plan, "table", out string tableToken))
                return Invalid("missing_operation_or_table");

            string operation = operationToken.Trim().ToLowerInvariant();
            if (operation is "delete" or "remove" or "drop" or "truncate" or "approve" or "issue" || operation.StartsWith("delete", StringComparison.Ordinal))
                return BlockedOp("blocked_operation");
            if (operation is not ("insert" or "update"))
                return Invalid("invalid_operation");

            tableToken = CleanIdentifier(tableToken);
            if (tableToken.Length == 0 || tableToken.Length > 128)
                return Invalid("invalid_table");
            if (AiDatabaseCatalog.IsSensitiveName(tableToken))
                return Blocked("sensitive_table");
            if (!catalog.Relations.TryGetValue(tableToken, out AiDbRelation? relation))
                return Invalid("unknown_table");
            if (relation.IsView)
                return Invalid("view_read_only");

            if (!TryProp(plan, "values", out JsonElement valuesEl) || valuesEl.ValueKind != JsonValueKind.Object)
                return Invalid("missing_values");

            var values = new List<AiAgentPlanValue>();
            var valueColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int rawValueCount = 0;
            foreach (JsonProperty property in valuesEl.EnumerateObject())
            {
                rawValueCount++;
                if (rawValueCount > MaxColumns)
                    return Invalid("too_many_columns");

                string colName = CleanIdentifier(property.Name);
                if (colName.Length == 0 || !ColumnNameRegex.IsMatch(colName))
                    return Invalid("invalid_column_name");

                AiDbColumn? col = FindColumn(relation, colName);
                if (col == null)
                    return IsSensitiveLike(colName, relation, catalog) ? Blocked("sensitive_column") : Invalid("unknown_column");
                if (col.IsSensitive && !IsWritablePassword(relation, col))
                    return Blocked("sensitive_column");
                if (!valueColumns.Add(col.Name))
                    return Invalid("duplicate_column");
                if (col.IsComputed || col.IsRowVersion || col.IsIdentity)
                    return Invalid("not_writable");

                if (property.Value.ValueKind == JsonValueKind.Null)
                {
                    if (!col.IsNullable || col.IsSensitive)
                        return Invalid("null_not_allowed");
                    values.Add(new AiAgentPlanValue { Relation = relation, Column = col, IsNull = true, StoredText = string.Empty });
                    continue;
                }

                if (IsWritablePassword(relation, col))
                {
                    if (property.Value.ValueKind != JsonValueKind.String)
                        return Invalid("invalid_password_value");
                    string plain = property.Value.GetString() ?? string.Empty;
                    if (plain.Length < 4 || plain.Length > 128)
                        return Invalid("invalid_password_value");
                    string hash = PasswordCredential.Hash(plain);
                    values.Add(new AiAgentPlanValue
                    {
                        Relation = relation,
                        Column = col,
                        TypedValue = hash,
                        StoredText = hash,
                        IsSecret = true
                    });
                    continue;
                }

                if (!TryConvertJsonValue(col, property.Value, out string stored, out object? typed))
                    return Invalid("invalid_value");
                if (IsStatusColumn(relation, col) && IsBlockedStatusValue(relation, col, typed, stored))
                    return Invalid("approval_status_blocked");

                values.Add(new AiAgentPlanValue
                {
                    Relation = relation,
                    Column = col,
                    TypedValue = typed,
                    StoredText = stored
                });
            }

            // ---------- update key (primary key or unique locator columns) ----------
            var key = new List<AiAgentPlanValue>();
            var keyColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (operation == "update")
            {
                if (!TryProp(plan, "key", out JsonElement keyEl) || keyEl.ValueKind != JsonValueKind.Object)
                    return Invalid("missing_key");

                int keyCount = 0;
                foreach (JsonProperty property in keyEl.EnumerateObject())
                {
                    keyCount++;
                    if (keyCount > 10)
                        return Invalid("too_many_key_columns");
                    string colName = CleanIdentifier(property.Name);
                    if (colName.Length == 0 || !ColumnNameRegex.IsMatch(colName))
                        return Invalid("invalid_column_name");
                    AiDbColumn? col = FindColumn(relation, colName);
                    if (col == null)
                        return IsSensitiveLike(colName, relation, catalog) ? Blocked("sensitive_column") : Invalid("unknown_key_column");
                    if (col.IsSensitive)
                        return Blocked("sensitive_column");
                    if (!keyColumns.Add(col.Name))
                        return Invalid("duplicate_key_column");
                    if (col.IsComputed || col.IsRowVersion)
                        return Invalid("invalid_key_column");
                    if (property.Value.ValueKind == JsonValueKind.Null ||
                        !TryConvertJsonValue(col, property.Value, out string stored, out object? typed))
                    {
                        return Invalid("invalid_key_value");
                    }
                    key.Add(new AiAgentPlanValue
                    {
                        Relation = relation,
                        Column = col,
                        TypedValue = typed,
                        StoredText = stored
                    });
                }

                if (key.Count == 0)
                    return Invalid("missing_key");

                if (relation.PrimaryKey.Count > 0)
                {
                    foreach (string pk in relation.PrimaryKey)
                    {
                        if (!keyColumns.Contains(pk))
                            return Invalid("key_missing_primary_key");
                    }
                }

                foreach (AiAgentPlanValue value in values)
                {
                    if (keyColumns.Contains(value.Column.Name) ||
                        relation.PrimaryKey.Contains(value.Column.Name, StringComparer.OrdinalIgnoreCase))
                    {
                        return Invalid("primary_key_change");
                    }
                }
            }

            if (values.Count == 0)
                return Invalid("no_values");

            if (operation == "insert")
            {
                foreach (AiDbColumn column in relation.Columns)
                {
                    if (column.IsIdentity || column.IsComputed || column.IsRowVersion || column.IsNullable || column.HasDefault)
                        continue;
                    if (column.IsSensitive && !IsWritablePassword(relation, column))
                        return Blocked("sensitive_column");
                    if (!valueColumns.Contains(column.Name))
                        return Invalid("missing_required");
                }
            }

            string summary = string.Empty;
            if (TryGetString(plan, "summary", out string summaryToken))
            {
                summary = new string(summaryToken.Where(ch => !char.IsControl(ch)).ToArray()).Trim();
                if (summary.Length > 200)
                    summary = summary[..200];
            }

            return new AiAgentPlanResult
            {
                Status = AiAgentPlanStatus.Ok,
                Relation = relation,
                Operation = operation,
                Values = values,
                Key = key,
                Summary = summary
            };
        }

        /// <summary>
        /// Re-parses a stored draft value (used on Confirm). Password values are already hashes and are
        /// accepted only when marked secret and shaped like a P1: credential.
        /// </summary>
        public static bool TryParseStoredValue(AiDbColumn column, AiAgentValue value, out object? typed)
        {
            typed = null;
            if (value.IsNull)
                return column.IsNullable && !column.IsSensitive;
            if (value.IsSecret)
            {
                return column.IsSensitive && PasswordCredential.IsHashed(value.Value);
            }
            if (column.IsSensitive)
                return false;

            string stored = value.Value ?? string.Empty;
            if (column.IsString)
            {
                if (column.MaxLength is > 0 && stored.Length > column.MaxLength.Value)
                    return false;
                typed = stored;
                return true;
            }
            if (column.IsBoolean)
            {
                if (string.Equals(stored, "true", StringComparison.OrdinalIgnoreCase)) { typed = true; return true; }
                if (string.Equals(stored, "false", StringComparison.OrdinalIgnoreCase)) { typed = false; return true; }
                return false;
            }
            if (column.IsDate)
            {
                if (!DateTime.TryParse(stored, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out DateTime dt))
                    return false;
                if (dt.Year < 1753 || dt.Year > 9999)
                    return false;
                typed = string.Equals(column.DataType, "date", StringComparison.OrdinalIgnoreCase) ? dt.Date : dt;
                return true;
            }
            if (column.IsNumeric)
            {
                if (!decimal.TryParse(stored, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal number))
                    return false;
                return TryNarrowNumber(column, number, out typed);
            }
            return false;
        }

        public static bool IsWritablePassword(AiDbRelation relation, AiDbColumn column) =>
            column.IsSensitive &&
            relation.Name.Equals("UsersInfo", StringComparison.OrdinalIgnoreCase) &&
            column.Name.Equals("Password", StringComparison.OrdinalIgnoreCase);

        public static bool IsStatusColumn(AiDbRelation relation, AiDbColumn column)
        {
            if (relation.Name.Equals("Status", StringComparison.OrdinalIgnoreCase))
                return false;
            string name = column.Name;
            return name.Equals("StatusID", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Status", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("IndentStatus", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("IndentStatusID", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsBlockedStatusValue(AiDbRelation relation, AiDbColumn column, object? typed, string storedText)
        {
            string text = (storedText ?? string.Empty).Trim().ToLowerInvariant();
            bool fileIndexStatus =
                (relation.Name.Equals("FileIndex", StringComparison.OrdinalIgnoreCase) ||
                 relation.Name.Equals("FileIndex2", StringComparison.OrdinalIgnoreCase)) &&
                column.Name.Equals("Status", StringComparison.OrdinalIgnoreCase);
            if (fileIndexStatus)
            {
                // Postal Stamp Branch legacy file status: 1 = Issued, 2 = Pending, 3 = Not relating to CommFile.
                if (text == "1" || text.Contains("issued", StringComparison.Ordinal) || text.Contains("approved", StringComparison.Ordinal))
                    return true;
                return false;
            }
            if (typed != null)
            {
                try
                {
                    decimal number = Convert.ToDecimal(typed, CultureInfo.InvariantCulture);
                    if (number == 2m || number == 3m)
                        return true;
                }
                catch (Exception)
                {
                    // non-numeric status value: checked as text below
                }
            }
            return text.Contains("approved", StringComparison.Ordinal) ||
                   text.Contains("issued", StringComparison.Ordinal);
        }

        private static bool TryConvertJsonValue(AiDbColumn col, JsonElement element, out string stored, out object? typed)
        {
            stored = string.Empty;
            typed = null;
            if (element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined or JsonValueKind.Object or JsonValueKind.Array)
                return false;

            if (col.IsString)
            {
                string text;
                if (element.ValueKind == JsonValueKind.String)
                    text = element.GetString() ?? string.Empty;
                else if (element.ValueKind == JsonValueKind.Number)
                    text = element.GetRawText();
                else if (element.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    text = element.GetBoolean() ? "true" : "false";
                else
                    return false;

                if (text.Length > MaxStringLength)
                    return false;
                if (col.MaxLength is > 0 && text.Length > col.MaxLength.Value)
                    return false;
                stored = text;
                typed = text;
                return true;
            }

            if (col.IsBoolean)
            {
                if (element.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    bool b = element.GetBoolean();
                    stored = b ? "true" : "false";
                    typed = b;
                    return true;
                }
                if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out long n) && (n == 0 || n == 1))
                {
                    bool b = n == 1;
                    stored = b ? "true" : "false";
                    typed = b;
                    return true;
                }
                if (element.ValueKind == JsonValueKind.String)
                {
                    string s = (element.GetString() ?? string.Empty).Trim().ToLowerInvariant();
                    if (s is "true" or "1" or "yes") { stored = "true"; typed = true; return true; }
                    if (s is "false" or "0" or "no") { stored = "false"; typed = false; return true; }
                }
                return false;
            }

            if (col.IsDate)
            {
                if (element.ValueKind != JsonValueKind.String)
                    return false;
                string s = (element.GetString() ?? string.Empty).Trim();
                if (s.Length == 0 || s.Length > 64)
                    return false;
                if (!DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out DateTime dt))
                    return false;
                if (dt.Year < 1753 || dt.Year > 9999)
                    return false;
                if (string.Equals(col.DataType, "date", StringComparison.OrdinalIgnoreCase))
                {
                    dt = dt.Date;
                    stored = dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                }
                else
                {
                    stored = dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                }
                typed = dt;
                return true;
            }

            if (col.IsNumeric)
            {
                decimal number;
                if (element.ValueKind == JsonValueKind.Number)
                {
                    if (!element.TryGetDecimal(out number))
                        return false;
                }
                else if (element.ValueKind == JsonValueKind.String)
                {
                    string s = (element.GetString() ?? string.Empty).Trim();
                    if (s.Length == 0 || s.Length > 64)
                        return false;
                    if (!decimal.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number))
                        return false;
                }
                else
                {
                    return false;
                }

                if (!TryNarrowNumber(col, number, out typed))
                    return false;
                stored = typed is IFormattable formattable
                    ? formattable.ToString(null, CultureInfo.InvariantCulture)
                    : Convert.ToString(typed, CultureInfo.InvariantCulture) ?? string.Empty;
                return true;
            }

            return false;
        }

        private static bool TryNarrowNumber(AiDbColumn col, decimal number, out object? typed)
        {
            typed = null;
            switch (col.DataType.ToLowerInvariant())
            {
                case "tinyint":
                    if (decimal.Truncate(number) != number || number < byte.MinValue || number > byte.MaxValue) return false;
                    typed = (byte)number;
                    return true;
                case "smallint":
                    if (decimal.Truncate(number) != number || number < short.MinValue || number > short.MaxValue) return false;
                    typed = (short)number;
                    return true;
                case "int":
                    if (decimal.Truncate(number) != number || number < int.MinValue || number > int.MaxValue) return false;
                    typed = (int)number;
                    return true;
                case "bigint":
                    if (decimal.Truncate(number) != number || number < long.MinValue || number > long.MaxValue) return false;
                    typed = (long)number;
                    return true;
                default:
                    typed = number;
                    return true;
            }
        }

        private static AiAgentPlanResult Invalid(string code) => new() { Status = AiAgentPlanStatus.Invalid, FailureCode = code };

        private static AiAgentPlanResult Blocked(string code) => new() { Status = AiAgentPlanStatus.BlockedSensitive, FailureCode = code };

        private static AiAgentPlanResult BlockedOp(string code) => new() { Status = AiAgentPlanStatus.BlockedOperation, FailureCode = code };

        private static bool TryProp(JsonElement obj, string name, out JsonElement value)
        {
            if (obj.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty property in obj.EnumerateObject())
                {
                    if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        value = property.Value;
                        return true;
                    }
                }
            }
            value = default;
            return false;
        }

        private static bool TryGetString(JsonElement obj, string name, out string value)
        {
            if (TryProp(obj, name, out JsonElement el) && el.ValueKind == JsonValueKind.String)
            {
                value = el.GetString() ?? string.Empty;
                return true;
            }
            value = string.Empty;
            return false;
        }

        private static string CleanIdentifier(string? text)
        {
            string value = (text ?? string.Empty).Trim();
            if (value.Length >= 2 && ((value[0] == '[' && value[^1] == ']') || (value[0] == '`' && value[^1] == '`') || (value[0] == '"' && value[^1] == '"')))
                value = value[1..^1].Trim();
            return value;
        }

        private static AiDbColumn? FindColumn(AiDbRelation relation, string name) =>
            relation.Columns.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

        private static bool IsSensitiveLike(string name, AiDbRelation relation, AiDatabaseCatalog catalog)
        {
            if (AiDatabaseCatalog.IsSensitiveName(name))
                return true;
            return relation.Columns.Any(c => c.IsSensitive && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) ||
                   catalog.RelationList.Any(r => r.Columns.Any(c => c.IsSensitive && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)));
        }
    }
}
