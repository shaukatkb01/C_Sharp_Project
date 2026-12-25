using System.Data;
using System.Globalization;
using SupplyBranchWeb.Models;

namespace SupplyBranchWeb.Helpers
{
    /// <summary>
    /// Builds RDLC-style report definitions and render rows for the Reports page.
    /// Column order, headers, widths, grouping and totals mirror the files in
    /// PostalRegistor/SupplyBranch/Reports/RDLC.
    /// </summary>
    public static class ReportBuilder
    {
        public static readonly string[] ReportTypes =
        {
            "office-wise-supply",
            "category-wise-supply",
            "supply-register",
            "indent-register",
            "pending-supplies",
            "dispatch-register",
            "invoice-register",
            "index-register",
            "current-stock",
            "stock-register",
            "office-wise-indent",
            "category-wise-indent",
            "sale-return-register"
        };

        public static string Normalize(string? reportType)
        {
            string value = (reportType ?? string.Empty).Trim().ToLowerInvariant();
            return ReportTypes.Contains(value) ? value : "indent-register";
        }

        public static string DisplayName(string reportType) => reportType switch
        {
            "office-wise-supply" => "Office Wise Supply",
            "category-wise-supply" => "Category Wise Supply",
            "supply-register" => "Supply Register",
            "indent-register" => "Indent Register",
            "pending-supplies" => "Pending Supplies",
            "dispatch-register" => "Dispatch Register",
            "invoice-register" => "Invoice Register",
            "index-register" => "Index Register",
            "current-stock" => "Current Stock",
            "stock-register" => "Stock Register",
            "office-wise-indent" => "Office Wise Indent",
            "category-wise-indent" => "Category Wise Indent",
            "sale-return-register" => "Sale Return Register",
            _ => "Indent Register"
        };

