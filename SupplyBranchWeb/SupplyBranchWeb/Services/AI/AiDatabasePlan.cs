using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace SupplyBranchWeb.Services.AI
{
    public enum AiPlanStatus
    {
        Ok,
        Invalid,
        BlockedSensitive
    }

    /// <summary>Outcome of validating a model plan and building the server-owned parameterized SELECT.</summary>
    public sealed class AiPlanBuildResult
    {
        public AiPlanStatus Status { get; init; }

        /// <summary>Generic machine code (never user text, never a filter value).</summary>
        public string FailureCode { get; init; } = string.Empty;

        public string Sql { get; init; } = string.Empty;

        public List<SqlParameter> Parameters { get; init; } = new();

        public string RelationName { get; init; } = string.Empty;

        public string Description { get; init; } = string.Empty;

        public List<string> OutputLabels { get; init; } = new();

        public int Limit { get; init; }

        /// <summary>Optional user-safe note, e.g. when a "*" expansion was capped at 12 columns.</summary>
        public string Note { get; init; } = string.Empty;
    }

    /// <summary>
    /// Phase 10: validates a structured JSON query plan against the live schema catalogue and writes a
    /// single parameterized SELECT. The model never supplies SQL and never supplies a raw identifier:
    /// relations, columns, joins, operators and aliases are all checked against the catalogue and a
    /// fixed whitelist; every value becomes a SqlParameter. Restricted columns are rejected.
    /// </summary>
    public static class AiDatabaseQueryBuilder
    {
        public const int MaxRows = 25;
        public const int MinRows = 1;
        public const int DefaultRows = 10;
        public const int MaxColumns = 12;
        public const int MaxJoins = 4;
        public const int MaxFilters = 8;
        public const int MaxAggregates = 5;
        public const int MaxGroupBy = 6;
        public const int MaxOrderBy = 4;
        public const int MaxInValues = 25;
        private const int MaxValueLength = 400;

        private static readonly Regex AliasRegex = new(
            @"^[A-Za-z_][A-Za-z0-9_]{0,29}$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private sealed class JoinInfo
        {
            public AiDbRelation Relation { get; init; } = null!;
            public AiDbColumn From { get; init; } = null!;
            public AiDbRelation Included { get; init; } = null!;
            public AiDbColumn To { get; init; } = null!;
        }

        private sealed class SelectItem
        {
            public string Label { get; init; } = string.Empty;
            public string Expression { get; init; } = string.Empty;
            public bool IsAggregate { get; init; }
            public string Alias { get; init; } = string.Empty;
            public string OwnerName { get; init; } = string.Empty;
            public string ColumnName { get; init; } = string.Empty;
        }

        private sealed class ColumnRef
        {
            public AiDbRelation Relation { get; init; } = null!;
            public AiDbColumn Column { get; init; } = null!;
        }

        public static AiPlanBuildResult Build(AiDatabaseCatalog catalog, JsonElement plan)
        {
            if (plan.ValueKind != JsonValueKind.Object)
                return Invalid("plan_not_object");

            if (!TryProp(plan, "relation", out JsonElement relEl) || relEl.ValueKind != JsonValueKind.String)
                return Invalid("missing_relation");

            string relationToken = CleanIdentifier(relEl.GetString());
            if (relationToken.Length == 0 || relationToken.Length > 128)
                return Invalid("invalid_relation");

            if (AiDatabaseCatalog.IsSensitiveName(relationToken))
                return Blocked("sensitive_relation");

            if (!catalog.Relations.TryGetValue(relationToken, out AiDbRelation? baseRel))
                return Invalid("unknown_relation");

            // ---------- joins (parsed first so column resolution knows the included tables) ----------
            var joins = new List<JoinInfo>();
            var included = new Dictionary<string, AiDbRelation>(StringComparer.OrdinalIgnoreCase) { [baseRel.Name] = baseRel };
            if (TryProp(plan, "joins", out JsonElement joinsEl) && joinsEl.ValueKind != JsonValueKind.Null)
            {
                if (joinsEl.ValueKind != JsonValueKind.Array)
                    return Invalid("joins_not_array");
                if (joinsEl.GetArrayLength() > MaxJoins)
                    return Invalid("too_many_joins");

                foreach (JsonElement joinEl in joinsEl.EnumerateArray())
                {
                    if (joinEl.ValueKind != JsonValueKind.Object)
                        return Invalid("join_not_object");
                    if (!TryGetString(joinEl, "table", out string tableToken) ||
                        !TryGetString(joinEl, "from_column", out string fromToken) ||
                        !TryGetString(joinEl, "to_column", out string toToken))
                    {
                        return Invalid("join_missing_field");
                    }

                    tableToken = CleanIdentifier(tableToken);
                    if (tableToken.Length == 0 || tableToken.Length > 128)
                        return Invalid("invalid_join_table");
                    if (AiDatabaseCatalog.IsSensitiveName(tableToken))
                        return Blocked("sensitive_join_table", baseRel.Name);
                    if (!catalog.Relations.TryGetValue(tableToken, out AiDbRelation? joinedRel))
                        return Invalid("unknown_join_table");
                    if (included.ContainsKey(joinedRel.Name))
                        return Invalid("duplicate_join_table");

                    if (!TrySplitColumnToken(fromToken, out string? fromTable, out string fromColumn) ||
                        !TrySplitColumnToken(toToken, out string? toTable, out string toColumn))
                    {
                        return Invalid("invalid_join_column");
                    }

                    if (fromTable != null && !string.Equals(fromTable, joinedRel.Name, StringComparison.OrdinalIgnoreCase))
                        return Invalid("invalid_join_column");
                    AiDbColumn? fromCol = FindColumn(joinedRel, fromColumn);
                    if (fromCol == null)
                        return IsSensitiveLike(fromColumn, catalog) ? Blocked("sensitive_column", baseRel.Name) : Invalid("unknown_join_column");
                    if (fromCol.IsSensitive)
                        return Blocked("sensitive_column", baseRel.Name);

                    AiDbColumn? toCol = null;
                    AiDbRelation? includedRel = null;
                    foreach (AiDbRelation candidate in included.Values)
                    {
                        if (toTable != null && !string.Equals(candidate.Name, toTable, StringComparison.OrdinalIgnoreCase))
                            continue;
                        AiDbColumn? candidateCol = FindColumn(candidate, toColumn);
                        if (candidateCol == null)
                            continue;
                        if (candidateCol.IsSensitive)
                            return Blocked("sensitive_column", baseRel.Name);
                        if (!HasForeignKeyEdge(catalog, joinedRel.Name, fromCol.Name, candidate.Name, candidateCol.Name))
                            continue;
                        includedRel = candidate;
                        toCol = candidateCol;
                        break;
                    }

                    if (includedRel == null || toCol == null)
                    {
                        if (IsSensitiveLike(toColumn, catalog))
                            return Blocked("sensitive_column", baseRel.Name);
                        if (toTable == null && included.Values.Any(r => FindColumn(r, toColumn) != null))
                            return Invalid("no_foreign_key");
                        return included.Values.Any(r => string.Equals(r.Name, toTable, StringComparison.OrdinalIgnoreCase))
                            ? Invalid("no_foreign_key")
                            : (toTable != null ? Invalid("unknown_join_column") : Invalid("no_foreign_key"));
                    }

                    joins.Add(new JoinInfo { Relation = joinedRel, From = fromCol, Included = includedRel, To = toCol });
                    included[joinedRel.Name] = joinedRel;
                }
            }

            // ---------- where / filters ----------
            var conditions = new List<string>();
            var parameters = new List<SqlParameter>();
            int parameterIndex = 0;

            string AddParameter(object value)
            {
                string name = "@p" + parameterIndex++.ToString(CultureInfo.InvariantCulture);
                parameters.Add(new SqlParameter(name, value));
                return name;
            }

            if (TryProp(plan, "where", out JsonElement whereEl) && whereEl.ValueKind != JsonValueKind.Null)
            {
                if (whereEl.ValueKind != JsonValueKind.Array)
                    return Invalid("where_not_array");
                if (whereEl.GetArrayLength() > MaxFilters)
                    return Invalid("too_many_filters");

                foreach (JsonElement condEl in whereEl.EnumerateArray())
                {
                    if (condEl.ValueKind != JsonValueKind.Object)
                        return Invalid("filter_not_object");
                    if (!TryGetString(condEl, "column", out string columnToken) ||
                        !TryGetString(condEl, "op", out string opToken))
                    {
                        return Invalid("filter_missing_field");
                    }

                    columnToken = CombineTableQualifier(condEl, columnToken);
                    ColumnRef? colRef = ResolveColumn(columnToken, baseRel, joins, catalog, out AiPlanBuildResult? resolveError);
                    if (colRef == null)
                        return resolveError!;

                    string op = NormalizeOperator(opToken);
                    if (op.Length == 0)
                        return Invalid("invalid_operator");

                    string expr = $"[{colRef.Relation.Name}].[{colRef.Column.Name}]";
                    bool hasValue = TryProp(condEl, "value", out JsonElement valueEl) && valueEl.ValueKind != JsonValueKind.Null;

                    if (op is "isnull" or "notnull")
                    {
                        conditions.Add(op == "isnull" ? expr + " IS NULL" : expr + " IS NOT NULL");
                        continue;
                    }

                    if (!hasValue)
                        return Invalid("filter_missing_value");

                    if (op is "contains" or "startswith" or "endswith")
                    {
                        if (!colRef.Column.IsString)
                            return Invalid("text_operator_on_non_text");
                        if (valueEl.ValueKind != JsonValueKind.String)
                            return Invalid("invalid_filter_value");
                        string raw = valueEl.GetString() ?? string.Empty;
                        if (raw.Length > MaxValueLength)
                            return Invalid("filter_value_too_long");
                        string escaped = EscapeLike(raw);
                        string pattern = op == "contains" ? "%" + escaped + "%"
                            : op == "startswith" ? escaped + "%"
                            : "%" + escaped;
                        conditions.Add(expr + " LIKE " + AddParameter(pattern) + " ESCAPE '\\'");
                        continue;
                    }

                    if (op == "in")
                    {
                        if (valueEl.ValueKind != JsonValueKind.Array)
                            return Invalid("invalid_filter_value");
                        int count = valueEl.GetArrayLength();
                        if (count < 1 || count > MaxInValues)
                            return Invalid("invalid_in_list");
                        var names = new List<string>();
                        foreach (JsonElement item in valueEl.EnumerateArray())
                        {
                            if (!TryConvertScalar(colRef.Column, item, out object? typed))
                                return Invalid("invalid_filter_value");
                            names.Add(AddParameter(typed!));
                        }
                        conditions.Add(expr + " IN (" + string.Join(", ", names) + ")");
                        continue;
                    }

                    if (op == "between")
                    {
                        if (valueEl.ValueKind != JsonValueKind.Array || valueEl.GetArrayLength() != 2)
                            return Invalid("invalid_between");
                        JsonElement lowEl = valueEl[0];
                        JsonElement highEl = valueEl[1];
                        if (!TryConvertScalar(colRef.Column, lowEl, out object? low) ||
                            !TryConvertScalar(colRef.Column, highEl, out object? high))
                        {
                            return Invalid("invalid_filter_value");
                        }
                        conditions.Add(expr + " BETWEEN " + AddParameter(low!) + " AND " + AddParameter(high!));
                        continue;
                    }

                    if (!TryConvertScalar(colRef.Column, valueEl, out object? scalar))
                        return Invalid("invalid_filter_value");

                    string sqlOp = op switch
                    {
                        "eq" => "=",
                        "ne" => "<>",
                        "gt" => ">",
                        "gte" => ">=",
                        "lt" => "<",
                        "lte" => "<=",
                        _ => string.Empty
                    };
                    if (sqlOp.Length == 0)
                        return Invalid("invalid_operator");
                    conditions.Add(expr + " " + sqlOp + " " + AddParameter(scalar!));
                }
            }

            // ---------- aggregates (parsed before columns so aliases are known) ----------
            var aggregateItems = new List<SelectItem>();
            if (TryProp(plan, "aggregates", out JsonElement aggEl) && aggEl.ValueKind != JsonValueKind.Null)
            {
                if (aggEl.ValueKind != JsonValueKind.Array)
                    return Invalid("aggregates_not_array");
                if (aggEl.GetArrayLength() > MaxAggregates)
                    return Invalid("too_many_aggregates");

                foreach (JsonElement itemEl in aggEl.EnumerateArray())
                {
                    if (itemEl.ValueKind != JsonValueKind.Object)
                        return Invalid("aggregate_not_object");
                    if (!TryGetString(itemEl, "fn", out string fnToken) || !TryGetString(itemEl, "column", out string aggColumnToken))
                        return Invalid("aggregate_missing_field");

                    string fn = fnToken.Trim().ToLowerInvariant();
                    if (fn is not ("count" or "sum" or "avg" or "min" or "max"))
                        return Invalid("invalid_aggregate_fn");

                    string argExpression;
                    AiDbColumn? aggColumn = null;
                    if (aggColumnToken.Trim() == "*")
                    {
                        if (fn != "count")
                            return Invalid("star_only_for_count");
                        argExpression = "*";
                    }
                    else
                    {
                        ColumnRef? aggRef = ResolveColumn(aggColumnToken, baseRel, joins, catalog, out AiPlanBuildResult? resolveError);
                        if (aggRef == null)
                            return resolveError!;
                        if (fn is "sum" or "avg" && !aggRef.Column.IsNumeric)
                            return Invalid("aggregate_needs_numeric");
                        aggColumn = aggRef.Column;
                        argExpression = $"[{aggRef.Relation.Name}].[{aggRef.Column.Name}]";
                    }

                    string? providedAlias = null;
                    if (TryGetString(itemEl, "alias", out string aliasToken))
                    {
                        providedAlias = aliasToken.Trim();
                        if (!AliasRegex.IsMatch(providedAlias))
                            return Invalid("invalid_alias");
                        if (AiDatabaseCatalog.IsSensitiveName(providedAlias))
                            return Blocked("sensitive_column", baseRel.Name);
                    }

                    string alias = providedAlias
                        ?? (fn + "_" + (aggColumn == null ? "rows" : aggColumn.Name))
                            .Replace(" ", "_");
                    if (alias.Length > 30)
                        alias = alias[..30];

                    string expression = fn.ToUpperInvariant() + "(" + argExpression + ")";
                    aggregateItems.Add(new SelectItem
                    {
                        Label = alias,
                        Expression = expression,
                        IsAggregate = true,
                        Alias = alias
                    });
                }
            }

            // ---------- base columns (or "*" expansion over readable columns only) ----------
            var baseItems = new List<SelectItem>();
            var selectedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool hasJoins = joins.Count > 0;
            bool columnsCapped = false;

            void AddBaseColumn(AiDbRelation owner, AiDbColumn column)
            {
                string key = owner.Name + "." + column.Name;
                if (!selectedKeys.Add(key))
                    return;
                if (baseItems.Count >= MaxColumns)
                {
                    columnsCapped = true;
                    return;
                }
                string label = hasJoins && !string.Equals(owner.Name, baseRel.Name, StringComparison.OrdinalIgnoreCase)
                    ? owner.Name + "." + column.Name
                    : column.Name;
                baseItems.Add(new SelectItem
                {
                    Label = label,
                    Expression = $"[{owner.Name}].[{column.Name}]",
                    IsAggregate = false,
                    OwnerName = owner.Name,
                    ColumnName = column.Name
                });
            }

            bool expandBase = aggregateItems.Count == 0;
            if (TryProp(plan, "columns", out JsonElement colsEl) && colsEl.ValueKind != JsonValueKind.Null)
            {
                if (colsEl.ValueKind != JsonValueKind.Array)
                    return Invalid("columns_not_array");
                if (colsEl.GetArrayLength() > 30)
                    return Invalid("too_many_columns");

                if (colsEl.GetArrayLength() > 0)
                {
                    expandBase = false;
                    bool sawStar = false;
                    bool sawOther = false;
                    foreach (JsonElement colEl in colsEl.EnumerateArray())
                    {
                        if (colEl.ValueKind != JsonValueKind.String)
                            return Invalid("column_not_string");
                        string token = (colEl.GetString() ?? string.Empty).Trim();
                        if (token == "*" || string.Equals(token, baseRel.Name + ".*", StringComparison.OrdinalIgnoreCase))
                        {
                            sawStar = true;
                            continue;
                        }
                        sawOther = true;
                        ColumnRef? colRef = ResolveColumn(token, baseRel, joins, catalog, out AiPlanBuildResult? resolveError);
                        if (colRef == null)
                            return resolveError!;
                        AddBaseColumn(colRef.Relation, colRef.Column);
                    }
                    if (sawStar)
                        expandBase = !sawOther || aggregateItems.Count == 0;
                }
                else if (aggregateItems.Count > 0)
                {
                    expandBase = false;
                }
            }

            if (expandBase)
            {
                foreach (AiDbColumn column in baseRel.Columns)
                {
                    if (column.IsSensitive)
                        continue;
                    AddBaseColumn(baseRel, column);
                }
            }

            if (baseItems.Count == 0 && aggregateItems.Count == 0)
                return Invalid("no_columns");

            // ---------- group by + aggregate validation ----------
            var groupBy = new List<ColumnRef>();
            var groupKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (TryProp(plan, "group_by", out JsonElement groupEl) && groupEl.ValueKind != JsonValueKind.Null)
            {
                if (groupEl.ValueKind != JsonValueKind.Array)
                    return Invalid("group_by_not_array");
                if (groupEl.GetArrayLength() > MaxGroupBy)
                    return Invalid("too_many_group_by");
                foreach (JsonElement gEl in groupEl.EnumerateArray())
                {
                    if (gEl.ValueKind != JsonValueKind.String)
                        return Invalid("group_by_not_string");
                    ColumnRef? gRef = ResolveColumn(gEl.GetString() ?? string.Empty, baseRel, joins, catalog, out AiPlanBuildResult? resolveError);
                    if (gRef == null)
                        return resolveError!;
                    if (groupKeys.Add(gRef.Relation.Name + "." + gRef.Column.Name))
                        groupBy.Add(gRef);
                }
            }

            if (aggregateItems.Count > 0 || groupBy.Count > 0)
            {
                foreach (SelectItem item in baseItems)
                {
                    if (!groupKeys.Contains(item.OwnerName + "." + item.ColumnName))
                        return Invalid("select_not_grouped");
                }
            }

            // ---------- final select list (base columns then aggregates) + unique aliases ----------
            var selectItems = new List<SelectItem>();
            var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (SelectItem item in baseItems)
            {
                if (!labels.Add(item.Label))
                    return Invalid("duplicate_output_label");
                selectItems.Add(item);
            }
            foreach (SelectItem item in aggregateItems)
            {
                SelectItem toAdd = item;
                if (!labels.Add(item.Label))
                {
                    // Only default aliases may be auto-suffixed; explicit duplicate aliases are rejected.
                    bool explicitAlias = TryGetAggregateExplicitAlias(aggEl, item.Label);
                    if (explicitAlias)
                        return Invalid("duplicate_alias");
                    string candidate = item.Label;
                    int suffix = 2;
                    while (candidate.Length > 26 && suffix < 100) candidate = candidate[..^1];
                    string baseAlias = candidate;
                    do
                    {
                        candidate = baseAlias + "_" + suffix.ToString(CultureInfo.InvariantCulture);
                        suffix++;
                    } while (!labels.Add(candidate));
                    toAdd = new SelectItem
                    {
                        Label = candidate,
                        Expression = item.Expression,
                        IsAggregate = true,
                        Alias = candidate
                    };
                }
                selectItems.Add(toAdd);
            }

            // ---------- order by ----------
            var orderParts = new List<string>();
            if (TryProp(plan, "order_by", out JsonElement orderEl) && orderEl.ValueKind != JsonValueKind.Null)
            {
                if (orderEl.ValueKind != JsonValueKind.Array)
                    return Invalid("order_by_not_array");
                if (orderEl.GetArrayLength() > MaxOrderBy)
                    return Invalid("too_many_order_by");
                foreach (JsonElement oEl in orderEl.EnumerateArray())
                {
                    if (oEl.ValueKind != JsonValueKind.Object)
                        return Invalid("order_by_not_object");
                    if (!TryGetString(oEl, "column", out string orderToken) && !TryGetString(oEl, "alias", out orderToken))
                        return Invalid("order_by_missing_field");
                    if (TryGetString(oEl, "table", out string orderTable) && !orderToken.Contains('.'))
                        orderToken = orderTable + "." + orderToken;
                    orderToken = CleanIdentifier(orderToken);
                    if (orderToken.Length == 0)
                        return Invalid("invalid_order_by");

                    string dir = "ASC";
                    if (TryGetString(oEl, "dir", out string dirToken) || TryGetString(oEl, "direction", out dirToken))
                    {
                        string d = dirToken.Trim().ToLowerInvariant();
                        if (d is "asc" or "ascending") dir = "ASC";
                        else if (d is "desc" or "descending") dir = "DESC";
                        else return Invalid("invalid_order_dir");
                    }

                    SelectItem? direct = selectItems.FirstOrDefault(s => string.Equals(s.Label, orderToken, StringComparison.OrdinalIgnoreCase));
                    if (direct != null)
                    {
                        orderParts.Add((direct.IsAggregate ? $"[{direct.Alias}]" : direct.Expression) + " " + dir);
                        continue;
                    }

                    ColumnRef? oRef = ResolveColumn(orderToken, baseRel, joins, catalog, out AiPlanBuildResult? oErr);
                    if (oRef == null)
                        return oErr!;
                    SelectItem? mapped = selectItems.FirstOrDefault(s => !s.IsAggregate &&
                        string.Equals(s.OwnerName, oRef.Relation.Name, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(s.ColumnName, oRef.Column.Name, StringComparison.OrdinalIgnoreCase));
                    if (mapped == null)
                        return Invalid("order_by_not_selected");
                    orderParts.Add(mapped.Expression + " " + dir);
                }
            }
            if (orderParts.Count == 0)
            {
                SelectItem first = selectItems[0];
                orderParts.Add((first.IsAggregate ? $"[{first.Alias}]" : first.Expression) + " ASC");
            }

            // ---------- distinct + limit ----------
            bool distinct = false;
            if (TryProp(plan, "distinct", out JsonElement distinctEl) && distinctEl.ValueKind != JsonValueKind.Null)
            {
                if (distinctEl.ValueKind == JsonValueKind.True) distinct = true;
                else if (distinctEl.ValueKind == JsonValueKind.False) distinct = false;
                else return Invalid("invalid_distinct");
            }

            int limit = DefaultRows;
            if (TryProp(plan, "limit", out JsonElement limitEl) && limitEl.ValueKind != JsonValueKind.Null)
            {
                if (limitEl.ValueKind != JsonValueKind.Number || !limitEl.TryGetInt32(out limit))
                    return Invalid("invalid_limit");
                limit = Math.Clamp(limit, MinRows, MaxRows);
            }

            // ---------- write the server-owned parameterized SELECT ----------
            var sql = new StringBuilder();
            sql.Append("SELECT ");
            if (distinct)
                sql.Append("DISTINCT ");
            sql.Append("TOP (@__limit) ");
            sql.Append(string.Join(", ", selectItems.Select(s => s.Expression + " AS [" + EscapeBracket(s.Label) + "]")));
            sql.Append(" FROM [dbo].[").Append(EscapeBracket(baseRel.Name)).Append("] AS [").Append(EscapeBracket(baseRel.Name)).Append(']');
            foreach (JoinInfo join in joins)
            {
                sql.Append(" INNER JOIN [dbo].[").Append(EscapeBracket(join.Relation.Name)).Append("] AS [").Append(EscapeBracket(join.Relation.Name))
                    .Append("] ON [").Append(EscapeBracket(join.Relation.Name)).Append("].[").Append(EscapeBracket(join.From.Name))
                    .Append("] = [").Append(EscapeBracket(join.Included.Name)).Append("].[").Append(EscapeBracket(join.To.Name)).Append(']');
            }
            if (conditions.Count > 0)
                sql.Append(" WHERE ").Append(string.Join(" AND ", conditions));
            if (groupBy.Count > 0)
            {
                sql.Append(" GROUP BY ");
                sql.Append(string.Join(", ", groupBy.Select(g => $"[{g.Relation.Name}].[{g.Column.Name}]")));
            }
            sql.Append(" ORDER BY ").Append(string.Join(", ", orderParts));

            parameters.Add(new SqlParameter("@__limit", System.Data.SqlDbType.Int) { Value = limit });

            string description = baseRel.Name;
            if (joins.Count > 0)
                description += " + " + string.Join(" + ", joins.Select(j => j.Relation.Name));

            return new AiPlanBuildResult
            {
                Status = AiPlanStatus.Ok,
                Sql = sql.ToString(),
                Parameters = parameters,
                RelationName = baseRel.Name,
                Description = description,
                OutputLabels = selectItems.Select(s => s.Label).ToList(),
                Limit = limit,
                Note = columnsCapped ? $"Showing the first {MaxColumns} readable columns." : string.Empty
            };
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------

        private static AiPlanBuildResult Invalid(string code) => new() { Status = AiPlanStatus.Invalid, FailureCode = code };

        private static AiPlanBuildResult Blocked(string code, string relationName = "") => new() { Status = AiPlanStatus.BlockedSensitive, FailureCode = code, RelationName = relationName };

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

        private static string CleanIdentifier(string? value)
        {
            string text = (value ?? string.Empty).Trim();
            if (text.Length >= 2 && ((text[0] == '[' && text[^1] == ']') || (text[0] == '`' && text[^1] == '`') || (text[0] == '"' && text[^1] == '"')))
                text = text[1..^1].Trim();
            return text;
        }

        private static bool TrySplitColumnToken(string? token, out string? table, out string column)
        {
            table = null;
            column = string.Empty;
            string text = (token ?? string.Empty).Trim();
            if (text.Length == 0 || text.Length > 300)
                return false;
            int dot = text.IndexOf('.');
            if (dot < 0)
            {
                column = CleanIdentifier(text);
                return column.Length > 0;
            }
            if (text.IndexOf('.', dot + 1) >= 0)
                return false;
            table = CleanIdentifier(text[..dot]);
            column = CleanIdentifier(text[(dot + 1)..]);
            return table.Length > 0 && column.Length > 0;
        }

        private static string CombineTableQualifier(JsonElement obj, string columnToken)
        {
            string token = (columnToken ?? string.Empty).Trim();
            if (!token.Contains('.') && TryGetString(obj, "table", out string table) && table.Trim().Length > 0)
                return table.Trim() + "." + token;
            return token;
        }

        private static AiDbColumn? FindColumn(AiDbRelation relation, string name) =>
            relation.Columns.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

        private static bool IsSensitiveLike(string name, AiDatabaseCatalog catalog)
        {
            if (AiDatabaseCatalog.IsSensitiveName(name))
                return true;
            return catalog.RelationList.Any(r => r.Columns.Any(c => c.IsSensitive && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)));
        }

        private static ColumnRef? ResolveColumn(
            string? token,
            AiDbRelation baseRel,
            IReadOnlyList<JoinInfo> joins,
            AiDatabaseCatalog catalog,
            out AiPlanBuildResult? error)
        {
            error = null;
            if (!TrySplitColumnToken(token, out string? table, out string column))
            {
                error = Invalid("invalid_column");
                return null;
            }

            if (table != null)
            {
                AiDbRelation? owner = null;
                if (string.Equals(baseRel.Name, table, StringComparison.OrdinalIgnoreCase))
                    owner = baseRel;
                else
                    owner = joins.Select(j => j.Relation).FirstOrDefault(r => string.Equals(r.Name, table, StringComparison.OrdinalIgnoreCase));
                if (owner == null)
                {
                    error = AiDatabaseCatalog.IsSensitiveName(table) ? Blocked("sensitive_column", baseRel.Name) : Invalid("unknown_column");
                    return null;
                }

                AiDbColumn? col = FindColumn(owner, column);
                if (col == null)
                {
                    error = IsSensitiveLike(column, catalog) ? Blocked("sensitive_column", baseRel.Name) : Invalid("unknown_column");
                    return null;
                }
                if (col.IsSensitive)
                {
                    error = Blocked("sensitive_column", baseRel.Name);
                    return null;
                }
                return new ColumnRef { Relation = owner, Column = col };
            }

            AiDbColumn? baseCol = FindColumn(baseRel, column);
            if (baseCol != null)
            {
                if (baseCol.IsSensitive)
                {
                    error = Blocked("sensitive_column", baseRel.Name);
                    return null;
                }
                return new ColumnRef { Relation = baseRel, Column = baseCol };
            }

            var matches = new List<ColumnRef>();
            foreach (JoinInfo join in joins)
            {
                AiDbColumn? joinCol = FindColumn(join.Relation, column);
                if (joinCol != null)
                        matches.Add(new ColumnRef { Relation = join.Relation, Column = joinCol });
            }
            if (matches.Count == 1)
            {
                if (matches[0].Column.IsSensitive)
                {
                    error = Blocked("sensitive_column", baseRel.Name);
                    return null;
                }
                return matches[0];
            }
            if (matches.Count > 1)
            {
                error = Invalid("ambiguous_column");
                return null;
            }

            error = IsSensitiveLike(column, catalog) ? Blocked("sensitive_column", baseRel.Name) : Invalid("unknown_column");
            return null;
        }

        private static bool HasForeignKeyEdge(AiDatabaseCatalog catalog, string tableA, string columnA, string tableB, string columnB)
        {
            foreach (AiDbForeignKey fk in catalog.ForeignKeys)
            {
                bool forward = string.Equals(fk.ParentTable, tableA, StringComparison.OrdinalIgnoreCase) &&
                               string.Equals(fk.ParentColumn, columnA, StringComparison.OrdinalIgnoreCase) &&
                               string.Equals(fk.ReferencedTable, tableB, StringComparison.OrdinalIgnoreCase) &&
                               string.Equals(fk.ReferencedColumn, columnB, StringComparison.OrdinalIgnoreCase);
                if (forward)
                    return true;
                bool reverse = string.Equals(fk.ReferencedTable, tableA, StringComparison.OrdinalIgnoreCase) &&
                               string.Equals(fk.ReferencedColumn, columnA, StringComparison.OrdinalIgnoreCase) &&
                               string.Equals(fk.ParentTable, tableB, StringComparison.OrdinalIgnoreCase) &&
                               string.Equals(fk.ParentColumn, columnB, StringComparison.OrdinalIgnoreCase);
                if (reverse)
                    return true;
            }
            return false;
        }

        private static string NormalizeOperator(string op)
        {
            string value = (op ?? string.Empty).Trim().ToLowerInvariant();
            return value switch
            {
                "=" or "==" or "eq" or "equals" => "eq",
                "!=" or "<>" or "ne" or "noteq" or "not_equal" => "ne",
                ">" or "gt" => "gt",
                ">=" or "gte" => "gte",
                "<" or "lt" => "lt",
                "<=" or "lte" => "lte",
                "contains" or "like" or "has" => "contains",
                "startswith" or "starts_with" or "begins" => "startswith",
                "endswith" or "ends_with" => "endswith",
                "in" => "in",
                "between" => "between",
                "isnull" or "is_null" or "null" => "isnull",
                "notnull" or "not_null" or "isnotnull" or "is_not_null" => "notnull",
                _ => string.Empty
            };
        }

        private static string EscapeLike(string value) =>
            value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[");

        private static string EscapeBracket(string value) => value.Replace("]", "]]");

        private static bool TryConvertScalar(AiDbColumn column, JsonElement element, out object? typed)
        {
            typed = null;
            if (element.ValueKind is JsonValueKind.Array or JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined)
                return false;

            if (column.IsString)
            {
                string text;
                if (element.ValueKind == JsonValueKind.String)
                {
                    text = element.GetString() ?? string.Empty;
                    if (text.Length > MaxValueLength)
                        return false;
                }
                else if (element.ValueKind == JsonValueKind.Number)
                {
                    text = element.GetRawText();
                    if (text.Length > MaxValueLength)
                        return false;
                }
                else if (element.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    text = element.GetBoolean() ? "true" : "false";
                }
                else
                {
                    return false;
                }
                typed = text;
                return true;
            }

            if (column.IsBoolean)
            {
                if (element.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    typed = element.GetBoolean();
                    return true;
                }
                if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out long b) && (b == 0 || b == 1))
                {
                    typed = b == 1;
                    return true;
                }
                if (element.ValueKind == JsonValueKind.String)
                {
                    string s = (element.GetString() ?? string.Empty).Trim().ToLowerInvariant();
                    if (s is "true" or "1" or "yes" or "y") { typed = true; return true; }
                    if (s is "false" or "0" or "no" or "n") { typed = false; return true; }
                }
                return false;
            }

            if (column.IsDate)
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
                if (string.Equals(column.DataType, "date", StringComparison.OrdinalIgnoreCase))
                    dt = dt.Date;
                typed = dt;
                return true;
            }

            if (column.IsNumeric)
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

                switch (column.DataType.ToLowerInvariant())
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

            return false;
        }

        private static bool TryGetAggregateExplicitAlias(JsonElement aggEl, string label)
        {
            if (aggEl.ValueKind != JsonValueKind.Array)
                return false;
            foreach (JsonElement item in aggEl.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object && TryGetString(item, "alias", out string alias) &&
                    string.Equals(alias.Trim(), label, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
