using System.Globalization;
namespace MovieScrap2000;

public static class LanguagePreferences
{
    // Capture the actual client culture before the UI changes CurrentUICulture.
    public static string ClientCulture { get; } = string.IsNullOrWhiteSpace(CultureInfo.CurrentUICulture.Name) ? "en-US" : CultureInfo.CurrentUICulture.Name;
    public static string ClientLanguage { get; } = InterfaceLanguage(ClientCulture);
    public static string InterfaceLanguage(string culture) => culture.Replace('_', '-').Split('-')[0].ToLowerInvariant() switch
    {
        "de" => "de", "hu" => "hu", _ => "en"
    };
    public static IReadOnlyList<string> ContentLanguages { get; } = new[] { "System", "de", "en" }
        .Concat(CultureInfo.GetCultures(CultureTypes.NeutralCultures)
            .Where(culture => culture.Name.Length > 0 && culture.TwoLetterISOLanguageName.Length == 2)
            .Select(culture => culture.TwoLetterISOLanguageName.ToLowerInvariant())
            .Where(code => code is not "de" and not "en").Distinct().OrderBy(code => CultureInfo.GetCultureInfo(code).EnglishName, StringComparer.Ordinal))
        .Concat(new[] { "pt-BR", "pt-PT", "zh-CN", "zh-TW", "en-GB", "fr-CA" }).ToArray();
    public static string Resolve(string? preference, string? follow = null, string? clientCulture = null) => preference switch
    {
        "de" => "de-DE", "en" => "en-US", "hu" => "hu-HU",
        _ => follow switch { "de" => "de-DE", "en" => "en-US", "hu" => "hu-HU",
            _ => InterfaceLanguage(clientCulture ?? ClientCulture) switch { "de" => "de-DE", "hu" => "hu-HU", _ => "en-US" } }
    };
    public static string FromIndex(int value) => value switch { 1 => "de", 2 => "en", 3 => "hu", _ => "System" };
    public static int ToIndex(string? value) => value switch { "de" => 1, "en" => 2, "hu" => 3, _ => 0 };

    public static string ResolveContent(string? preference, string? clientCulture = null)
    {
        var code = string.IsNullOrWhiteSpace(preference) || preference == "System" ? clientCulture ?? ClientCulture : preference;
        try
        {
            var culture = CultureInfo.GetCultureInfo(code);
            if (culture.TwoLetterISOLanguageName.Length != 2 || !ContentLanguages.Contains(culture.TwoLetterISOLanguageName)) return "en-US";
            var specific = culture.IsNeutralCulture ? CultureInfo.CreateSpecificCulture(culture.Name) : culture;
            var region = new RegionInfo(specific.Name).TwoLetterISORegionName;
            if (region.Length != 2) region = new RegionInfo(CultureInfo.CreateSpecificCulture(culture.TwoLetterISOLanguageName).Name).TwoLetterISORegionName;
            return culture.TwoLetterISOLanguageName + "-" + region;
        }
        catch (ArgumentException) { return "en-US"; }
    }

    public static string ContentFromIndex(int index) => index >= 0 && index < ContentLanguages.Count ? ContentLanguages[index] : "System";
    public static int ContentToIndex(string? code)
    {
        var exact = ContentLanguages.ToList().FindIndex(value => string.Equals(value, code, StringComparison.OrdinalIgnoreCase));
        if (exact >= 0) return exact;
        var language = code?.Split('-')[0];
        return Math.Max(0, ContentLanguages.ToList().FindIndex(value => value == language));
    }

    public static string ResolveArtwork(string? preference, string? metadataPreference, string? clientCulture = null) =>
        ResolveContent(string.IsNullOrWhiteSpace(preference) || preference.Equals("System", StringComparison.OrdinalIgnoreCase)
            ? metadataPreference : preference, clientCulture);

    public static string? ImageLanguage(string? language)
    {
        var code = language?.Trim().Replace('_', '-').Split('-')[0].ToLowerInvariant();
        if (string.IsNullOrEmpty(code) || code is "00" or "null" or "und" or "zxx") return null;
        if (code.Length == 3)
            return CultureInfo.GetCultures(CultureTypes.NeutralCultures)
                .FirstOrDefault(culture => culture.ThreeLetterISOLanguageName.Equals(code, StringComparison.OrdinalIgnoreCase))?.TwoLetterISOLanguageName ?? code;
        return code;
    }

    public static int ImagePriority(string? language, string preferred)
    {
        var code = ImageLanguage(language);
        if (code is not null && code == ImageLanguage(preferred)) return 0;
        return code == "en" ? 1 : code is null ? 2 : 3;
    }
}
