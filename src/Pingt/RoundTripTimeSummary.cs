using System;
using System.Threading;

namespace Pingt
{
    internal class RoundTripTimeSummary
    {
        private readonly int? _slowThreshold;
        private long _sum;
        private long _slowCount;

        public RoundTripTimeSummary(int? slowThreshold = null)
        {
            _slowThreshold = slowThreshold;
        }

        public int Count { get; private set; }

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

        public bool IsSlow(long roundTripTime)
        {
            return _slowThreshold.HasValue && roundTripTime > _slowThreshold.Value;
        }

        public virtual void Add(long roundTripTime)
        {
            if (IsSlow(roundTripTime))
            {
                Interlocked.Increment(ref _slowCount);
            }

            Minimum = Math.Min(Minimum.GetValueOrDefault(long.MaxValue), roundTripTime);
            Maximum = Math.Max(Maximum.GetValueOrDefault(long.MinValue), roundTripTime);
            _sum += roundTripTime;
            Count += 1;
        }
    }
}
