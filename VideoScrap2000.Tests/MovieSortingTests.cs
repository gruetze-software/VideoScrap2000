using System.Reflection;
using Avalonia.Headless.XUnit;
using MovieScrap2000;
using VideoScrap2000.ViewModels;
using Xunit;

namespace VideoScrap2000.Tests;
public class MovieSortingTests
{
    [AvaloniaFact]
    public async Task CaptureDatesAreCachedAndUsedAtNextStartupEvenWhenSourcesAreOffline()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "VideoScrap2000-sorting-" + Guid.NewGuid().ToString("N"))).FullName;
        var database = new DatabaseManager(Path.Combine(root, "cache.sqlite"));
        var token = TestContext.Current.CancellationToken;
        try
        {
            await database.InitializeDatabaseAsync();
            using var metadata = new MetadataService(database);
            var dates = new Dictionary<string, DateTime>
            {
                ["A older film"] = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                ["AWAKEN"] = new(2026, 12, 4, 8, 34, 0, DateTimeKind.Utc),
                ["Oldboy"] = new(2022, 2, 6, 19, 28, 0, DateTimeKind.Utc)
            };
            foreach (var (title, date) in dates)
            {
                var folder = Directory.CreateDirectory(Path.Combine(root, title)).FullName;
                var video = Path.Combine(folder, "Film.mkv");
                File.WriteAllBytes(video, [0]);
                var nfo = new System.Xml.Linq.XElement("movie",
                    new System.Xml.Linq.XAttribute(MovieFileFacts.CreationAttribute, date.ToString("O")),
                    new System.Xml.Linq.XElement("title", title));
                File.WriteAllText(Path.ChangeExtension(video, ".nfo"), nfo.ToString());
                await metadata.SaveMovieAsync(new Movie { Title = title }, folder, video, false, token, writeFiles: false);
            }
            async Task<string> ImportDate() => await database.ExecuteAsync(async connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT DateAdded FROM Movie WHERE Title='Oldboy';";
                return (string)(await command.ExecuteScalarAsync(token))!;
            });
            var importDate = await ImportDate();
            Assert.All(await metadata.LoadMoviesAsync(), movie => Assert.Null(movie.MetadataCapturedAtUtc));
            using (var first = new MainViewModel(database, new AppSettings()))
            {
                await first.InitializeAsync();
                await first.ArtworkLoadingTask;
                await first.TechnicalDetailsLoadingTask;
                var selected = first.SelectedMovie;
                first.Title = "Unsaved edit";
                first.StartBackgroundFileChecks();
                await first.FileFactsLoadingTask;
                Assert.Equal(new[] { "AWAKEN", "Oldboy", "A older film" }, first.Movies.Select(movie => movie.Title));
                Assert.Same(selected, first.SelectedMovie);
                Assert.Equal("Unsaved edit", first.Title);
                foreach (var movie in first.Movies) Assert.Equal(dates[movie.Title], movie.MetadataCapturedAtUtc);
            }
            Assert.Equal(importDate, await ImportDate());
            foreach (var movie in await metadata.LoadMoviesAsync())
                Assert.Equal(dates[movie.Title], movie.CachedMetadataCapturedAtUtc);
            await database.ExecuteAsync(async connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText = "UPDATE Movie SET FolderPath=@folder WHERE Title=@title;";
                foreach (var title in dates.Keys)
                {
                    command.Parameters.Clear();
                    command.Parameters.AddWithValue("@folder", Path.Combine(root, "Offline", title));
                    command.Parameters.AddWithValue("@title", title);
                    await command.ExecuteNonQueryAsync(token);
                }
            });
            using var second = new MainViewModel(database, new AppSettings());
            await second.InitializeAsync();
            Assert.Equal(new[] { "AWAKEN", "Oldboy", "A older film" }, second.Movies.Select(movie => movie.Title));
            await second.ArtworkLoadingTask;
            await second.TechnicalDetailsLoadingTask;
            second.StartBackgroundFileChecks();
            await second.FileFactsLoadingTask;
            foreach (var movie in second.Movies)
            {
                Assert.Equal(dates[movie.Title], movie.MetadataCapturedAtUtc);
                Assert.Equal(dates[movie.Title].ToLocalTime().ToString("dd.MM.yyyy HH:mm"), movie.MetadataCapturedDateText);
                Assert.True(movie.IsFolderUnavailable);
            }
            foreach (var movie in await metadata.LoadMoviesAsync())
                Assert.Equal(dates[movie.Title], movie.MetadataCapturedAtUtc);
            var oldboyFolder = Path.Combine(root, "Oldboy");
            await database.ExecuteAsync(async connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText = "UPDATE Movie SET FolderPath=@folder WHERE Title='Oldboy';";
                command.Parameters.AddWithValue("@folder", oldboyFolder);
                await command.ExecuteNonQueryAsync(token);
            });
            File.Delete(Path.Combine(oldboyFolder, "Film.nfo"));
            await second.ReloadAsync();
            await second.ArtworkLoadingTask;
            await second.TechnicalDetailsLoadingTask;
            Assert.Null(second.Movies.Single(movie => movie.Title == "Oldboy").MetadataCapturedAtUtc);
            Assert.Null((await metadata.LoadMoviesAsync()).Single(movie => movie.Title == "Oldboy").MetadataCapturedAtUtc);
            Assert.Equal(importDate, await ImportDate());
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
    }

    [AvaloniaFact]
    public void ClearingFilterRestoresLargeLibraryWithOneNotificationAndKeepsSelection()
    {
        using var model = new MainViewModel(settings: new AppSettings());
        var movies = Enumerable.Range(0, 680).Select(i => new MovieViewModel { Id = i + 1, Title = $"Movie {i:0000}" }).ToList();
        typeof(MainViewModel).GetField("allMovies", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(model, movies);
        typeof(MainViewModel).GetField("selectedMovie", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(model, movies[300]);
        model.Query = "Movie 0300";
        var notifications = 0;
        model.Movies.CollectionChanged += (_, _) => notifications++;
        model.Query = "";
        Assert.Equal(680, model.Movies.Count);
        Assert.Equal(1, notifications);
        Assert.Same(movies[300], model.SelectedMovie);
        Assert.All(model.Movies, movie => Assert.Contains(movie, movies));
    }

    [AvaloniaFact]
    public void SortChangesKeepNewMoviesFirstAndPreserveSelection()
    {
        using var model = new MainViewModel(settings: new AppSettings());
        MovieViewModel Movie(string title, string year, int day, bool isNew = false)
        {
            var movie = new MovieViewModel { Title = title, Year = year };
            movie.UpdateFileFacts(new MovieFileFacts(new DateTime(2020, 1, 5 - day), !isNew, true)
            {
                NfoCreatedAtUtc = isNew ? null : new DateTime(2024, 1, day, 0, 0, 0, DateTimeKind.Utc)
            });
            return movie;
        }
        var alpha = Movie("Alpha", "2022", 1);
        var beta = Movie("Beta", "2000", 3);
        var unknown = Movie("Unknown", "", 2);
        var fresh = Movie("Zulu new", "1990", 1, true);
        var movies = new List<MovieViewModel> { alpha, beta, unknown, fresh };
        typeof(MainViewModel).GetField("allMovies", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(model, movies);
        typeof(MainViewModel).GetField("selectedMovie", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(model, beta);
        model.Query = " ";
        Assert.Equal(new[] { fresh, beta, unknown, alpha }, model.Movies);
        model.MovieSortIndex = 1;
        Assert.Equal(new[] { fresh, alpha, beta, unknown }, model.Movies);
        model.MovieSortIndex = 2;
        Assert.Equal(new[] { fresh, alpha, beta, unknown }, model.Movies);
        Assert.Same(beta, model.SelectedMovie);
        Assert.True(fresh.MissingMetadata);
        model.Query = "Beta";
        Assert.Equal(new[] { beta }, model.Movies);
    }
    [AvaloniaFact]
    public void SemicolonSearchRequiresEachGenreAndKeepsPlainTextSearch()
    {
        using var model = new MainViewModel(settings: new AppSettings());
        var both = new MovieViewModel { Title = "Signal", Year = "1986", GenresString = "Sci-Fi, Horror" };
        var one = new MovieViewModel { Title = "Night", GenresString = "Horror" };
        var similar = new MovieViewModel { Title = "Panic", GenresString = "Horror Comedy, Sci-Fi" };
        var literalTitle = new MovieViewModel { Title = "Part One; Part Two" };
        typeof(MainViewModel).GetField("allMovies", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(model, new List<MovieViewModel> { both, one, similar, literalTitle });

        model.Query = "horror;  SCI-FI ;";
        Assert.Same(both, Assert.Single(model.Movies));

        model.Query = "Signal 1986";
        Assert.Same(both, Assert.Single(model.Movies));

        model.Query = "Horror";
        Assert.Equal(3, model.Movies.Count);

        model.Query = "Part One; Part Two";
        Assert.Same(literalTitle, Assert.Single(model.Movies));

        model.Query = " ; ; ";
        Assert.Equal(4, model.Movies.Count);
    }

    [AvaloniaFact]
    public async Task ReloadPublishesOnlyDatedMoviesInTheChosenOrder()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var database = new DatabaseManager(Path.Combine(root, "cache.sqlite"));
        try
        {
            await database.InitializeDatabaseAsync();
            using var service = new MetadataService(database);
            foreach (var (name, year, day) in new[] { ("Alpha", "2024", 1), ("Zulu", "2001", 3), ("Middle", "2010", 2) })
            {
                var folder = Path.Combine(root, name); Directory.CreateDirectory(folder);
                var video = Path.Combine(folder, name + ".mkv"); File.WriteAllBytes(video, [0]);
                File.SetLastWriteTime(video, new DateTime(2020, 1, day));
                await service.SaveMovieAsync(new Movie { Title = name, Year = year }, folder, video, false, TestContext.Current.CancellationToken);
                if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()) File.SetCreationTimeUtc(Path.ChangeExtension(video, ".nfo"), new DateTime(2024, 1, day, 0, 0, 0, DateTimeKind.Utc));
            }
            DateTime NfoCreation(string name) => File.GetCreationTimeUtc(Path.Combine(root, name, name + ".nfo"));
            DateTime? Captured(string name) => MovieFileFacts.Read(Path.Combine(root, name), Path.Combine(root, name, name + ".mkv")).NfoCreatedAtUtc;
            string[] ExpectedOrder() => new[] { "Alpha", "Middle", "Zulu" }.OrderByDescending(Captured).ThenBy(name => name).ToArray();
            using var model = new MainViewModel(database, new AppSettings());
            await model.InitializeAsync();
            await model.RefreshFileFactsAsync();
            Assert.Equal(ExpectedOrder(), model.Movies.Select(m => m.Title));
            var selected = model.SelectedMovie!.Id;
            var publishedDates = new List<bool>();
            model.Movies.CollectionChanged += (_, e) =>
            {
                if (e.NewItems is not null)
                    foreach (MovieViewModel movie in e.NewItems) publishedDates.Add(movie.MetadataCapturedAtUtc.HasValue);
            };
            var alphaFolder = Path.Combine(root, "Alpha");
            var alphaCreation = NfoCreation("Alpha");
            await service.SaveMovieAsync(new Movie { Title = "Alpha", Year = "2024" }, alphaFolder, Path.Combine(alphaFolder, "Alpha.mkv"), false, TestContext.Current.CancellationToken);
            await model.ReloadAsync();
            Assert.NotEmpty(publishedDates);
            Assert.All(publishedDates, Assert.True);
            Assert.Equal(ExpectedOrder(), model.Movies.Select(m => m.Title));
            if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()) Assert.Equal(alphaCreation, NfoCreation("Alpha"));
            Assert.Equal(alphaCreation, model.Movies.Single(movie => movie.Title == "Alpha").MetadataCapturedAtUtc);
            Assert.Equal(selected, model.SelectedMovie!.Id);
            model.MovieSortIndex = 1;
            await model.ReloadAsync();
            Assert.Equal(new[] { "Alpha", "Middle", "Zulu" }, model.Movies.Select(m => m.Title));
            model.MovieSortIndex = 2;
            await model.ReloadAsync();
            Assert.Equal(new[] { "Alpha", "Middle", "Zulu" }, model.Movies.Select(m => m.Title));
            for (var i = 0; !model.IsDetailReady && i < 200; i++) await Task.Delay(10, TestContext.Current.CancellationToken);
            Assert.True(model.IsDetailReady);

            var untouched = model.Movies.Where(movie => movie.Id != selected).ToArray();
            model.Title = "Zulu updated";
            await model.SaveCommand.ExecuteAsync(null);
            Assert.Equal(selected, model.SelectedMovie!.Id);
            Assert.Equal("Zulu updated", model.SelectedMovie.Title);
            Assert.Equal(untouched, model.Movies.Where(movie => movie.Id != selected));
            for (var i = 0; !model.IsDetailReady && i < 200; i++) await Task.Delay(10, TestContext.Current.CancellationToken);
            Assert.True(model.IsDetailReady);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
    }
}
