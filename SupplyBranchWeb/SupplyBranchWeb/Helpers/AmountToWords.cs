using System.Globalization;

namespace SupplyBranchWeb.Helpers
{
    /// <summary>Rupee amount in words, same output as the RDLC FormatAmountScale code.</summary>
    public static class AmountToWords
    {
        public static string Convert(object? amount)
        {
            if (amount == null || amount == DBNull.Value) return "Zero Only";

            if (!decimal.TryParse(System.Convert.ToString(amount), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal value))
                return "Zero Only";

            if (value < 0)
                return "Minus " + Number(Math.Abs(value)) + " Only";

            return Number(value) + " Only";
        }

        private static string Number(decimal amount)
        {
            if (amount == 0) return "Zero";

            long whole = (long)Math.Floor(amount);
            string words = Whole(whole);

            int paisa = (int)Math.Round((amount - whole) * 100);

            if (paisa > 0)
                words += " and " + Whole(paisa) + " Paisa";

            return words;
        }

        private static string Whole(long number)
        {
            string[] ones =
            {
                "", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten",
                "Eleven", "Twelve", "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen"
            };

            string[] tens =
            {
                "", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety"
            };

            if (number < 20) return ones[number];

            if (number < 100)
                return tens[number / 10] + (number % 10 > 0 ? " " + ones[number % 10] : "");

            if (number < 1000)
                return ones[number / 100] + " Hundred" +
                       (number % 100 > 0 ? " " + Whole(number % 100) : "");

            if (number < 1000000)
                return Whole(number / 1000) + " Thousand" +
                       (number % 1000 > 0 ? " " + Whole(number % 1000) : "");

            if (number < 1000000000)
                return Whole(number / 1000000) + " Million" +
                       (number % 1000000 > 0 ? " " + Whole(number % 1000000) : "");

            return Whole(number / 1000000000) + " Billion" +
                   (number % 1000000000 > 0 ? " " + Whole(number % 1000000000) : "");
        }
    }
}
