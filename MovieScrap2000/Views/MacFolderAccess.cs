using Avalonia.Platform.Storage;
using MovieScrap2000;
using System.Text.Json;

namespace VideoScrap2000.Views;

internal static class MacFolderAccess
{
    private static readonly Dictionary<string, IDisposable> OpenScopes = [];
    private static readonly Dictionary<string, string> Bookmarks = [];
    private static int users;
    private static string FilePath => Path.Combine(Utils.GetOptionsPath(), "folder-bookmarks.json");
    private static bool IsMacAppStore => OperatingSystem.IsMacOS() &&
        (File.Exists(Path.Combine(AppContext.BaseDirectory, "..", "Resources", "mac-app-store")) ||
         File.Exists(Path.Combine(AppContext.BaseDirectory, "..", "_MASReceipt", "receipt")));

    internal static void Retain() => users++;

    private static string NormalizePath(string path) => LibrarySources.Normalize([path])[0];

    internal static void LoadBookmarks(IEnumerable<KeyValuePair<string, string>> entries)
    {
        foreach (var entry in entries) Bookmarks[NormalizePath(entry.Key)] = entry.Value;
    }

    internal static string? FindBookmark(string path) => Bookmarks.GetValueOrDefault(NormalizePath(path));

    internal static async Task RestoreAsync(IStorageProvider storage, IEnumerable<string> configuredFolders)
    {
        System.Diagnostics.Trace.WriteLine($"[Folder access] Restore: Store={IsMacAppStore}; bookmark file={FilePath}; exists={File.Exists(FilePath)}.");
        if (!IsMacAppStore) return;
        if (File.Exists(FilePath))
            LoadBookmarks(JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(FilePath)) ?? []);
        System.Diagnostics.Trace.WriteLine($"[Folder access] Loaded bookmarks: {Bookmarks.Count}.");
        var errors = new List<string>();
        foreach (var path in LibrarySources.Normalize(configuredFolders))
        {
            try
            {
                if (OpenScopes.ContainsKey(path)) continue;
                var bookmark = FindBookmark(path);
                if (string.IsNullOrEmpty(bookmark))
                {
                    System.Diagnostics.Trace.WriteLine($"[Folder access] No saved bookmark: {path}");
                    errors.Add(path);
                    continue;
                }
                var scope = MacSecurityScope.Open(bookmark);
                try
                {
                    using var folder = await storage.OpenFolderBookmarkAsync(bookmark);
                    if (folder is null) throw new IOException(path);
                    OpenScopes[path] = scope;
                    System.Diagnostics.Trace.WriteLine($"[Folder access] Restored scope: {path}");
                }
                catch { scope.Dispose(); throw; }
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex); errors.Add(path); }
        }
        if (errors.Count > 0)
            throw new IOException(Localization.Locale.T("Bitte diese Ordner in den Einstellungen erneut auswählen:") +
                Environment.NewLine + string.Join(Environment.NewLine, errors));
    }

    internal static async Task RememberAsync(IStorageFolder folder)
    {
        if (!IsMacAppStore || folder.TryGetLocalPath() is not { } path) return;
        path = NormalizePath(path);
        var bookmark = await folder.SaveBookmarkAsync();
        if (string.IsNullOrEmpty(bookmark))
            throw new IOException(Localization.Locale.T("Der Ordnerzugriff konnte nicht dauerhaft gespeichert werden."));
        var scope = MacSecurityScope.Open(bookmark);
        if (OpenScopes.Remove(path, out var previous)) previous.Dispose();
        OpenScopes[path] = scope;
        Bookmarks[path] = bookmark;
        await SaveBookmarksAsync();
        System.Diagnostics.Trace.WriteLine($"[Folder access] Saved bookmark and activated scope: {path}");
    }

    private static async Task SaveBookmarksAsync()
    {
        var temporary = FilePath + ".tmp";
        await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(Bookmarks));
        if (OperatingSystem.IsMacOS())
            File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(temporary, FilePath, true);
    }

    internal static void Release()
    {
        if (users > 0 && --users > 0) return;
        foreach (var scope in OpenScopes.Values) scope.Dispose();
        OpenScopes.Clear();
        Bookmarks.Clear();
    }

    internal static async Task ForgetUnconfiguredAsync(IEnumerable<string> configuredFolders)
    {
        if (!IsMacAppStore) return;
        ForgetUnconfigured(configuredFolders);
        await SaveBookmarksAsync();
    }

    internal static void ForgetUnconfigured(IEnumerable<string> configuredFolders)
    {
        var configured = LibrarySources.Normalize(configuredFolders).ToHashSet(StringComparer.Ordinal);
        foreach (var path in Bookmarks.Keys.Where(path => !configured.Contains(path)).ToArray())
        {
            Bookmarks.Remove(path);
            if (OpenScopes.Remove(path, out var scope)) scope.Dispose();
            System.Diagnostics.Trace.WriteLine($"[Folder access] Removed unused bookmark: {path}");
        }
    }
}
