using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using MovieScrap2000;
using VideoScrap2000.Localization;
using VideoScrap2000.ViewModels;

namespace VideoScrap2000.Views;

public partial class SeriesView : UserControl
{
    private void RemoveArtwork(object? sender, RoutedEventArgs e)
    {
        if (DataContext is SeriesViewModel model && (sender as Control)?.DataContext is SeriesArtworkTile tile)
        {
            model.RemoveArtwork(tile);
            ListSelection.FocusSelectedItem(SeriesArtworkList);
        }
        e.Handled = true;
    }
    private void StopArtworkDoubleTap(object? sender, TappedEventArgs e) => e.Handled = true;
    public SeriesView() => InitializeComponent();
    private void PrepareShowRow(object? sender, ContainerPreparedEventArgs e)
    {
        if (e.Container is not ListBoxItem { DataContext: SeriesShowRow show } row) return;
        var reload = new MenuItem { Header = Locale.T("Neu einlesen"), DataContext = show };
        reload.Click += ReloadShow;
        var menu = new ContextMenu { Items = { reload } };
        menu.Opening += PrepareReloadMenu;
        row.ContextMenu = menu;
    }
    private void PrepareActorRow(object? sender, ContainerPreparedEventArgs e)
    {
        if (e.Container is not ListBoxItem { DataContext: ActorEditor actor } row) return;
        var edit = new MenuItem { Header = Locale.T("Bearbeiten"), DataContext = actor };
        edit.Click += EditActor;
        var menu = new ContextMenu { Items = { edit } };
        menu.Opening += (_, _) => edit.Header = Locale.T("Bearbeiten");
        row.ContextMenu = menu;
    }
    private void ClearRowMenu(object? sender, ContainerClearingEventArgs e)
    {
        e.Container.ContextMenu?.Close();
        e.Container.ContextMenu = null;
    }
    private void PrepareReloadMenu(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (sender is not ContextMenu menu || menu.Items[0] is not MenuItem item) return;
        item.Header = Locale.T("Neu einlesen");
        item.IsEnabled = DataContext is SeriesViewModel { CanRescan: true };
        if (item.DataContext is SeriesShowRow) return;
        if (menu.Items.Count == 1)
        {
            var rename = new MenuItem();
            rename.Click += RenameSeason;
            menu.Items.Add(rename);
        }
        if (menu.Items[1] is MenuItem renameItem)
        {
            renameItem.Header = Locale.T("Episodendateien umbenennen …");
            renameItem.IsEnabled = DataContext is SeriesViewModel { CanRescan: true, SelectedShow: not null };
        }
    }
    private void PrepareEpisodeRow(object? sender, ContainerPreparedEventArgs e)
    {
        if (e.Container is not ListBoxItem { DataContext: SeriesEpisodeRow episode } row) return;
        var rename = new MenuItem { DataContext = episode };
        rename.Click += async (_, _) => await RenameEpisodesAsync(episode);
        var menu = new ContextMenu { Items = { rename } };
        menu.Opening += (_, _) =>
        {
            rename.Header = Locale.T("Episodendateien umbenennen …");
            rename.IsEnabled = DataContext is SeriesViewModel { CanRescan: true };
        };
        row.ContextMenu = menu;
    }
    private async void RenameSeason(object? sender, RoutedEventArgs e) => await RenameEpisodesAsync();

