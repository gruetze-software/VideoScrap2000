using System.Collections.Concurrent;
using System.Diagnostics;
using Avalonia.Headless.XUnit;
using Microsoft.Data.Sqlite;
using MovieScrap2000;
using VideoScrap2000.ViewModels;
using Xunit;

namespace VideoScrap2000.Tests;

public sealed class DiagnosticsTests
{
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
