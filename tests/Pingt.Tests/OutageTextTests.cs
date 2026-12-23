using Xunit;

namespace Pingt.Tests
{
    public class OutageTextTests
    {
        [Fact]
        [UseCulture("en-US")]
        public void ShowsDurationAndLostRequestsInEnglish()
        {
            Assert.Equal("- outage 00:00:21.034, 5 lost", Program.GetOutageText(CreateOutage(new TimeSpan(0, 0, 0, 21, 34), 5)));
        }

        [Fact]
        [UseCulture("de-DE")]
        public void ShowsDurationAndLostRequestsInGerman()
        {
            Assert.Equal("- Ausfall 00:00:21.034, 5 verloren", Program.GetOutageText(CreateOutage(new TimeSpan(0, 0, 0, 21, 34), 5)));
        }

        [Fact]
        [UseCulture("de-DE")]
        public void ShowsDaysForLongOutages()
        {
            Assert.Equal("- Ausfall 1.02:03:04.005, 3 verloren", Program.GetOutageText(CreateOutage(new TimeSpan(1, 2, 3, 4, 5), 3)));
        }

        private static PingRange CreateOutage(TimeSpan duration, int lostRequests)
        {
            var startTime = new DateTime(2026, 12, 23, 18, 0, 0, DateTimeKind.Utc);
            var outage = new PingRange(startTime) { RangeType = RangeType.Failed, EndDate = startTime.Add(duration) };

            for (int index = 0; index < lostRequests; index++)
            {
                outage.IncCount();
            }

            return outage;
        }
    }
}
