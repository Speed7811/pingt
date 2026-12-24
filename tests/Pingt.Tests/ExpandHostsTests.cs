using Xunit;

namespace Pingt.Tests
{
    [UseCulture("en-US")]
    public class ExpandHostsTests
    {
        private const string RangePatternInvalid = "Range pattern is invalid.";
        private const string CountPatternInvalid = "Count pattern is invalid.";
        private const string RangeTooLarge = "Range is too large (max. 256 hosts).";
        private const string CountTooLarge = "Count is too large (max. 256 hosts).";

        [Theory]
        [InlineData("FE80::FFFD..FF", "fe80::fffd", "fe80::fffe", "fe80::ffff")]
        [InlineData("FE80::FFFD..E", "fe80::fffd", "fe80::fffe")]
        [InlineData("FE80::FFFA..D", "fe80::fffa", "fe80::fffb", "fe80::fffc", "fe80::fffd")]
        [InlineData("FE80::1234..5", "fe80::1234", "fe80::1235")]
        [InlineData("FE80::FF2A..2D", "fe80::ff2a", "fe80::ff2b", "fe80::ff2c", "fe80::ff2d")]
        [InlineData("FE80::FFFD..FFFF", "fe80::fffd", "fe80::fffe", "fe80::ffff")]
        [InlineData("FE80::FFFD..FE80::FFFF", "fe80::fffd", "fe80::fffe", "fe80::ffff")]
        [InlineData("FE80::1:FFFE..2:1", "fe80::1:fffe", "fe80::1:ffff", "fe80::2:0", "fe80::2:1")]
        [InlineData("FE80::12:FFFE..3:1", "fe80::12:fffe", "fe80::12:ffff", "fe80::13:0", "fe80::13:1")]
        [InlineData("2001:db8::10..14", "2001:db8::10", "2001:db8::11", "2001:db8::12", "2001:db8::13", "2001:db8::14")]
        public void ExpandsIPv6Ranges(string pattern, params string[] expected)
        {
            Assert.Equal(expected, Program.ExpandHosts(pattern));
        }

        [Theory]
        [InlineData("192.168.1.1..3", "192.168.1.1", "192.168.1.2", "192.168.1.3")]
        [InlineData("192.168.1.3..1", "192.168.1.1", "192.168.1.2", "192.168.1.3")]
        [InlineData("192.168.1.250..192.168.1.252", "192.168.1.250", "192.168.1.251", "192.168.1.252")]
        [InlineData("10.0.0.255..1.1", "10.0.0.255", "10.0.1.0", "10.0.1.1")]
        [InlineData("192.168.1.250..255", "192.168.1.250", "192.168.1.251", "192.168.1.252", "192.168.1.253", "192.168.1.254", "192.168.1.255")]
        [InlineData("192.168.1.8..010", "192.168.1.8", "192.168.1.9", "192.168.1.10")]
        [InlineData("192.168.1.253..0255", "192.168.1.253", "192.168.1.254", "192.168.1.255")]
        public void ExpandsIPv4Ranges(string pattern, params string[] expected)
        {
            Assert.Equal(expected, Program.ExpandHosts(pattern));
        }

        [Theory]
        [InlineData("host01..03", "host01", "host02", "host03")]
        [InlineData("host3..1", "host3", "host2", "host1")]
        [InlineData("web01+2", "web01", "web02", "web03")]
        [InlineData("server9+2", "server9", "server10", "server11")]
        [InlineData("host2147483646..2147483647", "host2147483646", "host2147483647")]
        [InlineData("web2147483647+1", "web2147483647", "web2147483648")]
        [InlineData("host99999999999999999999..99999999999999999998", "host99999999999999999999", "host99999999999999999998")]
        public void ExpandsHostnames(string pattern, params string[] expected)
        {
            Assert.Equal(expected, Program.ExpandHosts(pattern));
        }

