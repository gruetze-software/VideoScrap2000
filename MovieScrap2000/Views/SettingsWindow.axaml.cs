using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using MovieScrap2000;
using VideoScrap2000.ViewModels;
namespace VideoScrap2000.Views;

public partial class SettingsWindow : Window
{
    private readonly MainViewModel? main;
    private readonly SettingsViewModel draft;
    private bool saved;
    private bool saving;
    private bool previewingLanguage;
    public bool SwitchDemoRequested { get; private set; }
    public SettingsWindow() : this(null) { }
    public SettingsWindow(MainViewModel? main)
    {
        InitializeComponent();
        Closing += (_, e) => { if (saving) e.Cancel = true; };
        this.main = main;
        draft = new() { IsDemo = main?.IsDemo ?? false, LibraryPath = main?.LibraryPath ?? "", SeriesPath = main?.SeriesPath ?? "", ThemeIndex = main?.ThemeIndex ?? 0,
            LanguageIndex = main?.LanguageIndex ?? 0, MetadataLanguageIndex = main?.MetadataLanguageIndex ?? 0, ArtworkLanguageIndex = main?.ArtworkLanguageIndex ?? 0,
            UseFanartBackground = main?.UseFanartBackground ?? false, TabPosition = main?.TabPosition ?? 0, ArtworkOptimizationProfile = main?.ArtworkOptimizationProfile ?? 0,
            IncludeMovieFoldersWithoutVideo = main?.IncludeMovieFoldersWithoutVideo ?? false };
        DataContext = draft;
        draft.Scrapers = main?.Scrapers.Copy() ?? new();
        if (main is not null)
        {
            draft.MovieFolders.Clear(); foreach (var path in main.MovieFolders) draft.MovieFolders.Add(path);
            draft.SeriesFolders.Clear(); foreach (var path in main.SeriesFolders) draft.SeriesFolders.Add(path);
            foreach (var pair in main.MovieSourceModes) draft.MovieSourceModes[pair.Key] = pair.Value;
            draft.SelectedMovieFolder = draft.MovieFolders.FirstOrDefault();
            var originalTheme = main.ThemeIndex;
            var originalLanguage = main.LanguageIndex;
            draft.PropertyChanged += async (_, e) =>
            {
                if (e.PropertyName == nameof(SettingsViewModel.ThemeIndex) && draft.ThemeIndex >= 0)
                    MainWindow.ApplyTheme(MainViewModel.ThemeFromIndex(draft.ThemeIndex));
                if (e.PropertyName == nameof(SettingsViewModel.LanguageIndex) && draft.LanguageIndex >= 0 && !previewingLanguage)
                    await PreviewLanguageAsync(main);
            };
            Closed += (_, _) =>
            {
                if (saved) return;
                if (draft.ThemeIndex != originalTheme) MainWindow.ApplyTheme(MainViewModel.ThemeFromIndex(originalTheme));
                if (draft.LanguageIndex != originalLanguage) main.ApplyInterfaceLanguage(LanguagePreferences.FromIndex(originalLanguage));
            };
        }
    }

    private async Task PreviewLanguageAsync(MainViewModel main)
    {
        var previousCursor = Cursor;
        using var waitCursor = new Cursor(StandardCursorType.Wait);
        previewingLanguage = true;
        try
        {
            Cursor = waitCursor;
            // Let the window process the cursor change before updating its resources.
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (!IsVisible || draft.LanguageIndex < 0) return;

            main.ApplyInterfaceLanguage(LanguagePreferences.FromIndex(draft.LanguageIndex));
            draft.RefreshLanguage();
        }
        finally
        {
            Cursor = previousCursor;
            previewingLanguage = false;
        }
    }

