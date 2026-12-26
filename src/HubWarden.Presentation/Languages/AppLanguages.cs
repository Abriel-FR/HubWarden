using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using HubWarden.Core.Localization;
using HubWarden.Core.Settings;

namespace HubWarden.Presentation.Languages;

/// <summary>
/// Languages shipped with the app. The translations (fr.*.json, one file per area) are inside the program:
/// nothing is downloaded.
/// </summary>
public static class AppLanguages
{
    /// <summary>The language to show: the user's choice, or the Windows language when it is available (English otherwise).</summary>
    public static string Resolve(AppLanguage choice, CultureInfo windows)
    {
        ArgumentNullException.ThrowIfNull(windows);
        return choice switch
        {
            AppLanguage.English => "en",
            AppLanguage.French => "fr",
            _ => windows.TwoLetterISOLanguageName == "fr" ? "fr" : "en",
        };
    }

    /// <summary>Call once at start-up, before any view model or view exists. Returns the language in use.</summary>
    public static string Apply(AppLanguage choice, CultureInfo windows)
    {
        var language = Resolve(choice, windows);
        L10n.Use(language, Load(language));
        return language;
    }

    /// <summary>All the texts of a language. English has none: it is the text in the code.</summary>
    public static IReadOnlyDictionary<string, string> Load(string language)
    {
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        var assembly = typeof(AppLanguages).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith($"Languages.{language}.", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            foreach (var (english, text) in JsonSerializer.Deserialize(stream, LanguagesJsonContext.Default.DictionaryStringString)!)
            {
                texts[english] = text;
            }
        }

        return texts;
    }
}

[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class LanguagesJsonContext : JsonSerializerContext;
