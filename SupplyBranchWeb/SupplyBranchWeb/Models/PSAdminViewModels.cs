namespace SupplyBranchWeb.Models
{
    // ---------------------------------------------------------------------
    // Administration - Allow User (UserRoles.cs) and Register User (Registor.cs)
    // ---------------------------------------------------------------------
    public sealed class PSUserOptionViewModel
    {
        public int UserId { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string UserName { get; set; } = string.Empty;
        public string DisplayName => string.IsNullOrWhiteSpace(UserName)
            ? FullName
            : $"{FullName} ({UserName})";
    }

    public sealed class PSRoleOptionViewModel
    {
        public int RoleId { get; set; }
        public string RoleName { get; set; } = string.Empty;
    }

    public sealed class PSUserRoleRowViewModel
    {
        public int UserId { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string UserName { get; set; } = string.Empty;
        public int RoleId { get; set; }
        public string RoleName { get; set; } = string.Empty;
        public DateTime? AssignedAt { get; set; }
    }

    public sealed class PSUserRolesPageViewModel
    {
        public List<PSUserOptionViewModel> Users { get; set; } = new();
        public List<PSRoleOptionViewModel> Roles { get; set; } = new();
        public List<PSUserRoleRowViewModel> Assignments { get; set; } = new();
        public int? SelectedUserId { get; set; }
    }

    public sealed class PSRegisterViewModel
    {
        public string? FullName { get; set; }
        public string? UserName { get; set; }
        public string? Email { get; set; }
        public string? Password { get; set; }
        public string? ConfirmPassword { get; set; }
        public bool AcceptTerms { get; set; }
        public int? LegacyRoleId { get; set; }
        public List<PSRoleOptionViewModel> Roles { get; set; } = new();
    }
}