        [Theory]
        [InlineData("web01+255")]
        [InlineData("host01..256")]
        [InlineData("192.168.1.1+255")]
        [InlineData("192.168.1.0..255")]
        [InlineData("FE80::1+255")]
        public void AllowsUpToTheMaximumOfHosts(string pattern)
        {
            Assert.Equal(256, Program.ExpandHosts(pattern).Count);
        }

        [Theory]
        [InlineData("server01")]
        [InlineData("192.168.1.1")]
        [InlineData("fe80::1")]
        public void KeepsSingleHost(string pattern)
        {
            Assert.Equal(new[] { pattern }, Program.ExpandHosts(pattern));
        }

        [Theory]
        [InlineData("FE80::1:FFFA..2:FA", RangeTooLarge)]
        [InlineData("FE80::1234:FFFE..2:1", RangeTooLarge)]
        [InlineData("192.168.1.1..192.168.2.1", RangeTooLarge)]
        [InlineData("host01..300", RangeTooLarge)]
        [InlineData("web01+257", CountTooLarge)]
        [InlineData("web01+256", CountTooLarge)]
        [InlineData("192.168.1.1+256", CountTooLarge)]
        [InlineData("host01..257", RangeTooLarge)]
        [InlineData("192.168.1.0..2.0", RangeTooLarge)]
        [InlineData("192.168.1.1+99999999999", CountTooLarge)]
        [InlineData("192.168.1.1+99999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999", CountTooLarge)]
        [InlineData("web01+99999999999", CountTooLarge)]
        [InlineData("web01+2147483647", CountTooLarge)]
        [InlineData("host1..99999999999", RangeTooLarge)]
        [InlineData("host0..2147483647", RangeTooLarge)]
        [InlineData("FE80::FFFD..XYZ", RangePatternInvalid)]
        [InlineData("192.168.1.1..abc", RangePatternInvalid)]
        [InlineData("abc..def", RangePatternInvalid)]
        [InlineData("192.168.1.1+x", CountPatternInvalid)]
        [InlineData("server٠١..٠٣", RangePatternInvalid)]
        [InlineData("web०१+2", CountPatternInvalid)]
        [InlineData("192.168.1.1+٣", CountPatternInvalid)]
        [InlineData("1.2.3.4..٥", RangePatternInvalid)]
        public void RejectsInvalidPatterns(string pattern, string message)
        {
            ParameterException exception = Assert.Throws<ParameterException>(() => Program.ExpandHosts(pattern));
            Assert.Equal(message, exception.Message);
        }

        [Theory]
        [InlineData("192.168.1.10+2", "192.168.1.10", "192.168.1.11", "192.168.1.12")]
        [InlineData("FE80::FFFD+2", "fe80::fffd", "fe80::fffe", "fe80::ffff")]
        [InlineData("255.255.255.254+2", "255.255.255.254", "255.255.255.255")]
        [InlineData("192.168.1.1+0", "192.168.1.1")]
        public void ExpandsIPCounts(string pattern, params string[] expected)
        {
            Assert.Equal(expected, Program.ExpandHosts(pattern));
        }

        [Theory]
        [InlineData("fe80::1%12..3", "fe80::1%12", "fe80::2%12", "fe80::3%12")]
        [InlineData("fe80::1%12..fe80::3", "fe80::1%12", "fe80::2%12", "fe80::3%12")]
        [InlineData("fe80::1%12+2", "fe80::1%12", "fe80::2%12", "fe80::3%12")]
        public void KeepsZoneOfStartAddress(string pattern, params string[] expected)
        {
            Assert.Equal(expected, Program.ExpandHosts(pattern));
        }

        [Theory]
        [InlineData("1.2.3.4..999")]
        [InlineData("1.2.3.4..256")]
        [InlineData("1.2.3.4..3.256")]
        [InlineData("1.2.3.4..1.2.3.4.5")]
        [InlineData("1.2.3.4..1000")]
        public void RejectsInvalidIPv4EndParts(string pattern)
        {
            ParameterException exception = Assert.Throws<ParameterException>(() => Program.ExpandHosts(pattern));
            Assert.Equal(RangePatternInvalid, exception.Message);
        }
    }
}
