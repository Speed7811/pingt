using Xunit;

namespace Pingt.Tests
{
    public class OutageTextTests
    {
        [Fact]
        [UseCulture("en-US")]
        public void ShowsDurationInEnglish()
        {
            Assert.Equal("- outage 00:00:21.034", Program.GetOutageText(CreateOutage(new TimeSpan(0, 0, 0, 21, 34))));
        }

        [Fact]
        [UseCulture("de-DE")]
        public void ShowsDurationInGerman()
        {
            Assert.Equal("- Ausfall 00:00:21.034", Program.GetOutageText(CreateOutage(new TimeSpan(0, 0, 0, 21, 34))));
        }

        [Fact]
        [UseCulture("de-DE")]
        public void ShowsDaysForLongOutages()
        {
            Assert.Equal("- Ausfall 1.02:03:04.005", Program.GetOutageText(CreateOutage(new TimeSpan(1, 2, 3, 4, 5))));
        }

        private static PingRange CreateOutage(TimeSpan duration)
        {
            var startTime = new DateTime(2026, 12, 23, 18, 0, 0, DateTimeKind.Utc);

            return new PingRange(startTime) { RangeType = RangeType.Failed, EndDate = startTime.Add(duration) };
        }
    }
}
