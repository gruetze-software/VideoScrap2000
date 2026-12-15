using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using MovieScrap2000;
using VideoScrap2000.ViewModels;
using VideoScrap2000.Views;
using Xunit;

namespace VideoScrap2000.Tests;

public sealed class EpisodeRenamerTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "VideoScrap2000-rename-" + Guid.NewGuid().ToString("N"));

    public EpisodeRenamerTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);

    private EpisodeRenameRequest Episode(string filename = "release.S03E06.mkv", string title = "Valinorból", int number = 6)
    {
        var path = Path.Combine(folder, filename);
        File.WriteAllBytes(path, [1, 2, 3]);
        return new(path, "A Gyűrűk Ura A hatalom gyűrűi", title, 3, number, true);
    }

    [Fact]
    public void RenameKeepsUnicodeAndMovesSidecarsWhileUpdatingLocalNfoReferences()
    {
        var episode = Episode();
        var stem = Path.GetFileNameWithoutExtension(episode.VideoPath);
        var nfo = Path.ChangeExtension(episode.VideoPath, ".nfo");
        File.WriteAllText(nfo, $"<episodedetails><title>Valinorból</title><thumb>{stem}-thumb.jpg</thumb><filenameandpath>{episode.VideoPath}</filenameandpath><custom>keep</custom></episodedetails>");
        foreach (var suffix in new[] { ".hu.forced.srt", ".en.ass", ".idx", ".sub", "-thumb.jpg", ".nfo.bak" })
            File.WriteAllText(Path.Combine(folder, stem + suffix), suffix);
        File.WriteAllText(Path.Combine(folder, "poster.jpg"), "shared");
        File.WriteAllText(Path.Combine(folder, stem + ".extended.mkv"), "other video");
        var plan = EpisodeRenamer.CreatePlan([episode]);
        Assert.True(plan.CanApply);
        Assert.Equal(8, plan.Files.Count());
        EpisodeRenamer.Apply(plan, TestContext.Current.CancellationToken);
        var renamed = Assert.Single(plan.Entries).Target;
        Assert.Equal("A Gyűrűk Ura A hatalom gyűrűi - S03E06 - Valinorból.mkv", Path.GetFileName(renamed));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(renamed));
        Assert.All(plan.Files, file => { Assert.False(File.Exists(file.Source)); Assert.True(File.Exists(file.Target)); });
        var metadata = XDocument.Load(Path.ChangeExtension(renamed, ".nfo")).Root!;
        Assert.Equal(Path.GetFileNameWithoutExtension(renamed) + "-thumb.jpg", metadata.Element("thumb")!.Value);
        Assert.Equal(renamed, metadata.Element("filenameandpath")!.Value);
        Assert.Equal("keep", metadata.Element("custom")!.Value);
        Assert.True(File.Exists(Path.Combine(folder, "poster.jpg")));
        Assert.True(File.Exists(Path.Combine(folder, stem + ".extended.mkv")));
    }

    [Theory]
    [InlineData(false, "Title", 3, 6)]
    [InlineData(true, "", 3, 6)]
    [InlineData(true, "Title", -1, 6)]
    [InlineData(true, "Title", 3, 0)]
    [InlineData(true, "release.S03E06", 3, 6)]
    public void MissingMetadataIsSkippedWithoutGuessing(bool metadata, string title, int season, int number)
    {
        var episode = Episode() with { HasMetadata = metadata, EpisodeTitle = title, Season = season, Episode = number };
        var plan = EpisodeRenamer.CreatePlan([episode]);
        Assert.Equal(EpisodeRenameStatus.MissingMetadata, Assert.Single(plan.Entries).Status);
        Assert.False(plan.CanApply);
        Assert.True(File.Exists(episode.VideoPath));
    }

    [Theory]
    [InlineData("release.S03E06E07.mkv")]
    [InlineData("release.S03E06-E07.mkv")]
    [InlineData("release.S03E06-07.mkv")]
    [InlineData("release.3x06-3x07.mkv")]
    public void MultiEpisodeFilesAreNotRenamedAsASingleEpisode(string name)
    {
        var plan = EpisodeRenamer.CreatePlan([Episode(name)]);
        Assert.Equal(EpisodeRenameStatus.MultipleEpisodes, Assert.Single(plan.Entries).Status);
        Assert.False(plan.CanApply);
    }

    [Fact]
    public void DuplicateEpisodeEditionsBlockWholeBatch()
    {
        var first = Episode();
        var edition = Episode("extended.S03E06.mkv");
        var plan = EpisodeRenamer.CreatePlan([first, edition]);
        Assert.Contains(plan.Entries, entry => entry.Status == EpisodeRenameStatus.Conflict);
        Assert.False(plan.CanApply);
        Assert.Throws<InvalidOperationException>(() => EpisodeRenamer.Apply(plan, CancellationToken.None));
        Assert.True(File.Exists(first.VideoPath));
        Assert.True(File.Exists(edition.VideoPath));
    }

    [Fact]
    public void ExistingSidecarAndDestinationCreatedAfterPreviewAreNeverOverwritten()
    {
        var episode = Episode();
        File.WriteAllText(Path.ChangeExtension(episode.VideoPath, ".nfo"), "<episodedetails/>");
        var plan = EpisodeRenamer.CreatePlan([episode]);
        var target = Path.ChangeExtension(Assert.Single(plan.Entries).Target, ".nfo");
        File.WriteAllText(Path.Combine(folder, Path.GetFileName(target).ToUpperInvariant()), "existing");
        Assert.False(EpisodeRenamer.CreatePlan([episode]).CanApply);
        Assert.Throws<IOException>(() => EpisodeRenamer.Apply(plan, CancellationToken.None));
        Assert.True(File.Exists(episode.VideoPath));
    }

    [Fact]
    public void FailureAfterMovingFilesRestoresFilesAndPreviouslyRewrittenNfo()
    {
        var first = Episode();
        var second = Episode("release.S03E07.mkv", "Second", 7);
        var original = $"<episodedetails><thumb>{Path.GetFileNameWithoutExtension(first.VideoPath)}-thumb.jpg</thumb></episodedetails>";
        File.WriteAllText(Path.ChangeExtension(first.VideoPath, ".nfo"), original);
        File.WriteAllText(Path.ChangeExtension(second.VideoPath, ".nfo"), "invalid XML");
        File.WriteAllText(Path.ChangeExtension(first.VideoPath, null) + "-thumb.jpg", "picture");
        var before = Directory.GetFiles(folder).ToDictionary(path => Path.GetFileName(path)!, File.ReadAllBytes);
        var plan = EpisodeRenamer.CreatePlan([first, second]);
        Assert.Throws<System.Xml.XmlException>(() => EpisodeRenamer.Apply(plan, CancellationToken.None));
        Assert.Equal(before.Keys.Order(), Directory.GetFiles(folder).Select(Path.GetFileName).Order());
        foreach (var pair in before) Assert.Equal(pair.Value, File.ReadAllBytes(Path.Combine(folder, pair.Key!)));
    }

    [Fact]
    public void SidecarsOfAnotherEditionWithALongerFilenameAreNotTaken()
    {
        var first = Episode();
        var edition = Episode("release.S03E06.extended.mkv");
        var subtitle = Path.ChangeExtension(edition.VideoPath, ".hu.srt");
        var picture = Path.ChangeExtension(edition.VideoPath, null) + "-thumb.jpg";
        File.WriteAllText(subtitle, "other edition");
        File.WriteAllText(picture, "other picture");
        var plan = EpisodeRenamer.CreatePlan([first]);
        Assert.Single(plan.Files);
        EpisodeRenamer.Apply(plan, CancellationToken.None);
        Assert.True(File.Exists(edition.VideoPath));
        Assert.Equal("other edition", File.ReadAllText(subtitle));
        Assert.Equal("other picture", File.ReadAllText(picture));
    }

    [Fact]
    public void SameBasenamesInDifferentSeasonFoldersKeepTheirOwnArtworkReferences()
    {
        var requests = new List<EpisodeRenameRequest>();
        foreach (var season in new[] { 1, 2 })
        {
            var seasonFolder = Path.Combine(folder, $"Season {season}");
            Directory.CreateDirectory(seasonFolder);
            var video = Path.Combine(seasonFolder, "01.mkv");
            File.WriteAllBytes(video, [0]);
            File.WriteAllText(Path.ChangeExtension(video, ".nfo"), "<episodedetails><thumb>./01-thumb.jpg</thumb></episodedetails>");
            File.WriteAllText(Path.Combine(seasonFolder, "01-thumb.jpg"), "picture");
            requests.Add(new(video, "Example", "Pilot", season, 1, true));
        }
        var plan = EpisodeRenamer.CreatePlan(requests);
        EpisodeRenamer.Apply(plan, CancellationToken.None);
        foreach (var entry in plan.Entries)
        {
            var nfo = XDocument.Load(Path.ChangeExtension(entry.Target, ".nfo")).Root!;
            Assert.Equal(Path.GetFileNameWithoutExtension(entry.Target) + "-thumb.jpg", nfo.Element("thumb")!.Value);
        }
    }

    [Fact]
    public void InvalidCharactersAreSanitizedAndAlreadyNamedAndCancelledFilesStayUntouched()
    {
        var episode = Episode(title: "Why: /what?");
        var plan = EpisodeRenamer.CreatePlan([episode]);
        Assert.EndsWith("Why_ _what_.mkv", Assert.Single(plan.Entries).Target);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => EpisodeRenamer.Apply(plan, cts.Token));
        Assert.True(File.Exists(episode.VideoPath));
        EpisodeRenamer.Apply(plan, CancellationToken.None);
        var repeated = EpisodeRenamer.CreatePlan([episode with { VideoPath = plan.Entries[0].Target }]);
        Assert.Equal(EpisodeRenameStatus.AlreadyNamed, Assert.Single(repeated.Entries).Status);
        Assert.False(repeated.CanApply);
    }

    [AvaloniaFact]
    public async Task SeasonRenameUpdatesLivePathsWithoutDiscardingEditsOrOtherSeasons()
    {
        var showFolder = Path.Combine(folder, "Show");
        Directory.CreateDirectory(showFolder);
        File.WriteAllText(Path.Combine(showFolder, "tvshow.nfo"), "<tvshow><title>Example</title></tvshow>");
        foreach (var season in new[] { 1, 2 })
        {
            var video = Path.Combine(showFolder, $"release.S0{season}E01.mkv");
            File.WriteAllBytes(video, [0]);
            File.WriteAllText(Path.ChangeExtension(video, ".nfo"), $"<episodedetails><title>Pilot {season}</title><season>{season}</season><episode>1</episode></episodedetails>");
        }
        using var main = new MainViewModel(settings: new AppSettings { SeriesPath = folder, Language = "en" });
        var model = main.Series;
        await model.ScanAsync();
        model.SelectedSeason = model.Seasons.Single(season => season.Number == 1);
        var row = model.SelectedEpisode!;
        row.Editor.Plot = "Unsaved draft";
        var plan = await model.CreateEpisodeRenamePlanAsync();
        Assert.NotNull(plan);
        Assert.Single(plan.Entries);
        Assert.True(await model.RenameEpisodesAsync(plan), main.Status);
        Assert.Same(row, model.SelectedEpisode);
        Assert.Equal("Unsaved draft", row.Editor.Plot);
        Assert.Equal(Path.Combine(showFolder, "Example - S01E01 - Pilot 1.mkv"), model.SelectedEpisodePath);
        Assert.Equal(Path.ChangeExtension(model.SelectedEpisodePath, ".nfo"), row.Episode.NfoPath);
        Assert.True(File.Exists(Path.Combine(showFolder, "release.S02E01.mkv")));
        await model.SaveEpisodeCommand.ExecuteAsync(null);
        Assert.Equal("Unsaved draft", XDocument.Load(row.Episode.NfoPath).Root!.Element("plot")!.Value);
        Assert.False(File.Exists(Path.Combine(showFolder, "release.S01E01.nfo")));
    }

    [AvaloniaTheory]
    [InlineData("de", 940)]
    [InlineData("en", 680)]
    [InlineData("hu", 940)]
    public void PreviewSeparatesFilenameColumnsAndCollapsesCompanionFiles(string language, int width)
    {
        using var main = new MainViewModel(settings: new AppSettings { Language = language });
        var requests = Enumerable.Range(1, 10).Select(number =>
        {
            var request = Episode($"{number:00} - Spuk im Museum-S01-E{number:00}.avi", "Spuk im Museum", number)
                with { SeriesTitle = "Scooby Doo, wo bist du …", Season = 1 };
            File.WriteAllText(Path.ChangeExtension(request.VideoPath, ".nfo"), "<episodedetails/>");
            File.WriteAllText(Path.ChangeExtension(request.VideoPath, null) + "-thumb.jpg", "picture");
            return request;
        }).ToArray();
        var plan = EpisodeRenamer.CreatePlan(requests);
        var dialog = new EpisodeRenameWindow(plan) { Width = width };
        try
        {
            dialog.Show();
            dialog.UpdateLayout();
            var text = dialog.GetVisualDescendants().OfType<TextBlock>().ToArray();
            var source = Assert.Single(text, item => item.Text == Path.GetFileName(requests[0].VideoPath));
            var target = Assert.Single(text, item => item.Text == Path.GetFileName(plan.Entries[0].Target));
            var sourcePosition = source.TranslatePoint(default, dialog)!.Value;
            var targetPosition = target.TranslatePoint(default, dialog)!.Value;
            Assert.True(sourcePosition.X + source.Bounds.Width <= targetPosition.X);
            Assert.All(dialog.GetVisualDescendants().OfType<Expander>(), expander => Assert.False(expander.IsExpanded));
            var visibleRows = dialog.GetVisualDescendants().OfType<ListBoxItem>()
                .Count(row => row.DataContext is EpisodeRenameEntry && row.Bounds.Height > 0);
            Assert.True(visibleRows >= 3);
            var directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../artifacts/episode-rename"));
            Directory.CreateDirectory(directory);
            using var frame = dialog.CaptureRenderedFrame();
            Assert.NotNull(frame);
            frame.Save(Path.Combine(directory, language + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
        finally { dialog.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("de", "Umbenennen")]
    [InlineData("en", "Rename")]
    [InlineData("hu", "Átnevezés")]
    public void PreviewIsLocalizedAndConflictsDisableConfirmation(string language, string label)
    {
        using var main = new MainViewModel(settings: new AppSettings { Language = language });
        var plan = EpisodeRenamer.CreatePlan([Episode()]);
        File.WriteAllText(plan.Entries[0].Target, "existing");
        var dialog = new EpisodeRenameWindow(EpisodeRenamer.CreatePlan([plan.Entries[0].Episode]));
        var accept = Assert.Single(dialog.GetLogicalDescendants().OfType<Button>(), button => button.Name == "RenameButton");
        Assert.Equal(label, accept.Content);
        Assert.False(accept.IsEnabled);
    }
}
