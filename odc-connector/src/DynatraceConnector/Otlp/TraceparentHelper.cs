using System.Security.Cryptography;

namespace OutSystemsDynatrace.Connector.Otlp
{
    /// <summary>W3C Trace Context traceparent: version-traceid-spanid-flags.</summary>
    internal static class TraceparentHelper
    {
        public static TraceContext Create(bool sampled)
        {
            var traceId = RandomNonZero(16);
            var spanId = RandomNonZero(8);
            return new TraceContext
            {
                TraceId = traceId,
                SpanId = spanId,
                Sampled = sampled,
                Traceparent = $"00-{traceId}-{spanId}-{(sampled ? "01" : "00")}",
            };
        }

        public static bool TryParse(string? header, out string traceId, out string spanId, out bool sampled)
        {
            traceId = string.Empty; spanId = string.Empty; sampled = false;
            if (string.IsNullOrWhiteSpace(header)) return false;
            var parts = header.Trim().Split('-');
            if (parts.Length < 4) return false;

            var version = parts[0];
            if (version.Length != 2 || !IsHex(version) || version.Equals("ff", StringComparison.OrdinalIgnoreCase)) return false;
            if (version == "00" && parts.Length != 4) return false;
            if (parts[3].Length != 2 || !IsHex(parts[3])) return false;
            if (!Hex.TryParseId(parts[1], 16, out _) || !Hex.TryParseId(parts[2], 8, out _)) return false;

            traceId = parts[1].ToLowerInvariant();
            spanId = parts[2].ToLowerInvariant();
            sampled = (Convert.ToInt32(parts[3], 16) & 1) == 1;
            return true;
        }

        private static string RandomNonZero(int length)
        {
            var bytes = new byte[length];
            do { RandomNumberGenerator.Fill(bytes); } while (bytes.All(b => b == 0));
            return Hex.ToHex(bytes);
        }

        private static bool IsHex(string s) => s.All(Uri.IsHexDigit);
    }
}
