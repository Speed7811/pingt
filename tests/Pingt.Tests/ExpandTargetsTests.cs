using Xunit;

namespace Pingt.Tests
{
    [UseCulture("en-US")]
    public class ExpandTargetsTests
    {
        private const string TargetNameMissing = "IP address or host name must be specified.";
        private const string TargetsTooMany = "Too many targets (max. 256 hosts).";
        private const string RangeTooLarge = "Range is too large (max. 256 hosts).";

        [Fact]
        public void KeepsASingleTarget()
        {
            Assert.Equal(new[] { "router" }, Program.ExpandTargets(new[] { "router" }));
        }

        [Fact]
        public void ExpandsEveryTargetInTheGivenOrder()
        {
            Assert.Equal(new[] { "router", "8.8.8.8", "server01", "server02", "web05", "web06" },
                Program.ExpandTargets(new[] { "router", "8.8.8.8", "server01..02", "web05+1" }));
        }

        [Theory]
        [InlineData("router,8.8.8.8")]
        [InlineData("router, 8.8.8.8")]
        [InlineData("router,,8.8.8.8,")]
        public void SplitsTargetsAtCommas(string targetName)
        {
            Assert.Equal(new[] { "router", "8.8.8.8" }, Program.ExpandTargets(new[] { targetName }));
        }

        [Fact]
        public void CombinesSpacesAndCommas()
        {
            Assert.Equal(new[] { "router", "server01", "server02", "8.8.8.8" },
                Program.ExpandTargets(new[] { "router,server01..02", "8.8.8.8" }));
        }

        [Theory]
        [InlineData("router", "router", "router")]
        [InlineData("router", "ROUTER", "router")]
        [InlineData("192.168.1.2", "192.168.1.1..3", "192.168.1.2", "192.168.1.1", "192.168.1.3")]
        [InlineData("FE80::1", "fe80::0001", "FE80::1")]
        public void PingsADuplicateTargetOnce(string first, string second, params string[] expected)
        {
            Assert.Equal(expected, Program.ExpandTargets(new[] { first, second }));
        }

        [Fact]
        public void KeepsTheFirstSpellingOfADuplicateTarget()
        {
            Assert.Equal(new[] { "Router", "server01" }, Program.ExpandTargets(new[] { "Router", "router", "server01" }));
        }

        [Fact]
        public void AllowsTheMaximumOfTargetsInTotal()
        {
            Assert.Equal(256, Program.ExpandTargets(new[] { "host01..128", "web01+127" }).Count);
        }

        [Fact]
        public void CountsTheLimitAfterRemovingDuplicates()
        {
            Assert.Equal(256, Program.ExpandTargets(new[] { "host001..256", "host005", "host001+2" }).Count);
        }

        [Theory]
        [InlineData("host01..129", "web01+127", TargetsTooMany)]
        [InlineData("router", "192.168.1.0..255", TargetsTooMany)]
        [InlineData("router", "host01..257", RangeTooLarge)]
        public void RejectsTooManyTargets(string first, string second, string message)
        {
            ParameterException exception = Assert.Throws<ParameterException>(() => Program.ExpandTargets(new[] { first, second }));
            Assert.Equal(message, exception.Message);
        }

        [Theory]
        [InlineData(",")]
        [InlineData(" , ")]
        public void RejectsAListWithoutTargets(string targetName)
        {
            ParameterException exception = Assert.Throws<ParameterException>(() => Program.ExpandTargets(new[] { targetName }));
            Assert.Equal(TargetNameMissing, exception.Message);
        }
    }
}
