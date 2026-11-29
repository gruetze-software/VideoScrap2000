using System.Net;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using MovieScrap2000;
using MovieScrap2000.FanArtTvScraper;
using MovieScrap2000.TMDbScraper;
using SkiaSharp;
using VideoScrap2000.ViewModels;
using VideoScrap2000.Views;
using Xunit;

namespace VideoScrap2000.Tests;

public sealed class ArtworkLanguageSelectionTests
{
    [Theory]
    [InlineData("System", "de", "en-US", "de-DE")]
    [InlineData("System", "fr-CA", "de-DE", "fr-CA")]
    [InlineData("System", "System", "pt-PT", "pt-PT")]
    [InlineData("ja", "de", "en-US", "ja-JP")]
    public void AutomaticArtworkLanguageFollowsMetadataUnlessExplicit(string artwork, string metadata, string client, string expected) =>
        Assert.Equal(expected, LanguagePreferences.ResolveArtwork(artwork, metadata, client));

    [Theory]
    [InlineData("DEU", "de-DE", 0)]
    [InlineData(" de_AT ", "de-DE", 0)]
    [InlineData("eng", "de-DE", 1)]
    [InlineData("NULL", "de-DE", 2)]
    [InlineData("00", "de-DE", 2)]
    [InlineData("fr", "de-DE", 3)]
    public void ManualRankingUsesMetadataThenEnglishThenNeutralAndOthers(string language, string metadata, int expected) =>
        Assert.Equal(expected, LanguagePreferences.ImagePriority(language, metadata));

    [AvaloniaFact]
    public void ChangingMetadataLanguageUpdatesAutomaticArtworkPreview()
    {
        var draft = new SettingsViewModel { MetadataLanguageIndex = LanguagePreferences.ContentToIndex("de"), ArtworkLanguageIndex = 0 };
        Assert.Contains("de", draft.ArtworkLanguagePreview);
        draft.MetadataLanguageIndex = LanguagePreferences.ContentToIndex("fr-CA");
        Assert.Contains("fr", draft.ArtworkLanguagePreview);
        using var model = new MainViewModel(settings: new AppSettings { MetadataLanguage = "de", ArtworkLanguage = "System" });
        Assert.Equal("de-DE", model.ArtworkLanguage);
    }