    private async Task ChooseAsync(bool series)
    {
        if (draft.IsSelectingFolder) return;
        draft.IsSelectingFolder = true;
        draft.Status = Localization.Locale.T("Ordnerauswahl wird geöffnet …");
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var options = new FolderPickerOpenOptions { Title = Localization.Locale.T(series ? "Serienordner auswählen" : "Filmordner auswählen"), AllowMultiple = true };
            if (OperatingSystem.IsWindows())
            {
                // Do not let the second picker restore a slow/offline NAS
                // location from the first picker's Windows shell history.
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrWhiteSpace(home)) options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(home);
            }
            System.Diagnostics.Trace.WriteLine($"Folder picker: requesting {(series ? "TV" : "movie")} dialog after {elapsed.ElapsedMilliseconds} ms of preparation.");
            var folders = await StorageProvider.OpenFolderPickerAsync(options);
            foreach (var folder in folders) await MacFolderAccess.RememberAsync(folder);
            System.Diagnostics.Trace.WriteLine($"Folder picker: returned after {elapsed.ElapsedMilliseconds} ms (including user selection).");
            var target = series ? draft.SeriesFolders : draft.MovieFolders;
            foreach (var path in MovieScrap2000.LibrarySources.Normalize(folders.Select(folder => folder.TryGetLocalPath()).OfType<string>()))
            {
                if (!target.Contains(path, MovieScrap2000.LibrarySources.PathComparer)) target.Add(path);
            }
            if (!series && draft.SelectedMovieFolder is null) draft.SelectedMovieFolder = draft.MovieFolders.FirstOrDefault();
            draft.Status = "";
        }
        catch (Exception ex) { draft.Status = ex.Message; }
        finally { draft.IsSelectingFolder = false; }
    }
    private async void ChooseMovies(object? sender, RoutedEventArgs e) => await ChooseAsync(false);
    private async void ChooseSeries(object? sender, RoutedEventArgs e) => await ChooseAsync(true);
    private void RemoveMovies(object? sender, RoutedEventArgs e) => RemoveSelected(MovieSources, draft.MovieFolders);
    private void RemoveSeries(object? sender, RoutedEventArgs e) => RemoveSelected(SeriesSources, draft.SeriesFolders);
    private void RemoveSelected(ListBox list, System.Collections.ObjectModel.ObservableCollection<string> paths)
    {
        var index = list.SelectedIndex;
        foreach (var path in list.SelectedItems!.OfType<string>().ToArray())
        {
            paths.Remove(path);
            if (ReferenceEquals(list, MovieSources)) draft.MovieSourceModes.Remove(path);
        }
        if (ReferenceEquals(list, MovieSources)) draft.SelectedMovieFolder = draft.MovieFolders.FirstOrDefault();
        if (paths.Count > 0) { list.SelectedIndex = Math.Clamp(index, 0, paths.Count - 1); ListSelection.FocusSelectedItem(list); }
    }
    private void SourcesKeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (e.Key != Avalonia.Input.Key.Delete || sender is not ListBox list) return;
        RemoveSelected(list, ReferenceEquals(list, MovieSources) ? draft.MovieFolders : draft.SeriesFolders);
        e.Handled = true;
    }
    private async void Save(object? sender, RoutedEventArgs e)
    {
        if (saving) return;
        saving = true;
        IsEnabled = false;
        try
        {
            var modes = new Dictionary<string, MovieSourceMode>(draft.MovieSourceModes, LibrarySources.PathComparer);
            foreach (var source in draft.MovieFolders)
                modes.TryAdd(source, draft.IncludeMovieFoldersWithoutVideo ? MovieSourceMode.Folder : MovieSourceMode.File);
            main?.ApplySettings(draft.MovieFolders, draft.SeriesFolders, draft.ThemeIndex, draft.LanguageIndex, draft.MetadataLanguageIndex, draft.ArtworkLanguageIndex, draft.UseFanartBackground, draft.ArtworkOptimizationProfile, draft.Scrapers, tabPosition: draft.TabPosition, includeMovieFoldersWithoutVideo: false, movieSourceModes: modes);
            if (main is not null && !main.IsDemo)
            {
                await main.RemoveUnconfiguredCachedMoviesAsync();
                await MacFolderAccess.ForgetUnconfiguredAsync(main.MovieFolders.Concat(main.SeriesFolders));
            }
            saved = true;
            saving = false;
            Close();
        }
        catch (Exception ex) { draft.Status = $"Einstellungen konnten nicht gespeichert werden: {ex.Message}"; }
        finally { saving = false; IsEnabled = true; }
    }
    private async void ConfigureScrapers(object? sender, RoutedEventArgs e)
    {
        var dialog = new ScraperSettingsWindow(draft.Scrapers);
        if (await dialog.ShowDialog<MovieScrap2000.ScraperSettings?>(this) is { } result) draft.Scrapers = result;
    }
    private void Cancel(object? sender, RoutedEventArgs e) => Close();
    private async void OpenKodiSourceHelp(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (!await Launcher.LaunchUriAsync(new Uri("https://kodi.wiki/view/Adding_video_sources#Set_Content")))
                draft.Status = Localization.Locale.T("Der Link konnte nicht geöffnet werden.");
        }
        catch (Exception ex) { draft.Status = ex.Message; }
    }
    private async void ExportDebugProtocol(object? sender, RoutedEventArgs e)
    {
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Localization.Locale.T("Debug-Protokoll speichern …"),
                SuggestedFileName = $"VideoScrap2000-debug-{DateTime.Now:yyyyMMdd-HHmmss}.log",
                DefaultExtension = "log",
                FileTypeChoices = [new FilePickerFileType(Localization.Locale.T("Debug-Protokoll")) { Patterns = ["*.log", "*.txt"] }]
            });
            if (file is null) return;
            await using var stream = await file.OpenWriteAsync();
            await DebugProtocol.Session.ExportAsync(stream);
            draft.Status = Localization.Locale.T("Debug-Protokoll gespeichert.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            System.Diagnostics.Trace.WriteLine($"[Diagnostics] Export failed: {ex.Message}");
            draft.Status = Localization.Locale.T("Debug-Protokoll konnte nicht gespeichert werden: {0}").Replace("{0}", ex.Message);
        }
    }
    private async void OptimizeExisting(object? sender, RoutedEventArgs e)
        => await new ArtworkOptimizationWindow("", draft.ArtworkOptimizationProfile).ShowDialog(this);
    private void SwitchDemo(object? sender, RoutedEventArgs e) { SwitchDemoRequested = true; Close(); }
}