        public static ReportDefinition Create(string reportType)
        {
            ReportDefinition d = new ReportDefinition { ReportType = reportType };

            switch (reportType)
            {
                case "office-wise-supply":
                    d.Title = "SUPPLY REGISTOR-OFFICE WISE";
                    d.Landscape = true;
                    d.Groups.AddRange(new[]
                    {
                        G("Office Name", "OfficeName"),
                        G("Indent No", "IndentNo"),
                        G("Indent Date", "IndentDate", "date:dd,MM,yy"),
                        G("Supply No", "SupplyNo"),
                        G("Supply Date", "SupplyDate", "date:dd.MM.yy"),
                        G("Category", "CategoryName")
                    });
                    d.Columns.AddRange(new[]
                    {
                        C("Denomination", "Denomination", 0.80208, "right", "denom"),
                        C("Indent Qty", "IndentTotalPieces", 1, "right", "int"),
                        C("Supply Qty", "SupplyTotalPieces", 1, "right", "int"),
                        C("Balance", "BalanceTotalPieces", 0.79167, "right", "int")
                    });
                    d.SortFields.AddRange(new[]
                    {
                        "OfficeName", "IndentNo", "IndentDate", "SupplyNo", "SupplyDate",
                        "CategoryName", "Denomination"
                    });
                    break;

                case "category-wise-supply":
                    d.Title = "SUPPLY REGISTOR-CATEGORY WISE";
                    d.Landscape = true;
                    d.Groups.AddRange(new[]
                    {
                        G("Category Name", "CategoryName"),
                        G("Office Name", "OfficeName")
                    });
                    d.Columns.AddRange(new[]
                    {
                        C("Supply No", "SupplyNo", 1.82292),
                        C("Supply Date", "SupplyDate", 0.875, "left", "date:dd.MM.yy"),
                        C("Denomination", "Denomination", 0.6875, "right", "denom"),
                        C("Sheets", "SupplySheets", 0.79167, "right", "int"),
                        C("Pieces", "SupplyPieces", 0.73958, "right", "int"),
                        C("Total Pieces", "SupplyTotalPieces", 0.95833, "right", "int")
                    });
                    d.SortFields.AddRange(new[]
                    {
                        "CategoryName", "OfficeName", "SupplyDate", "SupplyNo", "Denomination"
                    });
                    break;

                case "supply-register":
                case "dispatch-register":
                    d.Title = "Supply Registor";
                    d.Subtitle = reportType == "dispatch-register" ? "Dispatch register (issued supplies)" : string.Empty;
                    d.Landscape = true;
                    d.Groups.AddRange(new[]
                    {
                        G("Office Name", "OfficeName"),
                        G("Indent No", "IndentNo"),
                        G("Indent Date", "IndentDate", "date:dd,MM,yy"),
                        G("Supply No", "SupplyNo")
                    });
                    d.Columns.AddRange(new[]
                    {
                        C("Supply Date", "SupplyDate", 0.83333, "left", "date:dd,MM,yy"),
                        C("Category Name", "CategoryName", 0.8125),
                        C("Denomination", "Denomination", 0.59375, "right", "denom"),
                        C("Indent Qty (Pieces)", "IndentTotalPieces", 0.88542, "right", "int"),
                        C("Supply Sheets", "SupplySheets", 0.66667, "right", "int"),
                        C("Supply Pieces", "SupplyPieces", 0.71528, "right", "int"),
                        C("TotalSupply (Pieces)", "SupplyTotalPieces", 0.89584, "right", "int"),
                        C("Balance sheets", "BalanceSheets", 0.85417, "right", "int")
                    });
                    if (reportType == "supply-register")
                    {
                        d.SortFields.Add("SupplyNo");
                    }
                    else
                    {
                        d.SortFields.AddRange(new[]
                        {
                            "OfficeName", "IndentNo", "IndentDate", "SupplyNo", "SupplyDate",
                            "CategoryName", "Denomination"
                        });
                    }
                    break;

                case "indent-register":
                case "pending-supplies":
                    d.Title = "Indent Register";
                    d.Subtitle = reportType == "pending-supplies" ? "Pending supplies only" : string.Empty;
                    d.Groups.AddRange(new[]
                    {
                        G("Office Name", "OfficeName"),
                        G("Indent No", "IndentNo"),
                        G("Indent Date", "IndentDate", "date:dd-MM-yy"),
                        G("Stamp Category", "CategoryName"),
                        G("Denomination", "Denomination", "denom")
                    });
                    d.Columns.AddRange(new[]
                    {
                        C("Indent Sheets", "IndentSheets", 0.88125, "right", "int"),
                        C("Indent Pieces", "IndentPieces", 0.77083, "right", "int"),
                        C("Total Supply Sheet", "TotalSupplySheet", 1.25, "right", "int"),
                        C("Total Supply Pieces", "TotalSupplyPieces", 1, "right", "int"),
                        C("Current Balance Sheets", "CurrentBalanceSheets", 1, "right", "int")
                    });
                    d.SortFields.AddRange(new[]
                    {
                        "OfficeName", "IndentNo", "IndentDate", "CategoryName", "Denomination"
                    });
                    break;

                case "office-wise-indent":
                    d.Title = "Indent Registor Office wise";
                    d.Landscape = true;
                    d.Groups.AddRange(new[]
                    {
                        G("Office Name", "OfficeName"),
                        G("Indent No", "IndentNo"),
                        G("Indent Date", "IndentDate", "date:dd.MM.yy")
                    });
                    d.Columns.AddRange(new[]
                    {
                        C("Category Name", "CategoryName", 2.3),
                        C("Denomination", "Denomination", 1.2, "right", "denom"),
                        C("Sheet", "IndentSheets", 1.0, "right", "int"),
                        C("Piece", "IndentPieces", 1.0, "right", "int"),
                        C("Total Pieces", "IndentTotalPieces", 1.2, "right", "int"),
                        C("Remarks", "Remarks", 1.8)
                    });
                    d.SortFields.AddRange(new[]
                    {
                        "OfficeName", "IndentDate", "IndentNo", "CategoryName", "Denomination"
                    });
                    break;

                case "category-wise-indent":
                    d.Title = "Indent Registor Category wise";
                    d.Landscape = true;
                    d.Groups.AddRange(new[]
                    {
                        G("Category Name", "CategoryName"),
                        G("Office", "OfficeName"),
                        G("Indent No", "IndentNo"),
                        G("Status", "StatusName"),
                        G("Date", "IndentDate", "date:dd.MM.yy")
                    });
                    d.Columns.AddRange(new[]
                    {
                        C("Denomination", "Denomination", 1.0, "right", "denom"),
                        C("Sheet", "IndentSheets", 1.0, "right", "int"),
                        C("Piece", "IndentPieces", 0.8, "right", "int"),
                        C("Pieces Per Sheet", "PiecesPerSheet", 0.9, "right", "int"),
                        C("Total Pieces", "IndentTotalPieces", 1.2, "right", "int")
                    });
                    d.SortFields.AddRange(new[]
                    {
                        "CategoryName", "IndentDate", "OfficeName", "IndentNo", "Denomination"
                    });
                    break;

                case "invoice-register":
                    d.Title = "Invoice Registor";
                    d.Landscape = true;
                    d.Columns.AddRange(new[]
                    {
                        C("Office", "OfficeName", 2.8),
                        C("Supply No", "SupplyNo", 2.5),
                        C("Invoice No", "InvoiceNo", 2.5)
                    });
                    d.SortFields.Add("SupplyNo");
                    break;

                case "index-register":
                    d.Title = "Index Registor";
                    d.Landscape = true;
                    d.Groups.AddRange(new[]
                    {
                        G("Supply Date", "SupplyDate", "date:dd.MM.yy"),
                        G("Supply No", "SupplyNo"),
                        G("Office Name", "OfficeName"),
                        new ReportGroup { Label = "Category", Field = "CategoryCod", KeyField = "CategoryName" },
                        G("Packing Details", "PackingQty", "packing")
                    });
                    d.Columns.AddRange(new[]
                    {
                        C("Denomination", "Denomination", 0.71875, "right", "denom"),
                        C("Sheets", "SupplySheets", 0.69792, "right", "int"),
                        C("Pieces", "SupplyPieces", 0.75, "right", "int"),
                        C("Case Details", "CaseCode", 1.83333, "left", "case")
                    });
                    d.SortFields.AddRange(new[]
                    {
                        "SupplyDate", "SupplyNo", "OfficeName", "CategoryName", "PackingQty",
                        "PackingType", "DispatchMode", "Denomination"
                    });
                    break;

                case "current-stock":
                    d.Title = "Current Stock";
                    d.CategoryHeader = true;
                    d.CategoryField = "CategoryName";
                    d.Columns.AddRange(new[]
                    {
                        C("Denomination", "DenominationValue", 1.30, "right", "denom"),
                        C("Packing (Pkt x Sh x Pcs)", "PacketsPerBox", 1.50, "center", "packing"),
                        C("Box", "BalanceBoxQty", 0.56, "right", "int"),
                        C("Pkt", "BalancePacketQty", 0.56, "right", "int"),
                        C("Sheets", "BalanceSheetQty", 0.80, "right", "int"),
                        C("Pieces", "BalanceStampQty", 0.80, "right", "int"),
                        C("Total Stamps", "TotalStamps", 1.10, "right", "int"),
                        C("Last Modified", "ModifiedDate", 0.98, "left", "date:dd-MMM-yy")
                    });
                    d.SortFields.AddRange(new[] { "CategoryName", "DenominationValue" });
                    break;

                case "stock-register":
                    d.Title = "Stock Register";
                    d.Columns.AddRange(new[]
                    {
                        C("Date", "TransactionDate", 0.70, "left", "date:dd-MMM-yyyy"),
                        C("Category", "StampCategory", 0.98),
                        C("Denom.", "Denomination", 0.56, "right"),
                        C("Type", "TransactionType", 0.32, "center"),
                        C("Office", "OfficeName", 1.30, "left", "dash"),
                        C("Box", "BoxQty", 0.32, "right", "int"),
                        C("Pkt", "PacketQty", 0.36, "right", "int"),
                        C("Sheets", "SheetQty", 0.64, "right", "int"),
                        C("Pieces", "StampQty", 0.42, "right", "int"),
                        C("Reference", "ReferenceNo", 1.22, "left", "dash"),
                        C("Remarks", "Remarks", 0.78)
                    });
                    break;

                case "sale-return-register":
                    d.Title = "Sale Return Register";
                    d.Landscape = true;
                    d.Columns.AddRange(new[]
                    {
                        C("Return No", "ReturnNo", 1.2),
                        C("Return Date", "ReturnDate", 0.9, "left", "date:dd-MM-yyyy"),
                        C("Supply No", "SupplyNo", 1.2),
                        C("Office", "OfficeName", 2.2),
                        C("Category", "CategoryName", 1.5),
                        C("Denomination", "Denomination", 0.8, "right", "denom"),
                        C("Return Sheets", "ReturnSheets", 0.8, "right", "int"),
                        C("Loose Pieces", "ReturnLoosePieces", 0.8, "right", "int"),
                        C("Total Pieces", "ReturnTotalPieces", 0.9, "right", "int"),
                        C("Status", "StatusName", 0.8)
                    });
                    d.SortFields.AddRange(new[] { "ReturnDate", "ReturnNo", "CategoryName", "Denomination" });
                    break;

                default:
                    d.Title = "Indent Register";
                    break;
            }

            return d;
        }

