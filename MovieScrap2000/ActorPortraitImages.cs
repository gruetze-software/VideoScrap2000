using VideoScrap2000.Views;
using VideoScrap2000.ViewModels;

namespace VideoScrap2000;

internal sealed record ActorPortraitImage(byte[] Bytes, byte[] Source);

internal static class ActorPortraitImages
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(15) };

    internal static bool CheckSource(ActorEditor actor, ArtworkProfile profile) =>
        (!actor.PortraitSourceChecked || actor.PortraitProfile != profile)
        && !(profile == ArtworkProfile.Original && actor.PortraitOriginalData is not null);

    internal static string DownloadUrl(string path)
    {
        if (!Uri.TryCreate(path, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
            || !uri.Host.Equals("image.tmdb.org", StringComparison.OrdinalIgnoreCase)) return path;
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 4 && parts[0] == "t" && parts[1] == "p"
            ? "https://image.tmdb.org/t/p/original/" + string.Join('/', parts.Skip(3)) : path;
    }

    internal static async Task<ActorPortraitImage?> ReadAsync(string path, byte[]? cached, ArtworkProfile profile,
        bool checkSmallCache, CancellationToken token, Func<string, CancellationToken, Task<byte[]?>>? download = null)
    {
        var remote = Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
        var size = cached is { Length: > 0 } ? ArtworkDecoder.SourceSize(cached) : default;
        // Old releases cached w185 portraits. Fetch the same TMDb image at full
        // quality before applying the chosen profile; never upscale thumbnails.
        var upgrade = checkSmallCache && remote && uri!.Host.Equals("image.tmdb.org", StringComparison.OrdinalIgnoreCase)
            && cached is { Length: > 0 } && (size.Width < 500 || profile == ArtworkProfile.Original);
        var bytes = cached;
        if (remote && (bytes is not { Length: > 0 } || upgrade))
        {
            try
            {
                var url = DownloadUrl(path);
                var fetched = download is null ? await Client.GetByteArrayAsync(url, token) : await download(url, token);
                if (fetched is { Length: > 0 }) bytes = fetched;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException || ex is OperationCanceledException && !token.IsCancellationRequested)
            {
                if (bytes is not { Length: > 0 }) throw;
                System.Diagnostics.Trace.WriteLine(ex);
            }
        }
        if (bytes is not { Length: > 0 }) return null;
        var prepared = await Task.Run(() => ArtworkOptimizer.Optimize(bytes, "actor", profile).Bytes, token);
        return new(prepared, bytes);
    }
}
