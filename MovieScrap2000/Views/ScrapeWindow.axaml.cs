using static VideoScrap2000.Localization.Locale;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using MovieScrap2000;
using MovieScrap2000.TMDbScraper;
namespace VideoScrap2000.Views;
public partial class ScrapeWindow : Window
{
    private readonly TMDbScraperManager scraper;
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? posterLoading;
    private bool busy;
    private TMDbMovie? movieById;
    private (string? Title, string? Year, string? Id)? searchParameters;
    private readonly string defaultLanguage;
    private readonly ScrapeLanguageChoices languageChoices;
    private readonly Func<string, CancellationToken, Task<IReadOnlyList<SearchTv>>>? seriesSearch;
    public TMDbMovie? Result { get; private set; }
    public SearchTv? SeriesResult { get; private set; }
    public string SelectedProvider => SourcePicker.SelectedItem as string ?? "TMDB";
    public string? LanguageOverride => languageChoices.SelectedCode;
    public string SelectedLanguage => LanguageOverride is { } code ? LanguagePreferences.ResolveContent(code) : defaultLanguage;
    public ScrapeWindow() : this("", "") { }
    public ScrapeWindow(string title, string imdb, string year = "", string language = "de-DE", ScraperSettings? settings = null,
        string? languageOverride = null, TMDbScraperManager? scraper = null,
        IEnumerable<string>? recentLanguages = null, Action<string>? rememberLanguage = null, int? tmdbId = null)
    {
        InitializeComponent();
        this.scraper = scraper ?? new(settings: settings);
        defaultLanguage = LanguagePreferences.ResolveContent(language);
        languageChoices = new(LanguagePicker, LanguageFilter, defaultLanguage, languageOverride, recentLanguages, rememberLanguage, InvalidateSearch);
        var parsed = MovieNameParser.ParseSearchTitle(title, extractYear: string.IsNullOrWhiteSpace(year));
        SearchText.Text = string.IsNullOrWhiteSpace(imdb) ? parsed.Title : imdb;
        YearText.Text = string.IsNullOrWhiteSpace(year) ? parsed.Year?.ToString() : year;
        TmdbIdText.Text = tmdbId is > 0 ? tmdbId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
        ToolTip.SetTip(TmdbIdText, T("Die TMDB-ID hat Vorrang. Nur ohne Treffer wird nach dem Titel gesucht."));
        Closed += (_, _) => { lifetime.Cancel(); ClearResults(); this.scraper.Dispose(); };
    }
    internal ScrapeWindow(string title, Func<string, CancellationToken, Task<IReadOnlyList<SearchTv>>> search, ScraperSettings? settings = null,
        string language = "de-DE")
        : this(title, "", language: language, settings: settings)
    {
        seriesSearch = search;
        LanguageSettings.IsVisible = false;
        SearchText.PlaceholderText = T("Serientitel");
        YearText.Text = "";
        YearText.IsVisible = false;
        SearchForm.ColumnDefinitions[1].Width = new Avalonia.Controls.GridLength(0);
        TmdbIdText.IsVisible = false;
        SearchForm.ColumnDefinitions[2].Width = new Avalonia.Controls.GridLength(0);
        SourcePicker.ItemsSource = settings?.EnableTvdb == true ? new[] { "TMDB", "TheTVDB" } : new[] { "TMDB" };
        SourcePicker.SelectedItem = settings?.EnableTvdb == true ? settings.SeriesProvider : "TMDB";
        SourcePicker.IsVisible = true;
    }
    private async void Search(object? sender, RoutedEventArgs e) => await SearchAsync();

