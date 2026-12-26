using Xunit;

namespace Pingt.Tests
{
    public class PingPermissionTests
    {
        [Theory]
        [InlineData("/usr/bin/pingt", "sudo setcap cap_net_raw+ep '/usr/bin/pingt'")]
        [InlineData("/opt/my tools/pingt", "sudo setcap cap_net_raw+ep '/opt/my tools/pingt'")]
        [InlineData("/opt/o'neil/pingt", @"sudo setcap cap_net_raw+ep '/opt/o'\''neil/pingt'")]
        public void GrantCommandContainsTheQuotedPath(string executablePath, string expectedCommand)
        {
            Assert.Equal(expectedCommand, PingPermission.GetGrantCommand(executablePath));
        }
    }
}