        public static List<ReportRenderRow> BuildRows(ReportDefinition definition, DataTable data)
        {
            var rows = new List<ReportRenderRow>();
            var source = data.Rows.Cast<DataRow>().ToList();

            if (definition.SortFields.Count > 0)
            {
                source.Sort((a, b) =>
                {
                    foreach (string field in definition.SortFields)
                    {
                        int result = CompareValues(a, b, field);
                        if (result != 0) return result;
                    }
                    return 0;
                });
            }

            if (definition.CategoryHeader)
            {
                foreach (var group in source.GroupBy(r => Text(r, definition.CategoryField)))
                {
                    int count = group.Count();
                    rows.Add(new ReportRenderRow
                    {
                        Kind = "category",
                        Value = group.Key.ToUpperInvariant() + "     (" + count.ToString("#,##0") +
                                (count == 1 ? " item)" : " items)"),
                        Span = definition.Columns.Count
                    });

                    foreach (DataRow row in group)
                    {
                        rows.Add(DetailRow(definition, row));
                    }
                }
            }
            else
            {
                int levels = definition.Groups.Count;
                var current = new string?[levels];

                foreach (DataRow row in source)
                {
                    int firstChanged = -1;
                    for (int i = 0; i < levels; i++)
                    {
                        string key = GroupKey(row, definition.Groups[i]);
                        if (firstChanged < 0 && current[i] != key)
                        {
                            firstChanged = i;
                        }
                    }

                    if (firstChanged >= 0)
                    {
                        for (int i = firstChanged; i < levels; i++)
                        {
                            current[i] = GroupKey(row, definition.Groups[i]);
                            rows.Add(new ReportRenderRow
                            {
                                Kind = "group",
                                Level = i,
                                Label = definition.Groups[i].Label,
                                Value = GroupValue(row, definition.Groups[i])
                            });
                        }
                    }

                    rows.Add(DetailRow(definition, row));
                }
            }

            foreach (ReportTotal total in definition.Totals)
            {
                rows.Add(new ReportRenderRow { Kind = "total", Total = total });
            }

            return rows;
        }

