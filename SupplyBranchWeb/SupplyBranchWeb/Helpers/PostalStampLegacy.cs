namespace SupplyBranchWeb.Helpers
{
    /// <summary>
    /// Legacy Postal Stamp (PSDB / FileIndex WinForms) rules that cannot come from the
    /// shared SupplyDB lookup tables:
    /// - SupplyDB.dbo.Status belongs to the Supply Branch module (Draft/Approved/...).
    ///   The Postal Stamp app stored its own statuses (Ids 1..3) in PSDB.dbo.Status.
    /// - File types 1..4 are auto-numbered (Ps.3-n/yyyy) and get status 2, others status 3.
    /// </summary>
    public static class PostalStampLegacy
    {
        public sealed record StatusOption(int Id, string Name);

        public static readonly IReadOnlyList<StatusOption> Statuses = new[]
        {
            new StatusOption(1, "Issued"),
            new StatusOption(2, "Pending"),
            new StatusOption(3, "Not relating to CommFile")
        };

        // SQL expression that reproduces PSDB.dbo.Status names from FileIndex.Status.
        public const string FileStatusSql =
            "CASE f.Status WHEN 1 THEN 'Issued' WHEN 2 THEN 'Pending' WHEN 3 THEN 'Not relating to CommFile' ELSE CONVERT(varchar(20), f.Status) END";

        public static string StatusName(int? status)
        {
            if (status == null) return string.Empty;
            foreach (StatusOption option in Statuses)
            {
                if (option.Id == status.Value) return option.Name;
            }
            return status.Value.ToString();
        }

        public static bool IsAutoNumberedType(int? fileType) => fileType is >= 1 and <= 4;

        public static int StatusForType(int fileType) => IsAutoNumberedType(fileType) ? 2 : 3;

        public static string SubjectForType(int fileType) => fileType switch
        {
            1 => "Issuance the Commemorative Postage Stamp",
            2 => "Issuance the Commemorative Postage stamp with Souvenir Sheet",
            3 => "Issuance the Special Postage Stamp",
            4 => "Issuance the Commemorative Souvenir Sheet",
            5 or 6 => "General File",
            _ => string.Empty
        };

        // -----------------------------------------------------------------
        // Philatelic supply / stationery lookup.
        // SupplyDB.dbo.SupplyType belongs to the Supply Branch module
        // (SupplyTypeID, SupplyTypeCode, SupplyTypeName: PHL/SPS/PPS/ST/COM),
        // while the Postal Stamp forms stored their own codes in PSDB.dbo.SupplyType:
        // 1 Issued-receive, 2 Issued-Supply, 3 Receive, 4 Supply.
        // Never join SupplyDB.dbo.SupplyType for the PS forms.
        // -----------------------------------------------------------------
        public sealed record SupplyTypeOption(int Id, string Name);

        public static readonly IReadOnlyList<SupplyTypeOption> SupplyTypeOptions = new[]
        {
            new SupplyTypeOption(1, "Issued-receive"),
            new SupplyTypeOption(2, "Issued-Supply"),
            new SupplyTypeOption(3, "Receive"),
            new SupplyTypeOption(4, "Supply")
        };

        /// <summary>SQL CASE expression; pass the column name via string.Format(SupplyTypeSql, "P.SupplyType").</summary>
        public const string SupplyTypeSql =
            "CASE {0} WHEN 1 THEN 'Issued-receive' WHEN 2 THEN 'Issued-Supply' WHEN 3 THEN 'Receive' WHEN 4 THEN 'Supply' ELSE CONVERT(varchar(20), {0}) END";

        public static string SupplyTypeName(int? type)
        {
            if (type == null) return string.Empty;
            foreach (SupplyTypeOption option in SupplyTypeOptions)
            {
                if (option.Id == type.Value) return option.Name;
            }
            return type.Value.ToString();
        }

        public static IReadOnlyList<SupplyTypeOption> SupplyTypeChoices(params int[] ids) =>
            ids.Select(id => SupplyTypeOptions.First(t => t.Id == id)).ToList();

        public static bool IsValidSupplyType(int? type) => type is >= 1 and <= 4;
    }
}
