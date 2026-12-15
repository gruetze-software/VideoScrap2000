using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MovieScrap2000;

public sealed record EpisodeRenameRequest(string VideoPath, string SeriesTitle, string EpisodeTitle,
    int? Season, int? Episode, bool HasMetadata);
public sealed record EpisodeFileRename(string Source, string Target);
public enum EpisodeRenameStatus { Ready, MissingMetadata, MultipleEpisodes, AlreadyNamed, MissingFile, Conflict, InvalidName }
public sealed record EpisodeRenameEntry(EpisodeRenameRequest Episode, string Target, EpisodeRenameStatus Status,
    IReadOnlyList<EpisodeFileRename> Files);
public sealed record EpisodeRenamePlan(IReadOnlyList<EpisodeRenameEntry> Entries)
{
    public IEnumerable<EpisodeFileRename> Files => Entries.SelectMany(entry => entry.Files);
    public bool CanApply => Entries.Any(entry => entry.Status == EpisodeRenameStatus.Ready)
        && Entries.All(entry => entry.Status is EpisodeRenameStatus.Ready or EpisodeRenameStatus.MissingMetadata
            or EpisodeRenameStatus.MultipleEpisodes or EpisodeRenameStatus.AlreadyNamed);
}

public static partial class EpisodeRenamer
{
    [GeneratedRegex(@"(?:S\d+E\d+|\d+x\d+)(?:[ ._-]*E\d+|[ ._-]*S\d+E\d+|[ ._-]*\d+x\d+|-\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MultipleEpisodes();

    public static EpisodeRenamePlan CreatePlan(IEnumerable<EpisodeRenameRequest> episodes)
    {
        var directories = new Dictionary<string, string[]>(LibrarySources.PathComparer);
        string[] Entries(string folder)
        {
            if (!directories.TryGetValue(folder, out var files))
                directories[folder] = files = Directory.GetFileSystemEntries(folder);
            return files;
        }
        var entries = episodes.Select(episode => CreateEntry(episode, Entries)).ToArray();
        var existingPaths = directories.Values.SelectMany(files => files).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index];
            if (entry.Status != EpisodeRenameStatus.Ready) continue;
            if (entry.Files.Any(file => !targets.Add(file.Target) || existingPaths.Contains(file.Target)))
                entries[index] = entry with { Status = EpisodeRenameStatus.Conflict };
        }
        return new(entries);
    }

