using System.Collections.Concurrent;
using System.Diagnostics;
using Avalonia.Headless.XUnit;
using Microsoft.Data.Sqlite;
using MovieScrap2000;
using VideoScrap2000.ViewModels;
using VideoScrap2000;
using Xunit;

namespace VideoScrap2000.Tests;

public sealed class DiagnosticsTests
{
    [Fact]
    public async Task ProtocolIsBoundedRedactsCredentialsAndExportsUtf8()
    {
        using var protocol = new DebugProtocol(400);
        protocol.WriteLine(new string('x', 390));
        protocol.WriteLine("GET ?api_key=SECRET1&token=SECRET2 Authorization: Bearer SECRET3");
        protocol.WriteLine("[Save] Grüße; finished in 37 ms.");
        var snapshot = protocol.Snapshot();
        Assert.DoesNotContain(new string('x', 390), snapshot);
        Assert.DoesNotContain("SECRET", snapshot);
        Assert.Contains("api_key=[redacted]&token=[redacted]", snapshot);
        Assert.Contains("Bearer [redacted]", snapshot);
        using var stream = new MemoryStream();
        await stream.WriteAsync(new byte[5000], TestContext.Current.CancellationToken);
        await protocol.ExportAsync(stream);
        var output = System.Text.Encoding.UTF8.GetString(stream.ToArray());
        Assert.Contains("Grüße", output);
        Assert.Contains("VideoScrap 2000", output);
        Assert.DoesNotContain('\0', output);
        Assert.True(stream.Length < 5000);
    }

    [AvaloniaFact]
    public async Task SavingAChangedPortraitTracesIndividualSavePhasesAndWrites()
    {
        var token = TestContext.Current.CancellationToken;
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "VideoScrap2000-save-trace", Guid.NewGuid().ToString("N"))).FullName;
        using var listener = new CaptureListener();
        Trace.Listeners.Add(listener);
        try
        {
            var database = new DatabaseManager(Path.Combine(root, "cache.sqlite"));
            await database.InitializeDatabaseAsync();
            using var metadata = new MetadataService(database);
            var video = Path.Combine(root, "Film.mkv");
            await File.WriteAllBytesAsync(video, [], token);
            await metadata.SaveMovieAsync(new Movie { Title = "Film", Actors = [new Actor { Name = "Actor" }] }, root, video, false, token);
            using var model = new MainViewModel(database, new AppSettings());
            await model.ReloadAsync(token);
            await model.ArtworkLoadingTask;
            using var bitmap = new SkiaSharp.SKBitmap(20, 30);
            bitmap.Erase(SkiaSharp.SKColors.Red);
            using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
            using var bytes = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            model.Actors[0].ThumbData = bytes.ToArray();
            model.Actors[0].HasPendingPortrait = true;
            await model.SaveCommand.ExecuteAsync(null);
            await model.ArtworkLoadingTask;
            var output = string.Join('\n', listener.Lines);
            foreach (var phase in new[] { "Wait for media analysis", "Resolve video path", "Read missing media details", "Ensure Kodi clearlogo", "Cast portraits", "NFO, artwork and database", "NFO file", "Movie artwork files", "Database transaction", "Reload saved movie" })
            {
                Assert.Contains($"[Save] {phase}: started.", output);
                Assert.Contains($"[Save] {phase}: finished in", output);
            }
            Assert.Contains("changed portraits=1", output);
            Assert.Contains("[Artwork write]", output);
            Assert.Contains("[Cast] Kodi copy Actor", output);
            Assert.Contains("[Cast] Reusing saved portrait bytes for Kodi copy: Actor.", output);
            Assert.True(File.Exists(Path.Combine(root, ".actors", "Actor.png")));
            Assert.Equal(video, model.SelectedVideoPath);
            model.SelectedMovie = null;
            Assert.Empty(model.SelectedVideoPath);
            Assert.Empty(model.SelectedFolderPath);
        }
        finally
        {
            Trace.Listeners.Remove(listener);
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, true);
        }
    }

    [AvaloniaFact]
    public async Task DatabaseAndMainOperationsAreTracedWithoutSqlDumps()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "VideoScrap2000-trace", Guid.NewGuid().ToString("N"))).FullName;
        using var listener = new CaptureListener();
        Trace.Listeners.Add(listener);
        try
        {
            var database = new DatabaseManager(Path.Combine(root, "cache.sqlite"));
            await database.InitializeDatabaseAsync();
            var seriesRoot = Directory.CreateDirectory(Path.Combine(root, "series")).FullName;
            var showFolder = Directory.CreateDirectory(Path.Combine(seriesRoot, "Example")).FullName;
            await File.WriteAllTextAsync(Path.Combine(showFolder, "tvshow.nfo"), "<tvshow><title>Example</title></tvshow>", TestContext.Current.CancellationToken);
            using var model = new MainViewModel(database, new AppSettings { SeriesFolders = [seriesRoot] });
            await model.RunAsync(_ => Task.CompletedTask, reloadAfterCancellation: false);
            await model.ReloadAsync(TestContext.Current.CancellationToken);
            await model.Series.ScanAsync();
            var output = string.Join('\n', listener.Lines);
            Assert.Contains("[Database] Initializing cache.", output);
            Assert.Contains("[Database] Cache ready; schema", output);
            Assert.Contains(nameof(DatabaseAndMainOperationsAreTracedWithoutSqlDumps) + ": started.", output);
            Assert.Contains(nameof(DatabaseAndMainOperationsAreTracedWithoutSqlDumps) + ": completed in", output);
            Assert.Contains("[Library] Loading cached movies: started.", output);
            Assert.Contains("[Library] Loading cached movies: completed; entries=0.", output);
            Assert.Contains("[Scan] Series: started; sources=1.", output);
            Assert.Contains("[Scan] Series: completed; entries=1, episodes=0, errors=0.", output);
            Assert.DoesNotContain("CREATE TABLE", output, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("SQL:", output);
            Assert.DoesNotContain("Params:", output);
        }
        finally
        {
            Trace.Listeners.Remove(listener);
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, true);
        }
    }

    private sealed class CaptureListener : TraceListener
    {
        public ConcurrentQueue<string> Lines { get; } = new();
        public override bool IsThreadSafe => true;
        public override void Write(string? message) => Lines.Enqueue(message ?? "");
        public override void WriteLine(string? message) => Lines.Enqueue(message ?? "");
    }
}
