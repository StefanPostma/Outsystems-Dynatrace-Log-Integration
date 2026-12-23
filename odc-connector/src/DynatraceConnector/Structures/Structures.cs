using OutSystems.ExternalLibraries.SDK;

namespace OutSystemsDynatrace.Connector
{
    [OSStructure(Description = "One attribute. ValueType is string (default), int, double or bool; an unparsable value is sent as a string.")]
    public struct TelemetryAttribute
    {
        [OSStructureField(Description = "Attribute name, preferably an OpenTelemetry semantic convention.", IsMandatory = true)]
        public string Key { get; set; }

        [OSStructureField(Description = "Attribute value as text.")]
        public string Value { get; set; }

        [OSStructureField(Description = "string, int, double or bool. Empty means string.")]
        public string ValueType { get; set; }
    }

    [OSStructure(Description = "Describes the service that produced the telemetry.")]
    public struct ResourceInfo
    {
        [OSStructureField(Description = "service.name, usually the app name.", IsMandatory = true)]
        public string ServiceName { get; set; }

        [OSStructureField(Description = "service.version, for example the app revision.")]
        public string ServiceVersion { get; set; }

        [OSStructureField(Description = "deployment.environment, for example Development.")]
        public string DeploymentEnvironment { get; set; }

        [OSStructureField(Description = "Extra resource attributes.")]
        public IEnumerable<TelemetryAttribute> Attributes { get; set; }
    }

    [OSStructure(Description = "One log record. Timestamps are read as UTC.")]
    public struct LogEntry
    {
        [OSStructureField(Description = "When the event happened, in UTC.", IsMandatory = true)]
        public DateTime Timestamp { get; set; }

        [OSStructureField(Description = "trace, debug, info, warn, error or fatal (common synonyms accepted).")]
        public string Severity { get; set; }

        [OSStructureField(Description = "The log message.")]
        public string Body { get; set; }

        [OSStructureField(Description = "32 hex characters. Links the log to a trace. Ignored when invalid.")]
        public string TraceId { get; set; }

        [OSStructureField(Description = "16 hex characters. Links the log to a span. Ignored when invalid.")]
        public string SpanId { get; set; }

        [OSStructureField(Description = "Extra attributes.")]
        public IEnumerable<TelemetryAttribute> Attributes { get; set; }
    }

    [OSStructure(Description = "One finished span. Times are read as UTC.")]
    public struct SpanEntry
    {
        [OSStructureField(Description = "32 hex characters.", IsMandatory = true)]
        public string TraceId { get; set; }

        [OSStructureField(Description = "16 hex characters.", IsMandatory = true)]
        public string SpanId { get; set; }

        [OSStructureField(Description = "16 hex characters. Empty for a root span.")]
        public string ParentSpanId { get; set; }

        [OSStructureField(Description = "Span name, for example the action name.", IsMandatory = true)]
        public string Name { get; set; }

        [OSStructureField(Description = "internal, server, client, producer or consumer. Empty means internal.")]
        public string Kind { get; set; }

        [OSStructureField(Description = "Start time in UTC.", IsMandatory = true)]
        public DateTime StartTime { get; set; }

        [OSStructureField(Description = "End time in UTC.", IsMandatory = true)]
        public DateTime EndTime { get; set; }

        [OSStructureField(Description = "unset, ok or error. Empty means unset.")]
        public string StatusCode { get; set; }

        [OSStructureField(Description = "Status message, used with the error status.")]
        public string StatusMessage { get; set; }

        [OSStructureField(Description = "Extra attributes.")]
        public IEnumerable<TelemetryAttribute> Attributes { get; set; }
    }

    [OSStructure(Description = "One metric data point. Counters are sent with delta temporality, which Dynatrace requires.")]
    public struct MetricPoint
    {
        [OSStructureField(Description = "Metric name, for example orders.created.", IsMandatory = true)]
        public string Name { get; set; }

        [OSStructureField(Description = "Unit, for example ms or 1.")]
        public string Unit { get; set; }

        [OSStructureField(Description = "Human readable description.")]
        public string Description { get; set; }

        [OSStructureField(Description = "gauge, counter (increases only) or updowncounter. Counters report the change since the last point.", IsMandatory = true)]
        public string Kind { get; set; }

        [OSStructureField(Description = "The value.", IsMandatory = true)]
        public double Value { get; set; }

