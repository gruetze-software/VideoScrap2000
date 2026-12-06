namespace MovieScrap2000;

public static class ArtworkFiles
{
    public static void RemoveNamed(string folder, IEnumerable<string> names, CancellationToken token)
    {
        var stems = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (stems.Any(name => string.IsNullOrWhiteSpace(name) || Path.GetFileName(name) != name || name is "." or ".."))
            throw new ArgumentException("Ungültiger Artwork-Dateiname.");
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(folder);
        foreach (var path in Directory.EnumerateFiles(folder))
        {
            token.ThrowIfCancellationRequested();
            if (stems.Contains(Path.GetFileNameWithoutExtension(path)) && Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".webp")
                File.Move(path, path + ".bak", true);
        }
    }

    public static IEnumerable<string> MovieStems(string video, string type)
    {
        if (!ImageTypes.AllTypes.Contains(type)) throw new ArgumentException("Unbekannter Bildtyp.");
        var suffix = type == ImageTypes.DiskArt ? "discart" : type.ToLowerInvariant();
        var legacy = type == ImageTypes.ClearLogo ? "logo" : suffix;
        if (string.IsNullOrEmpty(video)) return new[] { suffix, legacy }.Distinct(StringComparer.OrdinalIgnoreCase);
        return new[] { Path.GetFileNameWithoutExtension(video) + "-" + suffix, suffix,
            Path.GetFileNameWithoutExtension(video) + "-" + legacy, legacy, type.ToLowerInvariant() }.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    public static IEnumerable<string> SeriesStems(string key)
    {
        yield return key;
        if (key is "poster" or "fanart") yield return "tvshow-" + key;
        if (key.StartsWith("season-specials-", StringComparison.OrdinalIgnoreCase)) yield return "season00-" + key[16..];
    }
    public static Task SaveAsync(string folder, string videoName, ImageCacheItem image, CancellationToken token)
    {
        var suffix = image.Type switch
        {
            ImageTypes.Poster => "poster", ImageTypes.Fanart => "fanart", ImageTypes.ClearLogo => "clearlogo",
            ImageTypes.ClearArt => "clearart", ImageTypes.Banner => "banner", ImageTypes.Landscape => "landscape",
            ImageTypes.KeyArt => "keyart", ImageTypes.DiskArt => "discart", _ => throw new ArgumentException("Unbekannter Bildtyp.")
        };
        return SaveNamedAsync(folder, string.IsNullOrEmpty(videoName) ? suffix : videoName + "-" + suffix, image.Data, token);
    }

    public static async Task EnsureKodiMovieArtworkAsync(string folder, string video, CancellationToken token)
    {
        var basename = Path.GetFileNameWithoutExtension(video);
        var stem = string.IsNullOrEmpty(basename) ? "clearlogo" : basename + "-clearlogo";
        var extensions = new[] { ".png", ".jpg", ".jpeg", ".webp" };
        if (extensions.Any(extension => File.Exists(Path.Combine(folder, stem + extension)))) return;
        var legacy = new[] { basename + "-logo", "clearlogo", "logo" }
            .SelectMany(name => extensions.Select(extension => Path.Combine(folder, name + extension)))
            .FirstOrDefault(File.Exists);
        if (legacy is not null)
            await SaveNamedAsync(folder, stem, await File.ReadAllBytesAsync(legacy, token), token);
    }

    public static async Task<string> SaveNamedAsync(string folder, string name, byte[] bytes, CancellationToken token)
    {
        var extension = bytes.Length >= 8 && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ? ".png"
            : bytes.Length >= 3 && bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255 ? ".jpg"
            : bytes.Length >= 12 && System.Text.Encoding.ASCII.GetString(bytes, 0, 4) == "RIFF" && System.Text.Encoding.ASCII.GetString(bytes, 8, 4) == "WEBP" ? ".webp"
            : throw new InvalidDataException("Unterstützt werden PNG-, JPEG- und WebP-Bilder.");
        var stem = Path.Combine(folder, name);
        var path = stem + extension;
        using var timing = new TraceTiming($"[Artwork write] {path}; bytes={bytes.Length}");
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, token);
            token.ThrowIfCancellationRequested();
            foreach (var previous in new[] { ".jpg", ".jpeg", ".png", ".webp" }.Select(ext => stem + ext).Where(File.Exists))
            {
                if (previous == path) File.Copy(previous, previous + ".bak", true);
                else File.Move(previous, previous + ".bak", true);
            }
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return path;
    }

    public static async Task MigrateMovieNamesAsync(string folder, string video, MovieSourceMode mode,
        IReadOnlySet<string> changedTypes, IReadOnlySet<string> removedTypes, CancellationToken token)
    {
        var files = Directory.GetFiles(folder);
        foreach (var type in ImageTypes.AllTypes.Where(type => !removedTypes.Contains(type)))
        {
            token.ThrowIfCancellationRequested();
            var suffix = type == ImageTypes.DiskArt ? "discart" : type.ToLowerInvariant();
            var targetStem = mode == MovieSourceMode.Folder || string.IsNullOrEmpty(video) ? suffix : Path.GetFileNameWithoutExtension(video) + "-" + suffix;
            var stems = ArtworkFiles.MovieStems(video, type).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var candidates = files.Where(path => stems.Contains(Path.GetFileNameWithoutExtension(path)) &&
                Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".webp").ToArray();
            if (candidates.Length == 0 && string.IsNullOrEmpty(video))
            {
                var legacy = files.Where(path => stems.Any(stem => Path.GetFileNameWithoutExtension(path).EndsWith("-" + stem, StringComparison.OrdinalIgnoreCase)) &&
                    Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".webp").Take(2).ToArray();
                if (legacy.Length == 1) candidates = legacy;
            }
            var target = candidates.FirstOrDefault(path => Path.GetFileNameWithoutExtension(path).Equals(targetStem, StringComparison.OrdinalIgnoreCase));
            var source = changedTypes.Contains(type) ? target : MovieStems(video, type)
                .Select(stem => candidates.FirstOrDefault(path => Path.GetFileNameWithoutExtension(path).Equals(stem, StringComparison.OrdinalIgnoreCase)))
                .FirstOrDefault(path => path is not null) ?? (string.IsNullOrEmpty(video) && candidates.Length == 1 ? candidates[0] : null);
            if (source is null) continue;
            target ??= Path.Combine(folder, targetStem + Path.GetExtension(source));
            if (!LibrarySources.PathComparer.Equals(source, target))
                target = await SaveNamedAsync(folder, targetStem, await File.ReadAllBytesAsync(source, token), token);
            foreach (var oldPath in candidates.Where(path => !LibrarySources.PathComparer.Equals(path, target)))
                if (File.Exists(oldPath)) File.Move(oldPath, oldPath + ".bak", true);
        }
    }
}
