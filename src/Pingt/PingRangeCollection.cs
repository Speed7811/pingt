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

        public void IncCount(RangeType rangeType)
        {
            PingRange currentPingRange = _pingRanges.Last();

            if (currentPingRange.RangeType == null)
            {
                currentPingRange.RangeType = rangeType;
            }
            else if (currentPingRange.RangeType != rangeType)
            {
                currentPingRange.EndDate = DateTime.UtcNow;

                currentPingRange = new PingRange(currentPingRange.EndDate.Value); // New Ping Range
                currentPingRange.RangeType = rangeType;

                _pingRanges.Add(currentPingRange);
            }

            _totalCount += 1;
            currentPingRange.IncCount();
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