        [OSStructureField(Description = "Start of the interval, in UTC. Used by counters. Defaults to Time.")]
        public DateTime StartTime { get; set; }

        [OSStructureField(Description = "Time of the point, in UTC.", IsMandatory = true)]
        public DateTime Time { get; set; }

        [OSStructureField(Description = "Dimensions of the metric.")]
        public IEnumerable<TelemetryAttribute> Attributes { get; set; }
    }

    [OSStructure(Description = "A W3C trace context.")]
    public struct TraceContext
    {
        [OSStructureField(Description = "32 hex characters.")]
        public string TraceId { get; set; }

        [OSStructureField(Description = "16 hex characters.")]
        public string SpanId { get; set; }

        [OSStructureField(Description = "Value for the traceparent HTTP header.")]
        public string Traceparent { get; set; }

        [OSStructureField(Description = "Whether the sampled flag is set.")]
        public bool Sampled { get; set; }
    }
}

namespace OutSystemsDynatrace.Connector
{
    [OSStructure(Description = "Outcome of a send or connection test. Success is true only when Dynatrace accepted everything that was sent.")]
    public struct SendResult
    {
        [OSStructureField(Description = "True when the call completed and nothing was rejected.")]
        public bool Success { get; set; }

        [OSStructureField(Description = "HTTP status of the last request, or 0 when no response was received.")]
        public int HttpStatus { get; set; }

        [OSStructureField(Description = "Records Dynatrace accepted.")]
        public int Accepted { get; set; }

        [OSStructureField(Description = "Records Dynatrace rejected (partial success).")]
        public int Rejected { get; set; }

        [OSStructureField(Description = "Records left out before sending: invalid, or too large for one request.")]
        public int Skipped { get; set; }

        [OSStructureField(Description = "Number of HTTP requests made, including retries.")]
        public int Attempts { get; set; }

        [OSStructureField(Description = "Human readable outcome or error. Never contains the token.")]
        public string Message { get; set; }
    }

    [OSStructure(Description = "One importable dashboard from the repository catalog.")]
    public struct CatalogEntry
    {
        [OSStructureField(Description = "Stable id, used by PreviewDashboard and ImportDashboard.")]
        public string Id { get; set; }

        [OSStructureField(Description = "Dashboard name.")]
        public string Name { get; set; }

        [OSStructureField(Description = "log-streaming, logstash or shared.")]
        public string Track { get; set; }

        [OSStructureField(Description = "outsystems11 or any.")]
        public string Platform { get; set; }

        [OSStructureField(Description = "Path inside the repository.")]
        public string Path { get; set; }

        [OSStructureField(Description = "SHA-256 of the dashboard file, verified before import.")]
        public string Sha256 { get; set; }

        [OSStructureField(Description = "Number of tiles.")]
        public int Tiles { get; set; }
    }

    [OSStructure(Description = "What an import would do, shown to the user before they confirm.")]
    public struct DashboardPreview
    {
        [OSStructureField(Description = "True when the dashboard was fetched and its checksum matched the catalog.")]
        public bool Success { get; set; }

        [OSStructureField(Description = "Git ref the content came from (a tag or a branch).")]
        public string ResolvedRef { get; set; }

        [OSStructureField(Description = "Dashboard name.")]
        public string Name { get; set; }

        [OSStructureField(Description = "Number of tiles.")]
        public int Tiles { get; set; }

        [OSStructureField(Description = "Every DQL query in the dashboard, tiles and variables.")]
        public IEnumerable<string> Queries { get; set; }

        [OSStructureField(Description = "True when the file's SHA-256 matched the catalog.")]
        public bool ChecksumOk { get; set; }

        [OSStructureField(Description = "Outcome or error. Never contains the token.")]
        public string Message { get; set; }
    }

    [OSStructure(Description = "Outcome of a dashboard import.")]
    public struct ImportResult
    {
        [OSStructureField(Description = "True when the dashboard now exists in Dynatrace.")]
        public bool Success { get; set; }

        [OSStructureField(Description = "created, updated or none.")]
        public string Action { get; set; }

        [OSStructureField(Description = "Dynatrace document id of the dashboard.")]
        public string DocumentId { get; set; }

        [OSStructureField(Description = "Git ref the content came from.")]
        public string ResolvedRef { get; set; }

        [OSStructureField(Description = "Outcome or error. Never contains the token.")]
        public string Message { get; set; }
    }
}