        /// <summary>IN / OUT / NET totals for the Stock Register, matching rptStockRegister.rdlc.</summary>
        public static List<ReportTotal> StockTotals(DataTable data)
        {
            long Sum(string type, string field) => data.Rows.Cast<DataRow>()
                .Where(r => string.Equals(Text(r, "TransactionType"), type, StringComparison.OrdinalIgnoreCase))
                .Sum(r => Whole(r, field));

            long inBox = Sum("IN", "BoxQty"), outBox = Sum("OUT", "BoxQty");
            long inPkt = Sum("IN", "PacketQty"), outPkt = Sum("OUT", "PacketQty");
            long inSheet = Sum("IN", "SheetQty"), outSheet = Sum("OUT", "SheetQty");
            long inPcs = Sum("IN", "StampQty"), outPcs = Sum("OUT", "StampQty");

            return new List<ReportTotal>
            {
                new ReportTotal
                {
                    Label = "TOTAL IN   (receipts / opening)",
                    LabelSpan = 5,
                    TailSpan = 2,
                    Values = new List<string>
                    {
                        inBox.ToString("#,##0"), inPkt.ToString("#,##0"),
                        inSheet.ToString("#,##0"), inPcs.ToString("#,##0")
                    }
                },
                new ReportTotal
                {
                    Label = "TOTAL OUT   (issues to offices)",
                    LabelSpan = 5,
                    TailSpan = 2,
                    Values = new List<string>
                    {
                        outBox.ToString("#,##0"), outPkt.ToString("#,##0"),
                        outSheet.ToString("#,##0"), outPcs.ToString("#,##0")
                    }
                },
                new ReportTotal
                {
                    Label = "NET MOVEMENT   (IN - OUT)",
                    LabelSpan = 5,
                    TailSpan = 2,
                    Values = new List<string>
                    {
                        (inBox - outBox).ToString("#,##0"),
                        (inPkt - outPkt).ToString("#,##0"),
                        (inSheet - outSheet).ToString("#,##0"),
                        (inPcs - outPcs).ToString("#,##0")
                    }
                }
            };
        }

        private static ReportRenderRow DetailRow(ReportDefinition definition, DataRow row)
        {
            var cells = new List<string>(definition.Columns.Count);
            foreach (ReportColumn column in definition.Columns)
            {
                cells.Add(FormatValue(row, column));
            }

            return new ReportRenderRow { Kind = "detail", Cells = cells };
        }