    [AvaloniaTheory]
    [InlineData(ImageTypes.Poster)]
    [InlineData(ImageTypes.Fanart)]
    [InlineData(ImageTypes.ClearLogo)]
    [InlineData(ImageTypes.ClearArt)]
    [InlineData(ImageTypes.Banner)]
    [InlineData(ImageTypes.DiskArt)]
    [InlineData(ImageTypes.Landscape)]
    public async Task ManualMovieDialogUsesMetadataOrderForEveryLanguageBearingArtworkType(string type)
    {
        using var handler = new ImagesHandler();
        var window = new ArtworkWindow(42, type, Manager(handler), "de-DE", metadataLanguage: "fr-CA");
        window.Show();
        try
        {
            await window.LoadingTask;
            var items = window.FindControl<ListBox>("Candidates")!.Items.OfType<ArtworkCandidate>().ToArray();
            Assert.NotEmpty(items);
            Assert.Equal(0, items[0].Source.Priority);
            Assert.Contains("fr", items[0].Caption);
            Assert.Equal(items.Select(item => item.Source.Priority).Order(), items.Select(item => item.Source.Priority));
            Assert.Contains(items, item => item.Source.Priority == 1 && item.Caption.Contains("en", StringComparison.Ordinal));
            Assert.Contains(items, item => item.Source.Priority == 2);
            Assert.Contains(items, item => item.Source.Priority == 3);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task AutomaticMovieSelectionUsesExplicitArtworkLanguageForAllTypesIncludingClearLogo()
    {
        using var handler = new ImagesHandler();
        var window = new ArtworkWindow(42, "Alle", Manager(handler), "de-DE", automaticTypes: ImageTypes.AllTypes.ToHashSet(), metadataLanguage: "fr-CA");
        window.Show();
        try
        {
            await window.LoadingTask;
            Assert.True(window.IsAccepted);
            Assert.Equal(ImageTypes.AllTypes.Count, window.Results.Count);
            foreach (var result in window.Results)
                Assert.Equal(ImagesHandler.Image(result.Type == ImageTypes.KeyArt ? "00" : "de"), result.Data);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false, ImageTypes.Poster)]
    [InlineData(false, ImageTypes.Fanart)]
    [InlineData(false, ImageTypes.ClearLogo)]
    [InlineData(false, ImageTypes.ClearArt)]
    [InlineData(false, ImageTypes.Banner)]
    [InlineData(false, ImageTypes.Landscape)]
    [InlineData(false, ImageTypes.CharacterArt)]
    [InlineData(true, ImageTypes.Poster)]
    [InlineData(true, ImageTypes.Fanart)]
    [InlineData(true, ImageTypes.Banner)]
    [InlineData(true, ImageTypes.Landscape)]
    public async Task ManualSeriesAndSeasonArtworkUsesTheSameLanguageOrder(bool season, string type)
    {
        using var handler = new ImagesHandler();
        var window = new ArtworkWindow(42, type, Manager(handler), "de-DE", tvdbId: 7, season: season ? 1 : null, metadataLanguage: "fr-CA");
        window.Show();
        try
        {
            await window.LoadingTask;
            var items = window.FindControl<ListBox>("Candidates")!.Items.OfType<ArtworkCandidate>().ToArray();
            Assert.NotEmpty(items);
            Assert.Contains("fr", items[0].Caption);
            Assert.Equal(items.Select(item => item.Source.Priority).Order(), items.Select(item => item.Source.Priority));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ManualClearLogoFallsBackToEnglishBeforeNeutralArtwork()
    {
        using var handler = new ImagesHandler();
        var window = new ArtworkWindow(42, ImageTypes.ClearLogo, Manager(handler), "de-DE", metadataLanguage: "it-IT");
        window.Show();
        try
        {
            await window.LoadingTask;
            var items = window.FindControl<ListBox>("Candidates")!.Items.OfType<ArtworkCandidate>().ToArray();
            Assert.Equal(1, items[0].Source.Priority);
            Assert.Contains("en", items[0].Caption);
            Assert.Equal(items.Select(item => item.Source.Priority).Order(), items.Select(item => item.Source.Priority));
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LucyWithoutGermanLogoUsesEnglishEvenWhenRussianIsReturnedFirst(bool automatic)
    {
        // Actual TMDb response order and dimensions observed for Lucy (240832).
        using var handler = new LucyLogosHandler();
        using var model = new MainViewModel(settings: new AppSettings { MetadataLanguage = "de", ArtworkLanguage = "System" });
        var window = new ArtworkWindow(240832, "Alle", Manager(handler), model.ArtworkLanguage,
            automaticTypes: automatic ? new HashSet<string> { ImageTypes.ClearLogo } : null, metadataLanguage: model.MetadataLanguage);
        window.Show();
        try
        {
            await window.LoadingTask;
            Assert.True(window.IsAccepted);
            var logo = Assert.Single(window.Results);
            Assert.Equal(ImageTypes.ClearLogo, logo.Type);
            Assert.Equal(ImagesHandler.Image("en"), logo.Data);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("System", "de")]
    [InlineData("fr", "fr")]
    public async Task AutomaticSeriesSelectionDoesNotKeepForeignTvdbLogoAheadOfPreferredOtherProviders(string artworkLanguage, string expected)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(root, "Show");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "tvshow.nfo"), "<tvshow><title>Show</title></tvshow>");
        try
        {
            using var model = new MainViewModel(settings: new AppSettings { SeriesFolders = [root], MetadataLanguage = "de", ArtworkLanguage = artworkLanguage });
            await model.Series.ScanAsync();
            var show = model.Series.SelectedShow!;
            show.Editor.TmdbId = "42"; show.Editor.TvdbId = "7";
            using var handler = new ImagesHandler();
            using var manager = Manager(handler);
            using var details = JsonDocument.Parse("""{"tvdb_artworks":[{"Url":"https://lang-images.test/tvdb/en.png","Type":"ClearLogo","Season":null,"Language":"eng"}]}""");
            await model.Series.DownloadTvdbArtworkAsync(show, details.RootElement, manager, TestContext.Current.CancellationToken);
            Assert.Equal(ImagesHandler.Image(expected), show.Artwork["clearlogo"].PendingData);
        }
        finally { Directory.Delete(root, true); }
    }

    private static TMDbScraperManager Manager(HttpMessageHandler handler) => new(new HttpClient(handler, false), new FanArtTvScraper(new HttpClient(handler, false)));

    private sealed class LucyLogosHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var uri = request.RequestUri!;
            string json;
            if (uri.Host == "lucy-images.test")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(ImagesHandler.Image(uri.AbsolutePath.Contains("ax3ZZ1zY19ChEkZ45Ie7OxjTabt", StringComparison.Ordinal) ? "en" : "ru"))
                });
            if (uri.AbsolutePath.EndsWith("/configuration", StringComparison.Ordinal))
                json = """{"images":{"secure_base_url":"https://lucy-images.test/","logo_sizes":["w45","w92","w154","w185","w300","w500","original"]}}""";
            else if (uri.Host == "webservice.fanart.tv")
                json = "{}";
            else
                json = """{"logos":[{"file_path":"/udua4LvrsfAZMmoHa76YIYjatwM.png","width":1926,"height":1014,"iso_639_1":"ru"},{"file_path":"/1QZKxX9it4BhYC0qmMUexWA1TCN.png","width":890,"height":574,"iso_639_1":"zh"},{"file_path":"/ax3ZZ1zY19ChEkZ45Ie7OxjTabt.png","width":1696,"height":384,"iso_639_1":"en"}]}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }

    private sealed class ImagesHandler : HttpMessageHandler
    {
        private static readonly string[] Languages = ["es", "00", "en", "de", "fr"];
        internal static byte[] Image(string language)
        {
            using var bitmap = new SKBitmap(4, 6);
            bitmap.Erase(language switch { "de" => SKColors.Red, "fr" => SKColors.Green, "en" => SKColors.Blue, "00" => SKColors.Gray, _ => SKColors.Yellow });
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var uri = request.RequestUri!;
            object payload;
            if (uri.Host == "lang-images.test")
            {
                var language = Path.GetFileNameWithoutExtension(uri.AbsolutePath);
                if (language == "fr") await Task.Delay(20, token);
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Image(language)) };
            }
            if (uri.AbsolutePath.EndsWith("/configuration", StringComparison.Ordinal))
                payload = new { images = new { secure_base_url = "https://lang-images.test/", poster_sizes = new[] { "w1", "w2", "w3", "w4", "w5", "w6" }, backdrop_sizes = new[] { "w1", "w2", "w3", "original" }, logo_sizes = new[] { "w1", "w2", "w3", "w4", "w5", "w6" } } };
            else if (uri.Host == "webservice.fanart.tv")
            {
                var fields = new[] { "hdmovieclearart", "moviethumb", "moviebanner", "moviedisc", "movieposter", "movielogo", "hdmovielogo", "moviebackground", "movie4kbackground", "tvposter", "hdtvlogo", "seasonposter", "showbackground", "show4kbackground", "hdclearart", "tvbanner", "seasonbanner", "tvthumb", "seasonthumb", "characterart" };
                payload = fields.ToDictionary(field => field, field => Languages.Select(language => new { url = $"https://lang-images.test/{field}/{language}.png", lang = language == "de" ? "DEU" : language, season = field.StartsWith("season", StringComparison.Ordinal) ? "1" : "all" }).ToArray());
            }
            else
                payload = new
                {
                    posters = Languages.Select(language => new { file_path = $"/posters/{language}.png", iso_639_1 = language == "00" ? null : language, width = 1000, height = 1500 }).ToArray(),
                    backdrops = Languages.Select(language => new { file_path = $"/backdrops/{language}.png", iso_639_1 = language == "00" ? null : language, width = 1920, height = 1080 }).ToArray(),
                    logos = Languages.Select(language => new { file_path = $"/logos/{language}.png", iso_639_1 = language == "00" ? null : language, width = 800, height = 300 }).ToArray()
                };
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(payload)) };
        }
    }
}
