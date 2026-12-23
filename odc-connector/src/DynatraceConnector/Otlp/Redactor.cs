namespace OutSystemsDynatrace.Connector.Otlp
{
    /// <summary>Replaces the value of attributes whose key looks sensitive.</summary>
    internal sealed class Redactor
    {
        public const string Replacement = "[redacted]";
        public static readonly string[] DefaultKeyFragments =
        {
            "password", "passwd", "secret", "token", "authorization", "apikey", "api_key", "api-key", "credential", "private_key", "cookie",
        };

        public static Redactor Default { get; } = new(DefaultKeyFragments);
        public static Redactor None { get; } = new(Array.Empty<string>());

        private readonly string[] _fragments;

        public Redactor(IEnumerable<string> keyFragments) =>
            _fragments = keyFragments.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.ToLowerInvariant()).ToArray();

        public string? Apply(string key, string? value)
        {
            if (_fragments.Length == 0 || value == null) return value;
            var lower = key.ToLowerInvariant();
            return _fragments.Any(lower.Contains) ? Replacement : value;
        }
    }
}
