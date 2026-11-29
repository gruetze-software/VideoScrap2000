using System.Text.Json;
using MovieScrap2000;
using MovieScrap2000.TMDbScraper;

namespace VideoScrap2000.ViewModels;

public partial class SeriesViewModel
{
    internal async Task<int> DownloadTvdbArtworkAsync(SeriesShowRow show, JsonElement details, TMDbScraperManager scraper, CancellationToken token)
    {
        var images = details.GetProperty("tvdb_artworks").Deserialize<List<TvdbArtwork>>() ?? [];
        // Rank all available providers together before selecting a language.
        int.TryParse(show.Editor.TmdbId, out var tmdbId);
        return await DownloadArtworkAsync(show, tmdbId, default, scraper, token, images);
    }
    internal static string? TvdbArtworkLanguage(string? value)
    {
        return LanguagePreferences.ImageLanguage(value);
    }
}
