using System.Net;
using Xunit;

namespace Pingt.Tests
{
    public class HostResolverTests
    {
        [Fact]
        public void FindsHostNameOfLoopbackAddress()
        {
            Assert.True(HostResolver.TryGetHostName(IPAddress.Loopback, out string hostName));
            Assert.False(string.IsNullOrEmpty(hostName));
        }

        [Theory]
        [InlineData("0.0.0.0")]
        [InlineData("::")]
        [InlineData("192.0.2.1")]
        public void ReportsAddressWithoutHostName(string address)
        {
            Assert.False(HostResolver.TryGetHostName(IPAddress.Parse(address), out string hostName));
            Assert.Null(hostName);
        }
    }
}
