using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MovieScrap2000;
using VideoScrap2000.Localization;
using VideoScrap2000.Views;

namespace VideoScrap2000.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly DatabaseManager database;
    private readonly MetadataService metadata;
    private readonly MovieManager scanner;
    private readonly AppSettings settings;
    public bool IsDemo { get; }
    public string DemoLabel => Locale.T("Demo-Modus");
    private List<MovieViewModel> allMovies = [];
    private readonly Dictionary<int, HashSet<string>> removedArtwork = [];
    private CancellationTokenSource? operation;
    private int selectionVersion;
    private CancellationTokenSource? imageLoading;
    internal Task ArtworkLoadingTask { get; private set; } = Task.CompletedTask;
    internal Task<IReadOnlyList<(string Type, string Path)>> ArtworkDiscoveryTask { get; private set; } =
        Task.FromResult<IReadOnlyList<(string Type, string Path)>>([]);
    internal Task TechnicalDetailsLoadingTask { get; private set; } = Task.CompletedTask;
    private CancellationTokenSource? factsLoading;
    private TaskCompletionSource? fileChecksResume;
    internal Task FileFactsLoadingTask { get; private set; } = Task.CompletedTask;
    private const string PlaceholderPlotText = "Metadaten müssen noch durch Scraping geladen werden.";
    public string PlotPlaceholder => SelectedMovie is { } movie &&
        (movie.IsPlaceholder || movie.FullMovieNFO?.Plot == PlaceholderPlotText)
        ? Locale.T(PlaceholderPlotText) : "";
    internal void StartBackgroundFileChecks() => FileFactsLoadingTask = RefreshFileFactsAsync(reorder: false);
    [ObservableProperty] private bool isCheckingFiles;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FileCheckInfo))] private int fileCheckCompleted;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FileCheckInfo))] private int fileCheckTotal;
    public string FileCheckInfo => string.Format(Locale.T(IsBusy
        ? "Hintergrundprüfung pausiert: {0} von {1} Einträgen"
        : "Dateistatus wird im Hintergrund geprüft: {0} von {1} Einträgen"), FileCheckCompleted, FileCheckTotal);
    public LibraryCollection<MovieViewModel> Movies { get; } = [];
    public SeriesViewModel Series { get; }
    public ObservableCollection<ArtworkViewModel> Artwork { get; } = [];
    public IReadOnlyList<string> ArtworkTypes { get; } = new[] { "Alle" }.Concat(ImageTypes.AllTypes).ToArray();
    [ObservableProperty] private string artworkType = ImageTypes.Poster;
    [ObservableProperty] private ArtworkViewModel? selectedArtwork;
    partial void OnSelectedArtworkChanged(ArtworkViewModel? value)
    {
        if (value is not null) ArtworkType = value.Type;
    }
    public Action<string>? ThemeRequested { get; set; }
    public string Version => typeof(MainViewModel).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    [ObservableProperty] private string libraryPath;
    [ObservableProperty] private string seriesPath;
    [ObservableProperty] private bool isImagesLoading;
    [ObservableProperty] private int themeIndex;
    [ObservableProperty] private int languageIndex;
    [ObservableProperty] private int metadataLanguageIndex;
    [ObservableProperty] private int artworkLanguageIndex;
    public int ArtworkOptimizationProfile => Math.Clamp(settings.ArtworkOptimizationProfile, 0, 2);
    public int TabPosition => Math.Clamp(settings.TabPosition, 0, 2);
    public string MetadataLanguage => LanguagePreferences.ResolveContent(settings.MetadataLanguage);
    public string ArtworkLanguage => LanguagePreferences.ResolveArtwork(settings.ArtworkLanguage, settings.MetadataLanguage);
    public string MovieMetadataLanguage => LanguagePreferences.ResolveContent(string.IsNullOrWhiteSpace(SelectedMovie?.FullMovieNFO?.ScrapeLanguage)
        ? settings.MetadataLanguage : SelectedMovie.FullMovieNFO.ScrapeLanguage);
    public string MovieArtworkLanguage => string.IsNullOrWhiteSpace(SelectedMovie?.FullMovieNFO?.ScrapeLanguage) ? ArtworkLanguage : MovieMetadataLanguage;
    public string MovieLanguageLabel => Locale.T("Suchsprache") + ": "
        + System.Globalization.CultureInfo.GetCultureInfo(MovieMetadataLanguage.Split('-')[0]).NativeName + " (" + MovieMetadataLanguage + ")";
    public void SetMovieScrapeLanguage(string? language)
    {
        if (!CanEdit || SelectedMovie?.FullMovieNFO is not { } nfo) return;
        nfo.ScrapeLanguage = string.IsNullOrWhiteSpace(language) || language == "System" ? null
            : LanguagePreferences.ContentLanguages.Contains(language) ? language : throw new ArgumentException("Unsupported scraping language.", nameof(language));
        OnPropertyChanged(nameof(MovieMetadataLanguage));
        OnPropertyChanged(nameof(MovieArtworkLanguage));
        OnPropertyChanged(nameof(MovieLanguageLabel));
    }
    public ScraperSettings Scrapers => settings.Scrapers;
    internal IReadOnlyList<string> RecentScrapeLanguages => settings.RecentScrapeLanguages ?? [];
    internal void RememberScrapeLanguage(string language)
    {
        if (IsDemo) return;
        settings.RememberScrapeLanguage(language);
        try { settings.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { System.Diagnostics.Trace.WriteLine(ex); }
    }
    partial void OnStatusChanged(string value)
    {
        var translated = Locale.T(value);
        if (translated != value) Status = translated;
    }
    [ObservableProperty] private string query = "";
    [ObservableProperty] private int movieSortIndex;
    [ObservableProperty] private int detailTabIndex;
    partial void OnDetailTabIndexChanged(int value) => SelectFirstDetailEntry();
    internal void SelectFirstDetailEntry()
    {
        if (DetailTabIndex == 1)
        {
            SelectedActors.Clear();
            if (Actors.FirstOrDefault() is { } actor) SelectedActors.Add(actor);
        }
        else if (DetailTabIndex == 3) { SelectedArtwork = null; SelectedArtwork = Artwork.FirstOrDefault(); }
    }
    partial void OnMovieSortIndexChanged(int value) => Filter();
    [ObservableProperty] private MovieViewModel? selectedMovie;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGenerateOutline))]
    private bool isBusy;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    private bool isInitializing;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGenerateOutline))]
    private bool isDetailReady;
    [ObservableProperty] private string status = "Bereit. Wähle deinen Filmordner aus.";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProgressIndeterminate))]
    private int progress;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProgressIndeterminate))]
    private bool hasScanProgress;
    [ObservableProperty] private string scanProgressText = "";
    [ObservableProperty] private string scanFolder = "";
    public bool IsProgressIndeterminate => Progress == 0 && !HasScanProgress;
    [ObservableProperty] private string title = "";
    [ObservableProperty] private string originalTitle = "";
    [ObservableProperty] private string year = "";
    [ObservableProperty] private string genres = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGenerateOutline))]
    private string plot = "";
    [ObservableProperty] private string tagline = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ImdbLink), nameof(CanOpenImdbLink))]
    private string imdb = "";
    [ObservableProperty] private string directors = "";
    [ObservableProperty] private Bitmap? poster;
    [ObservableProperty] private Bitmap? fanartBackground;
    [ObservableProperty] private bool useFanartBackground;
    public string CountLabel => Locale.T(Movies.Count == 1 ? "1 Film" : $"{Movies.Count} Filme");
    public bool HasSelection => SelectedMovie is not null;
    public bool IsEmpty => Movies.Count == 0;
    public bool ShowEmptyState => IsEmpty && !IsInitializing;
    public string EmptyTitle => Locale.T(allMovies.Count == 0 ? "Platz für großes Kino." : "Kein passender Film.");
    public string EmptyDescription => Locale.T(allMovies.Count == 0
        ? "Wähle deinen Filmordner und lies deine Sammlung ein. Vorhandene NFOs und Bilder bleiben beim Einlesen unverändert."
        : "Ändere deinen Suchbegriff, um weitere Filme aus deiner Sammlung zu sehen.");
    public bool CanEdit => IsDetailReady && !IsBusy;
    public bool CanGenerateOutline => CanEdit && !string.IsNullOrWhiteSpace(Plot);
    public string SelectedVideoPath => SelectedMovie?.VideoFilePath ?? "";
    public string SelectedFolderPath => SelectedMovie?.FolderPath ?? "";
    public string SelectionPath => IsDemo && SelectedMovie is { } demoMovie
        ? "Demo / Movies / " + Path.GetFileName(demoMovie.FolderPath) + " / " + Path.GetFileName(demoMovie.VideoFilePath)
        : SelectedMovie?.VideoFilePath ?? "";

    public MainViewModel(DatabaseManager? database = null, AppSettings? settings = null, bool isDemo = false)
    {
        IsDemo = isDemo;
        this.database = database ?? new();
        this.settings = settings ?? AppSettings.Load();
        Series = new(this);
        SelectedActors.CollectionChanged += (_, _) =>
        {
            SelectedActor = SelectedActors.LastOrDefault();
            RemoveActorCommand.NotifyCanExecuteChanged();
        };
        languageIndex = LanguagePreferences.ToIndex(this.settings.Language);
        metadataLanguageIndex = LanguagePreferences.ContentToIndex(this.settings.MetadataLanguage);
        artworkLanguageIndex = LanguagePreferences.ContentToIndex(this.settings.ArtworkLanguage);
        useFanartBackground = this.settings.UseFanartBackground;
        appliedInterfaceLanguage = this.settings.Language;
        Locale.Apply(appliedInterfaceLanguage);
        status = Locale.T(status);
        libraryPath = this.settings.LibraryPath;
        seriesPath = this.settings.SeriesPath;
        themeIndex = this.settings.Theme switch { "Light" => 1, "Dark" => 2, _ => 0 };
        metadata = new MetadataService(this.database);
        scanner = new MovieManager(metadata) { IncludeFoldersWithoutVideo = this.settings.IncludeMovieFoldersWithoutVideo, SourceMode = this.settings.GetMovieSourceMode };
        scanner.DetailedProgress += (_, value) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!IsBusy) return;
            HasScanProgress = true;
            Progress = value.Total == 0 ? 90 : 90 * value.Completed / value.Total;
            ScanProgressText = Locale.T($"{value.Completed} von {value.Total} Ordnern geprüft · {value.Errors} Fehler");
            ScanFolder = value.Folder.Length == 0 ? "" : Locale.T($"Zuletzt geprüft: {Path.GetFileName(value.Folder)}");
        });
        scanner.LogMessage += (_, log) =>
        {
            if (log.Level is LogLevel.Error or LogLevel.Critical)
                Avalonia.Threading.Dispatcher.UIThread.Post(() => Status = log.Message);
        };
    }

    public async Task InitializeAsync() => await RunAsync(async token =>
    {
        IsInitializing = true;
        Status = "Filmsammlung wird geladen …";
        try
        {
            await Task.Run(database.InitializeDatabaseAsync, token);
            if (IsDemo) await Task.Run(() => scanner.ScanDirectoryAsync(LibraryPath, token), token);
            await ReloadAsync(token, reportProgress: true, checkFiles: false);
            SelectedMovie = Movies.FirstOrDefault();
        }
        finally { IsInitializing = false; }
        Status = allMovies.Count == 0 ? "Deine Filmsammlung beginnt mit einem Ordner." : allMovies.Count == 1 ? "1 Film geladen." : $"{allMovies.Count} Filme geladen.";
    }, reloadAfterCancellation: false);

    partial void OnQueryChanged(string value) => Filter();
    partial void OnSeriesPathChanged(string value) => Series.ResetLibrary();
    public IReadOnlyList<string> MovieFolders => LibrarySources.Normalize(settings.MovieFolders ?? [LibraryPath]);
    public bool IncludeMovieFoldersWithoutVideo => settings.IncludeMovieFoldersWithoutVideo;
    public IReadOnlyDictionary<string, MovieSourceMode> MovieSourceModes => settings.MovieSourceModes ?? [];
    public string MovieSearchTitle(MovieViewModel movie) => settings.GetMovieSourceMode(movie.FolderPath) == MovieSourceMode.Folder || string.IsNullOrEmpty(movie.VideoFilePath)
        ? MovieNameParser.SearchTitleFromFolder(movie.FolderPath) : MovieNameParser.Parse(movie.VideoFilePath).Title;
    public IReadOnlyList<string> SeriesFolders => LibrarySources.Normalize(settings.SeriesFolders ?? [SeriesPath]);
    partial void OnUseFanartBackgroundChanged(bool value) => Series.RefreshAppearance();
    internal static string ThemeFromIndex(int value) => value switch { 1 => "Light", 2 => "Dark", _ => "System" };

    partial void OnThemeIndexChanged(int value)
    {
        settings.Theme = ThemeFromIndex(value);
        ThemeRequested?.Invoke(settings.Theme);
    }

    private string appliedInterfaceLanguage;

    internal void ApplyInterfaceLanguage(string preference)
    {
        var previousLanguage = Locale.Language;
        Locale.Apply(preference);
        if (appliedInterfaceLanguage == preference && previousLanguage == Locale.Language) return;

        appliedInterfaceLanguage = preference;
        foreach (var movie in allMovies) movie.UpdateFileFacts(movie.FileFacts);
        OnPropertyChanged(nameof(CountLabel));
        OnPropertyChanged(nameof(PlotPlaceholder));
        OnPropertyChanged(nameof(FileCheckInfo));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyDescription));
        TechnicalDetails = Locale.T(TechnicalDetails);
        OnPropertyChanged(nameof(MovieLanguageLabel));
        Status = Locale.T(Status);
    }

    public void ApplySettings(string movies, string series, int theme, int language = 0, int metadataLanguage = 0, int artworkLanguage = 0, bool useFanartBackground = false, int artworkOptimizationProfile = 0)
        => ApplySettings(new[] { movies }, new[] { series }, theme, language, metadataLanguage, artworkLanguage, useFanartBackground, artworkOptimizationProfile);

    public void ApplySettings(IEnumerable<string> movies, IEnumerable<string> series, int theme, int language = 0, int metadataLanguage = 0, int artworkLanguage = 0, bool useFanartBackground = false, int artworkOptimizationProfile = 0, ScraperSettings? scrapers = null, int? tabPosition = null, bool? includeMovieFoldersWithoutVideo = null, IReadOnlyDictionary<string, MovieSourceMode>? movieSourceModes = null)
    {
        var scraperDraft = (scrapers ?? settings.Scrapers).Copy();
        scraperDraft.Normalize();
        settings.Scrapers = scraperDraft;
        if (includeMovieFoldersWithoutVideo.HasValue) settings.IncludeMovieFoldersWithoutVideo = includeMovieFoldersWithoutVideo.Value;
        scanner.IncludeFoldersWithoutVideo = settings.IncludeMovieFoldersWithoutVideo;
        OnPropertyChanged(nameof(IncludeMovieFoldersWithoutVideo));
        var previousSeries = SeriesFolders;
        if (!IsDemo)
        {
            settings.MovieFolders = LibrarySources.Normalize(movies);
            settings.SeriesFolders = LibrarySources.Normalize(series);
            settings.LibraryPath = settings.MovieFolders.FirstOrDefault() ?? "";
            settings.SeriesPath = settings.SeriesFolders.FirstOrDefault() ?? "";
            if (movieSourceModes is not null)
                settings.MovieSourceModes = movieSourceModes.Where(pair => settings.MovieFolders.Contains(pair.Key, LibrarySources.PathComparer))
                    .ToDictionary(pair => pair.Key, pair => pair.Value, LibrarySources.PathComparer);
        }
        settings.MetadataLanguage = LanguagePreferences.ContentFromIndex(metadataLanguage);
        settings.ArtworkLanguage = LanguagePreferences.ContentFromIndex(artworkLanguage);
        settings.UseFanartBackground = useFanartBackground;
        var portraitProfileChanged = settings.ArtworkOptimizationProfile != Math.Clamp(artworkOptimizationProfile, 0, 2);
        settings.ArtworkOptimizationProfile = Math.Clamp(artworkOptimizationProfile, 0, 2);
        if (portraitProfileChanged)
        {
            foreach (var actor in Actors.Concat(Series.ShowEditor?.Actors.AsEnumerable() ?? [])) actor.PortraitSourceChecked = false;
            RefreshActorPreview();
            Series.RefreshActorPreview();
        }
        if (tabPosition.HasValue) settings.TabPosition = Math.Clamp(tabPosition.Value, 0, 2);
        OnPropertyChanged(nameof(TabPosition));
        Series.RefreshTabPosition();
        var previousTheme = settings.Theme;
        var previousLanguage = settings.Language;
        settings.Theme = ThemeFromIndex(theme);
        settings.Language = LanguagePreferences.FromIndex(language);
        if (!IsDemo)
        {
            try { settings.Save(); }
            catch
            {
                settings.Theme = previousTheme;
                settings.Language = previousLanguage;
                throw;
            }
        }
        UseFanartBackground = useFanartBackground;
        LanguageIndex = language; MetadataLanguageIndex = metadataLanguage; ArtworkLanguageIndex = artworkLanguage;
        ApplyInterfaceLanguage(settings.Language);
        OnPropertyChanged(nameof(MetadataLanguage));
        OnPropertyChanged(nameof(ArtworkLanguage));
        OnPropertyChanged(nameof(MovieMetadataLanguage));
        OnPropertyChanged(nameof(MovieArtworkLanguage));
        OnPropertyChanged(nameof(MovieLanguageLabel));
        LibraryPath = settings.LibraryPath;
        SeriesPath = settings.SeriesPath;
        if (!previousSeries.SequenceEqual(SeriesFolders, LibrarySources.PathComparer)) Series.ResetLibrary();
        OnPropertyChanged(nameof(MovieFolders)); OnPropertyChanged(nameof(SeriesFolders));
        if (!IsDemo)
        {
            allMovies = allMovies.Where(movie => LibrarySources.ContainsFolder(MovieFolders, movie.FolderPath)).ToList();
            Filter(SelectedMovie?.Id);
        }
        ThemeIndex = theme;
        Status = "Einstellungen gespeichert.";
    }

    public async Task RefreshFileFactsAsync(bool reorder = true)
    {
        factsLoading?.Cancel();
        using var cts = new CancellationTokenSource();
        factsLoading = cts;
        var snapshot = allMovies;
        var moviesToCheck = snapshot.ToArray();
        FileCheckCompleted = 0;
        FileCheckTotal = moviesToCheck.Length;
        IsCheckingFiles = moviesToCheck.Length > 0;
        using var timing = new TraceTiming($"[Library] {(reorder ? "Refresh" : "Background")} file checks; entries={snapshot.Count}");
        try
        {
            await Parallel.ForEachAsync(moviesToCheck, new ParallelOptions { CancellationToken = cts.Token, MaxDegreeOfParallelism = reorder ? 4 : 2 }, async (movie, token) =>
            {
                if (!reorder) await WaitForBackgroundFileChecksAsync(token);
                using var itemTiming = new TraceTiming($"[File check] Movie {movie.Id}: {movie.FolderPath}");
                var facts = await ReadAndCacheFileFactsAsync(movie, token);
                if (token.IsCancellationRequested) return;
                var publication = Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (!cts.IsCancellationRequested && ReferenceEquals(factsLoading, cts) && ReferenceEquals(snapshot, allMovies))
                    {
                        movie.UpdateFileFacts(facts);
                        FileCheckCompleted++;
                    }
                }, DispatcherPriority.Normal, token).GetTask();
                // The dispatcher may discard a queued update during shutdown.
                await publication.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                if (publication.IsCanceled) cts.Cancel();
                if (publication.IsFaulted) await publication;
            });
            // Reconcile capture-date ordering once after the batch, never per background update.
            if ((reorder || MovieSortIndex == 0) && !cts.IsCancellationRequested && ReferenceEquals(snapshot, allMovies)) Filter();
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            System.Diagnostics.Trace.WriteLine("[Library] File checks cancelled.");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"[Library] File checks failed: {ex}");
            Status = $"Dateistatus konnte nicht geladen werden: {ex.Message}";
        }
        finally
        {
            if (ReferenceEquals(factsLoading, cts))
            {
                factsLoading = null;
                IsCheckingFiles = false;
            }
        }
    }
    private Task<MovieFileFacts> ReadAndCacheFileFactsAsync(MovieViewModel movie, CancellationToken token) => Task.Run(async () =>
    {
        var facts = MovieFileFacts.Read(movie.FolderPath, movie.VideoFilePath);
        if (facts.IsAvailable && facts.NfoCreatedAtUtc != movie.CachedMetadataCapturedAtUtc)
            await metadata.CacheMovieFileFactsAsync(movie.Id, movie.FolderPath, facts, token);
        return facts;
    }, token);

    internal async Task RemoveUnconfiguredCachedMoviesAsync()
    {
        if (IsDemo) return;
        var sources = MovieFolders.ToArray();
        await Task.Run(async () =>
        {
            var cached = await metadata.LoadMoviesAsync();
            foreach (var movie in cached)
                if (!LibrarySources.ContainsFolder(sources, movie.FolderPath))
                {
                    await metadata.RemoveCachedMovieAsync(movie.Id, CancellationToken.None);
                    ArtworkPreviewCache.Shared.InvalidateFolder(movie.FolderPath);
                }
        });
    }
    internal async Task WaitForBackgroundFileChecksAsync(CancellationToken token)
    {
        while (Volatile.Read(ref fileChecksResume) is { } resume)
            await resume.Task.WaitAsync(token).ConfigureAwait(false);
    }
    partial void OnIsBusyChanged(bool value)
    {
        if (value) Volatile.Write(ref fileChecksResume, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        else Interlocked.Exchange(ref fileChecksResume, null)?.TrySetResult();
        if (IsCheckingFiles) System.Diagnostics.Trace.WriteLine(value
            ? "[Library] Background file checks paused for active operation; in-flight checks may finish."
            : "[Library] Background file checks resumed.");
        OnPropertyChanged(nameof(FileCheckInfo));
        OnPropertyChanged(nameof(CanEdit));
        ScanCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
        RefreshMediaInfoCommand.NotifyCanExecuteChanged();
        RemoveActorCommand.NotifyCanExecuteChanged();
    }
    partial void OnIsDetailReadyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanEdit));
        SaveCommand.NotifyCanExecuteChanged();
        RefreshMediaInfoCommand.NotifyCanExecuteChanged();
        RemoveActorCommand.NotifyCanExecuteChanged();
    }
    private bool updatingMovieList;

    partial void OnSelectedMovieChanged(MovieViewModel? value)
    {
        if (!updatingMovieList) UpdateSelectedMovie(value);
    }

    private void UpdateSelectedMovie(MovieViewModel? value)
    {
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectedVideoPath));
        OnPropertyChanged(nameof(SelectedFolderPath));
        OnPropertyChanged(nameof(SelectionPath));
        ArtworkLoadingTask = LoadDetailsAsync(value);
    }

    private void Filter(int? selectedId = null)
    {
        var selected = SelectedMovie;
        var query = Query.Trim();
        var genres = query.Contains(';') ? Split(query) : null;
        var grouped = allMovies.Where(movie => actorMovieIds is null || actorMovieIds.Contains(movie.Id))
            .Where(MatchesQuery)
            .OrderByDescending(movie => movie.MissingMetadata);

        bool MatchesQuery(MovieViewModel movie)
        {
            if (genres is null)
                return query.Length == 0 ||
                    $"{movie.Title} {movie.Year} {movie.GenresString}".Contains(query, StringComparison.OrdinalIgnoreCase);
            if (genres.Count == 0 || movie.Title.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
            var movieGenres = movie.GenresString.Split([", ", "; "], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            return genres.All(genre => movieGenres.Contains(genre, StringComparer.OrdinalIgnoreCase));
        }

        var sorted = MovieSortIndex switch
        {
            1 => grouped.ThenBy(m => m.Title, StringComparer.CurrentCultureIgnoreCase),
            2 => grouped.ThenByDescending(m => int.TryParse(m.Year, out var year) ? year : int.MinValue),
            _ => grouped.ThenByDescending(m => m.MetadataCapturedAtUtc)
        };
        var desired = sorted.ThenBy(m => m.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        var desiredSet = desired.ToHashSet();
        updatingMovieList = true;
        try
        {
            // Clearing a filter can restore hundreds of rows. Notify the virtualized
            // list once instead of forcing layout and selection changes per insert.
            if (Math.Abs(Movies.Count - desired.Count) > 16) Movies.ReplaceAll(desired);
            for (var i = Movies.Count - 1; i >= 0; i--)
                if (!desiredSet.Contains(Movies[i])) Movies.RemoveAt(i);
            for (var i = 0; i < desired.Count; i++)
            {
                if (i < Movies.Count && ReferenceEquals(Movies[i], desired[i])) continue;
                var current = Movies.IndexOf(desired[i]);
                if (current < 0) Movies.Insert(i, desired[i]);
                else Movies.Move(current, i);
            }
            SelectedMovie = selectedId.HasValue ? desired.FirstOrDefault(m => m.Id == selectedId) ?? desired.FirstOrDefault()
                : selected is not null && desiredSet.Contains(selected) ? selected : desired.FirstOrDefault();
        }
        finally { updatingMovieList = false; }
        if (!ReferenceEquals(selected, SelectedMovie)) UpdateSelectedMovie(SelectedMovie);
        OnPropertyChanged(nameof(CountLabel));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyDescription));
    }

    /// <summary>
    /// Reloads the movie list. Must be called from the UI thread because the final
    /// <see cref="Filter"/> updates the bound <see cref="Movies"/> collection; only the
    /// file-fact publication is marshalled to the dispatcher.
    /// </summary>
    public async Task ReloadAsync(CancellationToken cancellationToken = default, bool reportProgress = false, bool checkFiles = true)
    {
        System.Diagnostics.Trace.WriteLine("[Library] Loading cached movies: started.");
        var id = SelectedMovie?.Id;
        factsLoading?.Cancel();
        var loadedMovies = await Task.Run(() => metadata.LoadMoviesAsync(), cancellationToken);
        await RefreshActorFilterAsync(cancellationToken);
        if (settings.MovieFolders is not null || MovieFolders.Count > 0)
            loadedMovies = loadedMovies.Where(movie => LibrarySources.ContainsFolder(MovieFolders, movie.FolderPath)).ToList();
        cancellationToken.ThrowIfCancellationRequested();
        if (checkFiles)
        {
            // Keep the current list visible until all sort keys and the new/NFO status are known.
            var prepared = 0;
            var progressLock = new object();
            var progressStart = Progress;
            if (reportProgress)
            {
                HasScanProgress = true;
                ScanProgressText = Locale.T($"{0} von {loadedMovies.Count} Einträgen vorbereitet");
                ScanFolder = "";
            }
            // Read file facts in parallel, but publish them on the caller's (UI) thread:
            // PropertyChanged from worker threads can break Avalonia bindings.
            var factsByIndex = new MovieFileFacts[loadedMovies.Count];
            await Parallel.ForAsync(0, loadedMovies.Count, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken }, async (index, token) =>
            {
                var movie = loadedMovies[index];
                // Parallel.ForAsync already runs this body on worker threads; an extra Task.Run
                // would only add a redundant thread hop for the blocking file read.
                factsByIndex[index] = MovieFileFacts.Read(movie.FolderPath, movie.VideoFilePath);
                if (factsByIndex[index].IsAvailable && factsByIndex[index].NfoCreatedAtUtc != movie.CachedMetadataCapturedAtUtc)
                    await metadata.CacheMovieFileFactsAsync(movie.Id, movie.FolderPath, factsByIndex[index], token);
                if (reportProgress)
                {
                    lock (progressLock)
                    {
                        var done = ++prepared;
                        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                        {
                            if (!IsBusy) return;
                            Progress = progressStart + (100 - progressStart) * done / Math.Max(1, loadedMovies.Count);
                            ScanProgressText = Locale.T($"{done} von {loadedMovies.Count} Einträgen vorbereitet");
                        });
                    }
                }
            });
            cancellationToken.ThrowIfCancellationRequested();
            void PublishFileFacts()
            {
                for (var index = 0; index < loadedMovies.Count; index++) loadedMovies[index].UpdateFileFacts(factsByIndex[index]);
            }
            // Only the fact publication is marshalled. ReloadAsync itself must still run on the
            // UI thread because Filter updates Movies; all current callers do.
            if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess()) PublishFileFacts();
            else await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(PublishFileFacts);
        }
        allMovies = loadedMovies;
        foreach (var group in loadedMovies.GroupBy(m => (m.Title.ToUpperInvariant(), m.Year)).Where(g => g.Count() > 1))
        {
            foreach (var movie in group)
            {
                var folder = Path.TrimEndingDirectorySeparator(movie.FolderPath);
                movie.VersionLabel = Path.GetFileName(folder);
                if (group.Count(other => LibrarySources.PathComparer.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(other.FolderPath)), movie.VersionLabel)) > 1)
                    movie.VersionLabel = Path.GetFileName(Path.GetDirectoryName(folder)) + " / " + Path.GetFileName(folder);
            }
            foreach (var duplicates in group.GroupBy(movie => movie.VersionLabel, LibrarySources.PathComparer).Where(items => items.Count() > 1))
                foreach (var movie in duplicates) movie.VersionLabel = movie.FolderPath;
        }
        Filter(id);
        System.Diagnostics.Trace.WriteLine($"[Library] Loading cached movies: completed; entries={allMovies.Count}.");
    }

    private async Task LoadDetailsAsync(MovieViewModel? movie)
    {
        imageLoading?.Cancel();
        var cts = new CancellationTokenSource();
        imageLoading = cts;
        var token = cts.Token;
        var version = ++selectionVersion;
        IsImagesLoading = movie is not null;
        IsDetailReady = false;
        SelectedArtwork = null;
        Poster = null;
        MediaInfo = null;
        FanartBackground = null;
        foreach (var image in Artwork) image.Dispose();
        Artwork.Clear();
        if (movie is null) { imageLoading = null; cts.Dispose(); return; }
        using var selectionTiming = new TraceTiming($"[Selection] Movie {movie.Id}");
        try
        {
            ShowMovieMetadata(movie, new Movie
            {
                Runtime = int.TryParse(movie.Runtime, out var minutes) ? minutes : 0,
                RatingString = movie.Rating > 0 ? movie.Rating.ToString(CultureInfo.InvariantCulture) : null
            });
            TechnicalDetails = "";
            using (new TraceTiming("[Selection] Cached metadata"))
                await Task.Run(() => movie.LoadFullDetailsAsync(metadata, token), token);
            token.ThrowIfCancellationRequested();
            if (version != selectionVersion) return;
            var nfo = movie.FullMovieNFO ?? new Movie { Title = movie.Title, Year = movie.Year, Plot = movie.Plot };
            movie.FullMovieNFO = nfo;
            ShowMovieMetadata(movie, nfo);

            using (new TraceTiming("[Selection] Resolve video path"))
                await ReconcileVideoPathAsync(movie, token);
            token.ThrowIfCancellationRequested();
            using (new TraceTiming("[Selection] Check movie folder"))
            {
                var facts = await ReadAndCacheFileFactsAsync(movie, token);
                if (version != selectionVersion) return;
                movie.UpdateFileFacts(facts);
            }
            if (version != selectionVersion) return;
            var artworkDiscovery = ArtworkPreviewCache.Shared.FindArtworkAsync(movie.FolderPath, movie.VideoFilePath, token);
            ArtworkDiscoveryTask = artworkDiscovery;
            var technicalDetailsTask = LoadTechnicalDetailsAsync(movie, nfo, version, token);
            TechnicalDetailsLoadingTask = technicalDetailsTask;
            IsDetailReady = true;
            IReadOnlyList<(string Type, string Path)> paths;
            using (new TraceTiming("[Selection] Discover artwork")) paths = await artworkDiscovery;
            if (version != selectionVersion) return;
            foreach (var item in paths)
            {
                if (removedArtwork.TryGetValue(movie.Id, out var removed) && removed.Contains(item.Type)) continue;
                try
                {
                    token.ThrowIfCancellationRequested();
                    using var previewTiming = new TraceTiming($"[Selection] Preview {item.Type}");
                    var preview = await ArtworkPreviewCache.Shared.AcquireAsync(item.Path, ArtworkPreviewWidth(item.Type), token: token);
                    if (preview is null) continue;
                    if (token.IsCancellationRequested || version != selectionVersion) { preview.Dispose(); return; }
                    var bitmap = preview.Image;
                    Artwork.Add(new(item.Type, item.Path, bitmap) { CachedPreview = preview });
                    if (DetailTabIndex == 3 && SelectedArtwork is null) SelectedArtwork = Artwork[0];
                    if (item.Type == ImageTypes.Poster) Poster = bitmap;
                    if (item.Type == ImageTypes.Fanart) FanartBackground = bitmap;
                }
                catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
                {
                    if (token.IsCancellationRequested || version != selectionVersion) return;
                    Status = $"Bild nicht lesbar: {Path.GetFileName(item.Path)}";
                }
            }
            IsImagesLoading = false;
            await technicalDetailsTask;
            if (version != selectionVersion) return;
            IsDetailReady = true;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (version == selectionVersion) Status = $"Film konnte nicht geladen werden: {ex.Message}"; }
        finally
        {
            if (version == selectionVersion) { IsImagesLoading = false; imageLoading = null; }
            cts.Dispose();
        }
    }

    private void ShowMovieMetadata(MovieViewModel movie, Movie nfo)
    {
        OnPropertyChanged(nameof(MovieMetadataLanguage));
        OnPropertyChanged(nameof(MovieArtworkLanguage));
        OnPropertyChanged(nameof(MovieLanguageLabel));
        Title = nfo.Title ?? movie.Title;
        OriginalTitle = nfo.OriginalTitle ?? "";
        Year = nfo.Year ?? movie.Year;
        Genres = nfo.DisplayGenres ?? movie.GenresString.Replace(", ", "; ");
        var plot = nfo.Plot ?? movie.Plot;
        Plot = plot == PlaceholderPlotText ? "" : plot;
        OnPropertyChanged(nameof(PlotPlaceholder));
        Tagline = nfo.Tagline ?? "";
        Imdb = nfo.Id ?? nfo.ImdbIdFromUnique ?? "";
        Directors = nfo.DisplayDirectors ?? "";
        LoadExtendedMetadata(nfo);
    }

    internal static IEnumerable<(string Type, string Path)> FindArtwork(MovieViewModel movie, string? requestedType = null)
        => FindArtwork(movie.FolderPath, movie.VideoFilePath, requestedType);

    internal static IEnumerable<(string Type, string Path)> FindArtwork(string folder, string video, string? requestedType = null)
    {
        if (!Directory.Exists(folder)) yield break;
        var basename = Path.GetFileNameWithoutExtension(video);
        var files = Directory.EnumerateFiles(folder).GroupBy(p => Path.GetFileName(p)!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var type in ImageTypes.AllTypes)
        {
            if (requestedType is not null && type != requestedType) continue;
            var stems = ArtworkFiles.MovieStems(video, type);
            var path = stems.SelectMany(stem => new[] { ".jpg", ".png", ".jpeg", ".webp" }.Select(ext => stem + ext)).Select(name => files.GetValueOrDefault(name)).FirstOrDefault(path => path is not null);
            if (path is null && string.IsNullOrEmpty(video))
            {
                var legacy = files.Values.Where(file => ArtworkFiles.MovieStems("", type).Any(stem => Path.GetFileNameWithoutExtension(file).EndsWith("-" + stem, StringComparison.OrdinalIgnoreCase)) &&
                    Path.GetExtension(file).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".webp").Take(2).ToArray();
                if (legacy.Length == 1) path = legacy[0];
            }
            if (path is not null) yield return (type, path);
        }
    }

    private bool CanScan() => !IsBusy;
    public async Task RescanMovieAsync(MovieViewModel movie)
    {
        if (IsBusy || IsDemo || !allMovies.Contains(movie)) return;
        await RunAsync(async token =>
        {
            Status = $"{Locale.T("Neu einlesen")}: {movie.Title}";
            System.Diagnostics.Trace.WriteLine($"[Scan] Movie: started; id={movie.Id}.");
            await Task.Run(() => scanner.ScanMovieFolderAsync(movie.FolderPath, token), token);
            if (scanner.ScanErrors > 0)
            {
                System.Diagnostics.Trace.WriteLine($"[Scan] Movie: completed; entries=0, errors={scanner.ScanErrors}.");
                Status = $"Scan beendet: {0} Filme, {scanner.ScanErrors} Fehler. Prüfe die betroffenen Ordner.";
                return;
            }
            var refreshed = (await metadata.LoadMoviesAsync([movie.Id])).SingleOrDefault();
            if (refreshed is null) return;
            var facts = await ReadAndCacheFileFactsAsync(refreshed, token);
            token.ThrowIfCancellationRequested();
            refreshed.UpdateFileFacts(facts);
            refreshed.VersionLabel = movie.VersionLabel;
            allMovies[allMovies.IndexOf(movie)] = refreshed;
            removedArtwork.Remove(movie.Id);
            ArtworkPreviewCache.Shared.RefreshFileState();
            await RefreshActorFilterAsync(token);
            Filter(SelectedMovie?.Id);
            Status = "1 Film geladen.";
            System.Diagnostics.Trace.WriteLine("[Scan] Movie: completed; entries=1.");
        }, reloadAfterCancellation: false);
    }

    public async Task RemoveUnavailableMovieAsync(MovieViewModel movie)
    {
        if (IsBusy || !movie.IsFolderUnavailable || !allMovies.Contains(movie)) return;
        await RunAsync(async token =>
        {
            Status = "Eintrag wird entfernt …";
            await metadata.RemoveCachedMovieAsync(movie.Id, token);
            var selectedId = SelectedMovie?.Id;
            var index = Movies.IndexOf(movie);
            if (ReferenceEquals(SelectedMovie, movie) && index >= 0 && Movies.Count > 1)
                selectedId = Movies[index + 1 < Movies.Count ? index + 1 : index - 1].Id;
            allMovies = allMovies.Where(item => item.Id != movie.Id).ToList();
            Filter(selectedId);
            Status = "Eintrag aus der Filmliste entfernt.";
        }, reloadAfterCancellation: false);
    }

    [RelayCommand(CanExecute = nameof(CanScan))]
    private async Task ScanAsync() => await RunAsync(async token =>
    {
        if (MovieFolders.Count == 0) throw new DirectoryNotFoundException("Bitte wähle einen erreichbaren Filmordner aus.");
        settings.LibraryPath = LibraryPath;
        if (!IsDemo) settings.Save();
        Status = "Filmsammlung wird eingelesen …";
        System.Diagnostics.Trace.WriteLine($"[Scan] Movies: started; sources={MovieFolders.Count}.");
        await Task.Run(() => scanner.ScanDirectoriesAsync(MovieFolders, token), token);
        Status = "Filmsammlung wird geladen …";
        ArtworkPreviewCache.Shared.RefreshFileState();
        await ReloadAsync(token, reportProgress: true);
        System.Diagnostics.Trace.WriteLine($"[Scan] Movies: completed; entries={allMovies.Count}, errors={scanner.ScanErrors}.");
        Status = scanner.ScanErrors == 0 ? $"Scan abgeschlossen. {allMovies.Count} Filme in deiner Sammlung."
            : $"Scan beendet: {allMovies.Count} Filme, {scanner.ScanErrors} Fehler. Prüfe die betroffenen Ordner.";
    });

    private bool CanSave() => CanEdit;
    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync() => await RunAsync(async token =>
    {
        Status = Artwork.Any(image => image.PendingData is not null)
            ? "Metadaten und Artwork werden gespeichert …"
            : "Metadaten werden gespeichert …";
        var movie = SelectedMovie!;
        var nfo = movie.FullMovieNFO!;
        var namingMode = settings.GetMovieSourceModeOverride(movie.FolderPath);
        System.Diagnostics.Trace.WriteLine($"[Save] Movie {movie.Id}; actors={Actors.Count}, changed portraits={Actors.Count(actor => actor.HasPendingPortrait)}, profile={ArtworkOptimizationProfile}.");
        using (new TraceTiming("[Save] Check movie folder"))
        {
            if (!await Task.Run(() => Directory.Exists(movie.FolderPath), token))
            {
                movie.UpdateFileFacts(new(null, false, false));
                Status = "Der Filmordner ist nicht erreichbar. Es wurden keine Dateien gespeichert.";
                return;
            }
        }
        try
        {
            using var timing = new TraceTiming("[Save] Wait for media analysis");
            await TechnicalDetailsLoadingTask.WaitAsync(token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        using (new TraceTiming("[Save] Resolve video path")) await ReconcileVideoPathAsync(movie, token);
        if (!TechnicalMediaReader.HasVideoDetails(nfo.FileInfo))
        {
            using var timing = new TraceTiming("[Save] Read missing media details");
            var info = await TechnicalMediaReader.ReadAsync(movie.VideoFilePath, token);
            if (info is not null) nfo.FileInfo = info;
        }
        ApplyExtendedMetadata(nfo);
        nfo.Title = Title; nfo.OriginalTitle = OriginalTitle; nfo.Year = Year;
        nfo.Plot = Plot; nfo.Tagline = Tagline; nfo.Id = Imdb;
        nfo.Genres = Split(Genres).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        nfo.Directors = Split(Directors);
        var removals = removedArtwork.GetValueOrDefault(movie.Id)?.ToArray() ?? [];
        nfo.FanArtPics.RemoveAll(image => removals.Contains(image.ImageType));
        var artworkChanged = removals.Length > 0 || Artwork.Any(image => image.PendingData is not null);
        var pendingArtworkTypes = Artwork.Where(image => image.PendingData is not null).Select(image => image.Type).ToHashSet();
        try
        {
            if (!removals.Contains(ImageTypes.ClearLogo) && namingMode is null)
            {
                using var timing = new TraceTiming("[Save] Ensure Kodi clearlogo");
                await Task.Run(() => ArtworkFiles.EnsureKodiMovieArtworkAsync(movie.FolderPath, movie.VideoFilePath, token), token);
            }
            using (new TraceTiming("[Save] Cast portraits"))
                await Task.Run(() => ArtworkOptimizer.OptimizeActorPortraitsAsync(movie.FolderPath, nfo.Actors, (ArtworkProfile)ArtworkOptimizationProfile, token), token);
            using (new TraceTiming("[Save] NFO, artwork and database"))
                await Task.Run(() => metadata.SaveMovieAsync(nfo, movie.FolderPath, movie.VideoFilePath, false, token,
                saveImage: (folder, stem, image, ct) => pendingArtworkTypes.Contains(image.Type)
                    ? ArtworkOptimizer.SaveMovieImageAsync(folder, stem, image, (ArtworkProfile)ArtworkOptimizationProfile, ct)
                    : Task.CompletedTask, namingMode: namingMode), token);
            if (namingMode is { } mode)
            {
                using var timing = new TraceTiming("[Save] Kodi file naming");
                await Task.Run(() => ArtworkFiles.MigrateMovieNamesAsync(movie.FolderPath, movie.VideoFilePath, mode,
                    pendingArtworkTypes, removals.ToHashSet(), token), token);
            }
            if (removals.Length > 0)
            {
                using var timing = new TraceTiming("[Save] Remove artwork");
                await Task.Run(() => ArtworkFiles.RemoveNamed(movie.FolderPath, removals.SelectMany(type => ArtworkFiles.MovieStems(movie.VideoFilePath, type)), token), token);
                await metadata.RemoveArtworkCacheAsync(movie.Id, removals, token);
                removedArtwork.Remove(movie.Id);
            }
        }
        finally { if (artworkChanged) ArtworkPreviewCache.Shared.InvalidateFolder(movie.FolderPath); }
        using (new TraceTiming("[Save] Reload saved movie")) await RefreshSavedMovieAsync(movie.Id);
        Status = "Metadaten gespeichert. Die vorherige NFO wurde als .bak gesichert.";
    });

    private async Task RefreshSavedMovieAsync(int id)
    {
        await RefreshActorFilterAsync(CancellationToken.None);
        var updated = await Task.Run(async () =>
        {
            var movie = (await metadata.LoadMoviesAsync([id])).Single();
            movie.UpdateFileFacts(await ReadAndCacheFileFactsAsync(movie, CancellationToken.None));
            return movie;
        });

        var index = allMovies.FindIndex(movie => movie.Id == id);
        if (index < 0) return;
        allMovies[index] = updated;
        Filter(id);
    }

    [RelayCommand] private void Cancel() => operation?.Cancel();
    private static List<string> Split(string value) => value.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
    public void StageArtwork(ImageCacheItem image)
    {
        if (SelectedMovie?.FullMovieNFO is not { } nfo) return;
        removedArtwork.GetValueOrDefault(SelectedMovie.Id)?.Remove(image.Type);
        imageLoading?.Cancel(); imageLoading = null; selectionVersion++;
        IsImagesLoading = false;
        using var stream = new MemoryStream(image.Data);
        var bitmap = Bitmap.DecodeToWidth(stream, ArtworkPreviewWidth(image.Type));
        nfo.FanArtPics.RemoveAll(p => p.ImageType == image.Type);
        nfo.FanArtPics.Add(new() { ImageType = image.Type, ImageData = image.Data });
        var previous = Artwork.FirstOrDefault(p => p.Type == image.Type);
        var staged = new ArtworkViewModel(image.Type, Locale.T("Neue Auswahl · noch nicht gespeichert"), bitmap, image.Data);
        if (previous is not null)
        {
            Artwork[Artwork.IndexOf(previous)] = staged;
        }
        else
        {
            var order = ArtworkTypeOrder(image.Type);
            var position = Artwork.TakeWhile(item => ArtworkTypeOrder(item.Type) < order).Count();
            Artwork.Insert(position, staged);
        }
        SelectedArtwork = staged;
        if (image.Type == ImageTypes.Poster) Poster = bitmap;
        if (image.Type == ImageTypes.Fanart) FanartBackground = bitmap;
        previous?.Dispose();
        Status = "Artwork übernommen. Mit Änderungen speichern wird das Bild in den Filmordner geschrieben.";
    }
    public void RemoveArtwork(ArtworkViewModel image)
    {
        if (!CanEdit || SelectedMovie is not { } movie || !Artwork.Contains(image)) return;
        imageLoading?.Cancel(); imageLoading = null; selectionVersion++;
        IsImagesLoading = false;
        if (!removedArtwork.TryGetValue(movie.Id, out var removed)) removedArtwork[movie.Id] = removed = [];
        removed.Add(image.Type);
        movie.FullMovieNFO?.FanArtPics.RemoveAll(item => item.ImageType == image.Type);
        var index = Artwork.IndexOf(image);
        Artwork.Remove(image);
        if (image.Type == ImageTypes.Poster) Poster = null;
        if (image.Type == ImageTypes.Fanart) FanartBackground = null;
        SelectedArtwork = Artwork.Count > 0 ? Artwork[Math.Min(index, Artwork.Count - 1)] : null;
        image.Dispose();
        Status = "Artwork zum Entfernen vorgemerkt. Mit Änderungen speichern wird es entfernt und als .bak gesichert.";
    }

    private static int ArtworkTypeOrder(string type)
    {
        var index = ImageTypes.AllTypes.IndexOf(type);
        return index >= 0 ? index : int.MaxValue;
    }
    private static int ArtworkPreviewWidth(string type) => type switch
    {
        ImageTypes.Poster => 340,
        ImageTypes.Fanart => 960,
        _ => 480
    };

    public async Task RunAsync(Func<CancellationToken, Task> action, bool reloadAfterCancellation = true,
        [System.Runtime.CompilerServices.CallerMemberName] string operationName = "")
    {
        if (IsBusy) return;
        using var cts = new CancellationTokenSource(); operation = cts;
        Progress = 0;
        HasScanProgress = false; ScanProgressText = ""; ScanFolder = "";
        IsBusy = true;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        System.Diagnostics.Trace.WriteLine($"[Operation] {operationName}: started.");
        try
        {
            await action(cts.Token);
            System.Diagnostics.Trace.WriteLine($"[Operation] {operationName}: completed in {timer.ElapsedMilliseconds} ms.");
        }
        catch (OperationCanceledException)
        {
            System.Diagnostics.Trace.WriteLine($"[Operation] {operationName}: cancelled.");
            if (reloadAfterCancellation) await ReloadAsync();
            Status = "Vorgang abgebrochen.";
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"[Operation] {operationName}: failed ({ex.GetType().Name}): {ex.Message}");
            Status = Utils.GetExcMsg(ex);
        }
        finally { operation = null; IsBusy = false; Progress = 0; HasScanProgress = false; ScanProgressText = ""; ScanFolder = ""; }
    }
    public void Dispose()
    {
        Series.CancelPreviews();
        operation?.Cancel();
        imageLoading?.Cancel(); selectionVersion++;
        factsLoading?.Cancel();
        actorLoading?.Cancel(); actorVersion++;
        actorPhotoLease?.Dispose(); actorPhotoLease = null; ActorPhoto = null;
        FanartBackground = null;
        foreach (var image in Artwork) image.Dispose();
        metadata.Dispose();
    }
}

public sealed record ArtworkViewModel(string Type, string Path, Bitmap Image, byte[]? PendingData = null) : IDisposable
{
    public string Resolution
    {
        get
        {
            if (CachedPreview is not null) return CachedPreview.Resolution;
            if (PendingData is null) return "";
            var size = ArtworkDecoder.SourceSize(PendingData);
            return size.Width > 0 ? $"{size.Width} × {size.Height}" : "";
        }
    }
    internal ArtworkPreviewCache.Lease? CachedPreview { get; init; }
    public async Task<string> GetOpenPathAsync()
    {
        if (PendingData is null) return Path;
        var extension = PendingData.Length > 2 && PendingData[0] == 255 && PendingData[1] == 216 ? ".jpg"
            : PendingData.Length > 8 && PendingData[0] == 137 ? ".png" : ".webp";
        Directory.CreateDirectory(Utils.GetTempPath());
        var path = System.IO.Path.Combine(Utils.GetTempPath(), "preview-" + Guid.NewGuid().ToString("N") + extension);
        await File.WriteAllBytesAsync(path, PendingData);
        return path;
    }
    public void Dispose()
    {
        if (CachedPreview is { } preview) preview.Dispose();
        else Image.Dispose();
    }
}
