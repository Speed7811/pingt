using Xunit;

namespace Pingt.Tests
{
    public class DurationTextTests
    {
        [Theory]
        [InlineData(0, 0, 0, 0, 0, "00:00:00.000")]
        [InlineData(0, 1, 2, 3, 4, "01:02:03.004")]
        [InlineData(0, 23, 59, 59, 999, "23:59:59.999")]
        [InlineData(1, 0, 0, 0, 0, "1.00:00:00.000")]
        [InlineData(12, 3, 4, 5, 6, "12.03:04:05.006")]
        public void FormatsDurationWithMilliseconds(int days, int hours, int minutes, int seconds, int milliseconds, string expected)
        {
            Assert.Equal(expected, Program.GetDurationText(new TimeSpan(days, hours, minutes, seconds, milliseconds)));
        }

        [Theory]
        [InlineData(0, 1, 2, 3, 4, "01:02:03")]
        [InlineData(2, 3, 4, 5, 6, "2.03:04:05")]
        public void FormatsDurationWithoutMilliseconds(int days, int hours, int minutes, int seconds, int milliseconds, string expected)
        {
            Assert.Equal(expected, Program.GetDurationText(new TimeSpan(days, hours, minutes, seconds, milliseconds), false));
        }
    }
}
