using System;
using System.Collections.Generic;

namespace Pingt
{
    internal class RoundTripTimeStatistics
    {
        private const int PercentileRank = 95;

        private readonly List<long> _roundTripTimes = new List<long>();
        private long[] _sortedRoundTripTimes;
        private long _sum;
        private long _jitterSum;

        public int Count
        {
            get
            {
                return _roundTripTimes.Count;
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

        public void Add(long roundTripTime)
        {
            if (Count > 0)
            {
                _jitterSum += Math.Abs(roundTripTime - _roundTripTimes[Count - 1]);
            }

            Minimum = Math.Min(Minimum.GetValueOrDefault(long.MaxValue), roundTripTime);
            Maximum = Math.Max(Maximum.GetValueOrDefault(long.MinValue), roundTripTime);
            _sum += roundTripTime;
            _roundTripTimes.Add(roundTripTime);
            _sortedRoundTripTimes = null;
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
