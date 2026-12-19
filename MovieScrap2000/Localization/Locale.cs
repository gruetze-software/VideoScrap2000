using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Data.Converters;
using MovieScrap2000;

namespace VideoScrap2000.Localization;

public static class Locale
{
    private static readonly Dictionary<string, string> English = ReadTranslations("en");
    private static readonly Dictionary<string, Dictionary<string, string>> Translations = new()
    {
        ["en"] = English,
        ["hu"] = ReadTranslations("hu"),
        ["es"] = ReadTranslations("es"),
        ["fr"] = ReadTranslations("fr"),
        ["pl"] = ReadTranslations("pl"),
        ["ru"] = ReadTranslations("ru"),
        ["zh"] = ReadTranslations("zh"),
        ["hi"] = ReadTranslations("hi"),
        ["it"] = ReadTranslations("it"),
        ["ja"] = ReadTranslations("ja")
    };
    private static readonly Dictionary<string, string> OriginalKeys = CreateOriginalKeys();
    private static readonly List<(Regex Pattern, string Key)> Patterns = CreatePatterns();
    public static string Language { get; private set; } = LanguagePreferences.ClientLanguage;
    public static bool IsEnglish => Language == "en";
    public static CultureInfo Culture => CultureInfo.GetCultureInfo(LanguagePreferences.Resolve(Language));
    public static string Key(string text) => "L" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..12];
    private static Dictionary<string, string> ReadTranslations(string language)
    {
        using var stream = typeof(Locale).Assembly.GetManifestResourceStream($"VideoScrap2000.Localization.{language}.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }
    public static void Apply(string preference)
    {
        var culture = CultureInfo.GetCultureInfo(LanguagePreferences.Resolve(preference));
        Language = LanguagePreferences.InterfaceLanguage(culture.Name);
        CultureInfo.CurrentUICulture = culture; CultureInfo.CurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture; CultureInfo.DefaultThreadCurrentCulture = culture;
        if (Application.Current is { } app)
            foreach (var pair in English) app.Resources[Key(pair.Key)] = TranslateKey(pair.Key);
    }
    public static string T(string? text)
    {
        if (text is null) return "";
        if (OriginalKeys.TryGetValue(text, out var original)) return TranslateKey(original);
        foreach (var item in Patterns)
        {
            var match = item.Pattern.Match(text);
            if (match.Success) return Regex.Replace(TranslateKey(item.Key), @"\{(\d+)\}", m => match.Groups["p" + m.Groups[1].Value].Value);
        }
        return text.Contains('\n') ? string.Join('\n', text.Split('\n').Select(T)) : text;
    }
    private static string TranslateKey(string key) => Language switch
    {
        "de" => key,
        _ when Translations.TryGetValue(Language == "es-AR" ? "es" : Language, out var translations) &&
            translations.TryGetValue(key, out var translated) && !string.IsNullOrWhiteSpace(translated) => translated,
        _ => English.GetValueOrDefault(key, key)
    };
    private static Dictionary<string, string> CreateOriginalKeys()
    {
        var result = English.Keys.ToDictionary(key => key, key => key);
        foreach (var pair in Translations.Values.SelectMany(translations => translations)) result.TryAdd(pair.Value, pair.Key);
        return result;
    }
    private static List<(Regex, string)> CreatePatterns()
    {
        var result = new List<(Regex, string)>();
        foreach (var pair in English.Where(p => Regex.IsMatch(p.Key, @"\{\d+\}")))
        {
            foreach (var template in Translations.Values.Select(translations => translations.GetValueOrDefault(pair.Key, pair.Value)).Prepend(pair.Key).Distinct())
                result.Add((Pattern(template), pair.Key));
        }
        return result;
    }
    private static Regex Pattern(string template)
    {
        var builder = new StringBuilder("^"); var position = 0;
        foreach (Match match in Regex.Matches(template, @"\{(\d+)\}"))
        {
            builder.Append(Regex.Escape(template[position..match.Index]));
            builder.Append("(?<p" + match.Groups[1].Value + ">.*?)"); position = match.Index + match.Length;
        }
        builder.Append(Regex.Escape(template[position..])).Append('$');
        return new(builder.ToString(), RegexOptions.Singleline | RegexOptions.CultureInvariant);
    }
}

public sealed class TranslateConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Locale.T(value?.ToString());
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
