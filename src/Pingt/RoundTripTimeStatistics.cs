using System;
using System.Collections.Generic;

namespace Pingt
{
    internal class RoundTripTimeStatistics : RoundTripTimeSummary
    {
        private const int PercentileRank = 95;

        private readonly List<long> _roundTripTimes = new List<long>();
        private long[] _sortedRoundTripTimes;
        private long _jitterSum;

        public RoundTripTimeStatistics(int? slowThreshold = null)
            : base(slowThreshold)
        {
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

                long[] sortedRoundTripTimes = GetSortedRoundTripTimes();
                int middle = Count / 2;

                return Count % 2 == 1 ? sortedRoundTripTimes[middle] : (sortedRoundTripTimes[middle - 1] + sortedRoundTripTimes[middle]) / 2.0;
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

                long rank = ((long)PercentileRank * Count + 99) / 100;

                return GetSortedRoundTripTimes()[rank - 1];
            }
        }

        public override void Add(long roundTripTime)
        {
            if (Count > 0)
            {
                _jitterSum += Math.Abs(roundTripTime - _roundTripTimes[Count - 1]);
            }

            _roundTripTimes.Add(roundTripTime);
            _sortedRoundTripTimes = null;

            base.Add(roundTripTime);
        }

        private long[] GetSortedRoundTripTimes()
        {
            if (_sortedRoundTripTimes == null)
            {
                _sortedRoundTripTimes = _roundTripTimes.ToArray();
                Array.Sort(_sortedRoundTripTimes);
            }

            return _sortedRoundTripTimes;
        }
    }
}
