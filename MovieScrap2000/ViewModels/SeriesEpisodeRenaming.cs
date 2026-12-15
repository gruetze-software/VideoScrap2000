using MovieScrap2000;
using VideoScrap2000.Localization;
using VideoScrap2000.Views;

namespace VideoScrap2000.ViewModels;

public partial class SeriesViewModel
{
    internal async Task<EpisodeRenamePlan?> CreateEpisodeRenamePlanAsync(SeriesEpisodeRow? episode = null)
    {
        if (!CanRescan || SelectedShow is not { } show) return null;
        var rows = episode is null ? Episodes.ToArray() : [episode];
        var requests = rows.Select(row => new EpisodeRenameRequest(row.Episode.VideoPath,
            show.Editor.HasNfo ? show.Editor.Title : "", row.Editor.Title, row.Editor.SeasonNumber,
            row.Editor.EpisodeNumber, row.Editor.HasNfo)).ToArray();
        EpisodeRenamePlan? plan = null;
        await main.RunAsync(async token =>
        {
            main.Status = Locale.T("Umbenennung wird vorbereitet …");
            plan = await Task.Run(() => EpisodeRenamer.CreatePlan(requests), token);
        }, reloadAfterCancellation: false);
        return plan;
    }

    internal async Task<bool> RenameEpisodesAsync(EpisodeRenamePlan plan)
    {
        if (!CanRescan || !plan.CanApply || SelectedShow is not { } show) return false;
        var renamed = false;
        await main.RunAsync(async token =>
        {
            main.Status = Locale.T("Episodendateien werden umbenannt …");
            await Task.Run(() => EpisodeRenamer.Apply(plan, token), token);
            foreach (var entry in plan.Entries.Where(entry => entry.Status == EpisodeRenameStatus.Ready))
            {
                var row = show.Episodes.Single(row => LibrarySources.PathComparer.Equals(row.Episode.VideoPath, entry.Episode.VideoPath));
                row.Episode = row.Episode with { VideoPath = entry.Target, NfoPath = Path.ChangeExtension(entry.Target, ".nfo") };
            }
            ArtworkPreviewCache.Shared.InvalidateFolder(show.Show.FolderPath);
            OnPropertyChanged(nameof(SelectedEpisodePath));
            RefreshEpisodePicture();
            RefreshArtworkPreviews(refreshTiles: true);
            renamed = true;
            main.Status = Locale.T($"{plan.Entries.Count(entry => entry.Status == EpisodeRenameStatus.Ready)} Episoden umbenannt.");
        }, reloadAfterCancellation: false);
        return renamed;
    }
}
