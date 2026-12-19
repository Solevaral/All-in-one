using System.Globalization;
using System.Text.Json;
using System.Text;
using System.Text.RegularExpressions;
using AllInOne.Core;
using AllInOne.Sdk;
using Xunit;

namespace AllInOne.Tests;

public class HostLanguageTests
{
    [Theory]
    [InlineData("ru-RU", HostLanguage.Automatic, HostLanguage.Russian)]
    [InlineData("ru-BY", HostLanguage.Automatic, HostLanguage.Russian)]
    [InlineData("en-GB", HostLanguage.Automatic, HostLanguage.English)]
    [InlineData("fr-FR", HostLanguage.Automatic, HostLanguage.English)]
    [InlineData("ru-RU", HostLanguage.English, HostLanguage.English)]
    [InlineData("en-US", HostLanguage.Russian, HostLanguage.Russian)]
    public void ResolvesWindowsLanguageAndOverrides(string culture, HostLanguage preference, HostLanguage expected)
        => Assert.Equal(expected, HostText.Resolve(preference, CultureInfo.GetCultureInfo(culture)));

    [Fact]
    public void EnglishMessagesPreserveEveryPlaceholder()
    {
        static string[] Fields(string text) => Regex.Matches(text, @"\{\d+[^}]*\}")
            .Select(m => m.Value).Order().ToArray();

        foreach (var (source, translation) in HostText.English)
        {
            Assert.Equal(CompositeFormat.Parse(source).MinimumArgumentCount,
                CompositeFormat.Parse(translation).MinimumArgumentCount);
            Assert.Equal(Fields(source), Fields(translation));
            Assert.DoesNotMatch(@"\p{IsCyrillic}", translation);
        }
    }

    [Fact]
    public void PreviousSettingsDefaultToAutomatic()
    {
        var settings = JsonSerializer.Deserialize<HostSettings>("""{"startMinimized":true}""", Json.Options)!;
        Assert.True(settings.StartMinimized);
        Assert.Equal(HostLanguage.Automatic, settings.Language);
    }
}
