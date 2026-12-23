using System.Globalization;
using Google.Protobuf.Collections;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Logs.V1;
using OtelResource = OpenTelemetry.Proto.Resource.V1.Resource;

namespace OutSystemsDynatrace.Connector.Otlp
{
    internal sealed record EncodedBatch(byte[] Payload, int Count);

    internal sealed class EncodeResult
    {
        public List<EncodedBatch> Batches { get; } = new();
        /// <summary>Records that were left out: invalid, or too large to fit one request.</summary>
        public int Skipped { get; set; }
        public int Accepted => Batches.Sum(b => b.Count);
    }

    internal static class Common
    {
        public const string SdkName = "outsystems-dynatrace-connector";
        public const string SdkVersion = "0.1.0";
        /// <summary>Stay under the 5.5 MB ODC payload limit with room for the HTTP envelope.</summary>
        public const int DefaultMaxRequestBytes = 4 * 1024 * 1024;

        private static readonly string[] ReservedResourceKeys = { "service.name", "service.version", "deployment.environment" };
        private static readonly DateTime Epoch = new(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static ulong ToUnixNano(DateTime value)
        {
            var utc = value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);
            if (utc <= Epoch) return 0;
            return (ulong)(utc - Epoch).Ticks * 100UL;
        }

        public static OtelResource BuildResource(ResourceInfo info, Redactor redactor)
        {
            var resource = new OtelResource();
            resource.Attributes.Add(Str("service.name", string.IsNullOrWhiteSpace(info.ServiceName) ? "unknown_service" : info.ServiceName));
            if (!string.IsNullOrWhiteSpace(info.ServiceVersion)) resource.Attributes.Add(Str("service.version", info.ServiceVersion));
            if (!string.IsNullOrWhiteSpace(info.DeploymentEnvironment)) resource.Attributes.Add(Str("deployment.environment", info.DeploymentEnvironment));
            resource.Attributes.Add(Str("telemetry.sdk.name", SdkName));
            resource.Attributes.Add(Str("telemetry.sdk.language", "dotnet"));
            resource.Attributes.Add(Str("telemetry.sdk.version", SdkVersion));
            AddAttributes(info.Attributes, resource.Attributes, redactor, ReservedResourceKeys);
            return resource;
        }

        public static InstrumentationScope Scope() => new() { Name = SdkName, Version = SdkVersion };

        public static void AddAttributes(IEnumerable<TelemetryAttribute>? source, RepeatedField<KeyValue> target, Redactor redactor, string[]? reserved = null)
        {
            if (source == null) return;
            foreach (var attribute in source)
            {
                if (string.IsNullOrWhiteSpace(attribute.Key)) continue;
                if (reserved != null && reserved.Contains(attribute.Key, StringComparer.Ordinal)) continue;
                var value = redactor.Apply(attribute.Key, attribute.Value);
                target.Add(new KeyValue { Key = attribute.Key, Value = ToAnyValue(value, attribute.ValueType) });
            }
        }

        public static AnyValue ToAnyValue(string? value, string? type)
        {
            value ??= string.Empty;
            switch ((type ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "int":
                case "long":
                case "integer":
                    if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return new AnyValue { IntValue = i };
                    break;
                case "double":
                case "float":
                case "decimal":
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d)) return new AnyValue { DoubleValue = d };
                    break;
                case "bool":
                case "boolean":
                    if (bool.TryParse(value, out var b)) return new AnyValue { BoolValue = b };
                    break;
            }
            return new AnyValue { StringValue = value };
        }

        public static KeyValue Str(string key, string value) => new() { Key = key, Value = new AnyValue { StringValue = value } };

        public static (SeverityNumber Number, string Text) MapSeverity(string? severity)
        {
            var text = (severity ?? string.Empty).Trim();
            var number = text.ToLowerInvariant() switch
            {
                "trace" or "verbose" => SeverityNumber.Trace,
                "debug" => SeverityNumber.Debug,
                "info" or "information" or "informational" => SeverityNumber.Info,
                "warn" or "warning" => SeverityNumber.Warn,
                "error" or "err" => SeverityNumber.Error,
                "fatal" or "critical" or "crit" => SeverityNumber.Fatal,
                _ => SeverityNumber.Unspecified,
            };
            return (number, text);
        }

        /// <summary>Greedy packing of items into batches whose encoded size stays within the budget. Items that cannot fit alone are reported as oversized.</summary>
        public static List<List<int>> Pack(IReadOnlyList<int> itemSizes, int budgetBytes, out List<int> oversized)
        {
            const int perItemOverhead = 8; // tag + length prefix
            var batches = new List<List<int>>();
            oversized = new List<int>();
            var current = new List<int>();
            long used = 0;
            for (var i = 0; i < itemSizes.Count; i++)
            {
                var size = (long)itemSizes[i] + perItemOverhead;
                if (size > budgetBytes) { oversized.Add(i); continue; }
                if (used + size > budgetBytes && current.Count > 0)
                {
                    batches.Add(current);
                    current = new List<int>();
                    used = 0;
                }
                current.Add(i);
                used += size;
            }
            if (current.Count > 0) batches.Add(current);
            return batches;
        }

        public static int Budget(int maxRequestBytes, OtelResource resource) =>
            Math.Max(1024, maxRequestBytes - resource.CalculateSize() - 256);
    }
}
