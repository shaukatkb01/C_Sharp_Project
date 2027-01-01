namespace SupplyBranchWeb.Services
{
    public sealed class NavItem
    {
        public string Text { get; init; } = string.Empty;
        public string Controller { get; init; } = "Home";
        public string Action { get; init; } = "Index";
        public string? Code { get; init; }
        public string Icon { get; init; } = "dot";
        public bool AdminOnly { get; init; }
        /// <summary>Optional sub-group heading when a dropdown lists many items (e.g. PS Branch).</summary>
        public string? Group { get; init; }
        /// <summary>Optional route values appended as query string (e.g. tab=...).</summary>
        public string? Tab { get; init; }
    }

    public sealed class NavSection
    {
        public string Title { get; init; } = string.Empty;
        public List<NavItem> Items { get; init; } = new();
    }

    /// <summary>
    /// Same sections and module codes as the desktop sidebar (frmMain).
    /// </summary>
    public static class NavCatalog
    {
        public static readonly List<NavSection> Sections = new()
        {
            new NavSection
            {
                Title = "Main",
                Items =
                {
                    new NavItem { Text = "Dashboard", Controller = "Home", Action = "Index", Icon = "dashboard" },
                    // Phase 3: AI Assistant chat (available to every signed-in user; no module code needed).
                    new NavItem { Text = "AI Assistant", Controller = "AIChat", Action = "Index", Icon = "ai" }
                }
            },
            new NavSection
            {
                Title = "Masters",
                Items =
                {
                    new NavItem { Text = "Office Zone", Controller = "OfficeZone", Action = "Index", Code = "Master", Icon = "zone" },
                    new NavItem { Text = "Office", Controller = "Office", Action = "Index", Code = "Master", Icon = "office" },
                    new NavItem { Text = "Stamp Category", Controller = "StampCategory", Action = "Index", Code = "Master", Icon = "category" },
                    new NavItem { Text = "Denomination", Controller = "Denomination", Action = "Index", Code = "Master", Icon = "money" },
                    new NavItem { Text = "Unit Conversion", Controller = "UnitConversion", Action = "Index", Code = "Master", Icon = "convert" }
                }
            },
            new NavSection
            {
                Title = "Stock",
                Items =
                {
                    new NavItem { Text = "Stock In", Controller = "Stock", Action = "In", Code = "StockIn", Icon = "stockin" },
                    new NavItem { Text = "Stock Balance", Controller = "Stock", Action = "Balance", Code = "StockBalance", Icon = "balance" },
                    new NavItem { Text = "Stock Adjustment", Controller = "Stock", Action = "Adjustment", Code = "StockAdjustment", Icon = "adjust" }
                }
            },
            new NavSection
            {
                Title = "Supply Operations",
                Items =
                {
                    new NavItem { Text = "Indent Entry", Controller = "Indent", Action = "Create", Code = "IndentEntryer", Icon = "indent" },
                    new NavItem { Text = "Indent Correction", Controller = "Indent", Action = "Index", Code = "IndentCorrection", Icon = "correction" },
                    new NavItem { Text = "Supply Search", Controller = "Supply", Action = "Index", Code = "SupplySearch", Icon = "search" },
                    new NavItem { Text = "Draft Supply", Controller = "Supply", Action = "Drafts", Code = "DraftSearch", Icon = "draft" },
                    new NavItem { Text = "Sale Return", Controller = "SaleReturn", Action = "Index", Code = "SaleReturn", Icon = "return" },
                    new NavItem { Text = "Postal Stationery", Controller = "PostalStationery", Action = "Index", Code = "SUPPLY", Icon = "stationery" }
                }
            },
            new NavSection
            {
                // Postal Stamp Branch (legacy WinForms FileIndex) - sub-options mirror the
                // desktop sidebar groups: File, Comm Details, Issue Printing Work,
                // Philatelic Supply, Invoice Work, Address Book, Items, Administration.
                Title = "PS Branch",
                Items =
                {
                    new NavItem { Text = "PS Branch Home", Controller = "PostalStamp", Action = "Index", Code = "POSTALSTAMP", Icon = "dashboard", Group = "Overview" },

                    new NavItem { Text = "Add New File", Controller = "PSFile", Action = "Add", Code = "POSTALSTAMP", Icon = "file", Group = "File Index" },
                    new NavItem { Text = "Edit / Update File", Controller = "PSFile", Action = "Correction", Code = "POSTALSTAMP", Icon = "correction", Group = "File Index" },
                    new NavItem { Text = "Search File", Controller = "PSFile", Action = "Search", Code = "POSTALSTAMP", Icon = "search", Group = "File Index" },

                    new NavItem { Text = "Add New Comm Details", Controller = "PSComm", Action = "Add", Code = "POSTALSTAMP", Icon = "stamp", Group = "Comm Details" },
                    new NavItem { Text = "Edit / Update Comm", Controller = "PSComm", Action = "Correction", Code = "POSTALSTAMP", Icon = "correction", Group = "Comm Details" },
                    new NavItem { Text = "Search Comm Records", Controller = "PSComm", Action = "Search", Code = "POSTALSTAMP", Icon = "search", Group = "Comm Details" },

                    new NavItem { Text = "Add Supply Distribution", Controller = "PSIssue", Action = "Distribution", Code = "POSTALSTAMP", Icon = "truck", Group = "Issue Printing Work" },
                    new NavItem { Text = "Issue Printing Work", Controller = "PSIssue", Action = "Printing", Code = "POSTALSTAMP", Icon = "print", Group = "Issue Printing Work" },
                    new NavItem { Text = "Issue Mail List", Controller = "PSIssue", Action = "MailList", Code = "POSTALSTAMP", Icon = "mail", Group = "Issue Printing Work" },
                    new NavItem { Text = "Single Mail List", Controller = "PSIssue", Action = "SingleMail", Code = "POSTALSTAMP", Icon = "mail", Group = "Issue Printing Work" },
                    new NavItem { Text = "WNS02 Form", Controller = "PSIssue", Action = "Wns02", Code = "POSTALSTAMP", Icon = "report", Group = "Issue Printing Work" },

                    new NavItem { Text = "Stamp Phil Supply", Controller = "PSPhilatelic", Action = "Supply", Code = "POSTALSTAMP", Icon = "stationery", Group = "Philatelic Supply" },
                    new NavItem { Text = "Change Phil Supply", Controller = "PSPhilatelic", Action = "SupplyDetail", Code = "POSTALSTAMP", Icon = "correction", Group = "Philatelic Supply" },
                    new NavItem { Text = "Add Stationery Items", Controller = "PSPhilatelic", Action = "StationeryItems", Code = "POSTALSTAMP", Icon = "box", Group = "Philatelic Supply" },
                    new NavItem { Text = "Stationery Issue", Controller = "PSPhilatelic", Action = "StationeryIssue", Code = "POSTALSTAMP", Icon = "print", Group = "Philatelic Supply" },

                    new NavItem { Text = "Generate Invoice", Controller = "PSInvoice", Action = "Entry", Code = "POSTALSTAMP", Icon = "receipt", Group = "Invoice Work" },
                    new NavItem { Text = "Invoice Correction", Controller = "PSInvoice", Action = "Correction", Code = "POSTALSTAMP", Icon = "correction", Group = "Invoice Work" },
                    new NavItem { Text = "Acknowledge Invoice", Controller = "PSInvoice", Action = "Acknowledge", Code = "POSTALSTAMP", Icon = "receipt", Group = "Invoice Work" },
                    new NavItem { Text = "Print Invoice", Controller = "PSInvoice", Action = "Print", Code = "POSTALSTAMP", Icon = "print", Group = "Invoice Work" },
                    new NavItem { Text = "Pending Invoice", Controller = "PSInvoice", Action = "Pending", Code = "POSTALSTAMP", Icon = "draft", Group = "Invoice Work" },

                    new NavItem { Text = "Add / Edit Address", Controller = "PSAddress", Action = "Index", Code = "POSTALSTAMP", Icon = "address", Group = "Address Book" },
                    new NavItem { Text = "Dispatch Type", Controller = "PSAddress", Action = "DispatchType", Code = "POSTALSTAMP", Icon = "truck", Group = "Address Book" },
                    new NavItem { Text = "Signature Authority", Controller = "PSAddress", Action = "Signature", Code = "POSTALSTAMP", Icon = "sign", Group = "Address Book" },

                    new NavItem { Text = "Add New Items", Controller = "PSItems", Action = "Index", Code = "POSTALSTAMP", Icon = "box", Group = "Items" },

                    new NavItem { Text = "Allow User (Roles)", Controller = "PSAdmin", Action = "UserRoles", Code = "POSTALSTAMP", Icon = "users", Group = "Administration", AdminOnly = true },
                    new NavItem { Text = "Register User", Controller = "PSAdmin", Action = "Register", Code = "POSTALSTAMP", Icon = "users", Group = "Administration", AdminOnly = true },

                    new NavItem { Text = "Postal Stamp Reports", Controller = "PSReports", Action = "Index", Code = "POSTALSTAMP", Icon = "report", Group = "Reports" }
                }
            },
            new NavSection
            {
                Title = "Reports",
                Items =
                {
                    new NavItem { Text = "Indent & Supply Report", Controller = "Reports", Action = "Index", Code = "GeneralReport", Icon = "report" },
                    new NavItem { Text = "Demand Print", Controller = "Reports", Action = "Demand", Code = "DemandPrint", Icon = "print" }
                }
            },
            new NavSection
            {
                Title = "Administration",
                Items =
                {
                    new NavItem { Text = "User Management", Controller = "UserManagement", Action = "Index", Code = "Master", Icon = "users", AdminOnly = true },
                    new NavItem { Text = "System Status", Controller = "SystemStatus", Action = "Index", Code = null, Icon = "status", AdminOnly = true },
                    new NavItem { Text = "AI Provider Settings", Controller = "AI", Action = "Index", Code = null, Icon = "ai", AdminOnly = true },
                    new NavItem { Text = "Change Password", Controller = "Account", Action = "ChangePassword", Code = "ChangePassword", Icon = "lock" }
                }
            },
            new NavSection
            {
                Title = "Help",
                Items =
                {
                    new NavItem { Text = "User Guide", Controller = "Help", Action = "Guide", Code = "Help", Icon = "help" },
                    new NavItem { Text = "About", Controller = "Help", Action = "About", Code = "Help", Icon = "info" }
                }
            }
        };

        /// <summary>Feather-style icon paths used by the sidebar.</summary>
        public static readonly Dictionary<string, string> Icons = new(StringComparer.OrdinalIgnoreCase)
        {
            ["dashboard"] = "M3 3h7v7H3zM14 3h7v7h-7zM14 14h7v7h-7zM3 14h7v7H3z",
            ["zone"] = "M9 20l-6-3V4l6 3 6-3 6 3v13l-6-3-6 3zM9 7v13M15 4v13",
            ["office"] = "M3 21h18M5 21V7l7-4 7 4v14M9 21v-5h6v5M9 10h.01M15 10h.01M9 13h.01M15 13h.01",
            ["category"] = "M20.6 13.4l-7.2 7.2a2 2 0 0 1-2.8 0l-7-7a2 2 0 0 1-.6-1.4V4a2 2 0 0 1 2-2h8.2a2 2 0 0 1 1.4.6l6 6a2 2 0 0 1 0 2.8zM7.5 7.5h.01",
            ["money"] = "M12 1v22M17 5H9.5a3.5 3.5 0 0 0 0 7h5a3.5 3.5 0 0 1 0 7H6",
            ["convert"] = "M17 1l4 4-4 4M3 11V9a4 4 0 0 1 4-4h14M7 23l-4-4 4-4M21 13v2a4 4 0 0 1-4 4H3",
            ["users"] = "M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2M9 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM23 21v-2a4 4 0 0 0-3-3.87M16 3.13a4 4 0 0 1 0 7.75",
            ["stockin"] = "M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4M7 10l5 5 5-5M12 15V3",
            ["balance"] = "M12 2l9 5-9 5-9-5 9-5zM3 12l9 5 9-5M3 17l9 5 9-5",
            ["adjust"] = "M4 21v-7M4 10V3M12 21v-9M12 8V3M20 21v-5M20 12V3M1 14h6M9 8h6M17 16h6",
            ["indent"] = "M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8zM14 2v6h6M16 13H8M16 17H8M10 9H8",
            ["correction"] = "M11 4H4a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2v-7M18.5 2.5a2.12 2.12 0 0 1 3 3L12 15l-4 1 1-4 9.5-9.5z",
            ["search"] = "M21 21l-4.35-4.35M11 19a8 8 0 1 0 0-16 8 8 0 0 0 0 16z",
            ["draft"] = "M19 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h11l5 5v11a2 2 0 0 1-2 2zM17 21v-8H7v8M7 3v5h8",
            ["return"] = "M3 2v6h6M3.5 8a9 9 0 1 1-1 5",
            ["stationery"] = "M21 16V8a2 2 0 0 0-1-1.73l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.73l7 4a2 2 0 0 0 2 0l7-4A2 2 0 0 0 21 16zM3.3 7l8.7 5 8.7-5M12 22V12",
            ["report"] = "M18 20V10M12 20V4M6 20v-6",
            ["print"] = "M6 9V2h12v7M6 18H4a2 2 0 0 1-2-2v-5a2 2 0 0 1 2-2h16a2 2 0 0 1 2 2v5a2 2 0 0 1-2 2h-2M6 14h12v8H6z",
            ["lock"] = "M5 11h14a2 2 0 0 1 2 2v7a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-7a2 2 0 0 1 2-2zM7 11V7a5 5 0 0 1 10 0v4",
            ["status"] = "M3 12h4l3-8 4 16 3-8h4",
            ["ai"] = "M12 3l1.9 5.1L19 10l-5.1 1.9L12 17l-1.9-5.1L5 10l5.1-1.9zM19 15l.9 2.1L22 18l-2.1.9L19 21l-.9-2.1L16 18l2.1-.9z",
            ["help"] = "M12 22a10 10 0 1 0 0-20 10 10 0 0 0 0 20zM9.1 9a3 3 0 0 1 5.8 1c0 2-3 3-3 3M12 17h.01",
            ["info"] = "M12 22a10 10 0 1 0 0-20 10 10 0 0 0 0 20zM12 16v-4M12 8h.01",
            ["file"] = "M13 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V9zM13 2v7h7",
            ["stamp"] = "M5 21h14M6 18h12v-3a2 2 0 0 0-2-2H8a2 2 0 0 0-2 2zM9 13V7a3 3 0 0 1 6 0v6M9 4h6",
            ["truck"] = "M1 3h15v13H1zM16 8h4l3 3v5h-7zM5.5 21a2.5 2.5 0 1 0 0-5 2.5 2.5 0 0 0 0 5zM18.5 21a2.5 2.5 0 1 0 0-5 2.5 2.5 0 0 0 0 5z",
            ["mail"] = "M4 4h16a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2zM22 6l-10 7L2 6",
            ["box"] = "M21 16V8a2 2 0 0 0-1-1.73l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.73l7 4a2 2 0 0 0 2 0l7-4A2 2 0 0 0 21 16zM3.3 7l8.7 5 8.7-5M12 22V12",
            ["receipt"] = "M4 2v20l2-1 2 1 2-1 2 1 2-1 2 1 2-1 2 1V2l-2 1-2-1-2 1-2-1-2 1-2-1-2 1zM8 7h8M8 11h8M8 15h5",
            ["address"] = "M21 10c0 7-9 13-9 13s-9-6-9-13a9 9 0 0 1 18 0zM12 13a3 3 0 1 0 0-6 3 3 0 0 0 0 6z",
            ["sign"] = "M3 17c3 0 5-12 8-12s2 12 5 12c2 0 3-2 5-2M3 21h18",
            ["dot"] = "M12 13a1 1 0 1 0 0-2 1 1 0 0 0 0 2z"
        };

        /// <summary>
        /// Bootstrap Icons class (without the "bi " prefix) for a navigation icon key.
        /// Used by the top navigation and admin menus; the Feather-style SVG paths above
        /// are kept for compatibility with any page that still renders them.
        /// </summary>
        public static string BiIcon(string? key)
        {
            if (string.IsNullOrEmpty(key)) return "bi-circle";
            return key.ToLowerInvariant() switch
            {
                "dashboard" => "bi-grid-1x2",
                "zone" => "bi-geo-alt",
                "office" => "bi-buildings",
                "category" => "bi-tags",
                "money" => "bi-cash-coin",
                "convert" => "bi-arrow-left-right",
                "stockin" => "bi-box-arrow-in-down",
                "balance" => "bi-boxes",
                "adjust" => "bi-sliders",
                "indent" => "bi-file-earmark-text",
                "correction" => "bi-pencil-square",
                "search" => "bi-search",
                "draft" => "bi-file-earmark",
                "return" => "bi-arrow-counterclockwise",
                "stationery" => "bi-box-seam",
                "report" => "bi-bar-chart-line",
                "print" => "bi-printer",
                "lock" => "bi-lock",
                "status" => "bi-activity",
                "ai" => "bi-stars",
                "help" => "bi-question-circle",
                "info" => "bi-info-circle",
                "file" => "bi-file-earmark-plus",
                "stamp" => "bi-postage-stamp",
                "truck" => "bi-truck",
                "mail" => "bi-envelope",
                "box" => "bi-box",
                "receipt" => "bi-receipt",
                "address" => "bi-geo",
                "sign" => "bi-pen",
                "users" => "bi-people",
                "dot" => "bi-circle-fill",
                _ => "bi-circle"
            };
        }
    }
}
