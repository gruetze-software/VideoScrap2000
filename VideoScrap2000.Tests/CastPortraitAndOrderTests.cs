using System.Collections.ObjectModel;
using System.Xml.Linq;
using Avalonia.Headless.XUnit;
using Microsoft.Data.Sqlite;
using MovieScrap2000;
using SkiaSharp;
using VideoScrap2000.ViewModels;
using VideoScrap2000.Views;
using Xunit;

namespace VideoScrap2000.Tests;

public sealed class CastPortraitAndOrderTests
{
    private static byte[] Picture(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Teal);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    [Theory]
    [InlineData(ArtworkProfile.Compact, 500, 750)]
    [InlineData(ArtworkProfile.Balanced, 500, 750)]
    [InlineData(ArtworkProfile.Original, 1800, 2700)]
    public async Task OldTmdbThumbnailIsDownloadedAtFullQualityThenSizedForProfile(ArtworkProfile profile, int width, int height)
    {
        var source = Picture(1800, 2700);
        string? requested = null;
        var result = await ActorPortraitImages.ReadAsync("https://image.tmdb.org/t/p/w185/person.jpg", Picture(185, 278), profile,
            true, TestContext.Current.CancellationToken, (url, _) => { requested = url; return Task.FromResult<byte[]?>(source); });
        Assert.Equal("https://image.tmdb.org/t/p/original/person.jpg", requested);
        Assert.Same(source, result!.Source);
        Assert.Equal(new Avalonia.PixelSize(width, height), ArtworkDecoder.SourceSize(result.Bytes));
    }

    [Fact]
    public async Task LargeCachedPortraitIsSizedWithoutAnotherDownload()
    {
        var original = Picture(2400, 3600);
        var result = await ActorPortraitImages.ReadAsync("https://image.tmdb.org/t/p/w185/person.jpg", original, ArtworkProfile.Compact,
            true, TestContext.Current.CancellationToken, (_, _) => throw new InvalidOperationException("Unnecessary network request"));
        Assert.Equal(new Avalonia.PixelSize(500, 750), ArtworkDecoder.SourceSize(result!.Bytes));
        Assert.Same(original, result.Source);
    }

