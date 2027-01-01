namespace SupplyBranchWeb.Models
{
    public sealed class AiSettingsViewModel
    {
        public string DefaultProvider { get; init; } = string.Empty;

        public string SelectedProvider { get; init; } = string.Empty;

        public int TimeoutSeconds { get; init; }

        public List<AiProviderViewModel> Providers { get; init; } = new();
    }

    public sealed class AiProviderViewModel
    {
        public string Name { get; init; } = string.Empty;

        public string DisplayName { get; init; } = string.Empty;

        public string Role { get; init; } = string.Empty;

        public string Model { get; init; } = string.Empty;

        public string FreeTierNote { get; init; } = string.Empty;

        public string KeySettingName { get; init; } = string.Empty;

        public bool KeyConfigured { get; init; }

        public bool IsSelected { get; init; }
    }
}
