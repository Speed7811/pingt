using System.Linq;
using Xunit;

namespace Pingt.Tests
{
    public class RoundTripTimeStatisticsTests
    {
        private static RoundTripTimeStatistics Create(params (int Count, long RoundTripTime)[] groups)
        {
            var statistics = new RoundTripTimeStatistics();

            foreach ((int count, long roundTripTime) in groups)
            {
                for (int index = 0; index < count; index++)
                {
                    statistics.Add(roundTripTime);
                }
            }

            return statistics;
        }

        private static RoundTripTimeStatistics Create(params long[] roundTripTimes)
        {
            return Create(roundTripTimes.Select(roundTripTime => (1, roundTripTime)).ToArray());
        }

        [Fact]
        public void HasNoSlowCountWithoutThreshold()
        {
            var statistics = new RoundTripTimeStatistics();

            statistics.Add(5000);

            Assert.False(statistics.IsSlow(5000));
            Assert.Null(statistics.SlowCount);
        }

        [Fact]
        public void CountsRepliesAboveTheThresholdAsSlow()
        {
            var statistics = new RoundTripTimeStatistics(100);
            Assert.Equal(0L, statistics.SlowCount);

            statistics.Add(99);
            statistics.Add(100);
            statistics.Add(101);
            statistics.Add(4000);

            Assert.Equal(2L, statistics.SlowCount);
        }

        [Theory]
        [InlineData(0, false)]
        [InlineData(100, false)]
        [InlineData(101, true)]
        public void IsSlowOnlyAboveTheThreshold(long roundTripTime, bool expected)
        {
            Assert.Equal(expected, new RoundTripTimeStatistics(100).IsSlow(roundTripTime));
        }

        [Fact]
        public void HasNoValuesWithoutReplies()
        {
            var statistics = new RoundTripTimeStatistics();

            Assert.Null(statistics.Minimum);
            Assert.Null(statistics.Maximum);
            Assert.Null(statistics.Average);
            Assert.Null(statistics.Median);
            Assert.Null(statistics.Percentile95);
            Assert.Null(statistics.Jitter);
        }

        [Fact]
        public void HasNoJitterWithOneReply()
        {
            RoundTripTimeStatistics statistics = Create(12);

            Assert.Equal(12, statistics.Minimum);
            Assert.Equal(12, statistics.Maximum);
            Assert.Equal(12, statistics.Average);
            Assert.Equal(12, statistics.Median);
            Assert.Equal(12, statistics.Percentile95);
            Assert.Null(statistics.Jitter);
        }

        [Theory]
        [InlineData(new long[] { 20, 22, 19, 21 }, 7.0 / 3)]
        [InlineData(new long[] { 5, 38, 8, 31 }, 86.0 / 3)]
        [InlineData(new long[] { 10, 10, 10 }, 0)]
        public void JitterIsTheAverageChangeBetweenReplies(long[] roundTripTimes, double expected)
        {
            Assert.Equal(expected, Create(roundTripTimes).Jitter.Value, 10);
        }

        [Theory]
        [InlineData(new long[] { 13, 10, 500, 11, 12 }, 12)]
        [InlineData(new long[] { 20, 10 }, 15)]
        [InlineData(new long[] { 10, 11, 14, 13 }, 12)]
        [InlineData(new long[] { 1, 2 }, 1.5)]
        public void MedianIsTheMiddleOfTheSortedReplies(long[] roundTripTimes, double expected)
        {
            Assert.Equal(expected, Create(roundTripTimes).Median);
        }

        [Theory]
        [InlineData(90, 10, 10, 900, 900)]
        [InlineData(96, 10, 4, 900, 10)]
        [InlineData(95, 10, 5, 900, 10)]
        [InlineData(94, 10, 6, 900, 900)]
        [InlineData(19, 10, 1, 900, 10)]
        [InlineData(18, 10, 2, 900, 900)]
        public void Percentile95IsReachedByNinetyFivePercentOfTheReplies(int fastCount, long fastTime, int slowCount, long slowTime, long expected)
        {
            Assert.Equal(expected, Create((fastCount, fastTime), (slowCount, slowTime)).Percentile95);
        }

        [Fact]
        public void KeepsMinimumMaximumAndAverage()
        {
            RoundTripTimeStatistics statistics = Create((90, 10), (8, 80), (2, 900));

            Assert.Equal(10, statistics.Minimum);
            Assert.Equal(900, statistics.Maximum);
            Assert.Equal(33.4, statistics.Average.Value, 10);
            Assert.Equal(10, statistics.Median);
            Assert.Equal(80, statistics.Percentile95);
        }

        [Fact]
        public void UpdatesMedianAfterMoreReplies()
        {
            RoundTripTimeStatistics statistics = Create(10, 20, 30);
            Assert.Equal(20, statistics.Median);

            statistics.Add(40);
            statistics.Add(50);

            Assert.Equal(30, statistics.Median);
            Assert.Equal(50, statistics.Percentile95);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(999)]
        [InlineData(5000)]
        public void MatchesTheSortedListOfAllReplies(int count)
        {
            var random = new Random(count);
            long[] roundTripTimes = Enumerable.Range(0, count).Select(index => (long)random.Next(random.Next(10) == 0 ? 4000 : 40)).ToArray();
            long[] sortedRoundTripTimes = roundTripTimes.Order().ToArray();

            RoundTripTimeStatistics statistics = Create(roundTripTimes);

            Assert.Equal((sortedRoundTripTimes[(count - 1) / 2] + sortedRoundTripTimes[count / 2]) / 2.0, statistics.Median);
            Assert.Equal(sortedRoundTripTimes[(int)Math.Ceiling(count * 0.95m) - 1], statistics.Percentile95);
        }

        [Theory]
        [UseCulture("en-US")]
        [InlineData(null, "n/a")]
        [InlineData(9.0, "9ms")]
        [InlineData(33.4, "33.4ms")]
        [InlineData(28.666666, "28.67ms")]
        [InlineData(0.125, "0.13ms")]
        public void FormatsRoundTripTime(double? roundTripTime, string expected)
        {
            Assert.Equal(expected, Program.GetRoundTripTimeText(roundTripTime));
        }
    }
}
