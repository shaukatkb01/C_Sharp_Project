using System.Globalization;

namespace SupplyBranchWeb.Helpers
{
    /// <summary>
    /// Legacy Postal Stamp invoice rules that lived in the WinForms code-behind:
    /// PendingInvoicePrint.cs PMG circle mapping / reminder letter paragraphs / ordinal
    /// suffixes, and the InvoicePrint.cs report header reference number.
    /// </summary>
    public static class PSInvoiceLegacy
    {
        public const string ReminderReferenceNo = "No.Ps.16-3/2023-24";
        public const string ReminderSubject = "ACKNOWLEDGEMENT OF INVOICES.";

        /// <summary>Port of PendingInvoicePrint.cmb_Address_SelectedIndexChanged switch.</summary>
        public static string PmgsRegion(int bureauId) => bureauId switch
        {
            4 or 14 or 16 => " Northern Punjab Circle, Rawalpindi,",
            11 or 15 => " Southern Punjab Circle, Multan",
            13 or 19 or 3 or 8 or 9 or 10 => " Central Punjab Circle, Lahore,",
            2 => " Metropolitan Circle, Karachi,",
            12 or 18 or 7 => " Northern Sindh Circle,",
            6 => " Balochistan Circle, Quetta,",
            5 or 17 => " Khyber Pakhtunkhwa Circle,",
            1 => " Islamabad & GB Circle,",
            _ => string.Empty
        };

        /// <summary>Port of PendingInvoicePrint.PMGName(pmg).</summary>
        public static string PmgReference(int bureauId) =>
            "The Postmaster General," + PmgsRegion(bureauId) +
            " for information and with request to issue direction to concerned for doing the needful attention.";

        /// <summary>Port of PendingInvoicePrint.GetOrdinal: returns e.g. 1&lt;sup&gt;st&lt;/sup&gt;.</summary>
        public static string Ordinal(long number)
        {
            if (number % 100 is >= 11 and <= 13)
                return number.ToString(CultureInfo.InvariantCulture) + "<sup>th</sup>";

            string suffix = (number % 10) switch
            {
                1 => "st",
                2 => "nd",
                3 => "rd",
                _ => "th"
            };
            return number.ToString(CultureInfo.InvariantCulture) + "<sup>" + suffix + "</sup>";
        }

        // Verbatim paragraph texts from PendingInvoicePrint.cs (leading spaces are intentional).
        public static string SubTopFirstReminder(bool multiple) => multiple
            ? "      It is hereby pointed out that the invoices pertaining to philatelic material, including FDCs, leaflets, and postmarks (canceller) for Commemorative Postage Stamps, are still outstanding at your end owing to the persistent non-receipt of acknowledgments. Despite lapse of considerable time, no acknowledgments have been received by this office. The details of the pending invoices are given below."
            : "  It is hereby pointed out that the invoice pertaining to philatelic material, including FDCs, leaflets, and postmark (canceller) for Commemorative Postage Stamp, is still outstanding at your end owing to the persistent non-receipt of acknowledgment. Despite lapse of considerable time, no acknowledgment has been received by this office. The details of the pending invoice are given below.";

        public static string SubTopSecondReminder(bool multiple, DateTime lastReminderDate)
        {
            string date = lastReminderDate.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);
            return multiple
                ? $"     Kindly refer to this office letter of even No. dated {date}, through which this office pointed out that the invoices pertaining to philatelic material, including FDCs, leaflets, and postmarks (cancellers) for Commemorative Postage Stamp, is still outstanding at your end owing to non-receipt of acknowledgment. The details of the pending invoices are given below."
                : $"     Kindly refer to this office letter of even No. dated {date}, through which this office pointed out that the invoice pertaining to philatelic material, including FDCs, leaflets, and postmark (cancellers) for Commemorative Postage Stamp, is still outstanding at your end owing to non-receipt of acknowledgment. The details of the pending invoice are given below.";
        }

        public static string SubBottom(bool multiple) => multiple
            ? "      In view of the above, you are requested to furnish the acknowledgments of the aforementioned invoices without any further delay, positively, for completion of office record."
            : "      In view of the above, you are requested to furnish the acknowledgment of the aforementioned invoice without any further delay, positively, for completion of office record.";
    }
}
