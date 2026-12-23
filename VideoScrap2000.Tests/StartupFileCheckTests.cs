using Avalonia.Headless.XUnit;
using Microsoft.Data.Sqlite;
using MovieScrap2000;
using VideoScrap2000.Localization;
using VideoScrap2000.ViewModels;
using VideoScrap2000.Views;
using Xunit;

namespace VideoScrap2000.Tests;

public sealed class StartupFileCheckTests : IDisposable
{
    private readonly string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "VideoScrap2000-startup", Guid.NewGuid().ToString("N"))).FullName;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [AvaloniaFact]
    public async Task SwitchingMoviesShowsCachedTextAndCancelsThePreviousDetailRead()
    {
        var database = new DatabaseManager(Path.Combine(root, "selection.sqlite"));
        await database.InitializeDatabaseAsync();
        using var metadata = new MetadataService(database);
        foreach (var name in new[] { "A", "B", "Body Bags" })
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
            await metadata.SaveMovieAsync(new Movie
            {
                Title = name, Year = "1993", Plot = $"Plot for {name}", Genres = ["Horror"], Tagline = $"Tagline for {name}"
            }, folder, "", false, Ct, writeFiles: false);
        }

        using var model = new MainViewModel(database, new AppSettings());
        model.MovieSortIndex = 1;
        await model.InitializeAsync();
        await model.ArtworkLoadingTask;
        Assert.Equal("A", model.SelectedMovie?.Title);
        var next = model.Movies.Single(movie => movie.Title == "B");
        var bodyBags = model.Movies.Single(movie => movie.Title == "Body Bags");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var heldDatabase = database.ExecuteAsync(async _ =>
        {
            entered.SetResult();
            await release.Task.WaitAsync(Ct);
        }, Ct);
        try
        {
            await entered.Task.WaitAsync(Ct);
            model.SelectedMovie = next;
            var previousLoad = model.ArtworkLoadingTask;
            Assert.Equal(next.Title, model.Title);
            Assert.Equal($"Plot for {next.Title}", model.Plot);
            Assert.Empty(model.Tagline);

            model.SelectedMovie = bodyBags;
            Assert.Equal("Body Bags", model.Title);
            Assert.Equal("1993", model.Year);
            Assert.Equal("Horror", model.Genres);
            Assert.Equal("Plot for Body Bags", model.Plot);
            Assert.Empty(model.Tagline);
            Assert.False(model.CanEdit);
            Assert.False(model.SaveCommand.CanExecute(null));
            await previousLoad.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            Assert.False(next.IsFullDetailsLoaded);
            Assert.False(model.ArtworkLoadingTask.IsCompleted);
        }
        finally
        {
            release.TrySetResult();
            await heldDatabase;
            await model.ArtworkLoadingTask.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        }

        Assert.Equal("Body Bags", model.Title);
        Assert.Equal("Tagline for Body Bags", model.Tagline);
        Assert.True(model.CanEdit);
    }

    [AvaloniaFact]
    public async Task BackgroundChecksWaitForActiveOperationsAndResumeWithoutRestarting()
    {
        var database = new DatabaseManager(Path.Combine(root, "paused.sqlite"));
        await database.InitializeDatabaseAsync();
        using var metadata = new MetadataService(database);
        foreach (var name in new[] { "A", "B" })
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
            await metadata.SaveMovieAsync(new Movie { Title = name }, folder, "", false, Ct, writeFiles: false);
        }
        using var model = new MainViewModel(database, new AppSettings());
        await model.InitializeAsync();
        await model.ArtworkLoadingTask;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = model.RunAsync(token => release.Task.WaitAsync(token));
        Task waiting = Task.CompletedTask;
        try
        {
            Assert.True(model.IsBusy);
            waiting = model.WaitForBackgroundFileChecksAsync(Ct);
            Assert.False(waiting.IsCompleted);
            using var cancelled = new CancellationTokenSource();
            var cancellableWait = model.WaitForBackgroundFileChecksAsync(cancelled.Token);
            cancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancellableWait);
            model.StartBackgroundFileChecks();
            await Task.Yield();
            Assert.False(model.FileFactsLoadingTask.IsCompleted);
            Assert.Equal(0, model.FileCheckCompleted);
        }
        finally { release.TrySetResult(); await operation; }
        await Task.WhenAll(waiting, model.FileFactsLoadingTask).WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.False(model.IsCheckingFiles);
        Assert.Equal(2, model.FileCheckCompleted);
        Assert.All(model.Movies, movie => Assert.NotNull(movie.FileFacts));
    }

    [AvaloniaFact]
    public async Task ClosingTheMainWindowStopsPublishingBackgroundFileChecks()
    {
        var database = new DatabaseManager(Path.Combine(root, "close.sqlite"));
        await database.InitializeDatabaseAsync();
        using var metadata = new MetadataService(database);
        foreach (var name in new[] { "A", "B", "C", "D" })
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
            await metadata.SaveMovieAsync(new Movie { Title = name }, folder, "", false, Ct, writeFiles: false);
        }

        var model = new MainViewModel(database, new AppSettings());
        var window = new MainWindow(model, initialize: false);
        try
        {
            await model.InitializeAsync();
            await model.ArtworkLoadingTask;
            await model.TechnicalDetailsLoadingTask;
            window.Show();
            var status = model.Status;
            model.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(MainViewModel.FileCheckCompleted) && model.FileCheckCompleted == 1)
                    window.Close();
            };

            model.StartBackgroundFileChecks();
            await model.FileFactsLoadingTask.WaitAsync(TimeSpan.FromSeconds(10), Ct);

            Assert.False(window.IsVisible);
            Assert.False(model.IsCheckingFiles);
            Assert.Equal(1, model.FileCheckCompleted);
            Assert.Equal(status, model.Status);
        }
        finally { if (window.IsVisible) window.Close(); }
    }

    [AvaloniaFact]
    public async Task ExplicitFileRefreshInsideAnOperationDoesNotWaitForItself()
    {
        var database = new DatabaseManager(Path.Combine(root, "explicit.sqlite"));
        await database.InitializeDatabaseAsync();
        using var metadata = new MetadataService(database);
        var folder = Directory.CreateDirectory(Path.Combine(root, "Film")).FullName;
        await metadata.SaveMovieAsync(new Movie { Title = "Film" }, folder, "", false, Ct, writeFiles: false);
        using var model = new MainViewModel(database, new AppSettings());
        await model.InitializeAsync();
        await model.ArtworkLoadingTask;
        var completed = false;
        await model.RunAsync(async _ =>
        {
            await model.RefreshFileFactsAsync(reorder: true);
            completed = true;
        }).WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.True(completed, model.Status);
        Assert.Equal(1, model.FileCheckCompleted);
    }

    [AvaloniaFact]
    public async Task CachedStartupDefersFolderChecksAndBackgroundKeepsSelectionAndEdits()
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
        var cachedB = (await metadata.LoadMoviesAsync()).Single(movie => movie.Title == "B");
        await metadata.CacheMovieFileFactsAsync(cachedB.Id, cachedB.FolderPath, new(null, true, true)
        {
            NfoCreatedAtUtc = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        }, Ct);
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

        Assert.Equal(order.OrderByDescending(movie => movie.MissingMetadata).ThenByDescending(movie => movie.MetadataCapturedAtUtc)
            .ThenBy(movie => movie.Title, StringComparer.CurrentCultureIgnoreCase), model.Movies);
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
