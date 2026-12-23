using Microsoft.Data.Sqlite;
using MovieScrap2000;
using Xunit;

namespace VideoScrap2000.Tests;

public sealed class MovieVideoReplacementTests
{
    [Theory]
    [InlineData(false, 1, true)]
    [InlineData(false, 2, false)]
    [InlineData(false, 0, false)]
    [InlineData(true, 1, false)]
    public async Task ReplacementPreservesMetadataAndOnlyClearsTechnicalDataWhenUnambiguous(bool keepOld, int replacements, bool changed)
    {
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var token = TestContext.Current.CancellationToken;
            var database = new DatabaseManager(Path.Combine(folder, "cache.sqlite"));
            await database.InitializeDatabaseAsync();
            using var metadata = new MetadataService(database);
            var old = Path.Combine(folder, "old.mkv");
            await File.WriteAllBytesAsync(old, [0], token);
            await metadata.SaveMovieAsync(new Movie
            {
                Title = "Lucy", Plot = "Keep this plot", TmdbId = "240832",
                Actors = [new Actor { Name = "Actor", TmdbId = 123, Role = "Lucy", Order = 0 }],
                FileInfo = new() { StreamDetails = new() { VideoStream = new() { Width = 1920, Height = 1080 } } }
            }, folder, old, false, token, writeFiles: false);
            if (!keepOld) File.Delete(old);
            for (var i = 0; i < replacements; i++)
                await File.WriteAllBytesAsync(Path.Combine(folder, $"new{i}.MKV"), [0], token);
            await File.WriteAllTextAsync(Path.Combine(folder, "poster.jpg"), "unrelated", token);
            var movie = Assert.Single(await metadata.LoadMoviesAsync());
            var result = await metadata.ReconcileMovieVideoPathAsync(movie.Id, folder, token);
            Assert.Equal(changed, result is not null);
            var reloaded = Assert.Single(await metadata.LoadMoviesAsync());
            Assert.Equal(changed ? Path.Combine(folder, "new0.MKV") : old, reloaded.VideoFilePath);
            await reloaded.LoadFullDetailsAsync(metadata, TestContext.Current.CancellationToken);
            Assert.Equal("Lucy", reloaded.FullMovieNFO!.Title);
            Assert.Equal("Keep this plot", reloaded.FullMovieNFO.Plot);
            Assert.Equal("240832", reloaded.FullMovieNFO.TmdbId);
            Assert.Equal(123, Assert.Single(reloaded.Actors!).TmdbId);
            Assert.Equal(changed, reloaded.FullMovieNFO.FileInfo is null);
            Assert.Null(await metadata.ReconcileMovieVideoPathAsync(movie.Id, folder, token));
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(folder, true); }
    }
}
