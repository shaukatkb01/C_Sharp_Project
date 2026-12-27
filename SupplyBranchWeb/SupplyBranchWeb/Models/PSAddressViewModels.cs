namespace SupplyBranchWeb.Models
{
    // ---------------------------------------------------------------------
    // Address Book - Add / Edit Address (Address.cs)
    // ---------------------------------------------------------------------
    public sealed class PSBpsOptionViewModel
    {
        public byte BpsId { get; set; }
        public byte Bps { get; set; }
    }

    public sealed class PSAddressRowViewModel
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? City { get; set; }
        public string Address { get; set; } = string.Empty;
        public byte Bps { get; set; }
        public byte? BpsValue { get; set; }
    }

    public sealed class PSAddressFormModel
    {
        public int Id { get; set; }                 // 0 = Add, > 0 = Edit
        public string? Name { get; set; }
        public string? City { get; set; }
        public string? Address { get; set; }
        public byte? Bps { get; set; }
    }

    public sealed class PSAddressPageViewModel
    {
        public PSAddressFormModel Form { get; set; } = new();
        public List<PSAddressRowViewModel> Addresses { get; set; } = new();
        public List<PSBpsOptionViewModel> BpsOptions { get; set; } = new();
    }

    // ---------------------------------------------------------------------
    // Dispatch Type (DispatchType.cs)
    // ---------------------------------------------------------------------
    public sealed class PSDispatchTypeRowViewModel
    {
        public byte Id { get; set; }
        public string DispatchType { get; set; } = string.Empty;
        public string? Remarks { get; set; }
    }

    public sealed class PSDispatchTypeFormModel
    {
        public byte Id { get; set; }
        public string? DispatchType { get; set; }
        public string? Remarks { get; set; }
    }

    public sealed class PSDispatchTypePageViewModel
    {
        public PSDispatchTypeFormModel Form { get; set; } = new();
        public List<PSDispatchTypeRowViewModel> Items { get; set; } = new();
    }

    // ---------------------------------------------------------------------
    // Signature Authority (Signature.cs)
    // ---------------------------------------------------------------------
    public sealed class PSSignatureRowViewModel
    {
        public byte Id { get; set; }
        public string Designation { get; set; } = string.Empty;
        public string? Name { get; set; }
        public string? Remark { get; set; }
    }

    public sealed class PSSignatureFormModel
    {
        public byte? Id { get; set; }
        public string? Designation { get; set; }
        public string? Name { get; set; }
        public string? Remark { get; set; }
    }

    public sealed class PSSignaturePageViewModel
    {
        public PSSignatureFormModel Form { get; set; } = new();
        public List<PSSignatureRowViewModel> Items { get; set; } = new();
    }
}