    private static EpisodeRenameEntry CreateEntry(EpisodeRenameRequest episode, Func<string, string[]> entries)
    {
        EpisodeRenameEntry Skip(EpisodeRenameStatus status, string target = "") => new(episode, target, status, []);
        var source = Path.GetFullPath(episode.VideoPath);
        var stem = Path.GetFileNameWithoutExtension(source);
        if (!episode.HasMetadata || string.IsNullOrWhiteSpace(episode.SeriesTitle) || string.IsNullOrWhiteSpace(episode.EpisodeTitle)
            || episode.Season is null or < 0 || episode.Episode is null or <= 0
            || episode.EpisodeTitle == stem)
            return Skip(EpisodeRenameStatus.MissingMetadata);
        if (MultipleEpisodes().IsMatch(stem)) return Skip(EpisodeRenameStatus.MultipleEpisodes);
        if (!File.Exists(source)) return Skip(EpisodeRenameStatus.MissingFile);
        var series = CleanName(episode.SeriesTitle);
        var title = CleanName(episode.EpisodeTitle);
        if (series.Length == 0 || title.Length == 0) return Skip(EpisodeRenameStatus.InvalidName);
        var name = $"{series} - S{episode.Season:00}E{episode.Episode:00} - {title}";
        var folder = Path.GetDirectoryName(source)!;
        var target = Path.Combine(folder, name + Path.GetExtension(source));
        if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase)) return Skip(EpisodeRenameStatus.AlreadyNamed, target);
        var files = new List<EpisodeFileRename> { new(source, target) };
        var siblings = entries(folder);
        var longerVideoStems = siblings.Where(path => MovieManager.VideoExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
            .Select(Path.GetFileNameWithoutExtension).OfType<string>()
            .Where(other => other.Length > stem.Length && other.StartsWith(stem, StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (var sidecar in siblings)
        {
            var file = Path.GetFileName(sidecar);
            if (file.Length <= stem.Length || !file.StartsWith(stem, StringComparison.OrdinalIgnoreCase)) continue;
            if (longerVideoStems.Any(other => file.StartsWith(other + ".", StringComparison.OrdinalIgnoreCase)
                || file.StartsWith(other + "-", StringComparison.OrdinalIgnoreCase))) continue;
            var suffix = file[stem.Length..];
            // Only episode-specific sidecars; never move another video or shared season artwork.
            var extension = Path.GetExtension(file).ToLowerInvariant();
            var associated = suffix.Equals(".nfo", StringComparison.OrdinalIgnoreCase)
                || suffix.Equals(".nfo.bak", StringComparison.OrdinalIgnoreCase)
                || suffix.StartsWith('.') && extension is ".srt" or ".ass" or ".ssa" or ".sub" or ".idx" or ".vtt" or ".sup" or ".mka" or ".ac3" or ".dts"
                || (suffix.StartsWith('.') || suffix.StartsWith("-thumb.", StringComparison.OrdinalIgnoreCase)
                    || suffix.StartsWith("-poster.", StringComparison.OrdinalIgnoreCase)
                    || suffix.StartsWith("-fanart.", StringComparison.OrdinalIgnoreCase))
                    && extension is ".jpg" or ".jpeg" or ".png" or ".webp" or ".tbn";
            if (associated && !Directory.Exists(sidecar)) files.Add(new(sidecar, Path.Combine(folder, name + suffix)));
        }
        if (files.Any(file => Encoding.UTF8.GetByteCount(Path.GetFileName(file.Target)) > 255))
            return Skip(EpisodeRenameStatus.InvalidName, target);
        return new(episode, target, EpisodeRenameStatus.Ready, files);
    }

    private static string CleanName(string text) => new string(text.Trim().Select(character =>
        char.IsControl(character) || "<>:\"/\\|?*".Contains(character) ? '_' : character).ToArray()).TrimEnd(' ', '.');

    public static void Apply(EpisodeRenamePlan plan, CancellationToken token)
    {
        if (!plan.CanApply) throw new InvalidOperationException("The episode rename preview contains conflicts or no changes.");
        var files = plan.Files.ToArray();
        var existingPaths = files.Select(file => Path.GetDirectoryName(file.Source)!).Distinct(LibrarySources.PathComparer)
            .SelectMany(Directory.GetFileSystemEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Check the entire batch before moving anything; File.Move never overwrites a destination.
        using (new TraceTiming("[Rename] Preflight"))
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            if (!File.Exists(file.Source)) throw new FileNotFoundException("An episode file changed after the preview.", file.Source);
            if (existingPaths.Contains(file.Target)) throw new IOException($"The destination already exists: {file.Target}");
        }
        var moved = new List<EpisodeFileRename>();
        var rewritten = new List<(string Path, byte[] Original)>();
        System.Diagnostics.Trace.WriteLine($"[Rename] Episodes: started; files={files.Length}.");
        try
        {
            using (new TraceTiming("[Rename] Move files"))
            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();
                File.Move(file.Source, file.Target);
                moved.Add(file);
                System.Diagnostics.Trace.WriteLine($"[Rename] {file.Source} -> {file.Target}");
            }
            using (new TraceTiming("[Rename] Inspect NFO references"))
            foreach (var file in files.Where(file => Path.GetExtension(file.Target).Equals(".nfo", StringComparison.OrdinalIgnoreCase)))
            {
                token.ThrowIfCancellationRequested();
                using var timing = new TraceTiming($"[Rename] NFO {file.Target}");
                var original = File.ReadAllBytes(file.Target);
                using var reader = NfoXmlReader.Open(new MemoryStream(original, writable: false));
                var document = XDocument.Load(reader);
                var changed = false;
                foreach (var node in document.Descendants().Where(node => !node.HasElements
                    && node.Name.LocalName is "thumb" or "filenameandpath" or "filename" or "file"))
                {
                    if (Uri.TryCreate(node.Value, UriKind.Absolute, out var uri) && !uri.IsFile) continue;
                    var fileUri = node.Value.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && uri?.IsFile == true;
                    string reference;
                    try { reference = Path.GetFullPath(fileUri ? uri!.LocalPath : node.Value, Path.GetDirectoryName(file.Source)!); }
                    catch (ArgumentException) { continue; }
                    var replacement = files.FirstOrDefault(candidate => LibrarySources.PathComparer.Equals(reference, candidate.Source));
                    if (replacement is null) continue;
                    node.Value = fileUri ? new Uri(replacement.Target).AbsoluteUri : Path.IsPathRooted(node.Value)
                        ? replacement.Target : Path.GetRelativePath(Path.GetDirectoryName(file.Target)!, replacement.Target);
                    changed = true;
                }
                if (!changed) continue;
                rewritten.Add((file.Target, original));
                File.WriteAllText(file.Target, document.ToString(SaveOptions.DisableFormatting), new UTF8Encoding(false));
            }
            System.Diagnostics.Trace.WriteLine($"[Rename] Episodes: completed; files={moved.Count}, updated NFOs={rewritten.Count}.");
        }
        catch (Exception failure)
        {
            System.Diagnostics.Trace.WriteLine($"[Rename] Rolling back {moved.Count} files: {failure}");
            var errors = new List<Exception> { failure };
            foreach (var (path, original) in rewritten.AsEnumerable().Reverse())
                try { File.WriteAllBytes(path, original); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors.Add(ex); }
            foreach (var file in moved.AsEnumerable().Reverse())
                try { File.Move(file.Target, file.Source); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors.Add(ex); }
            if (errors.Count > 1) throw new AggregateException("Episode renaming failed and could not be completely rolled back. Check the listed paths.", errors);
            throw;
        }
    }
}
