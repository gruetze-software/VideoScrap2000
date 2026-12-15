using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Input;
using Microsoft.Data.Sqlite;
using MovieScrap2000;
using VideoScrap2000.ViewModels;
using VideoScrap2000.Views;
using VideoScrap2000.Localization;
using Xunit;

namespace VideoScrap2000.Tests;

public sealed class LocalRescanTests : IDisposable
{
    private readonly string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "VideoScrap2000-rescan", Guid.NewGuid().ToString("N"))).FullName;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [AvaloniaFact]
    public async Task MovieRescanFindsRenamedVideoWithoutRefreshingOtherMovies()
    {
        var library = Directory.CreateDirectory(Path.Combine(root, "movies")).FullName;
        foreach (var name in new[] { "First", "Other" })
        {
            var folder = Directory.CreateDirectory(Path.Combine(library, name)).FullName;
            await File.WriteAllBytesAsync(Path.Combine(folder, name + ".mkv"), [0], Ct);
            await File.WriteAllTextAsync(Path.Combine(folder, "movie.nfo"), $"<movie><title>{name}</title></movie>", Ct);
        }
        var database = new DatabaseManager(Path.Combine(root, "cache.sqlite"));
        await database.InitializeDatabaseAsync();
        using var metadata = new MetadataService(database);
        await new MovieManager(metadata).ScanDirectoryAsync(library, Ct);
        var main = new MainViewModel(database, new AppSettings { MovieFolders = [library] });
        await main.ReloadAsync(Ct);
        var first = main.Movies.Single(movie => movie.Title == "First");
        var other = main.Movies.Single(movie => movie.Title == "Other");
        var window = new MainWindow(main, initialize: false);
        try
        {
            window.Show();
            window.UpdateLayout();
            var row = Assert.Single(window.GetVisualDescendants().OfType<ListBoxItem>(), row => ReferenceEquals(row.DataContext, first));
            row.RaiseEvent(new ContextRequestedEventArgs());
            Assert.True(row.ContextMenu!.IsOpen);
            var rescan = Assert.IsType<MenuItem>(row.ContextMenu.Items[0]);
            Assert.Equal(Locale.T("Neu einlesen"), rescan.Header);
            Assert.True(rescan.IsEnabled);
            row.ContextMenu.Close();
            var renamed = Path.Combine(first.FolderPath, "Renamed.mkv");
            File.Move(first.VideoFilePath, renamed);
            await File.WriteAllTextAsync(Path.Combine(first.FolderPath, "movie.nfo"), "<movie><title>Updated</title></movie>", Ct);
            await File.WriteAllTextAsync(Path.Combine(other.FolderPath, "movie.nfo"), "<movie><title>Must not be read</title></movie>", Ct);

            await main.RescanMovieAsync(first);

            var updated = main.Movies.Single(movie => movie.Id == first.Id);
            Assert.Equal("Updated", updated.Title);
            Assert.Equal(renamed, updated.VideoFilePath);
            Assert.Same(other, main.Movies.Single(movie => movie.Id == other.Id));
            Assert.Equal("Other", other.Title);
            Assert.Equal(2, (await metadata.LoadMoviesAsync()).Count);
            Assert.False(File.Exists(Path.Combine(first.FolderPath, "movie.nfo.bak")));
        }
        finally
        {
            await main.ArtworkLoadingTask;
            await main.TechnicalDetailsLoadingTask;
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task SeasonRescanReplacesRenamedEpisodesAndPreservesOtherSeasonsAndShows()
    {
        var library = Directory.CreateDirectory(Path.Combine(root, "series")).FullName;
        var folder = Directory.CreateDirectory(Path.Combine(library, "Example")).FullName;
        var otherFolder = Directory.CreateDirectory(Path.Combine(library, "Other")).FullName;
        await File.WriteAllTextAsync(Path.Combine(folder, "tvshow.nfo"), "<tvshow><title>Example</title></tvshow>", Ct);
        await File.WriteAllTextAsync(Path.Combine(otherFolder, "tvshow.nfo"), "<tvshow><title>Other</title></tvshow>", Ct);
        var firstPath = Path.Combine(folder, "Old S01E01.mkv");
        await File.WriteAllBytesAsync(firstPath, [0], Ct);
        await File.WriteAllBytesAsync(Path.Combine(folder, "Example S02E01.mkv"), [0], Ct);
        var database = new DatabaseManager(Path.Combine(root, "cache.sqlite"));
        await database.InitializeDatabaseAsync();
        using var main = new MainViewModel(database, new AppSettings { SeriesFolders = [library] });
        var series = main.Series;
        await series.ScanAsync();
        var show = series.Shows.Single(show => show.Title == "Example");
        var other = series.Shows.Single(show => show.Title == "Other");
        series.SelectedShow = show;
        series.SelectedSeason = series.Seasons.Single(season => season.Number == 1);
        var view = new SeriesView { DataContext = series };
        var window = new Window { Content = view, Width = 1200, Height = 800 };
        try
        {
            window.Show();
            window.UpdateLayout();
            var row = Assert.Single(view.GetVisualDescendants().OfType<ListBoxItem>(), row => ReferenceEquals(row.DataContext, show));
            var position = row.TranslatePoint(new Point(row.Bounds.Width - 4, row.Bounds.Height / 2), window)!.Value;
            window.MouseDown(position, MouseButton.Right);
            window.MouseUp(position, MouseButton.Right);
            Assert.True(row.ContextMenu!.IsOpen);
            var rescan = Assert.IsType<MenuItem>(Assert.Single(row.ContextMenu.Items));
            Assert.Same(show, rescan.DataContext);
            Assert.Equal(Locale.T("Neu einlesen"), rescan.Header);
            Assert.True(rescan.IsEnabled);
            row.ContextMenu.Close();
            series.DetailTabIndex = 2;
            window.UpdateLayout();
            var selector = Assert.Single(view.GetVisualDescendants().OfType<ComboBox>(), box => ReferenceEquals(box.ItemsSource, series.Seasons));
            position = selector.TranslatePoint(new Point(selector.Bounds.Width / 2, selector.Bounds.Height / 2), window)!.Value;
            window.MouseDown(position, MouseButton.Right);
            window.MouseUp(position, MouseButton.Right);
            Assert.True(selector.ContextMenu!.IsOpen);
            Assert.Equal(new[] { Locale.T("Neu einlesen"), Locale.T("Episodendateien umbenennen …") },
                selector.ContextMenu.Items.OfType<MenuItem>().Select(item => item.Header));
            Assert.All(selector.ContextMenu.Items.OfType<MenuItem>(), item => Assert.True(item.IsEnabled));
            selector.ContextMenu.Close();
            var episodeRow = Assert.Single(view.GetVisualDescendants().OfType<ListBoxItem>(),
                item => item.DataContext is SeriesEpisodeRow);
            position = episodeRow.TranslatePoint(new Point(episodeRow.Bounds.Width - 4, episodeRow.Bounds.Height / 2), window)!.Value;
            window.MouseDown(position, MouseButton.Right);
            window.MouseUp(position, MouseButton.Right);
            Assert.True(episodeRow.ContextMenu!.IsOpen);
            var rename = Assert.IsType<MenuItem>(Assert.Single(episodeRow.ContextMenu.Items));
            Assert.Equal(Locale.T("Episodendateien umbenennen …"), rename.Header);
            Assert.True(rename.IsEnabled);
            episodeRow.ContextMenu.Close();
        }
        finally { window.Close(); }
        var seasonTwo = show.Episodes.Single(episode => episode.Editor.SeasonNumber == 2);
        seasonTwo.Editor.Title = "Unsaved season two edit";
        show.Editor.Title = "Unsaved show edit";
        var renamed = Path.Combine(folder, "Example - S01E01 - New title.mkv");
        File.Move(firstPath, renamed);

        await series.RescanShowAsync(show, series.SelectedSeason);

        Assert.Equal(renamed, Assert.Single(series.Episodes).Episode.VideoPath);
        Assert.Same(seasonTwo, show.Episodes.Single(episode => episode.Editor.SeasonNumber == 2));
        Assert.Equal("Unsaved season two edit", seasonTwo.Editor.Title);
        Assert.Equal("Unsaved show edit", show.Editor.Title);
        Assert.Same(other, series.Shows.Single(show => show.Title == "Other"));
        Assert.Equal(1, series.SelectedSeason?.Number);

        await File.WriteAllTextAsync(Path.Combine(folder, "tvshow.nfo"), "<tvshow><title>Updated show</title></tvshow>", Ct);
        await series.RescanShowAsync(show);
        Assert.Equal("Updated show", series.SelectedShow?.Title);
        Assert.Same(other, series.Shows.Single(show => show.Title == "Other"));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(root, true);
    }
}
