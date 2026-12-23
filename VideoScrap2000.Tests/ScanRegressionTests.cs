using Microsoft.Data.Sqlite;
using MovieScrap2000;
using Xunit;
using Avalonia.Headless.XUnit;
using VideoScrap2000.ViewModels;

namespace VideoScrap2000.Tests;

public sealed class ScanRegressionTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "VideoScrap2000-scan", Guid.NewGuid().ToString("N"));
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    public ScanRegressionTests() => Directory.CreateDirectory(root);

    [AvaloniaFact]
    public async Task ScrapingHintIsLocalizedWithoutBecomingMovieMetadata()
    {
        const string legacyHint = "Metadaten müssen noch durch Scraping geladen werden.";
        var token = TestContext.Current.CancellationToken;
        var library = Directory.CreateDirectory(Path.Combine(root, "library")).FullName;
        var fresh = Directory.CreateDirectory(Path.Combine(library, "Fresh")).FullName;
        var legacy = Directory.CreateDirectory(Path.Combine(library, "Legacy")).FullName;
        var real = Directory.CreateDirectory(Path.Combine(library, "Real")).FullName;
        foreach (var folder in new[] { fresh, legacy, real })
            await File.WriteAllBytesAsync(Path.Combine(folder, "video.mkv"), [], token);
        await File.WriteAllTextAsync(Path.Combine(legacy, "movie.nfo"), $"<movie><title>Legacy</title><plot>{legacyHint}</plot></movie>", token);
        await File.WriteAllTextAsync(Path.Combine(real, "movie.nfo"), "<movie><title>Real</title><plot>Eine echte deutsche Inhaltsangabe.</plot></movie>", token);
        var database = new DatabaseManager(Path.Combine(root, "hint.sqlite"));
        await database.InitializeDatabaseAsync();
        using var metadata = new MetadataService(database);
        await new MovieManager(metadata).ScanDirectoryAsync(library, token);
        using var model = new MainViewModel(database, new AppSettings { MovieFolders = [library], Language = "en" });
        await model.ReloadAsync(token);
        await model.ArtworkLoadingTask;
        foreach (var folder in new[] { fresh, legacy })
        {
            model.SelectedMovie = model.Movies.Single(movie => movie.FolderPath == folder);
            await model.ArtworkLoadingTask;
            Assert.Empty(model.Plot);
            Assert.Equal("Use Find metadata to load this movie's details.", model.PlotPlaceholder);
        }
        model.ApplyInterfaceLanguage("de");
        Assert.Equal(legacyHint, model.PlotPlaceholder);
        model.ApplyInterfaceLanguage("en");
        model.SelectedMovie = model.Movies.Single(movie => movie.FolderPath == real);
        await model.ArtworkLoadingTask;
        Assert.Equal("Eine echte deutsche Inhaltsangabe.", model.Plot);
        Assert.Empty(model.PlotPlaceholder);
        var placeholder = (await metadata.LoadMoviesAsync()).Single(movie => movie.FolderPath == fresh);
        await placeholder.LoadFullDetailsAsync(metadata, TestContext.Current.CancellationToken);
        Assert.True(string.IsNullOrEmpty(placeholder.FullMovieNFO!.Plot));
    }

    [AvaloniaFact]
    public async Task ScanUsesFolderTitleForNewMoviesAndReloadKeepsSavedNames()
    {
        var database = new DatabaseManager(Path.Combine(root, "cache.sqlite"));
        await database.InitializeDatabaseAsync();
        using var metadata = new MetadataService(database);
        var library = Path.Combine(root, "library");
        var newFolder = Directory.CreateDirectory(Path.Combine(library, "Avatar (2009) [4K]")).FullName;
        var existingFolder = Directory.CreateDirectory(Path.Combine(library, "Existing Folder (2010)")).FullName;
        var newVideo = Path.Combine(newFolder, "movie.mkv");
        var existingVideo = Path.Combine(existingFolder, "Different Title (2011).mkv");
        await File.WriteAllBytesAsync(newVideo, [0], Ct);
        await File.WriteAllBytesAsync(existingVideo, [0], Ct);
        await metadata.SaveMovieAsync(new Movie { Title = "Saved Title", Year = "2001" }, existingFolder, existingVideo, true, Ct, writeFiles: false);

        var scanner = new MovieManager(metadata);
        await scanner.ScanDirectoryAsync(library, Ct);
        Assert.Equal(0, scanner.ScanErrors);

        using var model = new MainViewModel(database, new AppSettings { MovieFolders = [library] });
        await model.ReloadAsync(Ct);
        await model.ArtworkLoadingTask;
        Assert.Collection(model.Movies.OrderBy(movie => movie.Title),
            movie => Assert.Equal(("Avatar", "2009", newVideo), (movie.Title, movie.Year, movie.VideoFilePath)),
            movie => Assert.Equal(("Saved Title", "2001", existingVideo), (movie.Title, movie.Year, movie.VideoFilePath)));
        Assert.Equal(newVideo, Assert.Single(Directory.GetFiles(newFolder)));
        Assert.Equal(existingVideo, Assert.Single(Directory.GetFiles(existingFolder)));
    }

    [Theory]
    [InlineData("tt1234567")]
    [InlineData("")]
    public async Task VersionsInDifferentFoldersRemainIndependent(string imdb)
    {
        var database = new DatabaseManager(Path.Combine(root, "cache.sqlite"));
        await database.InitializeDatabaseAsync();
        using var metadata = new MetadataService(database);
        var library = Path.Combine(root, "library");
        foreach (var edition in new[] { "Theatrical", "Extended" })
        {
            var folder = Path.Combine(library, edition);
            Directory.CreateDirectory(folder);
            await File.WriteAllBytesAsync(Path.Combine(folder, "Film.mkv"), [0], Ct);
            await File.WriteAllTextAsync(Path.Combine(folder, "movie.nfo"),
                $"<movie><title>Same movie</title><plot>{edition}</plot><uniqueid type=\"imdb\">{imdb}</uniqueid></movie>", Ct);
        }
        var scanner = new MovieManager(metadata);
        await scanner.ScanDirectoryAsync(library, Ct);
        await scanner.ScanDirectoryAsync(library, Ct);
        Assert.Equal(0, scanner.ScanErrors);
        var movies = await metadata.LoadMoviesAsync();
        Assert.Equal(2, movies.Count);
        Assert.Equal(2, movies.Select(m => m.Id).Distinct().Count());
        foreach (var movie in movies)
        {
            await movie.LoadFullDetailsAsync(metadata, TestContext.Current.CancellationToken);
            Assert.Equal(Path.GetFileName(movie.FolderPath), movie.FullMovieNFO!.Plot);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LegacyCacheMigrationPreservesIdsRelationshipsAndImages(bool uniqueImdb)
    {
        var database = new DatabaseManager(Path.Combine(root, "legacy.sqlite"));
        await database.InitializeDatabaseAsync();
        using var metadata = new MetadataService(database);
        var nfo = new Movie { Title = "Existing", Actors = [new Actor { Name = "Actor", ThumbData = [1, 2, 3] }] };
        await metadata.SaveMovieAsync(nfo, root, Path.Combine(root, "film.mkv"), false, Ct, writeFiles: false);
        var id = await metadata.CheckMovieExistsAsync(root, Ct);
        await database.ExecuteAsync(async connection =>
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT sql FROM sqlite_master WHERE name='Movie';";
            var schema = (string)(await command.ExecuteScalarAsync())!;
            var legacySchema = System.Text.RegularExpressions.Regex.Replace(schema,
                @"^CREATE TABLE\s+(?:IF NOT EXISTS\s+)?Movie", "CREATE TABLE Movie_legacy");
            if (uniqueImdb) legacySchema = legacySchema.Replace("ImdbId TEXT,", "ImdbId TEXT UNIQUE,");
            command.CommandText = "PRAGMA foreign_keys=OFF;" + legacySchema + "; INSERT INTO Movie_legacy SELECT * FROM Movie; DROP TABLE Movie; ALTER TABLE Movie_legacy RENAME TO Movie; PRAGMA foreign_keys=ON;";
            await command.ExecuteNonQueryAsync();
            command.CommandText = "INSERT INTO ImageCache(MovieId,Type,Data) VALUES(@id,'Poster',X'010203');";
            command.Parameters.AddWithValue("@id", id);
            await command.ExecuteNonQueryAsync();
            command.CommandText = "ALTER TABLE Movie DROP COLUMN NfoCreatedAtUtc; PRAGMA user_version=1;";
            await command.ExecuteNonQueryAsync();
        }, Ct);
        await database.InitializeDatabaseAsync();
        await database.InitializeDatabaseAsync();
        var movie = Assert.Single(await metadata.LoadMoviesAsync());
        Assert.Equal(id, movie.Id);
        await movie.LoadFullDetailsAsync(metadata, TestContext.Current.CancellationToken);
        var actor = Assert.Single(movie.Actors!);
        Assert.Equal(new byte[] { 1, 2, 3 }, await metadata.GetActorPictureAsync(actor.Id, Ct));
        await database.ExecuteAsync(async connection =>
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM ImageCache WHERE MovieId=@id;";
            command.Parameters.AddWithValue("@id", id);
            Assert.Equal(1L, await command.ExecuteScalarAsync());
            command.CommandText = "PRAGMA foreign_key_check;";
            using var reader = await command.ExecuteReaderAsync();
            Assert.False(await reader.ReadAsync());
        }, Ct);
        await database.ExecuteAsync(async connection =>
        {
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE Movie SET ImdbId='tt123'; INSERT INTO Movie(ImdbId,Title,FolderPath,DateAdded,DateModified) VALUES('tt123','Other','other','2026-01-01','2026-01-01');";
            await command.ExecuteNonQueryAsync();
        }, Ct);
        Assert.Equal(2, (await metadata.LoadMoviesAsync()).Count);
    }

    [Theory]
    [InlineData(12)]
    [InlineData(680)]
    public async Task ScanDoesNotDownloadActorImagesAndReportsEveryFolderInOrder(int folderCount)
    {
        var database = new DatabaseManager(Path.Combine(root, "cache.sqlite"));
        await database.InitializeDatabaseAsync();
        using var handler = new CountingHandler();
        using var client = new HttpClient(handler);
        using var metadata = new MetadataService(database, client);
        var library = Path.Combine(root, "library");
        for (var i = 0; i < folderCount; i++)
        {
            var folder = Path.Combine(library, $"Film{i}");
            Directory.CreateDirectory(folder);
            await File.WriteAllBytesAsync(Path.Combine(folder, "film.mkv"), [0], Ct);
            await File.WriteAllTextAsync(Path.Combine(folder, "movie.nfo"),
                $"<movie><title>Film{i}</title><actor><name>Actor{i}</name><thumb>https://images.example/{i}.jpg</thumb></actor></movie>", Ct);
        }
        var scanner = new MovieManager(metadata);
        var progress = new List<ScanProgress>();
        scanner.DetailedProgress += (_, value) => progress.Add(value);
        await scanner.ScanDirectoryAsync(library, Ct);
        await scanner.ScanDirectoryAsync(library, Ct);
        Assert.Equal(0, scanner.ScanErrors);
        Assert.Equal(0, handler.Requests);
        Assert.Equal(Enumerable.Range(0, folderCount + 1).Concat(Enumerable.Range(0, folderCount + 1)), progress.Select(p => p.Completed));
        Assert.All(progress, p => Assert.Equal(folderCount, p.Total));
        Assert.Equal(folderCount, (await metadata.LoadMoviesAsync()).Count);
        var movie = (await metadata.LoadMoviesAsync())[0];
        await movie.LoadFullDetailsAsync(metadata, TestContext.Current.CancellationToken);
        Assert.StartsWith("https://images.example/", Assert.Single(movie.Actors!).Thumb);
    }

    private sealed class CountingHandler : HttpMessageHandler
    {
        public int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Requests);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent([1]) });
        }
    }

    [AvaloniaFact]
    public async Task PortraitLoadedOnDemandIsCachedForLaterSelections()
    {
        var database = new DatabaseManager(Path.Combine(root, "cache.sqlite"));
        await database.InitializeDatabaseAsync();
        using var metadata = new MetadataService(database);
        var portraitPath = Path.Combine(root, "portrait.png");
        using (var bitmap = new SkiaSharp.SKBitmap(2, 2))
        {
            bitmap.Erase(SkiaSharp.SKColors.Red);
            using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
            using var encoded = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            await File.WriteAllBytesAsync(portraitPath, encoded.ToArray(), Ct);
        }
        var movie = new Movie { Title = "Portrait", Actors = [new Actor { Name = "Example", Thumb = "portrait.png" }] };
        await metadata.SaveMovieAsync(movie, root, Path.Combine(root, "movie.mkv"), false, Ct, writeFiles: false);
        using var model = new MainViewModel(database, new AppSettings { Language = VideoScrap2000.Localization.Locale.IsEnglish ? "en" : "de" });
        await model.InitializeAsync();
        await model.ArtworkLoadingTask;
        var actor = Assert.Single(model.Actors);
        var firstPath = await model.GetActorOpenPathAsync(actor);
        Assert.NotNull(firstPath);
        Assert.NotNull(await metadata.GetActorPictureAsync(actor.Id, Ct));
        File.Delete(portraitPath);
        model.SelectedActor = null;
        actor.ThumbData = null;
        var secondPath = await model.GetActorOpenPathAsync(actor);
        Assert.NotNull(secondPath);
        Assert.NotNull(model.ActorPhoto);
        File.Delete(firstPath);
        File.Delete(secondPath);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(root, true);
    }
}
