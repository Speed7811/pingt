using System;

namespace Pingt
{
    internal record PingTargetSnapshot
    {
        public string Name { get; init; }
        public string Address { get; init; }
        public TargetState State { get; init; }
        public bool IsSlow { get; init; }
        public long? LastRoundTripTime { get; init; }
        public long? Minimum { get; init; }
        public long? Maximum { get; init; }
        public double? Average { get; init; }
        public double? Median { get; init; }
        public long? Percentile95 { get; init; }
        public double? Jitter { get; init; }
        public long SentCount { get; init; }
        public long ReceivedCount { get; init; }
        public long LostCount { get; init; }
        public long? SlowCount { get; init; }
        public int OutageCount { get; init; }
        public DateTime? OutageStartTime { get; init; }
    }
}