    private async Task RenameEpisodesAsync(SeriesEpisodeRow? episode = null)
    {
        if (DataContext is not SeriesViewModel model || TopLevel.GetTopLevel(this) is not Window owner) return;
        var plan = await model.CreateEpisodeRenamePlanAsync(episode);
        if (plan is null) return;
        var dialog = new EpisodeRenameWindow(plan);
        await dialog.ShowDialog(owner);
        if (dialog.IsAccepted) await model.RenameEpisodesAsync(plan);
    }
    private async void ReloadShow(object? sender, RoutedEventArgs e)
    {
        if (DataContext is SeriesViewModel model && (sender as Control)?.DataContext is SeriesShowRow show)
            await model.RescanShowAsync(show);
    }
    private async void ReloadSeason(object? sender, RoutedEventArgs e)
    {
        if (DataContext is SeriesViewModel { SelectedShow: { } show } model)
            await model.RescanShowAsync(show, model.SelectedSeason);
    }
    private async void OpenMetadataSource(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } owner) return;
        try { await owner.Launcher.LaunchUriAsync(new Uri("https://www.thetvdb.com/")); }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex); }
    }

    private async void SearchArtwork(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SeriesViewModel { SelectedShow: { } show } model
            || TopLevel.GetTopLevel(this) is not Window owner) return;
        var season = model.SelectedSeason?.Number;
        var dialog = model.CreateArtworkSearch();
        if (dialog is null) return;
        await dialog.ShowDialog(owner);
        if (dialog.IsAccepted && ReferenceEquals(show, model.SelectedShow))
            model.StageSeriesArtwork(dialog.Results, season);
    }

    private async void AddEpisode(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SeriesViewModel { SelectedShow: { } show } model || TopLevel.GetTopLevel(this) is not { } owner) return;
        try
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Locale.T("Episode hinzufügen"),
                SuggestedStartLocation = await owner.StorageProvider.TryGetFolderFromPathAsync(show.Show.FolderPath),
                FileTypeFilter = [new FilePickerFileType(Locale.T("Videodateien")) { Patterns = MovieManager.VideoExtensions.Select(extension => "*" + extension).ToArray() }], AllowMultiple = false
            });
            if (ReferenceEquals(show, model.SelectedShow) && files.FirstOrDefault()?.TryGetLocalPath() is { } file)
                await model.AddEpisodeAsync(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            model.ReportStatus(Locale.T($"Episode konnte nicht ausgewählt werden: {ex.Message}"));
        }
    }

    private async void SearchShow(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SeriesViewModel { ShowEditor: { } editor, SelectedShow: { } show } model || TopLevel.GetTopLevel(this) is not Window owner) return;
        ScrapeWindow? dialog = null;
        dialog = new ScrapeWindow(MovieNameParser.SearchTitleFromFolder(show.Show.FolderPath), (title, token) => model.SearchShowTitlesAsync(title, token, dialog?.SelectedProvider), model.Scrapers,
            language: model.MetadataLanguage);
        await dialog.ShowDialog(owner);
        if (dialog.SeriesResult is { Id: > 0 } selected && ReferenceEquals(editor, model.ShowEditor))
            await model.ApplyShowMatchAsync(selected.Id, dialog.SelectedProvider);
    }
    private async void SearchEpisode(object? sender, RoutedEventArgs e)
    {
        if (DataContext is SeriesViewModel model) await model.FindEpisodeAsync();
    }

    private async void AddActor(object? sender, RoutedEventArgs e) => await EditActorAsync(null);

    private async void EditSelectedActorPortrait(object? sender, RoutedEventArgs e)
    {
        if (DataContext is SeriesViewModel { SelectedActor: { } actor }) await EditActorAsync(actor);
    }

    private async void EditActor(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is ActorEditor actor) await EditActorAsync(actor);
    }

    private async Task EditActorAsync(ActorEditor? actor)
    {
        if (DataContext is not SeriesViewModel { ShowEditor: { } editor } model || TopLevel.GetTopLevel(this) is not Window owner) return;
        var dialog = new ActorEditWindow(actor ?? new ActorEditor(), model.SelectedShow?.Show.FolderPath,
            model.CanSearchActorPortraits ? model.Scrapers : null, model.ArtworkLanguage, model.ActorPortraitProfile);
        await dialog.ShowDialog(owner);
        if (!dialog.IsAccepted || !ReferenceEquals(editor, model.ShowEditor)) return;
        if (actor is null)
        {
            actor = dialog.Draft;
            editor.Actors.Add(actor);
        }
        else
        {
            actor.ApplyDraft(dialog.Draft);
        }
        model.SelectedActor = actor;
        model.RefreshActorPreview();
    }

    private void RemoveActor(object? sender, RoutedEventArgs e)
    {
        if (DataContext is SeriesViewModel { ShowEditor: { } editor } && (sender as Control)?.DataContext is ActorEditor actor)
        {
            var index = editor.Actors.IndexOf(actor);
            if (index < 0) return;
            SeriesCast.SelectedItems?.Clear();
            editor.Actors.Remove(actor);
            SeriesCast.SelectedIndex = Math.Min(index, editor.Actors.Count - 1);
            ListSelection.FocusSelectedItem(SeriesCast);
        }
        e.Handled = true;
    }

    private async void ActorKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not SeriesViewModel { ShowEditor: { } editor }) return;
        var selected = SeriesCast.SelectedItems?.OfType<ActorEditor>().ToArray() ?? [];
        if (e.Key == Key.Delete && selected.Length > 0)
        {
            var index = selected.Min(editor.Actors.IndexOf);
            SeriesCast.SelectedItems?.Clear();
            foreach (var actor in selected) editor.Actors.Remove(actor);
            SeriesCast.SelectedIndex = Math.Min(index, editor.Actors.Count - 1);
            ListSelection.FocusSelectedItem(SeriesCast);
            e.Handled = true;
        }
        else if (e.Key == Key.F2 && selected.Length == 1)
        {
            e.Handled = true;
            await EditActorAsync(selected[0]);
        }
    }

    private async void OpenPicture(object? sender, TappedEventArgs e)
    {
        if (sender is MoviePosterThumbnail picture && TopLevel.GetTopLevel(this) is { } owner) await OpenPictureAsync(picture, owner);
        e.Handled = true;
    }

    private async void OpenActorPicture(object? sender, TappedEventArgs e)
    {
        if (DataContext is SeriesViewModel model && (sender as Control)?.DataContext is ActorEditor actor && TopLevel.GetTopLevel(this) is { } owner)
        {
            model.SelectedActor = actor;
            await OpenPictureAsync(SeriesActorPhoto, owner);
        }
        e.Handled = true;
    }

    private static async Task OpenPictureAsync(MoviePosterThumbnail picture, TopLevel owner)
    {
        try { await picture.OpenImageAsync(owner); }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex); }
    }

}
