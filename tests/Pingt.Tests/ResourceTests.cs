using System.Collections;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;
using Pingt.Resources;
using Xunit;

namespace Pingt.Tests
{
    public class ResourceTests
    {
        public static TheoryData<string> Languages => new TheoryData<string> { "", "de" };

        public static TheoryData<string> Translations => new TheoryData<string> { "de" };

        [Theory]
        [MemberData(nameof(Languages))]
        public void EveryTextIsAValidFormatString(string cultureName)
        {
            Dictionary<string, string> texts = GetTexts(cultureName);

            Assert.NotEmpty(texts);
            foreach (string text in texts.Values)
            {
                string.Format(text, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9);
            }
        }

        [Theory]
        [MemberData(nameof(Translations))]
        public void TranslationHasEveryText(string cultureName)
        {
            Assert.Equal(GetTexts("").Keys.Order(), GetTexts(cultureName).Keys.Order());
        }

        [Theory]
        [MemberData(nameof(Translations))]
        public void TranslationUsesTheSamePlaceholders(string cultureName)
        {
            Assert.Equal(GetPlaceholdersPerText(""), GetPlaceholdersPerText(cultureName));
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
        [UseCulture("de-AT")]
        public void GermanVariantUsesGerman()
        {
            Assert.Equal("Optionen:", Strings.HelpOptions);
        }

        [Fact]
        [UseCulture("fr-FR")]
        public void UnknownLanguageFallsBackToEnglish()
        {
            Assert.Equal("Options:", Strings.HelpOptions);
        }

        private static Dictionary<string, string> GetTexts(string cultureName)
        {
            return Strings.ResourceManager.GetResourceSet(CultureInfo.GetCultureInfo(cultureName), true, false)
                .Cast<DictionaryEntry>()
                .ToDictionary(entry => (string)entry.Key, entry => (string)entry.Value);
        }

        private static IEnumerable<string> GetPlaceholdersPerText(string cultureName)
        {
            return GetTexts(cultureName)
                .OrderBy(text => text.Key)
                .Select(text => $"{text.Key}: {string.Join(" ", Regex.Matches(text.Value, @"\{[0-9]+\}").Select(match => match.Value).Distinct().Order())}");
        }
    }
}
