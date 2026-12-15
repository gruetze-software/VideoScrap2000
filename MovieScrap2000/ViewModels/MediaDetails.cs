using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MovieScrap2000;

namespace VideoScrap2000.ViewModels;

public partial class MainViewModel
{
    private async Task ReconcileVideoPathAsync(MovieViewModel movie, CancellationToken token)
    {
        if (IsDemo) return;
        var path = await Task.Run(() => metadata.ReconcileMovieVideoPathAsync(movie.Id, movie.FolderPath, token), token);
        if (path is null) return;
        movie.VideoFilePath = path;
        if (movie.FullMovieNFO is { } nfo) nfo.FileInfo = null;
        movie.UpdateFileFacts(await ReadAndCacheFileFactsAsync(movie, token));
        if (ReferenceEquals(movie, SelectedMovie))
        {
            MediaInfo = null;
            OnPropertyChanged(nameof(SelectionPath));
            OnPropertyChanged(nameof(SelectedVideoPath));
        }
    }

    [ObservableProperty] private MovieFileInfo? mediaInfo;
    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task RefreshMediaInfoAsync()
    {
        if (IsDemo) { Status = "Die Demo verwendet ausschließlich mitgelieferte Beispieldaten."; return; }
        if (SelectedMovie is not { } movie) return;
        await RunAsync(async token =>
        {
            Status = "Technische Mediendaten werden gelesen …";
            try { await TechnicalDetailsLoadingTask.WaitAsync(token); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
            await ReconcileVideoPathAsync(movie, token);
            if (!File.Exists(movie.VideoFilePath))
            {
                Status = "Die bisherige Videodatei fehlt. Keine eindeutige Ersatzdatei im Filmordner gefunden. Bitte den Ordner prüfen.";
                return;
            }
            MovieFileInfo? info;
            try { info = await TechnicalMediaReader.ReadAsync(movie.VideoFilePath, token, reportFailure: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                Status = $"Technische Mediendaten konnten nicht gelesen werden: {ex.Message}";
                return;
            }
            if (info is null) { Status = "Technische Mediendaten konnten nicht gelesen werden."; return; }
            if (!ReferenceEquals(movie, SelectedMovie)) return;
            if (movie.FullMovieNFO is { } nfo) nfo.FileInfo = info;
            MediaInfo = info;
            TechnicalDetails = Localization.Locale.T(DescribeStreams(info));
            Status = "Mediendetails neu eingelesen. Mit Änderungen speichern übernehmen.";
        }, reloadAfterCancellation: false);
    }
}

public partial class SeriesViewModel
{
    private static async Task<bool> ReadEpisodeMediaAsync(SeriesEpisodeRow episode, CancellationToken token)
    {
        var info = await TechnicalMediaReader.ReadAsync(episode.Episode.VideoPath, token);
        token.ThrowIfCancellationRequested();
        if (info is null) return false;
        episode.Editor.MediaInfo = info;
        return true;
    }

    [RelayCommand]
    private async Task RefreshEpisodeMediaAsync()
    {
        if (UseDemoData() || SelectedEpisode is not { } episode) return;
        await main.RunAsync(async token =>
        {
            main.Status = "Technische Mediendaten werden gelesen …";
            MovieFileInfo? info;
            try { info = await TechnicalMediaReader.ReadAsync(episode.Episode.VideoPath, token, reportFailure: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                main.Status = $"Technische Mediendaten konnten nicht gelesen werden: {ex.Message}";
                return;
            }
            if (info is null) { main.Status = "Technische Mediendaten konnten nicht gelesen werden."; return; }
            episode.Editor.MediaInfo = info;
            main.Status = "Mediendetails neu eingelesen. Mit Änderungen speichern übernehmen.";
        }, reloadAfterCancellation: false);
    }
}
