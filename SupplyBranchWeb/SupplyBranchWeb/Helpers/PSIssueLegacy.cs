using System.Globalization;
using System.Text;

namespace SupplyBranchWeb.Helpers
{
    /// <summary>
    /// Legacy rules shared by the PS Branch "Issue Printing Work" forms and reports
    /// (DistributionList.cs, IssuePrinting.cs, IssueMaillist.cs, SingleMaillist.cs, WNS02.cs
    /// and the 12 RDLC files converted to Razor print views in Views/PSIssue).
    /// </summary>
    public static class PSIssueLegacy
    {
        // IssuePrinting.txt_DgRefer default text (57 characters).
        public const string DefaultDgReference = "Director General Pakistan Post Islamabad letter No./Email";
        public const int DefaultDgReferenceLength = 57;

        // IssuePrinting default salient-features template: 12 lines, labels padded to column 28.
        // Built with AppendLine in WinForms so the legacy TextBox length is 595 (571 + 12 * 2).
        public const int DefaultSalientLength = 595;

        public static readonly IReadOnlyList<string> DefaultSalientLines = BuildSalientLines(null);

        /// <summary>Default salient text with CRLF between the 12 lines (no trailing CRLF).</summary>
        public static readonly string DefaultSalientText = string.Join("\r\n", DefaultSalientLines);

        /// <summary>
        /// Database values used to prefill the Issue Printing Work "Salient Features" template
        /// (the desktop form always showed the same static sample values).
        /// </summary>
        public sealed record PSIssueSalientData(
            DateTime? DateOfIssue,
            decimal? StampPrice,
            decimal? SouvenirPrice,
            int StampQuantity,
            string? Printers);

        /// <summary>
        /// 12-line salient-features template with all database-backed values filled in
        /// (Date of Issue, Denomination, Quantity of Stamp, Printers). Lines with no database
        /// source keep the original legacy template value. Passing null returns the exact
        /// legacy default template (595 characters with CRLF line endings).
        /// </summary>
        public static string BuildSalientText(PSIssueSalientData? data)
        {
            return string.Join("\r\n", BuildSalientLines(data));
        }

        private static string[] BuildSalientLines(PSIssueSalientData? data)
        {
            (string Label, string Value)[] pairs =
            {
                ("Size of Stamp", "56 mm x 35 mm."),
                ("Number of Stamps in a sheet", "3 x 5 (15 Stamps)"),
                ("Denomination", BuildDenomination(data)),
                ("Colors", "CMYK"),
                ("Printing Technology", "Lithography (Offset)"),
                ("Format", "Vertical"),
                ("Paper", "100 GSM W/M Gummed Paper"),
                ("Gum", "PVA"),
                ("Quantity of Stamp", BuildQuantity(data)),
                ("Stamp Design", "Supplied by Customer"),
                ("Printers", string.IsNullOrWhiteSpace(data?.Printers)
                    ? "Pakistan Security Printing Corporation, Karachi."
                    : data!.Printers!.Trim()),
                ("Date of Issue", data?.DateOfIssue?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "10/12/2025")
            };

            return pairs.Select(p => p.Label.PadRight(28) + ": " + p.Value).ToArray();
        }

        private static string BuildDenomination(PSIssueSalientData? data)
        {
            decimal? price = data?.StampPrice;
            if (!price.HasValue || price.Value <= 0) price = data?.SouvenirPrice;
            if (!price.HasValue || price.Value <= 0) return "Rs.30/-";
            return "Rs." + price.Value.ToString("0.##", CultureInfo.InvariantCulture) + "/-";
        }

        private static string BuildQuantity(PSIssueSalientData? data)
        {
            // StockPhilQuantity.StampQty (actual stamp quantity), not StampFCQty / the
            // SupplyType = 1 receipt quantity which is the free-of-cost (FOC) stock.
            int quantity = data?.StampQuantity ?? 0;
            if (quantity <= 0) return "0.0.3 million (Thirty Thousand Only)";
            string words = LakhAmountToWords(quantity);
            string number = quantity.ToString("#,##0", CultureInfo.InvariantCulture);
            return words.Length > 0 ? number + " (" + words + " Only)" : number;
        }

        public static string NormalizeNewlines(string? text)
        {
            return (text ?? string.Empty).Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n");
        }

        /// <summary>
        /// Effective legacy textbox length for the salient-features guards. The default template
        /// counts as 595 characters (the WinForms AppendLine length); any edited text is measured
        /// after normalising line endings to CRLF.
        /// </summary>
        public static int SalientLength(string? text)
        {
            string normalized = NormalizeNewlines(text);
            if (normalized.TrimEnd('\r', '\n') == DefaultSalientText)
                return DefaultSalientLength;
            return normalized.Length;
        }

        /// <summary>
        /// RDLC subject cleanup used by rptDGCircular, rptDGQty and rptWNS02:
        /// the same five case-sensitive Replace calls in the same order, then Trim.
        /// </summary>
        public static string TrimSubjectPrefixes(string? subject)
        {
            string value = subject ?? string.Empty;
            value = value.Replace("Issuance the Commemorative Postage Stamp with Souvenir Sheet", string.Empty);
            value = value.Replace("Issuance the Commemorative Postage Stamp", string.Empty);
            value = value.Replace("Issuance of the Commemorative Postage Stamp and Souvenir Sheet", string.Empty);
            value = value.Replace("Issuance the Special Postage Stamp", string.Empty);
            value = value.Replace("Issuance the Commemorative Souvenir Sheet", string.Empty);
            return value.Trim();
        }

