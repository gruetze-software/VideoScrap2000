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

    internal static void Retain() => users++;

    internal static async Task RestoreAsync(IStorageProvider storage, IEnumerable<string> configuredFolders)
    {
        if (!ReleaseUpdateCheck.IsMacAppStore) return;
        if (File.Exists(FilePath))
            foreach (var entry in JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(FilePath)) ?? [])
                Bookmarks[entry.Key] = entry.Value;
        var errors = new List<string>();
        foreach (var path in configuredFolders.Distinct(StringComparer.Ordinal))
        {
            try
            {
                if (OpenScopes.ContainsKey(path)) continue;
                if (!Bookmarks.TryGetValue(path, out var bookmark) ||
                    string.IsNullOrEmpty(bookmark))
                {
                    errors.Add(path);
                    continue;
                }
                var scope = MacSecurityScope.Open(bookmark);
                try
                {
                    using var folder = await storage.OpenFolderBookmarkAsync(bookmark);
                    if (folder is null) throw new IOException(path);
                    OpenScopes[path] = scope;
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
        if (!ReleaseUpdateCheck.IsMacAppStore || folder.TryGetLocalPath() is not { } path) return;
        var bookmark = await folder.SaveBookmarkAsync();
        if (string.IsNullOrEmpty(bookmark))
            throw new IOException(Localization.Locale.T("Der Ordnerzugriff konnte nicht dauerhaft gespeichert werden."));
        var scope = MacSecurityScope.Open(bookmark);
        if (OpenScopes.Remove(path, out var previous)) previous.Dispose();
        OpenScopes[path] = scope;
        Bookmarks[path] = bookmark;
        await SaveBookmarksAsync();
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
        if (!ReleaseUpdateCheck.IsMacAppStore) return;
        var configured = configuredFolders.ToHashSet(StringComparer.Ordinal);
        foreach (var path in Bookmarks.Keys.Where(path => !configured.Contains(path)).ToArray())
        {
            Bookmarks.Remove(path);
            if (OpenScopes.Remove(path, out var scope)) scope.Dispose();
        }
        await SaveBookmarksAsync();
    }
}
