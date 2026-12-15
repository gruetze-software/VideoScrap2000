using CommunityToolkit.Mvvm.ComponentModel;
namespace VideoScrap2000.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    public bool IsDemo { get; init; }
    public string DemoTitle => Localization.Locale.T("Demo-Modus");
    public string DemoDescription => Localization.Locale.T("Erkunde die Anwendung mit erfundenen Filmen, Serien und eigenen Bildern. Die Demo verwendet einen separaten Speicherbereich. Deine Sammlung und Einstellungen bleiben unverändert.");
    public string DemoAction => Localization.Locale.T(IsDemo ? "Zur eigenen Sammlung" : "Demo-Modus öffnen");
    public string DetectedLanguage => Localization.Locale.T("Erkannte Client-Sprache: {0}").Replace("{0}",
        System.Globalization.CultureInfo.GetCultureInfo(MovieScrap2000.LanguagePreferences.ClientCulture).NativeName + " (" + MovieScrap2000.LanguagePreferences.ClientCulture + ")");
    public IReadOnlyList<string> ContentLanguageOptions => MovieScrap2000.LanguagePreferences.ContentLanguages
        .Select(code => code == "System" ? Localization.Locale.T("Client-Sprache automatisch erkennen")
            : System.Globalization.CultureInfo.GetCultureInfo(code).NativeName + " (" + code + ")").ToArray();
    public IReadOnlyList<string> ArtworkLanguageOptions => MovieScrap2000.LanguagePreferences.ContentLanguages
        .Select(code => code == "System" ? Localization.Locale.T("Metadatensprache verwenden")
            : System.Globalization.CultureInfo.GetCultureInfo(code).NativeName + " (" + code + ")").ToArray();
    public string InterfaceLanguageInfo => Localization.Locale.T("Die Oberfläche ist auf Deutsch, Englisch, Ungarisch, Spanisch, Französisch und Polnisch verfügbar. Bei anderen Systemsprachen erscheint sie auf Englisch. Metadaten und Artworks folgen standardmäßig der Systemsprache.");
    public string MetadataLanguageInfo => Localization.Locale.T("TMDB unterstützt viele ISO-639-1-Sprachen. Übersetzungen sind je nach Titel und Feld unterschiedlich vollständig. Ohne Übersetzung können Originaltexte oder leere Felder erscheinen. Texte werden nicht automatisch übersetzt.");
    public string ArtworkLanguageInfo => Localization.Locale.T("Automatische Auswahl: gewählte Artwork-Sprache, dann Englisch, sprachneutrale und andere Bilder. Bei automatischer Bildsprache gilt die Metadatensprache. Manuelle Auswahl: Metadatensprache, Englisch, übrige Bilder. Bildtexte werden nicht übersetzt; Episodenbilder sind meist sprachneutral.");
    public string MetadataLanguagePreview => Localization.Locale.T("Aktuelle Abfragesprache: {0}").Replace("{0}",
        MovieScrap2000.LanguagePreferences.ResolveContent(MovieScrap2000.LanguagePreferences.ContentFromIndex(MetadataLanguageIndex)));
    public string ArtworkLanguagePreview => Localization.Locale.T("Bevorzugte Bildsprache: {0}").Replace("{0}",
        MovieScrap2000.LanguagePreferences.ResolveArtwork(MovieScrap2000.LanguagePreferences.ContentFromIndex(ArtworkLanguageIndex),
            MovieScrap2000.LanguagePreferences.ContentFromIndex(MetadataLanguageIndex)).Split('-')[0]);
    public System.Collections.ObjectModel.ObservableCollection<string> MovieFolders { get; } = [];
    public System.Collections.ObjectModel.ObservableCollection<string> SeriesFolders { get; } = [];
    public string LibraryPath { get => MovieFolders.FirstOrDefault() ?? ""; set { MovieFolders.Clear(); if (!string.IsNullOrWhiteSpace(value)) MovieFolders.Add(value); } }
    public string SeriesPath { get => SeriesFolders.FirstOrDefault() ?? ""; set { SeriesFolders.Clear(); if (!string.IsNullOrWhiteSpace(value)) SeriesFolders.Add(value); } }
    public string AddFolderText => Localization.Locale.T("Ordner hinzufügen …");
    public string MovieSourcesTitle => Localization.Locale.T("Filmquellen");
    public string IncludeMovieFoldersWithoutVideoText => Localization.Locale.T("Ordner ohne Videodatei ebenfalls als Filme führen");
    public string IncludeMovieFoldersWithoutVideoInfo => Localization.Locale.T("Nur direkte Unterordner der Filmquellen. Metadaten und Artworks können auch ohne Video verwaltet werden.");
    [ObservableProperty] private bool includeMovieFoldersWithoutVideo;
    public Dictionary<string, MovieScrap2000.MovieSourceMode> MovieSourceModes { get; } = new(MovieScrap2000.LibrarySources.PathComparer);
    [ObservableProperty] private string? selectedMovieFolder;
    [ObservableProperty] private int movieSourceModeIndex;
    private bool selectingMovieSource;
    public bool HasSelectedMovieFolder => SelectedMovieFolder is not null;
    public bool IsFileBasedMovieSource { get => MovieSourceModeIndex == 0; set { if (value) MovieSourceModeIndex = 0; } }
    public bool IsFolderBasedMovieSource { get => MovieSourceModeIndex == 1; set { if (value) MovieSourceModeIndex = 1; } }
    public string MovieSourceModeTitle => Localization.Locale.T("Suchbegriff und Kodi-Dateinamen für diese Filmquelle");
    public string MovieSourceExpertTitle => Localization.Locale.T("Experteneinstellungen");
    public string KodiSourceHelpText => Localization.Locale.T("Kodi-Quelleneinstellungen öffnen");
    public string FileBasedMovieSourceText => Localization.Locale.T("Videodateiname (Standard)");
    public string FolderBasedMovieSourceText => Localization.Locale.T("Ordnername und kurze Kodi-Dateinamen");
    public string MovieSourceModeInfo => Localization.Locale.T(MovieSourceModeIndex == 1
        ? "Jeder direkte Unterordner ist ein Film, auch ohne Video. Suche nach Ordnername; neue Dateien: movie.nfo, poster.jpg, fanart.jpg, clearlogo.png. In Kodi muss „Filme liegen in separaten Ordnern, die dem Filmtitel entsprechen“ eingeschaltet sein."
        : "Ein Film pro Unterordner mit Videodatei. Suche nach Videodateiname; neue Dateien: Videoname.nfo, Videoname-poster.jpg usw. In Kodi kann „Filme liegen in separaten Ordnern, die dem Filmtitel entsprechen“ ausgeschaltet bleiben.");
    public string MovieSourceModeLimits => Localization.Locale.T("Beide Modi unterstützen derzeit einen Film pro Unterordner, nicht mehrere Filme im selben Ordner. Videolose Ordner sind Katalogeinträge in VideoScrap; Kodi benötigt einen Medieneintrag, z. B. eine Videodatei oder einen .disc-Platzhalter.");
    public string MovieSourceModeMigration => Localization.Locale.T("Beim Wechsel der Benennung werden zugeordnete NFOs und Artworks erst beim nächsten Speichern übernommen. Bisherige Dateien werden als .bak gesichert. Lange Artwork-Dateinamen haben in Kodi Vorrang vor kurzen. Prüfe dieselbe Einstellung auch in Kodi; VideoScrap ändert Kodi nicht.");
    partial void OnSelectedMovieFolderChanged(string? value)
    {
        selectingMovieSource = true;
        MovieSourceModeIndex = value is not null && MovieSourceModes.TryGetValue(value, out var mode)
            ? (int)mode : IncludeMovieFoldersWithoutVideo ? 1 : 0;
        selectingMovieSource = false;
        OnPropertyChanged(nameof(HasSelectedMovieFolder));
    }
    partial void OnMovieSourceModeIndexChanged(int value)
    {
        if (!selectingMovieSource && SelectedMovieFolder is not null)
            MovieSourceModes[SelectedMovieFolder] = value == 1 ? MovieScrap2000.MovieSourceMode.Folder : MovieScrap2000.MovieSourceMode.File;
        OnPropertyChanged(nameof(IsFileBasedMovieSource));
        OnPropertyChanged(nameof(IsFolderBasedMovieSource));
        OnPropertyChanged(nameof(MovieSourceModeInfo));
    }
    public string SeriesSourcesTitle => Localization.Locale.T("Serienquellen");
    public string RemoveFolderText => Localization.Locale.T("Ausgewählte entfernen");
    public string SourcesInfo => Localization.Locale.T("Jede Quelle enthält die Unterordner deiner Filme oder Serien. Das Entfernen einer Quelle löscht keine Dateien.");
    [ObservableProperty] private int themeIndex;
    [ObservableProperty] private int languageIndex;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(MetadataLanguagePreview)), NotifyPropertyChangedFor(nameof(ArtworkLanguagePreview))] private int metadataLanguageIndex;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ArtworkLanguagePreview))] private int artworkLanguageIndex;
    [ObservableProperty] private bool useFanartBackground;
    [ObservableProperty] private int artworkOptimizationProfile;
    [ObservableProperty] private int tabPosition;
    public string TabPositionTitle => Localization.Locale.T("Reiterposition");
    public IReadOnlyList<string> TabPositions => new[] { "Oben", "Links", "Rechts" }.Select(Localization.Locale.T).ToArray();
    public string OptimizationTitle => Localization.Locale.T("Artwork-Optimierung");
    public string OptimizationAction => Localization.Locale.T("Vorhandene Artworks optimieren …");
    public string OptimizationInfo => Localization.Locale.T("Optional für Android und schwächere Geräte. Wird beim Speichern neuer Artworks angewendet. Seitenverhältnis bleibt erhalten; kleine Bilder werden nicht vergrößert. Originale bleiben im Unterordner .artwork-originals erhalten. Transparente Bilder und Logos werden nicht verändert.") + " " + Localization.Locale.T("Darstellerbilder: 500 Pixel breit bei Kompakt und Ausgewogen.");
    public IReadOnlyList<string> OptimizationProfiles => new[] { "Original (unverändert)", "Kompakt · Poster 600 × 900, Fanart 1280 × 720", "Ausgewogen · Poster 1000 × 1500, Fanart 1920 × 1080" }.Select(Localization.Locale.T).ToArray();
    [ObservableProperty] private string status = "";
    [ObservableProperty] private bool isSelectingFolder;
    public MovieScrap2000.ScraperSettings Scrapers { get; set; } = new();
    public string ScrapersTitle => Localization.Locale.T("Scraper …");
    public string DebugProtocolAction => Localization.Locale.T("Debug-Protokoll speichern …");
    public string DebugProtocolInfo => Localization.Locale.T("Enthält Zeitmessungen, Fehlermeldungen, Filmtitel und lokale Dateipfade aus der aktuellen Sitzung.");

    internal void RefreshLanguage()
    {
        var (metadata, artwork, tab, profile) = (MetadataLanguageIndex, ArtworkLanguageIndex, TabPosition, ArtworkOptimizationProfile);
        Status = Localization.Locale.T(Status);
        OnPropertyChanged(string.Empty);
        // Replacing translated item collections can clear their current selections.
        MetadataLanguageIndex = metadata;
        ArtworkLanguageIndex = artwork;
        TabPosition = tab;
        ArtworkOptimizationProfile = profile;
        OnPropertyChanged(nameof(MetadataLanguageIndex));
        OnPropertyChanged(nameof(ArtworkLanguageIndex));
        OnPropertyChanged(nameof(TabPosition));
        OnPropertyChanged(nameof(ArtworkOptimizationProfile));
    }

    partial void OnStatusChanged(string value)
    {
        var translated = Localization.Locale.T(value);
        if (translated != value) Status = translated;
    }
}
