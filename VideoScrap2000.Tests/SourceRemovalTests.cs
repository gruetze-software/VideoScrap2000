using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Microsoft.Data.Sqlite;
using MovieScrap2000;
using VideoScrap2000.ViewModels;
using VideoScrap2000.Views;
using Xunit;

namespace VideoScrap2000.Tests;

public sealed class SourceRemovalTests : IDisposable
{
    private readonly string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "VideoScrap2000-removal", Guid.NewGuid().ToString("N"))).FullName;

    [AvaloniaFact]
    public async Task RemovingASourceClearsOnlyItsCachedMoviesAndPreservesMediaFiles()
    {
        var token = TestContext.Current.CancellationToken;
        var kept = Directory.CreateDirectory(Path.Combine(root, "Kept")).FullName;
        var removed = Directory.CreateDirectory(Path.Combine(root, "Removed")).FullName;
        var nfo = Path.Combine(removed, "movie.nfo");
        await File.WriteAllTextAsync(nfo, "<movie><title>Local metadata</title></movie>", token);
        var database = new DatabaseManager(Path.Combine(root, "cache.sqlite"));
        await database.InitializeDatabaseAsync();
        using var metadata = new MetadataService(database);
        await metadata.SaveMovieAsync(new Movie { Title = "Kept" }, kept, "", false, token, writeFiles: false);
        await metadata.SaveMovieAsync(new Movie { Title = "Removed" }, removed, "", false, token, writeFiles: false);
        var settings = new AppSettings { MovieFolders = [kept], Theme = "Light", ArtworkOptimizationProfile = 1 };
        using var model = new MainViewModel(database, settings);
        await model.RemoveUnconfiguredCachedMoviesAsync();
        Assert.Equal("Kept", Assert.Single(await metadata.LoadMoviesAsync()).Title);
        Assert.Equal("<movie><title>Local metadata</title></movie>", await File.ReadAllTextAsync(nfo, token));
        Assert.Equal("Light", settings.Theme);
        Assert.Equal(1, settings.ArtworkOptimizationProfile);
    }

    [AvaloniaFact]
    public void RemoveAndReaddInTheSameSettingsDialogResetsOnlyThatSourcesExpertMode()
    {
        var second = Path.Combine(root, "Second");
        using var model = new MainViewModel(settings: new AppSettings
        {
            MovieFolders = [root, second], MovieSourceModes = new()
            {
                [root] = MovieSourceMode.Folder, [second] = MovieSourceMode.Folder
            }
        });
        var window = new SettingsWindow(model);
        window.Show();
        try
        {
            var draft = Assert.IsType<SettingsViewModel>(window.DataContext);
            var list = window.FindControl<ListBox>("MovieSources")!;
            list.SelectedIndex = 0;
            list.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Delete });
            Assert.DoesNotContain(root, draft.MovieFolders);
            Assert.False(draft.MovieSourceModes.ContainsKey(root));
            Assert.Equal(MovieSourceMode.Folder, draft.MovieSourceModes[second]);
            draft.MovieFolders.Add(root);
            draft.SelectedMovieFolder = root;
            Assert.True(draft.IsFileBasedMovieSource);
            Assert.Equal(MovieSourceMode.Folder, model.MovieSourceModes[root]); // Cancel preserves persisted settings.
        }
        finally { window.Close(); }
    }

    [Fact]
    public void SavedFolderBookmarkSurvivesSourceNormalizationAndRestart()
    {
        var pickerPath = root + Path.DirectorySeparatorChar;
        var bookmark = "persisted-bookmark";
        MacFolderAccess.Release();
        try
        {
            // Existing picker bookmarks can retain the trailing slash that source settings remove.
            var stored = new Dictionary<string, string> { [pickerPath] = bookmark };
            MacFolderAccess.LoadBookmarks(stored);
            MacFolderAccess.ForgetUnconfigured([root]);
            Assert.Equal(bookmark, MacFolderAccess.FindBookmark(root));
            Assert.Equal(bookmark, MacFolderAccess.FindBookmark(pickerPath));
            MacFolderAccess.Release();
            // A second launch reloads persisted entries before applying the same source list.
            MacFolderAccess.LoadBookmarks(stored);
            MacFolderAccess.ForgetUnconfigured([pickerPath]);
            Assert.Equal(bookmark, MacFolderAccess.FindBookmark(root));
            MacFolderAccess.ForgetUnconfigured([]);
            Assert.Null(MacFolderAccess.FindBookmark(root));
        }
        finally { MacFolderAccess.Release(); }
    }

    [Fact]
    public void MacBookmarkDecoderAcceptsOnlyTheKnownNativeFormat()
    {
        byte[] bytes = [.. "ava.v1.macOS"u8.ToArray(), 0, 0, 0, 0, 1, 2, 3];
        Assert.Equal(new byte[] { 1, 2, 3 }, MacSecurityScope.DecodeBookmark(Convert.ToBase64String(bytes)));
        Assert.Throws<InvalidDataException>(() => MacSecurityScope.DecodeBookmark(Convert.ToBase64String("ava.v1.bcl"u8)));
        Assert.Throws<FormatException>(() => MacSecurityScope.DecodeBookmark("!invalid!"));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(root, true);
    }
}
