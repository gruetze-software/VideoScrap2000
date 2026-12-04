using MovieScrap2000;
using SkiaSharp;
using VideoScrap2000.Views;
using Xunit;

namespace VideoScrap2000.Tests;

public sealed class CastPortraitExportTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "VideoScrap-Cast-" + Guid.NewGuid().ToString("N"));
    public CastPortraitExportTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static byte[] Picture(int width, int height, SKEncodedImageFormat format = SKEncodedImageFormat.Jpeg)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Teal);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    [Theory]
    [InlineData(ArtworkProfile.Original, 900)]
    [InlineData(ArtworkProfile.Compact, 500)]
    [InlineData(ArtworkProfile.Balanced, 500)]
    public async Task DownloadsAndExportsEntireCastWithoutOpeningPortraitPreviews(ArtworkProfile profile, int width)
    {
        var source = Picture(900, 1350);
        var requests = new List<string>();
        var actors = new[]
        {
            new Actor { Name = "First Actor", Thumb = "https://image.tmdb.org/t/p/w185/first.jpg" },
            new Actor { Name = "Second Actor", Thumb = "https://image.tmdb.org/t/p/original/second.jpg" }
        };
        var unrelated = Path.Combine(folder, ".actors", "keep.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(unrelated)!);
        await File.WriteAllTextAsync(unrelated, "Keep", TestContext.Current.CancellationToken);
        await ArtworkOptimizer.OptimizeActorPortraitsAsync(folder, actors, profile, TestContext.Current.CancellationToken,
            (url, _) => { requests.Add(url); return Task.FromResult<byte[]?>(source); });
        Assert.Equal(2, requests.Count);
        Assert.All(requests, url => Assert.Contains("/original/", url));
        foreach (var actor in actors)
        {
            var path = Path.Combine(folder, actor.Thumb!);
            Assert.True(File.Exists(path));
            Assert.Equal(new Avalonia.PixelSize(width, width * 3 / 2), ArtworkDecoder.SourceSize(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken)));
            Assert.True(File.Exists(Path.Combine(folder, ".actors", actor.Name.Replace(' ', '_') + ".jpg")));
        }
        Assert.Equal("Keep", await File.ReadAllTextAsync(unrelated, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(ArtworkProfile.Original)]
    [InlineData(ArtworkProfile.Compact)]
    public async Task AlreadySizedCachedImageIsStillExportedToActorsFolder(ArtworkProfile profile)
    {
        var bytes = Picture(300, 450);
        var actor = new Actor { Name = "Cached Actor", ThumbData = bytes };
        await ArtworkOptimizer.OptimizeActorPortraitsAsync(folder, [actor], profile, TestContext.Current.CancellationToken);
        Assert.Equal(".actors/Cached_Actor.jpg", actor.Thumb);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(folder, actor.Thumb!), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task MissingRemotePortraitKeepsItsLinkAndDoesNotPreventSavingOtherPortraits()
    {
        var source = Picture(500, 750);
        var actors = new[] { new Actor { Name = "Missing", Thumb = "https://example.com/missing.jpg" },
            new Actor { Name = "Available", Thumb = "https://example.com/available.jpg" } };
        await ArtworkOptimizer.OptimizeActorPortraitsAsync(folder, actors, ArtworkProfile.Original, TestContext.Current.CancellationToken,
            (url, _) => url.Contains("missing") ? throw new HttpRequestException("Not found") : Task.FromResult<byte[]?>(source));
        Assert.Equal("https://example.com/missing.jpg", actors[0].Thumb);
        Assert.True(File.Exists(Path.Combine(folder, actors[1].Thumb!)));
    }

    [Fact]
    public async Task WebpSourceIsPreservedAlongsideKodiCompatibleNamedPng()
    {
        var source = Picture(500, 750, SKEncodedImageFormat.Webp);
        var actor = new Actor { Name = "Webp Actor", ThumbData = source };
        await ArtworkOptimizer.OptimizeActorPortraitsAsync(folder, [actor], ArtworkProfile.Original, TestContext.Current.CancellationToken);
        Assert.True(Actor.IsReplacementPortrait(actor.Thumb));
        Assert.Equal(source, await File.ReadAllBytesAsync(Path.Combine(folder, actor.Thumb!), TestContext.Current.CancellationToken));
        Assert.True(File.Exists(Path.Combine(folder, ".actors", "Webp_Actor.png")));
    }
}
