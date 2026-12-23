using Xunit;

namespace Pingt.Tests
{
    public class StartDelayTests
    {
        [Theory]
        [InlineData(0, 2, 0)]
        [InlineData(1, 2, 10)]
        [InlineData(49, 50, 490)]
        [InlineData(1, 256, 3)]
        [InlineData(128, 256, 500)]
        [InlineData(255, 256, 996)]
        public void SpreadsTheTargetsOverOneSecondAtMost(int targetIndex, int targetCount, int expected)
        {
            Assert.Equal(expected, Program.GetStartDelay(targetIndex, targetCount));
        }
    }
}