    private async Task SearchAsync()
    {
        if (busy || string.IsNullOrWhiteSpace(SearchText.Text) && string.IsNullOrWhiteSpace(TmdbIdText.Text)) return;
        searchParameters = (SearchText.Text, YearText.Text, TmdbIdText.Text);
        busy = true; SearchButton.IsEnabled = false; AcceptButton.IsEnabled = false; SourcePicker.IsEnabled = false; LanguagePicker.IsEnabled = false; LanguageFilter.IsEnabled = false;
        SearchText.IsEnabled = YearText.IsEnabled = TmdbIdText.IsEnabled = false;
        ClearResults();
        StatusText.Text = SelectedProvider + " · " + T("Suche läuft …");
        try
        {
            int? requestedId = null;
            if (seriesSearch is null && !string.IsNullOrWhiteSpace(TmdbIdText.Text))
            {
                if (!int.TryParse(TmdbIdText.Text.Trim(), out var parsedId) || parsedId <= 0)
                { StatusText.Text = T("Bitte eine gültige TMDB-ID eingeben oder das ID-Feld leeren."); return; }
                requestedId = parsedId;
            }
            var parsedTitle = MovieNameParser.ParseSearchTitle(SearchText.Text ?? "", extractYear: string.IsNullOrWhiteSpace(YearText.Text));
            var query = parsedTitle.Title;
            if (query.Length == 0 && requestedId is null) { StatusText.Text = T("Kein Treffer"); return; }
            var year = parsedTitle.Year;
            var validYear = true;
            if (!string.IsNullOrWhiteSpace(YearText.Text))
            {
                if (!int.TryParse(YearText.Text, out var parsed) || parsed < 1888 || parsed > DateTime.UtcNow.Year + 1)
                    validYear = false;
                else year = parsed;
            }
            IReadOnlyList<SearchMovieTvBase> results = [];
            System.Diagnostics.Trace.WriteLine($"[Search] {SelectedProvider}: query='{query}', id={requestedId?.ToString() ?? "none"}, language={SelectedLanguage}, year={year?.ToString() ?? "any"}.");
            if (SelectedProvider == "TheTVDB" && !TvdbScraper.HasProjectAccess(scraper.Providers))
            {
                StatusText.Text = T(TvdbScraper.MissingProjectAccessMessage);
                System.Diagnostics.Trace.WriteLine("[Search] TheTVDB skipped: project access missing.");
                return;
            }
            if (requestedId is { } id)
            {
                movieById = await scraper.GetMovieFullDetailsAsync(id, SelectedLanguage).WaitAsync(lifetime.Token);
                if (movieById is { } exact)
                    results = [new SearchMovie { Id = exact.Id, Title = exact.Title, OriginalTitle = exact.OriginalTitle, ReleaseDate = exact.ReleaseDate, PosterPath = exact.PosterPath }];
                else System.Diagnostics.Trace.WriteLine("[Search] TMDB ID not found; falling back to the title when available.");
            }
            if (movieById is null && query.Length > 0)
            {
                if (!validYear)
                { StatusText.Text = T("Bitte ein gültiges Erscheinungsjahr eingeben oder das Jahr leeren."); return; }
                if (seriesSearch is not null)
                    results = await seriesSearch(query, lifetime.Token).WaitAsync(lifetime.Token);
                else
                    results = query.StartsWith("tt", StringComparison.OrdinalIgnoreCase)
                        ? await scraper.FindMovieByImdbIdAsync(query, SelectedLanguage).WaitAsync(lifetime.Token)
                        : await scraper.SearchMoviesAsync(query, lifetime.Token, year, SelectedLanguage);
            }
            lifetime.Token.ThrowIfCancellationRequested();
            System.Diagnostics.Trace.WriteLine($"[Search] {SelectedProvider}: {results.Count} result(s).");
            var rows = results.Select(movie => new MovieSearchResult(movie)).ToArray();
            Results.ItemsSource = rows;
            if (rows.Length > 0) Results.SelectedIndex = 0;
            posterLoading = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            _ = LoadPostersAsync(rows, posterLoading.Token);
            StatusText.Text = T(results.Count switch
            {
                0 => "Kein Treffer",
                1 => "Ein Treffer",
                _ => $"{results.Count} Treffer"
            });
        }
        catch (OperationCanceledException) { }
        catch (HttpRequestException ex)
        {
            System.Diagnostics.Trace.WriteLine(ex);
            StatusText.Text = T(SelectedProvider == "TheTVDB" && ex.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden
                ? "TheTVDB-Zugang abgelehnt. Bitte Projekt-API-Key und gegebenenfalls Abo-PIN prüfen."
                : "Suche derzeit nicht möglich. Bitte die Verbindung prüfen und erneut versuchen.");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine(ex);
            StatusText.Text = T("Die Suche konnte nicht abgeschlossen werden. Bitte erneut versuchen.");
        }
        finally
        {
            busy = false;
            SearchButton.IsEnabled = SourcePicker.IsEnabled = LanguagePicker.IsEnabled = LanguageFilter.IsEnabled = true;
            SearchText.IsEnabled = YearText.IsEnabled = TmdbIdText.IsEnabled = true;
            AcceptButton.IsEnabled = Results.SelectedItem is MovieSearchResult;
        }
    }
    private void ClearResults()
    {
        movieById = null;
        posterLoading?.Cancel();
        posterLoading?.Dispose();
        posterLoading = null;
        var rows = Results.ItemsSource as MovieSearchResult[];
        Results.ItemsSource = null;
        if (rows is not null)
            foreach (var row in rows) row.DisposePoster();
    }
    private async Task LoadPostersAsync(MovieSearchResult[] rows, CancellationToken token)
    {
        var withPosters = rows.Where(row => !string.IsNullOrWhiteSpace(row.Movie.PosterPath)).ToArray();
        if (withPosters.Length == 0) return;
        try
        {
            if (rows.Any(row => row.Movie.PosterPath is { } path && !Uri.IsWellFormedUriString(path, UriKind.Absolute)))
                await scraper.SetConfigAsync().WaitAsync(token);
            await Parallel.ForEachAsync(withPosters, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = token }, async (row, ct) =>
            {
                try
                {
                    var bytes = Uri.IsWellFormedUriString(row.Movie.PosterPath, UriKind.Absolute)
                        ? await scraper.GetImageFromFanArtTvByteArrayAsync(row.Movie.PosterPath, ct)
                        : await scraper.GetImageFromTMDbByteArrayAsync(row.Movie.PosterPath, ImageSize.Small, ImageType.Poster, ct);
                    if (bytes is not { Length: > 0 }) return;
                    ct.ThrowIfCancellationRequested();
                    var preview = await ArtworkPreviewCache.Shared.AcquireAsync(row.Movie.PosterPath!, 88, bytes, ct, retainOriginal: false);
                    if (preview is null) return;
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (token.IsCancellationRequested) preview.Dispose();
                        else { row.CachedPreview = preview; row.Poster = preview.Image; }
                    });
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { System.Diagnostics.Trace.WriteLine(ex); }
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex); }
    }
    private void SelectionChanged(object? sender, SelectionChangedEventArgs e) => AcceptButton.IsEnabled = !busy && Results.SelectedItem is MovieSearchResult;
    private void InvalidateSearch()
    {
        if (!IsVisible || busy) return;
        ClearResults();
        AcceptButton.IsEnabled = false;
        StatusText.Text = "";
    }
    private void SourceChanged(object? sender, SelectionChangedEventArgs e) => InvalidateSearch();
    private void SearchParametersChanged(object? sender, TextChangedEventArgs e)
    {
        if (searchParameters is { } previous && previous != (SearchText.Text, YearText.Text, TmdbIdText.Text)) InvalidateSearch();
    }
    private async void Accept(object? sender, RoutedEventArgs e)
    {
        if (busy || Results.SelectedItem is not MovieSearchResult row) return;
        System.Diagnostics.Trace.WriteLine($"[Search] Accepting {SelectedProvider} id={row.Movie.Id}, language={SelectedLanguage}.");
        if (row.Movie is SearchTv show)
        {
            SeriesResult = show;
            Close();
            return;
        }
        busy = true; AcceptButton.IsEnabled = false; SearchButton.IsEnabled = false; LanguagePicker.IsEnabled = false; LanguageFilter.IsEnabled = false;
        SearchText.IsEnabled = YearText.IsEnabled = TmdbIdText.IsEnabled = false;
        StatusText.Text = T("Filmdetails werden geladen …");
        try
        {
            Result = movieById?.Id == row.Movie.Id ? movieById
                : await scraper.GetMovieFullDetailsAsync(row.Movie.Id, SelectedLanguage).WaitAsync(lifetime.Token);
            if (Result is not null) Close(); else StatusText.Text = T("Für diesen Film wurden keine Details gefunden.");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { StatusText.Text = T(ex.Message); }
        finally
        {
            busy = false;
            SearchButton.IsEnabled = LanguagePicker.IsEnabled = LanguageFilter.IsEnabled = true;
            SearchText.IsEnabled = YearText.IsEnabled = TmdbIdText.IsEnabled = true;
            AcceptButton.IsEnabled = true;
        }
    }
    private void Cancel(object? sender, RoutedEventArgs e) => Close();
}

public sealed class MovieSearchResult(SearchMovieTvBase movie) : ObservableObject
{
    internal ArtworkPreviewCache.Lease? CachedPreview { get; set; }
    private Bitmap? poster;
    public SearchMovieTvBase Movie { get; } = movie;
    public string Title => Movie switch { SearchMovie film => film.Title ?? "", SearchTv show => show.Name ?? "", _ => "" };
    public string Year => (Movie switch { SearchMovie film => film.ReleaseDate, SearchTv show => show.FirstAirDate, _ => null })?.ToString("yyyy") ?? "";
    public Bitmap? Poster { get => poster; set => SetProperty(ref poster, value); }
    public void DisposePoster()
    {
        if (CachedPreview is { } preview) preview.Dispose();
        else Poster?.Dispose();
        CachedPreview = null;
        Poster = null;
    }
}
