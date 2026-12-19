using System.Globalization;

namespace AllInOne.Core;

public enum HostLanguage { Automatic, Russian, English }

public static partial class HostText
{
    // Keep Windows regional formats and the culture of hosted programs unchanged.
    private static volatile bool _english;

    internal static HostLanguage Resolve(HostLanguage preference, CultureInfo windowsUi) =>
        preference switch
        {
            HostLanguage.Russian or HostLanguage.English => preference,
            _ => windowsUi.TwoLetterISOLanguageName == "ru" ? HostLanguage.Russian : HostLanguage.English,
        };

    public static void Apply(HostLanguage preference) =>
        _english = Resolve(preference, CultureInfo.CurrentUICulture) == HostLanguage.English;

    public static string Tr(string source) =>
        _english && English.TryGetValue(source, out var translation) ? translation : source;

    public static string Fmt(FormattableString message) =>
        string.Format(CultureInfo.CurrentCulture, Tr(message.Format), message.GetArguments());
}
