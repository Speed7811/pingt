using pingt;
using Xunit;
using Program = pingt.pingt;

namespace Pingt.Tests
{
  public class ExpandHostsTests
  {

    private const string RANGE_PATTERN_INVALID = "Range pattern is invalid.";
    private const string COUNT_PATTERN_INVALID = "Count pattern is invalid.";
    private const string RANGE_TOO_LARGE = "Range is too large (max. 10 hosts).";
    private const string COUNT_TOO_LARGE = "Count is too large (max. 10 hosts).";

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
    public void ExpandsIPv6Ranges(string strPattern, params string[] objExpected)
    {
      Assert.Equal(objExpected, Program.ExpandHosts(strPattern));
    }

    [Theory]
    [InlineData("192.168.1.1..3", "192.168.1.1", "192.168.1.2", "192.168.1.3")]
    [InlineData("192.168.1.3..1", "192.168.1.1", "192.168.1.2", "192.168.1.3")]
    [InlineData("192.168.1.250..192.168.1.252", "192.168.1.250", "192.168.1.251", "192.168.1.252")]
    [InlineData("10.0.0.255..1.1", "10.0.0.255", "10.0.1.0", "10.0.1.1")]
    [InlineData("192.168.1.250..255", "192.168.1.250", "192.168.1.251", "192.168.1.252", "192.168.1.253", "192.168.1.254", "192.168.1.255")]
    [InlineData("192.168.1.8..010", "192.168.1.8", "192.168.1.9", "192.168.1.10")]
    [InlineData("192.168.1.253..0255", "192.168.1.253", "192.168.1.254", "192.168.1.255")]
    public void ExpandsIPv4Ranges(string strPattern, params string[] objExpected)
    {
      Assert.Equal(objExpected, Program.ExpandHosts(strPattern));
    }

    [Theory]
    [InlineData("host01..03", "host01", "host02", "host03")]
    [InlineData("host3..1", "host3", "host2", "host1")]
    [InlineData("web01+2", "web01", "web02", "web03")]
    [InlineData("server9+2", "server9", "server10", "server11")]
    public void ExpandsHostnames(string strPattern, params string[] objExpected)
    {
      Assert.Equal(objExpected, Program.ExpandHosts(strPattern));
    }

    [Theory]
    [InlineData("server01")]
    [InlineData("192.168.1.1")]
    [InlineData("fe80::1")]
    public void KeepsSingleHost(string strPattern)
    {
      Assert.Equal(new[] { strPattern }, Program.ExpandHosts(strPattern));
    }

    [Theory]
    [InlineData("FE80::1:FFFA..2:D", RANGE_TOO_LARGE)]
    [InlineData("FE80::1234:FFFE..2:1", RANGE_TOO_LARGE)]
    [InlineData("192.168.1.1..192.168.2.1", RANGE_TOO_LARGE)]
    [InlineData("host01..20", RANGE_TOO_LARGE)]
    [InlineData("web01+11", COUNT_TOO_LARGE)]
    [InlineData("FE80::FFFD..XYZ", RANGE_PATTERN_INVALID)]
    [InlineData("192.168.1.1..abc", RANGE_PATTERN_INVALID)]
    [InlineData("abc..def", RANGE_PATTERN_INVALID)]
    [InlineData("192.168.1.1+x", COUNT_PATTERN_INVALID)]
    public void RejectsInvalidPatterns(string strPattern, string strMessage)
    {
      clsParameterException objException = Assert.Throws<clsParameterException>(() => Program.ExpandHosts(strPattern));
      Assert.Equal(strMessage, objException.Message);
    }

    [Theory(Skip = "Known bug: +count with IP addresses stops one address early (TODO: Bug bei +anzahl mit IP-Adressen)")]
    [InlineData("192.168.1.10+2", "192.168.1.10", "192.168.1.11", "192.168.1.12")]
    [InlineData("FE80::FFFD+2", "fe80::fffd", "fe80::fffe", "fe80::ffff")]
    public void ExpandsIPCounts(string strPattern, params string[] objExpected)
    {
      Assert.Equal(objExpected, Program.ExpandHosts(strPattern));
    }

    [Theory]
    [InlineData("1.2.3.4..999")]
    [InlineData("1.2.3.4..256")]
    [InlineData("1.2.3.4..3.256")]
    [InlineData("1.2.3.4..1.2.3.4.5")]
    [InlineData("1.2.3.4..1000")]
    public void RejectsInvalidIPv4EndParts(string strPattern)
    {
      clsParameterException objException = Assert.Throws<clsParameterException>(() => Program.ExpandHosts(strPattern));
      Assert.Equal(RANGE_PATTERN_INVALID, objException.Message);
    }

  }
}
