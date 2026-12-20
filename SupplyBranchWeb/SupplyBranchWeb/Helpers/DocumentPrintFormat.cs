using System.Data;
using System.Globalization;

namespace SupplyBranchWeb.Helpers
{
    /// <summary>
    /// Formatting helpers shared by the RDLC-style print views
    /// (Demand / Dispatch / Memo / Invoice).
    /// </summary>
    public static class DocumentPrintFormat
    {
        public static string Text(object? value)
        {
            return value == null || value == DBNull.Value ? string.Empty : Convert.ToString(value) ?? string.Empty;
        }

        public static int Int(object? value)
        {
            if (value == null || value == DBNull.Value) return 0;
            string raw = Convert.ToString(value)?.Trim() ?? string.Empty;
            return int.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out int number) ? number : 0;
        }

        public static decimal Decimal(object? value)
        {
            if (value == null || value == DBNull.Value) return 0m;
            string raw = Convert.ToString(value)?.Trim() ?? string.Empty;
            return decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal number) ? number : 0m;
        }

        /// <summary>RDLC: Format(value, "#,##0")</summary>
        public static string Number(object? value)
        {
            return Decimal(value).ToString("#,##0", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Denomination display without a trailing ".00".
        /// Accepts both raw decimal values (10.00 -&gt; 10) and values that are
        /// already formatted by SQL (for example "Rs. 10/-"), which are returned as-is.
        /// </summary>
        public static string Denomination(object? value)
        {
            if (value == null || value == DBNull.Value) return string.Empty;

            string raw = Convert.ToString(value)?.Trim() ?? string.Empty;
            if (raw.Length == 0) return string.Empty;

            return decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal number)
                ? number.ToString("#,##0", CultureInfo.InvariantCulture)
                : raw;
        }

        /// <summary>
        /// Full "Rs. n/-" label. Returns an empty string when the denomination
        /// is missing / zero, so a bare "Rs." is never printed.
        /// </summary>
        public static string DenominationText(object? value, string suffix = "/-")
        {
            if (value == null || value == DBNull.Value) return string.Empty;

            string raw = Convert.ToString(value)?.Trim() ?? string.Empty;
            if (raw.Length == 0) return string.Empty;

            if (decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal number))
                return number == 0 ? string.Empty : "Rs. " + number.ToString("#,##0", CultureInfo.InvariantCulture) + suffix;

            // Already formatted by SQL, for example "Rs. 10/-".
            return raw;
        }

        public static bool HasDenomination(object? value)
        {
            return DenominationText(value).Length > 0;
        }

        /// <summary>RDLC: FormatReportDate → dd-MM-yyyy</summary>
        public static string ReportDate(object? value)
        {
            if (value == null || value == DBNull.Value) return string.Empty;

            return DateTime.TryParse(Convert.ToString(value), out DateTime date)
                ? date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)
                : string.Empty;
        }

        /// <summary>RDLC: Format(value, "dd-MM-yy")</summary>
        public static string ShortDate(object? value)
        {
            if (value == null || value == DBNull.Value) return string.Empty;

            return DateTime.TryParse(Convert.ToString(value), out DateTime date)
                ? date.ToString("dd-MM-yy", CultureInfo.InvariantCulture)
                : string.Empty;
        }

        /// <summary>RDLC: Format(Denomination,"#,##0") &amp; "/-" &amp; CategoryName</summary>
        public static string Description(DataRow line)
        {
            object? value = line.Table.Columns.Contains("Denomination") ? line["Denomination"] : null;
            string denomination = DenominationText(value);
            if (denomination.Length == 0) return string.Empty;

            string category = Text(line.Table.Columns.Contains("CategoryName") ? line["CategoryName"] : null)
                .Replace("\r", " ")
                .Replace("\n", " ")
                .Trim();

            return denomination + category;
        }

        /// <summary>((Sheets * PiecesPerSheet) + LoosePieces) * Denomination</summary>
        public static decimal FaceValue(DataRow line)
        {
            decimal total = (Int(line["SupplySheets"]) * Int(line["PiecesPerSheet"])) + Int(line["SupplyPieces"]);
            return total * Decimal(line["Denomination"]);
        }

        public static string FaceValueText(DataRow line)
        {
            return Number(FaceValue(line));
        }

        /// <summary>
        /// RDLC packing text used by Dispatch / Memo / Invoice:
        /// "03 Bags", "05 Box(es)" or the custom "Other" packing name.
        /// </summary>
        public static string PackingText(DataRow header)
        {
            string packing = Text(header["PackingType"]).Trim();
            string other = Text(header["OtherPackingType"]).Trim();
            int qty = Int(header["PackingQty"]);

            if (string.Equals(packing, "other", StringComparison.OrdinalIgnoreCase))
                return other.Length > 0 ? other : "Other";

            string unit = string.Equals(packing, "case", StringComparison.OrdinalIgnoreCase) ? "Box(es)" : packing;
            return qty.ToString("00", CultureInfo.InvariantCulture) + "  " + unit;
        }

        /// <summary>VB Val(): leading numeric part of a string, 0 when none.</summary>
        public static int Val(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return 0;

            value = value.Trim();
            int index = 0;

            while (index < value.Length && (char.IsDigit(value[index]) || value[index] == '-'))
                index++;

            return index > 0 && int.TryParse(value.Substring(0, index), out int number) ? number : 0;
        }

        public static string Trimmed(object? value)
        {
            return Text(value).Trim();
        }
    }
}
