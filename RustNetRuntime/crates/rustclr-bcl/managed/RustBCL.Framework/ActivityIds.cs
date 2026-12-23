namespace System.Diagnostics
{
    public readonly struct ActivityTraceId : IEquatable<ActivityTraceId>
    {
        readonly string _hex;
        internal ActivityTraceId(string hex) { _hex = hex; }
        public static ActivityTraceId CreateRandom() => new ActivityTraceId(Guid.NewGuid().ToString("N"));
        public static ActivityTraceId CreateFromString(ReadOnlySpan<char> idData) => new ActivityTraceId(idData.ToString());
        public string ToHexString() => _hex ?? "00000000000000000000000000000000";
        public override string ToString() => ToHexString();
        public bool Equals(ActivityTraceId traceId) => ToHexString() == traceId.ToHexString();
        public override bool Equals(object obj) => obj is ActivityTraceId id && Equals(id);
        public override int GetHashCode() => ToHexString().GetHashCode();
        public static bool operator ==(ActivityTraceId traceId1, ActivityTraceId traceId2) => traceId1.Equals(traceId2);
        public static bool operator !=(ActivityTraceId traceId1, ActivityTraceId traceId2) => !traceId1.Equals(traceId2);
    }

    public readonly struct ActivitySpanId : IEquatable<ActivitySpanId>
    {
        readonly string _hex;
        internal ActivitySpanId(string hex) { _hex = hex; }
        public static ActivitySpanId CreateRandom() => new ActivitySpanId(Guid.NewGuid().ToString("N").Substring(0, 16));
        public static ActivitySpanId CreateFromString(ReadOnlySpan<char> idData) => new ActivitySpanId(idData.ToString());
        public string ToHexString() => _hex ?? "0000000000000000";
        public override string ToString() => ToHexString();
        public bool Equals(ActivitySpanId spanId) => ToHexString() == spanId.ToHexString();
        public override bool Equals(object obj) => obj is ActivitySpanId id && Equals(id);
        public override int GetHashCode() => ToHexString().GetHashCode();
        public static bool operator ==(ActivitySpanId spanId1, ActivitySpanId spandId2) => spanId1.Equals(spandId2);
        public static bool operator !=(ActivitySpanId spanId1, ActivitySpanId spandId2) => !spanId1.Equals(spandId2);
    }
}
