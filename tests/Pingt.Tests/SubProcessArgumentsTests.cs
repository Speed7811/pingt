using Xunit;

namespace Pingt.Tests
{
    public class SubProcessArgumentsTests
    {
        [Theory]
        [InlineData(@"C:\Tools\pingt.exe", "", "router", @"""C:\Tools\pingt.exe"" router")]
        [InlineData(@"C:\Downloads\pingt-win-x64 (2)\pingt.exe", "", "router", @"""C:\Downloads\pingt-win-x64 (2)\pingt.exe"" router")]
        [InlineData(@"C:\Program Files\Pingt\pingt.exe", @" -n 5 -o ""C:\Log files\log_router.txt"" ", "router", @"""C:\Program Files\Pingt\pingt.exe""  -n 5 -o ""C:\Log files\log_router.txt"" router")]
        public void QuotesExecutablePath(string exePath, string exeArgs, string host, string expected)
        {
            Assert.Equal(expected, Program.GetSubProcessCommandLine(exePath, exeArgs, host));
        }

        [Fact]
        public void WrapsCommandLineInOuterQuotesForCmd()
        {
            Assert.Equal(@"/k """"C:\Downloads\pingt-win-x64 (2)\pingt.exe"" router""", Program.GetCmdArguments(@"""C:\Downloads\pingt-win-x64 (2)\pingt.exe"" router"));
        }

        [Fact]
        public void EscapesQuotesForWindowsTerminal()
        {
            Assert.Equal(@"-w 0 nt -p --remain-on-exit cmd /k ""\""C:\Downloads\pingt-win-x64 (2)\pingt.exe\"" -o \""C:\Log files\log.txt\"" router""", Program.GetWindowsTerminalArguments(@"""C:\Downloads\pingt-win-x64 (2)\pingt.exe"" -o ""C:\Log files\log.txt"" router"));
        }
    }
}
