using Xunit;

namespace Pingt.Tests
{
    public class DateTimePatternTests
    {
        private static readonly DateTime s_sample = new DateTime(2026, 11, 10, 22, 24, 45, 746);

        [Fact]
        [UseCulture("de-DE")]
        public void UsesGermanRegionalFormat()
        {
            Assert.Equal("10.11.2026 22:24:45.746", s_sample.ToString(Program.GetDateTimePattern(true)));
            Assert.Equal("22:24:45.746", s_sample.ToString(Program.GetDateTimePattern(false)));
        }

        [Fact]
        [UseCulture("en-GB")]
        public void UsesBritishRegionalFormat()
        {
            Assert.Equal("10/11/2026 22:24:45.746", s_sample.ToString(Program.GetDateTimePattern(true)));
        }

        [Fact]
        [UseCulture("en-US")]
        public void UsesAmericanRegionalFormat()
        {
            string text = s_sample.ToString(Program.GetDateTimePattern(true));

            Assert.StartsWith("11/10/2026 10:24:45.746", text);
            Assert.EndsWith("PM", text);
        }
    }
}
