using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using MovieScrap2000;
using VideoScrap2000.ViewModels;
using VideoScrap2000.Views;
using Xunit;

namespace VideoScrap2000.Tests;

public sealed class NonVideoMovieTests : IDisposable
{
    private readonly string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "VideoScrap2000-no-video", Guid.NewGuid().ToString("N"))).FullName;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [AvaloniaFact]
    public async Task FolderOptionScansOnlyDirectChildrenAndSupportsSavingWithoutVideo()
    {
        var settingsPath = Path.Combine(Utils.GetOptionsPath(), "settings.json");
        var userSettings = File.Exists(settingsPath) ? await File.ReadAllTextAsync(settingsPath, Ct) : null;
        var library = Directory.CreateDirectory(Path.Combine(root, "library")).FullName;
        var empty = Directory.CreateDirectory(Path.Combine(library, "Cars.2006")).FullName;
        var existing = Directory.CreateDirectory(Path.Combine(library, "Existing")).FullName;
        Directory.CreateDirectory(Path.Combine(empty, "Not another movie"));
        await File.WriteAllTextAsync(Path.Combine(existing, "movie.nfo"), "<movie><title>Saved title</title></movie>", Ct);
        var database = new DatabaseManager(Path.Combine(root, "cache.sqlite"));
        await database.InitializeDatabaseAsync();
        using var metadata = new MetadataService(database);
        var scanner = new MovieManager(metadata);
        await scanner.ScanDirectoryAsync(library, Ct);
        Assert.Empty(await metadata.LoadMoviesAsync());
        Assert.False(new AppSettings().IncludeMovieFoldersWithoutVideo);
        var settings = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(new AppSettings
        {
            MovieFolders = [library], IncludeMovieFoldersWithoutVideo = true, ArtworkOptimizationProfile = 1
        }))!;
        using var model = new MainViewModel(database, settings);
        // Exercise the scanner against the isolated database, not the command that saves the user profile.
        scanner.IncludeFoldersWithoutVideo = settings.IncludeMovieFoldersWithoutVideo;
        await scanner.ScanDirectoryAsync(library, Ct);
        await model.ReloadAsync(Ct);
        Assert.Equal(2, model.Movies.Count);
        var movie = model.Movies.Single(m => m.Title == "Cars");
        Assert.Equal("2006", movie.Year);
        Assert.Empty(movie.VideoFilePath);
        model.SelectedMovie = movie;
        await model.ArtworkLoadingTask.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.True(model.IsDetailReady);
        Assert.False(movie.IsFolderUnavailable);
        model.Title = "Catalog title";
        await model.SaveCommand.ExecuteAsync(null);
        Assert.True(File.Exists(Path.Combine(empty, "movie.nfo")));
        Assert.DoesNotContain(Directory.GetFiles(empty), path => MovieManager.VideoExtensions.Contains(Path.GetExtension(path)));
        Assert.Empty(Directory.GetFiles(Path.Combine(empty, "Not another movie")));

        using var bitmap = new SkiaSharp.SKBitmap(20, 30);
        bitmap.Erase(SkiaSharp.SKColors.Red);
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        foreach (var type in ImageTypes.AllTypes)
        {
            var artwork = new ImageCacheItem { Type = type, Data = encoded.ToArray() };
            await ArtworkOptimizer.SaveMovieImageAsync(empty, "", artwork, ArtworkProfile.Compact, Ct);
            var stem = type == ImageTypes.DiskArt ? "discart" : type.ToLowerInvariant();
            Assert.True(File.Exists(Path.Combine(empty, stem + ".png")));
            Assert.Contains(MainViewModel.FindArtwork(empty, ""), item => item.Type == type);
        }
        await ArtworkFiles.EnsureKodiMovieArtworkAsync(empty, "", Ct);
        Assert.DoesNotContain(Directory.GetFiles(empty), file => Path.GetFileName(file).StartsWith('-'));
        await scanner.ScanMovieFolderAsync(existing, Ct); // The default scanner still ignores video-less folders.
        Assert.Equal(2, (await metadata.LoadMoviesAsync()).Count);

        var video = Path.Combine(empty, "Cars.mkv");
        await File.WriteAllBytesAsync(video, [1], Ct);
        Assert.Equal(video, await metadata.ReconcileMovieVideoPathAsync(movie.Id, empty, Ct));
        Assert.Equal(2, (await metadata.LoadMoviesAsync()).Count);
        await movie.LoadFullDetailsAsync(metadata, TestContext.Current.CancellationToken);
        Assert.Equal("Catalog title", movie.FullMovieNFO!.Title);
        Assert.Equal(userSettings, File.Exists(settingsPath) ? await File.ReadAllTextAsync(settingsPath, Ct) : null);
    }

    [AvaloniaFact]
    public async Task CancelledDatabaseLookupIsHandledByTheOperationBoundary()
    {
        var database = new DatabaseManager(Path.Combine(root, "cache.sqlite"));
        await database.InitializeDatabaseAsync();
        using var metadata = new MetadataService(database);
        using var model = new MainViewModel(database, new AppSettings());
        await model.RunAsync(async token =>
        {
            model.CancelCommand.Execute(null);
            await metadata.CheckMovieExistsAsync(root, token);
        }, reloadAfterCancellation: false);
        Assert.False(model.IsBusy);
        Assert.Equal(VideoScrap2000.Localization.Locale.T("Vorgang abgebrochen."), model.Status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("missing.mkv")]
    [InlineData("empty.avi")]
    [InlineData("empty.mkv")]
    public async Task MissingAndEmptyFilesSkipNativeAnalysis(string filename)
    {
        var path = filename.Length == 0 ? "" : Path.Combine(root, filename);
        if (filename.StartsWith("empty")) await File.WriteAllBytesAsync(path, [], Ct);
        Assert.False(TechnicalMediaReader.HasMediaFile(path));
        Assert.Null(await TechnicalMediaReader.ReadAsync(path, Ct).WaitAsync(TimeSpan.FromSeconds(3), Ct));
        if (filename.StartsWith("empty"))
            await Assert.ThrowsAsync<InvalidDataException>(() => TechnicalMediaReader.ReadAsync(path, Ct, reportFailure: true));
    }

    [AvaloniaFact]
    public async Task PlayButtonRequiresANonemptyExistingFileButFolderStaysAvailable()
    {
        var path = Path.Combine(root, "film.avi");
        await File.WriteAllBytesAsync(path, [], Ct);
        var control = new MediaBadgesView { FolderPath = root, FilePath = path };
        Button[] Buttons() => ((StackPanel)((Viewbox)control.Content!).Child!).Children.OfType<Button>().ToArray();
        await control.AvailabilityTask;
        Assert.True(Assert.Single(Buttons()).IsEnabled);
        await File.WriteAllBytesAsync(path, [1], Ct);
        control.FilePath = null;
        control.FilePath = path;
        await control.AvailabilityTask;
        Assert.Equal(2, Buttons().Length);
        File.Delete(path);
        control.Info = new MovieFileInfo();
        await control.AvailabilityTask;
        Assert.True(Assert.Single(Buttons()).IsEnabled);
        control.FilePath = "";
        await control.AvailabilityTask;
        Assert.True(Assert.Single(Buttons()).IsEnabled);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SelectingAnEmptyVideoFinishesWithOrWithoutMetadata(bool withMetadata)
    {
        var library = Directory.CreateDirectory(Path.Combine(root, "library")).FullName;
        var folder = Directory.CreateDirectory(Path.Combine(library, "Film (2006)")).FullName;
        await File.WriteAllBytesAsync(Path.Combine(folder, "videoscrap2000detector.avi"), [], Ct);
        if (withMetadata)
            await File.WriteAllTextAsync(Path.Combine(folder, "movie.nfo"), "<movie><title>Film</title></movie>", Ct);
        var database = new DatabaseManager(Path.Combine(root, "cache.sqlite"));
        await database.InitializeDatabaseAsync();
        using var metadata = new MetadataService(database);
        await new MovieManager(metadata).ScanDirectoryAsync(library, Ct);
        using var model = new MainViewModel(database, new AppSettings { MovieFolders = [library] });
        await model.ReloadAsync(Ct);
        await model.ArtworkLoadingTask.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.True(model.IsDetailReady);
        Assert.Single(model.Movies);
        Assert.Null(model.MediaInfo);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(root, true);
    }
}
