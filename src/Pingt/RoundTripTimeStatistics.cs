using System;
using System.Collections.Generic;
using System.Threading;

namespace Pingt
{
    internal class RoundTripTimeStatistics
    {
        private const int PercentileRank = 95;

        private readonly int? _slowThreshold;
        private readonly SortedDictionary<long, long> _replyCounts = new SortedDictionary<long, long>();
        private long _lastRoundTripTime;
        private long _sum;
        private long _jitterSum;
        private long _slowCount;

        public RoundTripTimeStatistics(int? slowThreshold = null)
        {
            _slowThreshold = slowThreshold;
        }

        public long Count { get; private set; }

        public long? SlowCount
        {
            get
            {
                return _slowThreshold.HasValue ? Interlocked.Read(ref _slowCount) : null;
            }
        }

        public long? Minimum { get; private set; }
        public long? Maximum { get; private set; }

        public double? Average
        {
            get
            {
                return Count > 0 ? (double)_sum / Count : null;
            }
        }

        public double? Jitter
        {
            get
            {
                return Count > 1 ? (double)_jitterSum / (Count - 1) : null;
            }
        }

        public double? Median
        {
            get
            {
                if (Count == 0)
                {
                    return null;
                }

                return (GetRoundTripTimeAtRank((Count + 1) / 2) + GetRoundTripTimeAtRank(Count / 2 + 1)) / 2.0;
            }
        }

        public long? Percentile95
        {
            get
            {
                if (Count == 0)
                {
                    return null;
                }

                return GetRoundTripTimeAtRank((PercentileRank * Count + 99) / 100);
            }
        }

        public bool IsSlow(long roundTripTime)
        {
            return _slowThreshold.HasValue && roundTripTime > _slowThreshold.Value;
        }

        public void Add(long roundTripTime)
        {
            if (IsSlow(roundTripTime))
            {
                Interlocked.Increment(ref _slowCount);
            }

            if (Count > 0)
            {
                _jitterSum += Math.Abs(roundTripTime - _lastRoundTripTime);
            }

            Minimum = Math.Min(Minimum.GetValueOrDefault(long.MaxValue), roundTripTime);
            Maximum = Math.Max(Maximum.GetValueOrDefault(long.MinValue), roundTripTime);
            _sum += roundTripTime;
            _replyCounts[roundTripTime] = _replyCounts.GetValueOrDefault(roundTripTime) + 1;
            _lastRoundTripTime = roundTripTime;
            Count += 1;
        }

        private long GetRoundTripTimeAtRank(long rank)
        {
            long replyCount = 0;

            foreach (KeyValuePair<long, long> entry in _replyCounts)
            {
                replyCount += entry.Value;

                if (replyCount >= rank)
                {
                    return entry.Key;
                }
            }

            throw new ArgumentOutOfRangeException(nameof(rank));
        }
    }
}
