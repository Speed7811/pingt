using System.Globalization;
using Xunit;

namespace Pingt.Tests
{
    public class PercentageLossTextTests
    {
        [Theory]
        [InlineData(0, 0, "0%")]
        [InlineData(10, 0, "0%")]
        [InlineData(3, 1, "33.33%")]
        [InlineData(3, 2, "66.67%")]
        [InlineData(10, 10, "100.00%")]
        [InlineData(1000, 1, "0.10%")]
        [InlineData(20000, 1, "0.01%")]
        [InlineData(100000, 1, "<0.01%")]
        [InlineData(1000, 999, "99.90%")]
        [InlineData(10000, 9999, "99.99%")]
        [InlineData(100000, 99999, ">99.99%")]
        public void FormatsPercentageLoss(long countSend, long countLost, string expected)
        {
            Assert.Equal(expected, GetPercentageLossText("", countSend, countLost));
        }

        [Theory]
        [InlineData(3, 1, "33,33%")]
        [InlineData(100000, 1, "<0,01%")]
        [InlineData(100000, 99999, ">99,99%")]
        public void UsesDecimalSeparatorOfCurrentCulture(long countSend, long countLost, string expected)
        {
            Assert.Equal(expected, GetPercentageLossText("de-DE", countSend, countLost));
        }

        private static string GetPercentageLossText(string cultureName, long countSend, long countLost)
        {
            CultureInfo previousCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
                return Program.GetPercentageLossText(countSend, countLost);
            }
            finally
            {
                CultureInfo.CurrentCulture = previousCulture;
            }
        }
    }
}
