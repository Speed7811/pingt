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

            pingRanges.IncCount(RangeType.Success);
            pingRanges.IncCount(RangeType.Success);
            pingRanges.IncCount(RangeType.Success);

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

            pingRanges.IncCount(RangeType.Success);
            pingRanges.IncCount(RangeType.Success);
            pingRanges.IncCount(RangeType.Failed);
            pingRanges.IncCount(RangeType.Success);
            pingRanges.IncCount(RangeType.Success);
            pingRanges.IncCount(RangeType.Success);

            List<PingRange> ranges = pingRanges.ToList();
            Assert.Equal(new RangeType?[] { RangeType.Success, RangeType.Failed, RangeType.Success }, ranges.Select(range => range.RangeType));
            Assert.Equal(new long[] { 2, 1, 3 }, ranges.Select(range => range.Count));
            Assert.Equal(6L, pingRanges.TotalCount);
            Assert.Equal(ranges[0].EndDate.Value, ranges[1].StartDate);
            Assert.Equal(ranges[1].EndDate.Value, ranges[2].StartDate);
            Assert.Null(ranges[2].EndDate);
        }

        [Fact]
        public void ReportsOnlyTheFirstReplyOfARangeAsNewRange()
        {
            var pingRanges = new PingRangeCollection(DateTime.UtcNow);

            Assert.True(pingRanges.IncCount(RangeType.Success));
            Assert.False(pingRanges.IncCount(RangeType.Success));
            Assert.True(pingRanges.IncCount(RangeType.Failed));
            Assert.False(pingRanges.IncCount(RangeType.Failed));
            Assert.True(pingRanges.IncCount(RangeType.Success));
            Assert.False(pingRanges.IncCount(RangeType.Success));
        }

        [Fact]
        public void HasNoPreviousRangeBeforeTheTypeChanges()
        {
            var pingRanges = new PingRangeCollection(DateTime.UtcNow);
            Assert.Null(pingRanges.PreviousRange);

            pingRanges.IncCount(RangeType.Failed);
            pingRanges.IncCount(RangeType.Failed);

            Assert.Null(pingRanges.PreviousRange);
        }

        [Fact]
        public void PreviousRangeIsTheOutageAfterTheFirstReply()
        {
            var pingRanges = new PingRangeCollection(DateTime.UtcNow);

            pingRanges.IncCount(RangeType.Success);
            pingRanges.IncCount(RangeType.Failed);
            pingRanges.IncCount(RangeType.Failed);
            pingRanges.IncCount(RangeType.Success);

            Assert.Equal(RangeType.Failed, pingRanges.PreviousRange.RangeType);
            Assert.Equal(2L, pingRanges.PreviousRange.Count);
            Assert.NotNull(pingRanges.PreviousRange.EndDate);
        }
    }
}
