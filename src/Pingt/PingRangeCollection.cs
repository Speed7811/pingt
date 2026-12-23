using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Pingt
{
    internal class PingRangeCollection : IEnumerable<PingRange>
    {
        private List<PingRange> _pingRanges;

        private long _totalCount;

        public PingRangeCollection(DateTime startTime)
        {
            _pingRanges = new List<PingRange>();
            _pingRanges.Add(new PingRange(startTime));

            _totalCount = 0;
        }

        public long TotalCount
        {
            get
            {
                return _totalCount;
            }
        }

        public bool IncCount(RangeType rangeType, DateTime changeTime)
        {
            PingRange currentPingRange = _pingRanges.Last();
            bool isNewRange = currentPingRange.RangeType != rangeType;

            if (currentPingRange.RangeType == null)
            {
                currentPingRange.RangeType = rangeType;
            }
            else if (currentPingRange.RangeType != rangeType)
            {
                currentPingRange.EndDate = changeTime;

                currentPingRange = new PingRange(currentPingRange.EndDate.Value); // New Ping Range
                currentPingRange.RangeType = rangeType;

                _pingRanges.Add(currentPingRange);
            }

            _totalCount += 1;
            currentPingRange.IncCount();

            return isNewRange;
        }

        public IEnumerator<PingRange> GetEnumerator()
        {
            return _pingRanges.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return _pingRanges.GetEnumerator();
        }
    }
}