    [Fact]
    public async Task SmallRealOriginalIsNotUpscaledAndUnavailableUpgradeKeepsCachedImage()
    {
        var small = Picture(185, 278);
        var genuine = await ActorPortraitImages.ReadAsync("https://image.tmdb.org/t/p/original/small.jpg", null, ArtworkProfile.Compact,
            true, TestContext.Current.CancellationToken, (_, _) => Task.FromResult<byte[]?>(small));
        Assert.Same(small, genuine!.Bytes);
        var unavailable = await ActorPortraitImages.ReadAsync("https://image.tmdb.org/t/p/w185/small.jpg", small, ArtworkProfile.Compact,
            true, TestContext.Current.CancellationToken, (_, _) => throw new HttpRequestException("offline"));
        Assert.Same(small, unavailable!.Bytes);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ActorPortraitImages.ReadAsync("https://image.tmdb.org/t/p/w185/small.jpg", small,
            ArtworkProfile.Compact, true, cts.Token, (_, _) => throw new OperationCanceledException(cts.Token)));
    }

    [Fact]
    public async Task PreparedPortraitIsSavedAtCompactSizeAndOriginalIsPreserved()
    {
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var original = Picture(1800, 2700);
            var prepared = (await ActorPortraitImages.ReadAsync("", original, ArtworkProfile.Compact, false, TestContext.Current.CancellationToken))!;
            var editor = new ActorEditor { Name = "Example", Thumb = "https://image.tmdb.org/t/p/original/person.jpg", ThumbData = prepared.Bytes,
                PortraitPreviewData = prepared.Bytes, PortraitOriginalData = prepared.Source };
            var actor = editor.ToActor();
            await ArtworkOptimizer.OptimizeActorPortraitsAsync(folder, [actor], ArtworkProfile.Compact, TestContext.Current.CancellationToken);
            Assert.Equal(new Avalonia.PixelSize(500, 750), ArtworkDecoder.SourceSize(await File.ReadAllBytesAsync(Path.Combine(folder, actor.Thumb!), TestContext.Current.CancellationToken)));
            var backup = Assert.Single(Directory.GetFiles(Path.Combine(folder, ".actors", ArtworkOptimizer.OriginalFolder)));
            Assert.Equal(original, await File.ReadAllBytesAsync(backup, TestContext.Current.CancellationToken));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void MovingMultipleActorsKeepsTheirRelativeOrderAndRenumbersThem()
    {
        var actors = new ObservableCollection<ActorEditor>(new[] { "A", "B", "C", "D", "E" }.Select((name, i) => new ActorEditor { Name = name, Order = i }));
        ActorReorder.Move(actors, [actors[1], actors[3]], 5);
        Assert.Equal(new[] { "A", "C", "E", "B", "D" }, actors.Select(actor => actor.Name));
        Assert.Equal(Enumerable.Range(0, 5), actors.Select(actor => actor.Order));
        ActorReorder.Move(actors, [actors[4]], 0);
        Assert.Equal(new[] { "D", "A", "C", "E", "B" }, actors.Select(actor => actor.Name));
        ActorReorder.Move(actors, [actors[0]], 1);
        Assert.Equal(new[] { "D", "A", "C", "E", "B" }, actors.Select(actor => actor.Name));
    }

    [Fact]
    public void SeriesReorderingPreservesActorMetadataAndWritesOrder()
    {
        var xml = XElement.Parse("<tvshow><title>Show</title><actor><name>A</name><role>Lead</role><order>0</order><extra>Keep</extra></actor><actor><name>B</name><role>Guest</role><order>1</order></actor></tvshow>");
        var editor = new SeriesNfoEditor(xml, true);
        ActorReorder.Move(editor.Actors, [editor.Actors[1]], 0);
        var saved = editor.ToXml(false);
        Assert.Equal(new[] { "B", "A" }, saved.Elements("actor").Select(actor => actor.Element("name")!.Value));
        Assert.Equal(new[] { "0", "1" }, saved.Elements("actor").Select(actor => actor.Element("order")!.Value));
        Assert.Equal("Keep", saved.Elements("actor").Last().Element("extra")!.Value);
        Assert.Equal("Lead", saved.Elements("actor").Last().Element("role")!.Value);
    }

    [AvaloniaFact]
    public async Task ActorEditorFindsNamedLocalPortraitAndAppliesCompactSize()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, ".actors"));
        var original = Picture(1200, 1800);
        await File.WriteAllBytesAsync(Path.Combine(root, ".actors", "Example_Actor.jpg"), original, TestContext.Current.CancellationToken);
        var editor = new ActorEditWindow(new ActorEditor { Name = "Example Actor" }, root, profile: ArtworkProfile.Compact);
        try
        {
            editor.Show();
            for (var i = 0; editor.Draft.PortraitPreviewData is null && i < 300; i++)
                await Task.Delay(10, TestContext.Current.CancellationToken);
            Assert.NotNull(editor.Draft.PortraitPreviewData);
            Assert.Equal(new Avalonia.PixelSize(500, 750), ArtworkDecoder.SourceSize(editor.Draft.PortraitPreviewData));
            Assert.Equal(original, editor.Draft.PortraitOriginalData);
            Assert.False(editor.Draft.HasPendingPortrait);
        }
        finally { editor.Close(); Directory.Delete(root, true); }
    }

    [AvaloniaFact]
    public async Task PendingPortraitCanSwitchProfilesWithoutLosingTheSelectedOriginal()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var original = Picture(1200, 1800);
        var actor = new ActorEditor { Name = "Example", ThumbData = original, HasPendingPortrait = true,
            PortraitPreviewData = ArtworkOptimizer.Optimize(original, "actor", ArtworkProfile.Compact).Bytes,
            PortraitProfile = ArtworkProfile.Compact };
        var editor = new ActorEditWindow(actor, profile: ArtworkProfile.Original);
        try
        {
            editor.Show();
            for (var i = 0; editor.Draft.PortraitProfile != ArtworkProfile.Original && i < 300; i++)
                await Task.Delay(10, TestContext.Current.CancellationToken);
            Assert.Equal(ArtworkProfile.Original, editor.Draft.PortraitProfile);
            Assert.Equal(new Avalonia.PixelSize(1200, 1800), ArtworkDecoder.SourceSize(editor.Draft.PortraitPreviewData!));
            Assert.Same(original, editor.Draft.ThumbData);
            Assert.True(editor.Draft.HasPendingPortrait);
        }
        finally { editor.Close(); Directory.Delete(root, true); }
    }

    [AvaloniaFact]
    public async Task SeriesLocalPortraitPreviewAndSavedFileRespectCompactProfile()
    {
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var show = Path.Combine(folder, "Show");
        Directory.CreateDirectory(Path.Combine(show, ".actors"));
        try
        {
            var original = Picture(2400, 3600);
            await File.WriteAllBytesAsync(Path.Combine(show, ".actors", "portrait.jpg"), original, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(show, "tvshow.nfo"), "<tvshow><title>Show</title><actor><name>Example</name><thumb>.actors/portrait.jpg</thumb></actor></tvshow>", TestContext.Current.CancellationToken);
            var database = new DatabaseManager(Path.Combine(folder, "cache.sqlite"));
            using var model = new MainViewModel(database, new AppSettings { SeriesFolders = [folder], ArtworkOptimizationProfile = (int)ArtworkProfile.Compact });
            await model.Series.ScanAsync();
            model.Series.SelectedActor = Assert.Single(model.Series.ShowEditor!.Actors);
            await model.Series.ActorPortraitLoadingTask;
            var preview = model.Series.ActorPreview!.PendingData!;
            Assert.Equal(new Avalonia.PixelSize(500, 750), ArtworkDecoder.SourceSize(preview));
            await model.Series.SaveShowCommand.ExecuteAsync(null);
            await model.Series.ActorPortraitLoadingTask;
            var xml = XDocument.Load(Path.Combine(show, "tvshow.nfo"));
            var portrait = Path.Combine(show, xml.Root!.Element("actor")!.Element("thumb")!.Value);
            Assert.Equal(new Avalonia.PixelSize(500, 750), ArtworkDecoder.SourceSize(await File.ReadAllBytesAsync(portrait, TestContext.Current.CancellationToken)));
            Assert.NotEmpty(Directory.GetFiles(Path.Combine(show, ".actors", ArtworkOptimizer.OriginalFolder)));
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(folder, true); }
    }

    [AvaloniaFact]
    public async Task MovieReorderingSurvivesSavingToNfoAndDatabase()
    {
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var database = new DatabaseManager(Path.Combine(folder, "cache.sqlite"));
            await database.InitializeDatabaseAsync();
            using var metadata = new MetadataService(database);
            var video = Path.Combine(folder, "film.mkv");
            await File.WriteAllBytesAsync(video, [0], TestContext.Current.CancellationToken);
            await metadata.SaveMovieAsync(new Movie { Title = "Film", Actors = [new Actor { Name = "A", Order = 0 }, new Actor { Name = "B", Order = 1 }],
                FileInfo = new() { StreamDetails = new() { VideoStream = new() { Width = 1920, Height = 1080, Codec = "h264" } } } },
                folder, video, false, TestContext.Current.CancellationToken);
            using var model = new MainViewModel(database, new AppSettings { MovieFolders = [folder] });
            await model.InitializeAsync();
            for (var i = 0; !model.IsDetailReady && i < 300; i++) await Task.Delay(10, TestContext.Current.CancellationToken);
            Assert.True(model.IsDetailReady);
            ActorReorder.Move(model.Actors, [model.Actors[1]], 0);
            await model.SaveCommand.ExecuteAsync(null);
            var nfo = XDocument.Load(Path.ChangeExtension(video, ".nfo"));
            Assert.Equal(new[] { "B", "A" }, nfo.Root!.Elements("actor").Select(actor => actor.Element("name")!.Value));
            var loaded = Assert.Single(await metadata.LoadMoviesAsync());
            await loaded.LoadFullDetailsAsync(metadata, TestContext.Current.CancellationToken);
            Assert.Equal(new[] { "B", "A" }, loaded.Actors!.Select(actor => actor.Name));
            for (var i = 0; !model.IsDetailReady && i < 300; i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(folder, true); }
    }
}
