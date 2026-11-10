using System.Collections;
using System.Globalization;
using System.Net.NetworkInformation;
using Pingt.Resources;
using Xunit;

namespace Pingt.Tests
{
    public class ResourceTests
    {
        [Fact]
        public void EveryTextIsAValidFormatString()
        {
            foreach (DictionaryEntry entry in Strings.ResourceManager.GetResourceSet(CultureInfo.InvariantCulture, true, false))
            {
                string.Format((string)entry.Value, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9);
            }
        }

        [Fact]
        public void EveryIPStatusHasItsOwnText()
        {
            foreach (IPStatus status in Enum.GetValues<IPStatus>().Distinct().Where(status => status != IPStatus.Success))
            {
                Assert.NotEqual(string.Format(Strings.StatusUnknownStatus, status), Program.GetStatusText(status));
            }
        }

        [Fact]
        [UseCulture("fr-FR")]
        public void UnknownLanguageFallsBackToEnglish()
        {
            Assert.Equal("Options:", Strings.HelpOptions);
        }
    }
}
