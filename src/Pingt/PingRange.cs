using System;

namespace Pingt
{
    internal class PingRange
    {
        private RangeType? _rangeType;
        private long _count;

        public PingRange(DateTime startDate)
        {
            StartDate = startDate;
        }

        public DateTime StartDate { get; }
        public DateTime? EndDate { get; set; }
        public RangeType? RangeType { get; set; }

        public long Count
        {
            get
            {
                return _count;
            }
        }

        public void IncCount()
        {
            _count += 1;
        }
    }
}
