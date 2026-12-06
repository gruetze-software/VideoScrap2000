using System.Text.Json;
namespace MovieScrap2000;

public sealed class AppSettings
{
    public string Theme { get; set; } = "System";
    public string LibraryPath { get; set; } = "";
    public string SeriesPath { get; set; } = "";
    // Null means an older settings file; an empty list intentionally has no sources.
    public List<string>? MovieFolders { get; set; }
    public List<string>? SeriesFolders { get; set; }
    public bool IncludeMovieFoldersWithoutVideo { get; set; }
    public Dictionary<string, MovieSourceMode> MovieSourceModes { get; set; } = new(LibrarySources.PathComparer);
    public MovieSourceMode? GetMovieSourceModeOverride(string folder)
    {
        var source = GetMovieFolders().OrderByDescending(path => path.Length)
            .FirstOrDefault(path => LibrarySources.ContainsFolder([path], folder));
        if (source is not null)
            foreach (var pair in MovieSourceModes ?? [])
                if (LibrarySources.PathComparer.Equals(pair.Key, source)) return pair.Value;
        return IncludeMovieFoldersWithoutVideo ? MovieSourceMode.Folder : null;
    }
    public MovieSourceMode GetMovieSourceMode(string folder) => GetMovieSourceModeOverride(folder) ?? MovieSourceMode.File;
    public List<string> GetMovieFolders() => LibrarySources.Normalize(MovieFolders ?? [LibraryPath]);
    public List<string> GetSeriesFolders() => LibrarySources.Normalize(SeriesFolders ?? [SeriesPath]);
    public string Language { get; set; } = "System";
    public string MetadataLanguage { get; set; } = "System";
    public string ArtworkLanguage { get; set; } = "System";
    public List<string> RecentScrapeLanguages { get; set; } = [];
    public void RememberScrapeLanguage(string language)
    {
        if (language == "System" || !LanguagePreferences.ContentLanguages.Contains(language)) return;
        RecentScrapeLanguages = new[] { language }.Concat(RecentScrapeLanguages ?? [])
            .Where(code => code != "System" && LanguagePreferences.ContentLanguages.Contains(code))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToList();
    }
    public bool UseFanartBackground { get; set; }
    public int ArtworkOptimizationProfile { get; set; }
    public int TabPosition { get; set; }
    private ScraperSettings scrapers = new();
    public ScraperSettings Scrapers { get => scrapers; set => scrapers = value ?? new(); }
    private static string FilePath => Path.Combine(Utils.GetOptionsPath(), "settings.json");
    public static AppSettings Load()
    {
        try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }
    public void Save()
    {
        MovieFolders = GetMovieFolders(); SeriesFolders = GetSeriesFolders();
        LibraryPath = MovieFolders.FirstOrDefault() ?? "";
        SeriesPath = SeriesFolders.FirstOrDefault() ?? "";
        var temporary = FilePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(temporary, FilePath, true);
    }
}
