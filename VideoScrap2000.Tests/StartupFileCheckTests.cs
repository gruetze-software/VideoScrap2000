using Avalonia.Headless.XUnit;
using Microsoft.Data.Sqlite;
using MovieScrap2000;
using VideoScrap2000.Localization;
using VideoScrap2000.ViewModels;
using Xunit;

namespace VideoScrap2000.Tests;

public sealed class StartupFileCheckTests : IDisposable
{
    private readonly string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "VideoScrap2000-startup", Guid.NewGuid().ToString("N"))).FullName;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [AvaloniaFact]
    public async Task CachedStartupDefersFolderChecksAndBackgroundKeepsOrderSelectionAndEdits()
    {
        var database = new DatabaseManager(Path.Combine(root, "cache.sqlite"));
        await database.InitializeDatabaseAsync();
        using var metadata = new MetadataService(database);
        foreach (var name in new[] { "A", "B", "C" })
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
            await metadata.SaveMovieAsync(new Movie { Title = name }, folder, Path.Combine(folder, "Film.mkv"), false, Ct, writeFiles: false);
        }
        await File.WriteAllTextAsync(Path.Combine(root, "A", "movie.nfo"), "<movie><title>A</title></movie>", Ct);
        Directory.Delete(Path.Combine(root, "B"));

        using var model = new MainViewModel(database, new AppSettings());
        await model.InitializeAsync();
        Assert.False(model.IsBusy);
        Assert.Equal(3, model.Movies.Count);
        // The middle cached row has not been selected or physically checked at startup.
        var unavailable = model.Movies.Single(movie => movie.Title == "B");
        Assert.Null(unavailable.FileFacts);
        Assert.NotNull(unavailable.MetadataCapturedAtUtc);
        await model.ArtworkLoadingTask;
        model.SelectedMovie = model.Movies.Single(movie => movie.Title == "A");
        await model.ArtworkLoadingTask;
        var selection = model.SelectedMovie;
        var order = model.Movies.ToArray();
        model.Title = "Unsaved edit";
        var progress = new List<int>();
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.FileCheckCompleted))
            {
                Assert.True(model.IsCheckingFiles);
                Assert.False(model.IsBusy);
                progress.Add(model.FileCheckCompleted);
            }
        };
        model.StartBackgroundFileChecks();
        await model.FileFactsLoadingTask;
        Assert.False(model.IsCheckingFiles);
        Assert.Equal(3, model.FileCheckTotal);
        Assert.Equal(new[] { 1, 2, 3 }, progress);

        Assert.Equal(order, model.Movies);
        Assert.Same(selection, model.SelectedMovie);
        Assert.Equal("Unsaved edit", model.Title);
        Assert.True(unavailable.IsFolderUnavailable);
        Assert.True(model.Movies.Single(movie => movie.Title == "C").MissingMetadata);
        Assert.False(model.SelectedMovie!.MissingMetadata);
        Assert.Equal(3, (await metadata.LoadMoviesAsync()).Count);
    }

    [AvaloniaFact]
    public async Task SaveRechecksFolderAndDoesNotRecreateAnUnavailableSource()
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "Film")).FullName;
        var database = new DatabaseManager(Path.Combine(root, "cache.sqlite"));
        await database.InitializeDatabaseAsync();
        using var metadata = new MetadataService(database);
        await metadata.SaveMovieAsync(new Movie { Title = "Original" }, folder, Path.Combine(folder, "Film.mkv"), false, Ct, writeFiles: false);
        using var model = new MainViewModel(database, new AppSettings());
        await model.InitializeAsync();
        await model.ArtworkLoadingTask;
        Assert.True(model.CanEdit);
        Directory.Delete(folder);
        model.Title = "Unsaved";
        await model.SaveCommand.ExecuteAsync(null);
        Assert.False(Directory.Exists(folder));
        Assert.True(model.SelectedMovie!.IsFolderUnavailable);
        Assert.Equal("Original", Assert.Single(await metadata.LoadMoviesAsync()).Title);
        Assert.Equal(Locale.T("Der Filmordner ist nicht erreichbar. Es wurden keine Dateien gespeichert."), model.Status);
    }

    [AvaloniaFact]
    public async Task BackgroundChecksTolerateEntryReplacementByAnIndividualRescan()
    {
        var database = new DatabaseManager(Path.Combine(root, "cache.sqlite"));
        await database.InitializeDatabaseAsync();
        using var metadata = new MetadataService(database);
        for (var index = 0; index < 8; index++)
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, "Film" + index)).FullName;
            await metadata.SaveMovieAsync(new Movie { Title = "Film" + index }, folder, "", false, Ct, writeFiles: false);
        }
        using var model = new MainViewModel(database, new AppSettings
        {
            MovieFolders = [root], MovieSourceModes = new() { [root] = MovieSourceMode.Folder }
        });
        await model.InitializeAsync();
        await model.ArtworkLoadingTask;
        var movies = model.Movies.ToArray();
        var backing = (List<MovieViewModel>)typeof(MainViewModel)
            .GetField("allMovies", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(model)!;
        var replaced = false;
        foreach (var movie in movies)
            movie.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName != nameof(MovieViewModel.FileFacts) || replaced) return;
                replaced = true;
                // Individual rescans replace an item in the existing backing list.
                backing[0] = backing[0];
            };
        model.StartBackgroundFileChecks();
        await model.FileFactsLoadingTask;
        Assert.True(replaced);
        Assert.All(movies, movie => Assert.NotNull(movie.FileFacts));
        Assert.Equal(8, model.Movies.Count);
        var target = movies[2];
        await File.WriteAllTextAsync(Path.Combine(target.FolderPath, "movie.nfo"), "<movie><title>Rescanned without video</title></movie>", Ct);
        await model.RescanMovieAsync(target);
        await model.ArtworkLoadingTask;
        var refreshed = model.Movies.Single(movie => movie.Id == target.Id);
        Assert.Equal("Rescanned without video", refreshed.Title);
        Assert.Empty(refreshed.VideoFilePath);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(root, true);
    }
}
