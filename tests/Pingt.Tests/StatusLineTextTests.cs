using Xunit;

namespace Pingt.Tests
{
    public class StatusLineTextTests
    {
        [Fact]
        [UseCulture("en-US")]
        public void ShowsRuntimeAndCountsInEnglish()
        {
            Assert.Equal("Running for 00:12:41 - 745 sent, 4 lost", Program.GetStatusLineText(new TimeSpan(0, 0, 12, 41, 250), 745, 4));
        }

        [Fact]
        [UseCulture("de-DE")]
        public void ShowsRuntimeAndCountsInGerman()
        {
            Assert.Equal("Läuft seit 00:12:41 - 745 gesendet, 4 verloren", Program.GetStatusLineText(new TimeSpan(0, 0, 12, 41, 250), 745, 4));
        }

        [Fact]
        [UseCulture("de-DE")]
        public void ShowsDaysForLongRuns()
        {
            Assert.Equal("Läuft seit 3.04:05:06 - 273900 gesendet, 12 verloren", Program.GetStatusLineText(new TimeSpan(3, 4, 5, 6), 273900, 12));
        }
    }
}
