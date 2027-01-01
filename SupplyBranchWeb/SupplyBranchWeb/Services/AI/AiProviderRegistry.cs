using Microsoft.Extensions.Options;

namespace SupplyBranchWeb.Services.AI
{
    /// <summary>
    /// Server-side allowlist of AI providers. Only registered free-tier providers (Gemini and Groq)
    /// can be resolved; any other name falls back to the configured default.
    /// </summary>
    public sealed class AiProviderRegistry
    {
        private readonly Dictionary<string, IAiProvider> _providers;

        public AiProviderRegistry(IEnumerable<IAiProvider> providers, IOptions<AiOptions> options)
        {
            _providers = new Dictionary<string, IAiProvider>(StringComparer.OrdinalIgnoreCase);
            foreach (IAiProvider registered in providers)
                _providers[registered.Name] = registered;

            string? configuredDefault = AiProviderNames.Normalize(options.Value.DefaultProvider);
            if (configuredDefault != null && _providers.TryGetValue(configuredDefault, out IAiProvider? defaultProvider))
            {
                DefaultProviderName = defaultProvider.Name;
            }
            else if (_providers.TryGetValue(AiProviderNames.Gemini, out IAiProvider? gemini))
            {
                DefaultProviderName = gemini.Name;
            }
            else
            {
                DefaultProviderName = _providers.Keys.FirstOrDefault() ?? AiProviderNames.Gemini;
            }
        }

        public string DefaultProviderName { get; }

        /// <summary>Registered providers in display order (Gemini primary, Groq alternative).</summary>
        public IReadOnlyList<IAiProvider> All =>
            AiProviderNames.All
                .Where(name => _providers.ContainsKey(name))
                .Select(name => _providers[name])
                .ToList();

        public IAiProvider? Find(string? name)
        {
            string? normalized = AiProviderNames.Normalize(name);
            if (normalized == null) return null;

            return _providers.TryGetValue(normalized, out IAiProvider? provider) ? provider : null;
        }

        /// <summary>Canonical provider name for a user-supplied value, or the server default when invalid.</summary>
        public string ResolveName(string? name) => Find(name)?.Name ?? DefaultProviderName;

        public IAiProvider GetDefault() =>
            _providers.TryGetValue(DefaultProviderName, out IAiProvider? provider)
                ? provider
                : _providers.Values.First();
    }
}
