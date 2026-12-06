using System.Text.Json;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Microsoft.Data.Sqlite;
using MovieScrap2000;
using VideoScrap2000.Localization;
using VideoScrap2000.ViewModels;
using VideoScrap2000.Views;
using Xunit;

namespace VideoScrap2000.Tests;

public sealed class MovieSourceModeTests : IDisposable
{
    private readonly string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "VideoScrap2000-source-mode", Guid.NewGuid().ToString("N"))).FullName;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void ModesRoundTripAndMostSpecificSourceWinsWithoutGuessingFromFiles()
    {
        var nested = Path.Combine(root, "nested");
        var settings = new AppSettings { MovieFolders = [root, nested], MovieSourceModes = new()
        {
            [root] = MovieSourceMode.Folder, [nested] = MovieSourceMode.File
        } };
        var restored = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;
        Assert.Equal(MovieSourceMode.Folder, restored.GetMovieSourceMode(Path.Combine(root, "Film")));
        Assert.Equal(MovieSourceMode.File, restored.GetMovieSourceMode(Path.Combine(nested, "Film")));
        Assert.Equal(MovieSourceMode.File, new AppSettings().GetMovieSourceMode(root));
        Assert.Equal(MovieSourceMode.Folder, new AppSettings { IncludeMovieFoldersWithoutVideo = true }.GetMovieSourceMode(root));
    }

    [AvaloniaFact]
    public async Task ScanAndSearchUseExplicitModeAndOnlyFolderModeIncludesEmptyFolders()
    {
        var folderSource = Directory.CreateDirectory(Path.Combine(root, "Folder source")).FullName;
        var fileSource = Directory.CreateDirectory(Path.Combine(root, "File source")).FullName;
        foreach (var source in new[] { folderSource, fileSource })
        {
            var folder = Directory.CreateDirectory(Path.Combine(source, "Folder Title (2001)")).FullName;
            await File.WriteAllBytesAsync(Path.Combine(folder, "Video.Title.2002.mkv"), [], Ct);
            Directory.CreateDirectory(Path.Combine(source, "Empty Film (2003)"));
        }
        var settings = new AppSettings { MovieFolders = [folderSource, fileSource], MovieSourceModes = new()
        {
            [folderSource] = MovieSourceMode.Folder, [fileSource] = MovieSourceMode.File
        } };
        var database = new DatabaseManager(Path.Combine(root, "cache.sqlite"));
        await database.InitializeDatabaseAsync();
        using var metadata = new MetadataService(database);
        var scanner = new MovieManager(metadata) { SourceMode = settings.GetMovieSourceMode };
        await scanner.ScanDirectoriesAsync(settings.GetMovieFolders(), Ct);
        Assert.Equal(0, scanner.ScanErrors);
        var movies = await metadata.LoadMoviesAsync();
        Assert.Equal(new[] { "Empty Film", "Folder Title", "Video Title" }, movies.Select(movie => movie.Title).Order());
        Assert.Equal("2001", movies.Single(movie => movie.Title == "Folder Title").Year);
        Assert.Equal("2002", movies.Single(movie => movie.Title == "Video Title").Year);
        using var main = new MainViewModel(database, settings);
        Assert.Equal("Folder Title", main.MovieSearchTitle(movies.Single(movie => movie.Title == "Folder Title")));
        Assert.Equal("Video Title", main.MovieSearchTitle(movies.Single(movie => movie.Title == "Video Title")));
        Assert.False(File.Exists(Path.Combine(folderSource, "Folder Title (2001)", "movie.nfo")));
    }

    [AvaloniaFact]
    public async Task ExplicitNamingSwitchPreservesNfoFieldsAndBacksUpConflictingArtwork()
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "Film")).FullName;
        var video = Path.Combine(folder, "Video.mkv");
        await File.WriteAllBytesAsync(video, [], Ct);
        var oldNfo = "<movie><title>Film</title><custom>Keep me</custom><dateadded>2020-01-02 03:04:05</dateadded>"
            + "<thumb aspect=\"poster\" preview=\"Video-poster.png\">Video-poster.png</thumb>"
            + "<thumb aspect=\"banner\">https://example.com/Video-banner.png</thumb></movie>";
        await File.WriteAllTextAsync(Path.Combine(folder, "Video.nfo"), oldNfo, Ct);
        using var bitmap = new SkiaSharp.SKBitmap(20, 30);
        bitmap.Erase(SkiaSharp.SKColors.Red);
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        var bytes = encoded.ToArray();
        await File.WriteAllBytesAsync(Path.Combine(folder, "Video-poster.png"), bytes, Ct);
        var settings = new AppSettings { MovieFolders = [root], MovieSourceModes = new() { [root] = MovieSourceMode.Folder } };
        var database = new DatabaseManager(Path.Combine(root, "cache.sqlite"));
        await database.InitializeDatabaseAsync();
        using var metadata = new MetadataService(database);
        await metadata.SaveMovieAsync(new Movie { Title = "Film" }, folder, video, false, Ct, writeFiles: false);
        using var main = new MainViewModel(database, settings);
        await main.InitializeAsync();
        await main.ArtworkLoadingTask;
        await main.SaveCommand.ExecuteAsync(null);
        await main.ArtworkLoadingTask;
        Assert.True(File.Exists(Path.Combine(folder, "Video.nfo.bak")));
        Assert.False(File.Exists(Path.Combine(folder, "Video.nfo")));
        Assert.Equal("Keep me", (string?)XDocument.Load(Path.Combine(folder, "movie.nfo")).Root!.Element("custom"));
        Assert.Equal("2020-01-02 03:04:05", (string?)XDocument.Load(Path.Combine(folder, "movie.nfo")).Root!.Element("dateadded"));
        var thumbs = XDocument.Load(Path.Combine(folder, "movie.nfo")).Root!.Elements("thumb").ToArray();
        Assert.Equal("poster.png", thumbs[0].Value);
        Assert.Equal("poster.png", (string?)thumbs[0].Attribute("preview"));
        Assert.Equal("https://example.com/Video-banner.png", thumbs[1].Value);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(folder, "poster.png"), Ct));
        Assert.True(File.Exists(Path.Combine(folder, "Video-poster.png.bak")));
        Assert.False(File.Exists(Path.Combine(folder, "Video-poster.png")));

        settings.MovieSourceModes[root] = MovieSourceMode.File;
        await main.SaveCommand.ExecuteAsync(null);
        await main.ArtworkLoadingTask;
        Assert.True(File.Exists(Path.Combine(folder, "movie.nfo.bak")));
        Assert.False(File.Exists(Path.Combine(folder, "movie.nfo")));
        Assert.Equal("Keep me", (string?)XDocument.Load(Path.Combine(folder, "Video.nfo")).Root!.Element("custom"));
        Assert.Equal("Video-poster.png", XDocument.Load(Path.Combine(folder, "Video.nfo")).Root!.Element("thumb")!.Value);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(folder, "Video-poster.png"), Ct));
        Assert.False(File.Exists(Path.Combine(folder, "poster.png")));
        Assert.Single(await metadata.LoadMoviesAsync());
    }

    [AvaloniaTheory]
    [InlineData("de")]
    [InlineData("en")]
    [InlineData("hu")]
    public void SettingsExplainKodiPerSourceAndCancelDoesNotChangeModes(string language)
    {
        var previousLanguage = Locale.Language;
        using var main = new MainViewModel(settings: new AppSettings { Language = language, MovieFolders = [root, Path.Combine(root, "Second")] });
        var window = new SettingsWindow(main);
        try
        {
            window.Show();
            var draft = Assert.IsType<SettingsViewModel>(window.DataContext);
            Assert.Equal(root, draft.SelectedMovieFolder);
            Assert.True(draft.IsFileBasedMovieSource);
            var expert = window.FindControl<Expander>("MovieSourceExpertSettings")!;
            Assert.False(expert.IsExpanded);
            Assert.Equal(Locale.T("Experteneinstellungen"), expert.Header);
            draft.IsFolderBasedMovieSource = true;
            Assert.Equal(MovieSourceMode.Folder, draft.MovieSourceModes[root]);
            draft.SelectedMovieFolder = Path.Combine(root, "Second");
            Assert.True(draft.IsFileBasedMovieSource);
            draft.SelectedMovieFolder = root;
            Assert.True(draft.IsFolderBasedMovieSource);
            Assert.Contains("Kodi", draft.MovieSourceModeInfo);
            Assert.Contains("movie.nfo", draft.MovieSourceModeInfo);
            Assert.Contains(".disc", draft.MovieSourceModeLimits);
            Assert.Contains(".bak", draft.MovieSourceModeMigration);
            window.UpdateLayout();
            expert.BringIntoView();
            window.UpdateLayout();
            var scroll = expert.GetVisualAncestors().OfType<ScrollViewer>().First();
            scroll.Offset = new Vector(0, scroll.Offset.Y + 300);
            window.UpdateLayout();
            var directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../artifacts/source-modes"));
            Directory.CreateDirectory(directory);
            using (var collapsedFrame = window.CaptureRenderedFrame())
            {
                Assert.NotNull(collapsedFrame);
                collapsedFrame.Save(Path.Combine(directory, "settings-collapsed-" + language + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
            expert.IsExpanded = true;
            window.UpdateLayout();
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            frame.Save(Path.Combine(directory, "settings-" + language + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            draft.IsFileBasedMovieSource = true;
            window.UpdateLayout();
            using var fileFrame = window.CaptureRenderedFrame();
            Assert.NotNull(fileFrame);
            fileFrame.Save(Path.Combine(directory, "settings-file-" + language + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            window.Close();
            Assert.Empty(main.MovieSourceModes);
        }
        finally { window.Close(); Locale.Apply(previousLanguage); }
    }

    [Fact]
    public async Task VideoLessFolderMigratesUniqueLegacyArtworkButDoesNotGuessAmbiguousFiles()
    {
        using var bitmap = new SkiaSharp.SKBitmap(20, 30);
        bitmap.Erase(SkiaSharp.SKColors.Red);
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        var bytes = encoded.ToArray();
        var oldPoster = Path.Combine(root, "Removed-video-poster.png");
        await File.WriteAllBytesAsync(oldPoster, bytes, Ct);
        await File.WriteAllBytesAsync(Path.Combine(root, "First-clearart.png"), bytes, Ct);
        await File.WriteAllBytesAsync(Path.Combine(root, "Second-clearart.png"), bytes, Ct);
        await File.WriteAllTextAsync(Path.Combine(root, "Removed-video.nfo"),
            "<movie><title>Film</title><thumb aspect=\"poster\">Removed-video-poster.png</thumb></movie>", Ct);
        Assert.Equal(oldPoster, Assert.Single(MainViewModel.FindArtwork(root, "", ImageTypes.Poster)).Path);
        Assert.Empty(MainViewModel.FindArtwork(root, "", ImageTypes.ClearArt));
        await MovieManager.SaveNfoFileAsync(new Movie { Title = "Film" }, root, "", Ct, MovieSourceMode.Folder);
        await ArtworkFiles.MigrateMovieNamesAsync(root, "", MovieSourceMode.Folder, new HashSet<string>(), new HashSet<string>(), Ct);
        Assert.Equal("poster.png", XDocument.Load(Path.Combine(root, "movie.nfo")).Root!.Element("thumb")!.Value);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(root, "poster.png"), Ct));
        Assert.True(File.Exists(oldPoster + ".bak"));
        Assert.False(File.Exists(oldPoster));
        Assert.True(File.Exists(Path.Combine(root, "First-clearart.png")));
        Assert.True(File.Exists(Path.Combine(root, "Second-clearart.png")));
        Assert.False(File.Exists(Path.Combine(root, "clearart.png")));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(root, true);
    }
}