        /// <summary>rptWNS02 Subject cell: UCase(Left(trimmed,1)) &amp; Mid(trimmed,2).</summary>
        public static string WnsSubjectTitle(string? subject)
        {
            string trimmed = TrimSubjectPrefixes(subject);
            if (trimmed.Length == 0) return string.Empty;
            return char.ToUpperInvariant(trimmed[0]) + trimmed.Substring(1);
        }

        /// <summary>
        /// First line of a bureau name split at the first comma, with the trailing comma:
        /// Split(name, ",")(0) &amp; "," (Tag / Invoice) or IIF(contains comma, part0, name) &amp; ","
        /// (DG Qty covering letter - same result when there is no comma).
        /// </summary>
        public static string BureauLine1(string? bureauName)
        {
            string name = bureauName ?? string.Empty;
            int idx = name.IndexOf(',');
            return (idx >= 0 ? name.Substring(0, idx) : name) + ",";
        }

        /// <summary>
        /// Second line of a bureau name split at the first comma. When the name has no comma,
        /// fallbackToWhole returns the whole name (DG Qty letter); otherwise it is empty
        /// (Tag / Invoice assume a comma like the legacy Split(...).GetValue(1)).
        /// </summary>
        public static string BureauLine2(string? bureauName, bool fallbackToWhole = false)
        {
            string name = bureauName ?? string.Empty;
            int idx = name.IndexOf(',');
            if (idx < 0) return fallbackToWhole ? name.Trim() : string.Empty;
            return name.Substring(idx + 1).Trim();
        }

        // -----------------------------------------------------------------
        // Embedded VB code from the RDLC reports
        // -----------------------------------------------------------------

        private static readonly string[] UnitsWords =
        {
            "Zero", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine",
            "Ten", "Eleven", "Twelve", "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen"
        };

        private static readonly string[] TensWords =
        {
            "Zero", "Ten", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety"
        };

        private static readonly string[] LakhUnits =
        {
            "", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine",
            "Ten", "Eleven", "Twelve", "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen"
        };

        private static readonly string[] LakhTens = { "", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety" };

        /// <summary>rptFoundtionPO / rptIssueInvoice: private NumberToWords(num As Integer).</summary>
        private static string NumberToWords(int num)
        {
            if (num < 0) return num.ToString(CultureInfo.InvariantCulture);
            if (num < 20) return UnitsWords[num];
            if (num < 100) return TensWords[num / 10] + (num % 10 > 0 ? "-" + UnitsWords[num % 10] : string.Empty);
            if (num < 1000)
                return UnitsWords[num / 100] + " Hundred" + (num % 100 > 0 ? " " + NumberToWords(num % 100) : string.Empty);
            if (num < 1000000)
                return NumberToWords(num / 1000) + " Thousand" + (num % 1000 > 0 ? " " + NumberToWords(num % 1000) : string.Empty);
            return num.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// rptFoundtionPO / rptIssueInvoice: IntegerToWords(amount As Decimal) with the optional
        /// " Only" suffix (rptIssueInvoice appends it; rptFoundtionPO does not).
        /// </summary>
        public static string IntegerToWords(decimal amount, bool appendOnly)
        {
            decimal floored = Math.Floor(amount);
            int intPart = (int)floored;
            // VB CInt rounds half to even; the DB amounts have 2 decimals so the value is exact.
            int decPart = (int)Math.Round((amount - floored) * 100m, MidpointRounding.ToEven);

            string words = NumberToWords(intPart);
            if (decPart > 0)
                words += " and " + NumberToWords(decPart) + " Paisa";
            return appendOnly ? words + " Only" : words;
        }

        /// <summary>rptNSPCPrintOrder: AmountToWords(n As Double) - Lac / Thousand / Hundred scale.</summary>
        public static string LakhAmountToWords(double n)
        {
            if (n <= 0) return string.Empty;

            string words = string.Empty;
            if (n / 100000 >= 1)
            {
                words += LakhAmountToWords(Math.Floor(n / 100000)) + " Lac ";
                n %= 100000;
            }
            if (n / 1000 >= 1)
            {
                words += LakhAmountToWords(Math.Floor(n / 1000)) + " Thousand ";
                n %= 1000;
            }
            if (n / 100 >= 1)
            {
                words += LakhAmountToWords(Math.Floor(n / 100)) + " Hundred ";
                n %= 100;
            }
            if (n > 0)
            {
                if (words.Length > 0) words += "and ";
                if (n < 20)
                {
                    words += LakhUnits[(int)n];
                }
                else
                {
                    words += LakhTens[(int)(n / 10)];
                    if (n % 10 > 0) words += "-" + LakhUnits[(int)(n % 10)];
                }
            }
            return words.Trim();
        }

        /// <summary>rptIssueMailList / rptSingleMailList: IntegerToWords(num As Integer) + " Only".</summary>
        public static string MailListIntegerToWords(int num)
        {
            string words;
            if (num < 20)
                words = UnitsWords[Math.Max(0, num)];
            else if (num < 100)
                words = TensWords[num / 10] + (num % 10 > 0 ? "-" + UnitsWords[num % 10] : string.Empty);
            else
                words = num.ToString(CultureInfo.InvariantCulture);
            return words + " Only";
        }

        /// <summary>Date formats used by the RDLC expressions (InvariantCulture).</summary>
        public static string FormatDate(DateTime? value, string format)
        {
            return value.HasValue ? value.Value.ToString(format, CultureInfo.InvariantCulture) : string.Empty;
        }

        /// <summary>VB Int(decimal): truncate toward zero.</summary>
        public static long Truncate(decimal value) => (long)decimal.Truncate(value);

        /// <summary>RDLC Int(decimal? / double): truncation, NULL/0 -> 0.</summary>
        public static string IntText(decimal? value) => Truncate(value ?? 0m).ToString(CultureInfo.InvariantCulture);
    }
}
