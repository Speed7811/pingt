using System.Net;
using Xunit;

namespace Pingt.Tests
{
    public class IPAddressParserTests
    {
        [Theory]
        [InlineData("192.168.1.1")]
        [InlineData("0.0.0.0")]
        [InlineData("255.255.255.255")]
        [InlineData("::1")]
        [InlineData("fe80::1")]
        [InlineData("fe80::1%12")]
        public void AcceptsAddress(string ip)
        {
            IPAddress address = null;

            Assert.True(IPAddressParser.TryParseStrict(ip, ref address));
            Assert.Equal(IPAddress.Parse(ip), address);
        }

        [Theory]
        [InlineData("127.1")]
        [InlineData("1234")]
        [InlineData("010.0.0.1")]
        [InlineData("256.1.1.1")]
        [InlineData("1.2.3")]
        [InlineData("1.2.3.4.5")]
        [InlineData("0x7f.0.0.1")]
        [InlineData(" 1.2.3.4")]
        [InlineData("١.٢.٣.٤")]
        [InlineData("server01")]
        [InlineData(":::")]
        public void RejectsAddress(string ip)
        {
            IPAddress address = null;

            Assert.False(IPAddressParser.TryParseStrict(ip, ref address));
        }
    }
}
