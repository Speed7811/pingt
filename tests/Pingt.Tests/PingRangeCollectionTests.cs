using Xunit;

namespace Pingt.Tests
{
    public class PingRangeCollectionTests
    {
        [Fact]
        public void StartsWithOneEmptyRange()
        {
            var startTime = new DateTime(2026, 11, 10, 8, 0, 0, DateTimeKind.Utc);
            var pingRanges = new PingRangeCollection(startTime);

            PingRange range = Assert.Single(pingRanges);
            Assert.Equal(startTime, range.StartDate);
            Assert.Null(range.EndDate);
            Assert.Null(range.RangeType);
            Assert.Equal(0L, range.Count);
            Assert.Equal(0L, pingRanges.TotalCount);
        }

        [Fact]
        public void CountsRepliesOfTheSameTypeInOneRange()
        {
            var pingRanges = new PingRangeCollection(DateTime.UtcNow);

            pingRanges.IncCount(RangeType.Success, DateTime.UtcNow);
            pingRanges.IncCount(RangeType.Success, DateTime.UtcNow);
            pingRanges.IncCount(RangeType.Success, DateTime.UtcNow);

            PingRange range = Assert.Single(pingRanges);
            Assert.Equal(RangeType.Success, range.RangeType);
            Assert.Equal(3L, range.Count);
            Assert.Null(range.EndDate);
            Assert.Equal(3L, pingRanges.TotalCount);
        }

        [Fact]
        public void StartsNewRangeWhenTheTypeChanges()
        {
            var pingRanges = new PingRangeCollection(DateTime.UtcNow);

            pingRanges.IncCount(RangeType.Success, DateTime.UtcNow);
            pingRanges.IncCount(RangeType.Success, DateTime.UtcNow);
            pingRanges.IncCount(RangeType.Failed, DateTime.UtcNow);
            pingRanges.IncCount(RangeType.Success, DateTime.UtcNow);
            pingRanges.IncCount(RangeType.Success, DateTime.UtcNow);
            pingRanges.IncCount(RangeType.Success, DateTime.UtcNow);

            List<PingRange> ranges = pingRanges.ToList();
            Assert.Equal(new RangeType?[] { RangeType.Success, RangeType.Failed, RangeType.Success }, ranges.Select(range => range.RangeType));
            Assert.Equal(new long[] { 2, 1, 3 }, ranges.Select(range => range.Count));
            Assert.Equal(6L, pingRanges.TotalCount);
            Assert.Equal(ranges[0].EndDate.Value, ranges[1].StartDate);
            Assert.Equal(ranges[1].EndDate.Value, ranges[2].StartDate);
            Assert.Null(ranges[2].EndDate);
        }

        [Fact]
        public void StartsAnOutageWhenTheFirstLostPingWasSent()
        {
            var startTime = new DateTime(2026, 11, 10, 8, 0, 0, DateTimeKind.Utc);
            var pingRanges = new PingRangeCollection(startTime);
            DateTime firstLostPingSendTime = startTime.AddSeconds(10);
            DateTime secondLostPingSendTime = startTime.AddSeconds(15);
            DateTime replyTime = startTime.AddSeconds(20);

            pingRanges.IncCount(RangeType.Success, startTime);
            pingRanges.IncCount(RangeType.Failed, firstLostPingSendTime);
            pingRanges.IncCount(RangeType.Failed, secondLostPingSendTime);
            pingRanges.IncCount(RangeType.Success, replyTime);

            List<PingRange> ranges = pingRanges.ToList();
            Assert.Equal(new[] { startTime, firstLostPingSendTime, replyTime }, ranges.Select(range => range.StartDate));
            Assert.Equal(new DateTime?[] { firstLostPingSendTime, replyTime, null }, ranges.Select(range => range.EndDate));
        }

        [Fact]
        public void ReportsOnlyTheFirstReplyOfARangeAsNewRange()
        {
            var pingRanges = new PingRangeCollection(DateTime.UtcNow);

            Assert.True(pingRanges.IncCount(RangeType.Success, DateTime.UtcNow));
            Assert.False(pingRanges.IncCount(RangeType.Success, DateTime.UtcNow));
            Assert.True(pingRanges.IncCount(RangeType.Failed, DateTime.UtcNow));
            Assert.False(pingRanges.IncCount(RangeType.Failed, DateTime.UtcNow));
            Assert.True(pingRanges.IncCount(RangeType.Success, DateTime.UtcNow));
            Assert.False(pingRanges.IncCount(RangeType.Success, DateTime.UtcNow));
        }
    }
}