        private static string FormatValue(DataRow row, ReportColumn column)
        {
            object? value = Value(row, column.Field);

            switch (column.Format)
            {
                case "int":
                    return value == null ? string.Empty : Whole(row, column.Field).ToString("#,##0");

                case "money":
                    return value == null ? string.Empty : Number(row, column.Field).ToString("#,##0.##");

                case "denom":
                    return DocumentPrintFormat.DenominationText(value);

                case "packing":
                    if (value == null) return "-";
                    return Number(row, "PacketsPerBox").ToString("#,##0") + " x " +
                           Number(row, "SheetsPerPacket").ToString("#,##0") + " x " +
                           Number(row, "PiecesPerSheet").ToString("#,##0");

                case "dash":
                    string dashed = Text(row, column.Field);
                    return dashed.Length == 0 ? "-" : dashed;

                case "case":
                    return Text(row, "CaseCode") + "-" + Text(row, "CaseNoFrom") + "-" + Text(row, "CaseNoTo");

                default:
                    if (column.Format.StartsWith("date:", StringComparison.OrdinalIgnoreCase))
                    {
                        return FormatDate(value, column.Format.Substring(5));
                    }
                    return Text(row, column.Field);
            }
        }

        private static string GroupKey(DataRow row, ReportGroup group)
        {
            return string.IsNullOrEmpty(group.KeyField)
                ? GroupValue(row, group)
                : Text(row, group.KeyField);
        }

        private static string GroupValue(DataRow row, ReportGroup group)
        {
            object? value = Value(row, group.Field);

            switch (group.Format)
            {
                case "int":
                    return value == null ? string.Empty : Whole(row, group.Field).ToString();

                case "denom":
                    return DocumentPrintFormat.DenominationText(value);

                case "cod":
                    return Text(row, group.Field);

                case "packing":
                    return Text(row, "PackingQty") + "-" + Text(row, "PackingType") + "-" + Text(row, "DispatchMode");

                default:
                    if (group.Format.StartsWith("date:", StringComparison.OrdinalIgnoreCase))
                    {
                        return FormatDate(value, group.Format.Substring(5));
                    }
                    return Text(row, group.Field);
            }
        }

        private static int CompareValues(DataRow a, DataRow b, string field)
        {
            object? av = Value(a, field);
            object? bv = Value(b, field);

            if (av == null && bv == null) return 0;
            if (av == null) return -1;
            if (bv == null) return 1;

            if (av is DateTime ad && bv is DateTime bd) return ad.CompareTo(bd);
            if (IsNumber(av) && IsNumber(bv)) return Convert.ToDecimal(av).CompareTo(Convert.ToDecimal(bv));

            return string.Compare(Convert.ToString(av), Convert.ToString(bv),
                StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsNumber(object value)
        {
            return value is byte or short or int or long or float or double or decimal;
        }

        private static object? Value(DataRow row, string field)
        {
            if (string.IsNullOrEmpty(field) || !row.Table.Columns.Contains(field)) return null;
            object value = row[field];
            return value == DBNull.Value ? null : value;
        }

        private static string Text(DataRow row, string field)
        {
            object? value = Value(row, field);
            return value == null ? string.Empty : (Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty).Trim();
        }

        private static long Whole(DataRow row, string field)
        {
            object? value = Value(row, field);
            if (value == null) return 0;
            return long.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture),
                NumberStyles.Any, CultureInfo.InvariantCulture, out long result) ? result : 0;
        }

        private static decimal Number(DataRow row, string field)
        {
            object? value = Value(row, field);
            if (value == null) return 0m;
            return decimal.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture),
                NumberStyles.Any, CultureInfo.InvariantCulture, out decimal result) ? result : 0m;
        }

        private static string FormatDate(object? value, string format)
        {
            if (value == null) return string.Empty;
            if (value is DateTime date) return date.ToString(format, CultureInfo.InvariantCulture);
            return DateTime.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture),
                out DateTime parsed) ? parsed.ToString(format, CultureInfo.InvariantCulture) : string.Empty;
        }

        private static ReportGroup G(string label, string field, string format = "text")
            => new ReportGroup { Label = label, Field = field, Format = format };

        private static ReportColumn C(string header, string field, double width,
            string align = "left", string format = "text")
            => new ReportColumn { Header = header, Field = field, Width = width, Align = align, Format = format };
    }
}
