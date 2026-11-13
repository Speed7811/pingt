using Xunit;

namespace Pingt.Tests
{
    public class HelpTextTests
    {
        private const int Indent = 21;
        private const int LineWidth = 79;

        [Fact]
        public void KeepsShortTextOnOneLine()
        {
            Assert.Equal("Force using IPv4.", Program.WrapHelpText("Force using IPv4.", Indent));
        }

        [Theory]
        [InlineData("Write the output to a file. Caution: An existing file is overwritten without prompting.")]
        [InlineData("Schreibt die Ausgabe in eine Datei. Achtung: Eine vorhandene Datei wird ohne Rückfrage überschrieben.")]
        public void WrapsLongTextBelowTheDescriptionColumn(string text)
        {
            string[] lines = Program.WrapHelpText(text, Indent).Split(Environment.NewLine);

            Assert.True(lines.Length > 1);
            Assert.True(Indent + lines[0].Length <= LineWidth);
            foreach (string line in lines.Skip(1))
            {
                Assert.StartsWith(new string(' ', Indent), line);
                Assert.NotEqual(' ', line[Indent]);
                Assert.True(line.Length <= LineWidth);
            }

            Assert.Equal(text, string.Join(" ", lines.Select(line => line.Trim())));
        }

        [Fact]
        public void KeepsAWordLongerThanTheLineWidthIntact()
        {
            string word = new string('x', LineWidth);

            Assert.Equal($"a{Environment.NewLine}{new string(' ', Indent)}{word}", Program.WrapHelpText($"a {word}", Indent));
        }
    }
}
