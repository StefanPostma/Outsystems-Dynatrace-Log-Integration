namespace OutSystemsDynatrace.Connector
{
    public partial class DynatraceConnector : IDynatraceConnector
    {
        public TraceContext NewTraceContext(bool? sampled = null) =>
            Otlp.TraceparentHelper.Create(sampled ?? true);

        public void ParseTraceparent(string traceparent, out bool isValid, out string traceId, out string spanId, out bool sampled)
        {
            isValid = Otlp.TraceparentHelper.TryParse(traceparent, out traceId, out spanId, out sampled);
        }
    }
}
