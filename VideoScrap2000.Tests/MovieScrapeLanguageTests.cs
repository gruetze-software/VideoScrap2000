using System.Net;
using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Microsoft.Data.Sqlite;
using MovieScrap2000;
using MovieScrap2000.TMDbScraper;
using VideoScrap2000.Localization;
using VideoScrap2000.ViewModels;
using VideoScrap2000.Views;
using Xunit;

namespace VideoScrap2000.Tests;

public sealed class MovieScrapeLanguageTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [AvaloniaTheory]
    [InlineData("en", null, "en-US")]
    [InlineData("de", "sv", "sv-SE")]
    public async Task SingleMatchWaitsForAcceptanceAndLanguageChangesRefreshSearchAndDetails(string setting, string? languageOverride, string initialLanguage)
    {
        using var handler = new MovieSearchHandler();
        var dialog = new ScrapeWindow("Cars", "", "2006", setting, languageOverride: languageOverride,
            scraper: new TMDbScraperManager(new HttpClient(handler)));
        try
        {
            dialog.Show();
            Assert.Empty(handler.Requests);
            Assert.Empty(dialog.FindControl<ListBox>("Results")!.Items);
            Assert.False(dialog.FindControl<Button>("AcceptButton")!.IsEnabled);
            Assert.Equal(initialLanguage, dialog.SelectedLanguage);
            StartSearch(dialog);
            await WaitForAsync(() => dialog.FindControl<Button>("AcceptButton")!.IsEnabled);
            Assert.True(dialog.IsVisible);
            Assert.Null(dialog.Result);
            Assert.Equal(initialLanguage, dialog.SelectedLanguage);
            Assert.Equal(languageOverride, dialog.LanguageOverride);
            Assert.Single(dialog.FindControl<ListBox>("Results")!.Items);
            Assert.Contains("language=" + initialLanguage, handler.Requests[0].Query);

            ChooseLanguage(dialog.FindControl<ComboBox>("LanguagePicker")!, "sv");
            Assert.Single(handler.Requests);
            StartSearch(dialog);
            await WaitForAsync(() => dialog.FindControl<Button>("AcceptButton")!.IsEnabled);
            Assert.True(dialog.IsVisible);
            Assert.Null(dialog.Result);
            Assert.Equal("Bilar", Assert.IsType<MovieSearchResult>(dialog.FindControl<ListBox>("Results")!.SelectedItem).Title);
            Assert.Contains("language=sv-SE", handler.Requests.Last().Query);

            if (languageOverride is null)
            {
                dialog.UpdateLayout();
                var artifacts = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../artifacts/movie-search-language"));
                Directory.CreateDirectory(artifacts);
                using var frame = dialog.CaptureRenderedFrame();
                Assert.NotNull(frame);
                frame.Save(Path.Combine(artifacts, "search-sv.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }

            dialog.FindControl<Button>("AcceptButton")!.RaiseEvent(new(Button.ClickEvent));
            await WaitForAsync(() => !dialog.IsVisible);
            Assert.Equal("Bilar", dialog.Result?.Title);
            Assert.Equal("Svensk handling", dialog.Result?.Overview);
            Assert.Equal("sv", dialog.LanguageOverride);
            Assert.Contains("language=sv-SE", handler.Requests.Last().Query);
            Assert.EndsWith("/movie/920", handler.Requests.Last().AbsolutePath);
        }
        finally { dialog.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("en", "en-US")]
    [InlineData("de", "de-DE")]
    public void MovieLanguageEditorStartsWithSettingsAndRequiresAcceptance(string setting, string culture)
    {
        var dialog = new MovieLanguageWindow(culture, null);
        try
        {
            dialog.Show();
            dialog.UpdateLayout();
            var picker = Assert.Single(dialog.GetVisualDescendants().OfType<ComboBox>());
            Assert.Equal(0, picker.SelectedIndex);
            Assert.Null(dialog.LanguageOverride);
            Assert.Contains(culture, picker.SelectedItem!.ToString());
            ChooseLanguage(picker, "sv");
            dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "AcceptButton").RaiseEvent(new(Button.ClickEvent));
            Assert.True(dialog.IsAccepted);
            Assert.Equal("sv", dialog.LanguageOverride);
        }
        finally { dialog.Close(); }
        var cancelled = new MovieLanguageWindow(LanguagePreferences.ResolveContent(setting), "sv");
        try
        {
            cancelled.Show();
            Assert.Equal("sv", cancelled.LanguageOverride);
            cancelled.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "CancelButton").RaiseEvent(new(Button.ClickEvent));
            Assert.False(cancelled.IsAccepted);
        }
        finally { cancelled.Close(); }
    }

    [AvaloniaFact]
    public async Task ReturningToSettingsRefreshesSearchAndCancellingDoesNotAcceptAMatch()
    {
        using var handler = new MovieSearchHandler();
        var dialog = new ScrapeWindow("Cars", "", language: "en", languageOverride: "sv",
            scraper: new TMDbScraperManager(new HttpClient(handler)));
        try
        {
            dialog.Show();
            Assert.Empty(handler.Requests);
            StartSearch(dialog);
            await WaitForAsync(() => dialog.FindControl<Button>("AcceptButton")!.IsEnabled);
            ChooseLanguage(dialog.FindControl<ComboBox>("LanguagePicker")!, null);
            Assert.Single(handler.Requests);
            Assert.False(dialog.FindControl<Button>("AcceptButton")!.IsEnabled);
            StartSearch(dialog);
            await WaitForAsync(() => dialog.FindControl<Button>("AcceptButton")!.IsEnabled);
            Assert.Equal("en-US", dialog.SelectedLanguage);
            Assert.Null(dialog.LanguageOverride);
            Assert.Contains("language=en-US", handler.Requests.Last().Query);
            Assert.Equal("Cars", Assert.IsType<MovieSearchResult>(dialog.FindControl<ListBox>("Results")!.SelectedItem).Title);
            dialog.Close();
            Assert.Null(dialog.Result);
        }
        finally { dialog.Close(); }
    }

    [AvaloniaFact]
    public async Task FilmLanguageSurvivesSavingAndImportOnAnotherDatabaseWhileOtherFoldersKeepSettings()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "VideoScrap2000-language", Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var library = Directory.CreateDirectory(Path.Combine(root, "movies")).FullName;
            var database = new DatabaseManager(Path.Combine(root, "first.sqlite"));
            await database.InitializeDatabaseAsync();
            using var metadata = new MetadataService(database);
            foreach (var name in new[] { "Cars", "Bilar" })
            {
                var folder = Directory.CreateDirectory(Path.Combine(library, name)).FullName;
                var video = Path.Combine(folder, name + ".mkv");
                await File.WriteAllBytesAsync(video, [0], Ct);
                await metadata.SaveMovieAsync(new Movie { Title = name, TmdbId = "920" }, folder, video, false, Ct);
            }
            using var model = new MainViewModel(database, new AppSettings { MovieFolders = [library], MetadataLanguage = "en", ArtworkLanguage = "de" });
            await model.ReloadAsync(Ct);
            model.SelectedMovie = model.Movies.Single(movie => movie.Title == "Bilar");
            await model.ArtworkLoadingTask;
            Assert.True(model.CanEdit);
            Assert.Equal("en-US", model.MovieMetadataLanguage);
            Assert.Equal("de-DE", model.MovieArtworkLanguage);
            model.SetMovieScrapeLanguage("sv");
            Assert.Equal("sv-SE", model.MovieMetadataLanguage);
            Assert.Contains("svenska", model.MovieLanguageLabel);
            Assert.Contains("sv-SE", model.MovieLanguageLabel);
            Assert.Equal("sv-SE", model.MovieArtworkLanguage);
            Assert.Equal("en-US", model.MetadataLanguage);
            Assert.Equal("de-DE", model.ArtworkLanguage);
            await model.SaveCommand.ExecuteAsync(null);
            await model.ArtworkLoadingTask;
            var nfo = Path.Combine(library, "Bilar", "Bilar.nfo");
            Assert.Equal("sv", (string?)XDocument.Load(nfo).Root!.Element("videoscrap2000-scrape-language"));

            var otherDatabase = new DatabaseManager(Path.Combine(root, "second.sqlite"));
            await otherDatabase.InitializeDatabaseAsync();
            using var otherMetadata = new MetadataService(otherDatabase);
            await new MovieManager(otherMetadata).ScanDirectoryAsync(library, Ct);
            var imported = await otherMetadata.LoadMoviesAsync();
            Assert.Equal(2, imported.Count);
            foreach (var movie in imported) await movie.LoadFullDetailsAsync(otherMetadata, TestContext.Current.CancellationToken);
            Assert.Equal("sv", imported.Single(movie => movie.Title == "Bilar").FullMovieNFO?.ScrapeLanguage);
            Assert.Null(imported.Single(movie => movie.Title == "Cars").FullMovieNFO?.ScrapeLanguage);

            model.SelectedMovie = model.Movies.Single(movie => movie.Title == "Cars");
            await model.ArtworkLoadingTask;
            Assert.Equal("en-US", model.MovieMetadataLanguage);
            Assert.Equal("de-DE", model.MovieArtworkLanguage);
            model.SelectedMovie = model.Movies.Single(movie => movie.Title == "Bilar");
            await model.ArtworkLoadingTask;
            Assert.Equal("sv-SE", model.MovieMetadataLanguage);
            model.SetMovieScrapeLanguage(null);
            Assert.Equal("en-US", model.MovieMetadataLanguage);
            Assert.Contains("en-US", model.MovieLanguageLabel);
            Assert.Equal("de-DE", model.MovieArtworkLanguage);
            await model.SaveCommand.ExecuteAsync(null);
            await model.ArtworkLoadingTask;
            Assert.Null(XDocument.Load(nfo).Root!.Element("videoscrap2000-scrape-language"));
            var window = new MainWindow(model, initialize: false) { Width = 920 };
            var previousLanguage = Locale.Language;
            try
            {
                window.Show();
                window.UpdateLayout();
                var label = window.FindControl<TextBlock>("MovieLanguageInfo")!;
                Assert.Equal(model.MovieLanguageLabel, label.Text);
                model.SetMovieScrapeLanguage("de");
                var artifacts = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../artifacts/movie-search-language"));
                Directory.CreateDirectory(artifacts);
                foreach (var (language, expected, imageName) in new[]
                {
                    ("fr", "Langue de recherche: Deutsch (de-DE)", "movie-language.png"),
                    ("pl", "Język wyszukiwania: Deutsch (de-DE)", "movie-language-pl.png")
                })
                {
                    model.ApplyInterfaceLanguage(language);
                    window.UpdateLayout();
                    Assert.Equal(expected, label.Text);
                    Assert.All(label.TextLayout.TextLines, line => Assert.False(line.HasCollapsed));
                    Assert.True(label.TextLayout.Height <= label.Bounds.Height);
                    using var frame = window.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    frame.Save(Path.Combine(artifacts, imageName), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                }
                model.ApplyInterfaceLanguage(previousLanguage);
                model.SetMovieScrapeLanguage("sv");
                model.Title = "Stored localized title";
                window.GetVisualDescendants().OfType<Button>().Single(button => button.Content?.ToString() == VideoScrap2000.Localization.Locale.T("Metadaten suchen"))
                    .RaiseEvent(new(Button.ClickEvent));
                await WaitForAsync(() => window.OwnedWindows.OfType<ScrapeWindow>().Any());
                var search = Assert.Single(window.OwnedWindows.OfType<ScrapeWindow>());
                Assert.Equal("Stored localized title", search.FindControl<TextBox>("SearchText")!.Text);
                Assert.Equal("920", search.FindControl<TextBox>("TmdbIdText")!.Text);
                Assert.Equal("sv-SE", search.SelectedLanguage);
                Assert.Empty(search.FindControl<ListBox>("Results")!.Items);
                search.UpdateLayout();
                using var searchFrame = search.CaptureRenderedFrame();
                Assert.NotNull(searchFrame);
                searchFrame.Save(Path.Combine(artifacts, "search-existing.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                search.Close();
            }
            finally { window.Close(); model.ApplyInterfaceLanguage(previousLanguage); }
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
    }

    private static async Task WaitForAsync(Func<bool> ready)
    {
        for (var i = 0; !ready() && i < 300; i++) await Task.Delay(10, Ct);
        Assert.True(ready());
    }

    private static void StartSearch(ScrapeWindow dialog) => dialog.FindControl<Button>("SearchButton")!.RaiseEvent(new(Button.ClickEvent));
    private static void ChooseLanguage(ComboBox picker, string? code) =>
        picker.SelectedItem = picker.Items.Cast<ScrapeLanguageChoice>().Single(choice => choice.Code == code);

    [AvaloniaTheory]
    [InlineData(HttpStatusCode.OK, 920)]
    [InlineData(HttpStatusCode.NotFound, 1084199)]
    public async Task TmdbIdTakesPriorityAndOnlyMissingIdsFallBackToTheTitle(HttpStatusCode status, int expectedId)
    {
        using var handler = new IdLookupHandler(status);
        var dialog = new ScrapeWindow("Companion", "", "2025", "el-GR", tmdbId: 920,
            scraper: new TMDbScraperManager(new HttpClient(handler)));
        try
        {
            dialog.Show();
            Assert.Empty(handler.Requests);
            StartSearch(dialog);
            await WaitForAsync(() => dialog.FindControl<Button>("AcceptButton")!.IsEnabled);
            Assert.EndsWith("/movie/920", handler.Requests[0].AbsolutePath);
            Assert.Equal(status == HttpStatusCode.OK ? 1 : 2, handler.Requests.Count);
            if (status == HttpStatusCode.NotFound)
            {
                Assert.EndsWith("/search/movie", handler.Requests[1].AbsolutePath);
                Assert.Contains("query=Companion", handler.Requests[1].Query);
            }
            Assert.Null(dialog.Result);
            dialog.FindControl<Button>("AcceptButton")!.RaiseEvent(new(Button.ClickEvent));
            await WaitForAsync(() => !dialog.IsVisible);
            Assert.Equal(expectedId, dialog.Result?.Id);
            Assert.Equal(status == HttpStatusCode.OK ? 1 : 3, handler.Requests.Count);
            Assert.All(handler.Requests, uri => Assert.Contains("language=el-GR", uri.Query));
        }
        finally { dialog.Close(); }
    }

    [AvaloniaFact]
    public async Task IdLookupWorksWithoutATitleAndDoesNotFallBackOnServiceErrors()
    {
        foreach (var status in new[] { HttpStatusCode.OK, HttpStatusCode.ServiceUnavailable })
        {
            using var handler = new IdLookupHandler(status);
            var dialog = new ScrapeWindow(status == HttpStatusCode.OK ? "" : "Companion", "", language: "sv", tmdbId: 920,
                scraper: new TMDbScraperManager(new HttpClient(handler)));
            try
            {
                dialog.Show();
                StartSearch(dialog);
                await WaitForAsync(() => dialog.FindControl<Button>("SearchButton")!.IsEnabled);
                Assert.Single(handler.Requests);
                Assert.Equal(status == HttpStatusCode.OK, dialog.FindControl<Button>("AcceptButton")!.IsEnabled);
                Assert.True(dialog.IsVisible);
            }
            finally { dialog.Close(); }
        }
    }

    private sealed class IdLookupHandler(HttpStatusCode status) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var uri = request.RequestUri!;
            Requests.Add(uri);
            if (uri.AbsolutePath.EndsWith("/movie/920", StringComparison.Ordinal))
                return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("{\"id\":920,\"title\":\"Exact ID\",\"release_date\":\"2006-06-08\"}") });
            var json = uri.AbsolutePath.EndsWith("/search/movie", StringComparison.Ordinal)
                ? "{\"results\":[{\"id\":1084199,\"title\":\"Companion\",\"release_date\":\"2025-01-22\"}]}"
                : "{\"id\":1084199,\"title\":\"Companion\"}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }

    [AvaloniaFact]
    public async Task LanguageFilterAndRecentSortingPreserveTheFilmOverride()
    {
        var picker = new ComboBox();
        var filter = new TextBox();
        var remembered = new List<string>();
        var choices = new ScrapeLanguageChoices(picker, filter, "en-US", "sv", ["de", "en"], remembered.Add);
        ScrapeLanguageChoice[] Items() => picker.Items.Cast<ScrapeLanguageChoice>().ToArray();
        Assert.Equal(new string?[] { null, "de", "en" }, Items().Take(3).Select(choice => choice.Code));
        var labels = Items().Skip(3).Select(choice => choice.Label).ToArray();
        Assert.Equal(labels.OrderBy(label => label, StringComparer.Create(VideoScrap2000.Localization.Locale.Culture, true)), labels);
        Assert.Equal("sv", choices.SelectedCode);
        Assert.Equal("sv", Assert.IsType<ScrapeLanguageChoice>(picker.SelectedItem).Code);
        Assert.Empty(remembered);

        filter.Text = "Swedish";
        await WaitForAsync(() => Items().Length == 2);
        Assert.Equal(new string?[] { null, "sv" }, Items().Select(choice => choice.Code));
        filter.Text = "no-language-matches";
        await Task.Delay(10, Ct);
        Assert.Equal("sv", choices.SelectedCode);
        Assert.Equal("sv", Assert.IsType<ScrapeLanguageChoice>(picker.SelectedItem).Code);
        filter.Text = "";
        await WaitForAsync(() => Items().Length > 3);
        ChooseLanguage(picker, "en");
        Assert.Equal(new[] { "en" }, remembered);
        Assert.Equal(new string?[] { null, "en", "de" }, Items().Take(3).Select(choice => choice.Code));

        var next = new ComboBox();
        var reopened = new ScrapeLanguageChoices(next, new TextBox(), "en-US", "sv", ["en", "de"]);
        Assert.Equal("sv", reopened.SelectedCode);
        Assert.Equal("sv", Assert.IsType<ScrapeLanguageChoice>(next.SelectedItem).Code);
    }

    [Fact]
    public void RecentLanguagesAreUniqueLimitedAndSurviveSettingsSerialization()
    {
        var settings = new AppSettings { MetadataLanguage = "de", RecentScrapeLanguages = ["en", "de", "hu", "fr", "it"] };
        settings.RememberScrapeLanguage("sv");
        settings.RememberScrapeLanguage("en");
        settings.RememberScrapeLanguage("System");
        settings.RememberScrapeLanguage("invalid");
        var reloaded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(settings))!;
        Assert.Equal(new[] { "en", "sv", "de", "hu", "fr" }, reloaded.RecentScrapeLanguages);
        Assert.Equal("de", reloaded.MetadataLanguage);
    }

    [AvaloniaTheory]
    [InlineData(null)]
    [InlineData("en-GB")]
    public async Task LanguageFilterMatchesWordStartsAndClearlyMarksAnUnmatchedCurrentSelection(string? selected)
    {
        var previous = VideoScrap2000.Localization.Locale.Language;
        try
        {
            VideoScrap2000.Localization.Locale.Apply("de");
            var picker = new ComboBox();
            var filter = new TextBox();
            var choices = new ScrapeLanguageChoices(picker, filter, "de-DE", selected);
            filter.Text = "gr";
            await WaitForAsync(() => picker.Items.Count == (selected is null ? 3 : 4));
            var codes = picker.Items.Cast<ScrapeLanguageChoice>().Select(choice => choice.Code).ToArray();
            Assert.Contains("el", codes);
            Assert.Contains("kl", codes);
            Assert.DoesNotContain("ti", codes);
            if (selected is null) Assert.DoesNotContain("en-GB", codes);
            else Assert.StartsWith("Ausgewählt:", Assert.IsType<ScrapeLanguageChoice>(picker.SelectedItem).Label);
            Assert.Equal(selected, choices.SelectedCode);
            filter.Text = "English United";
            await WaitForAsync(() => picker.Items.Count == 2 && picker.Items.Cast<ScrapeLanguageChoice>().Any(choice => choice.Code == "en-GB"));
            Assert.Equal(new string?[] { null, "en-GB" }, picker.Items.Cast<ScrapeLanguageChoice>().Select(choice => choice.Code));
        }
        finally { VideoScrap2000.Localization.Locale.Apply(previous); }
    }

    private sealed class MovieSearchHandler : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var uri = request.RequestUri!;
            Requests.Add(uri);
            var swedish = uri.Query.Contains("language=sv-SE", StringComparison.Ordinal);
            var title = swedish ? "Bilar" : "Cars";
            var json = uri.AbsolutePath.EndsWith("/search/movie", StringComparison.Ordinal)
                ? $$"""{"results":[{"id":920,"title":"{{title}}","release_date":"2006-06-08"}]}"""
                : $$"""{"id":920,"title":"{{title}}","overview":"{{(swedish ? "Svensk handling" : "English plot")}}"}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }
}
