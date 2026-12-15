using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using MovieScrap2000;
using VideoScrap2000.Localization;

namespace VideoScrap2000.Views;

public sealed class EpisodeRenameWindow : Window
{
    public bool IsAccepted { get; private set; }

    public EpisodeRenameWindow(EpisodeRenamePlan plan)
    {
        Title = Locale.T("Episodendateien umbenennen …");
        Width = 940; Height = 600; MinWidth = 680; MinHeight = 380;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new Grid { Margin = new Thickness(20), RowDefinitions = new("Auto,Auto,*,Auto,Auto,Auto"), RowSpacing = 8 };
        root.Children.Add(new TextBlock
        {
            Text = Locale.T("Serientitel - S01E01 - Episodentitel"), FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
        });
        var headings = FileColumns();
        headings.Margin = new Thickness(8, 0, 8, 0);
        AddCell(headings, Locale.T("Bisheriger Dateiname"), 0);
        AddCell(headings, Locale.T("Neuer Dateiname"), 1);
        AddCell(headings, Locale.T("Status"), 2);
        Grid.SetRow(headings, 1); root.Children.Add(headings);
        var list = new ListBox
        {
            Name = "RenamePreview", ItemsSource = plan.Entries,
            ItemTemplate = new FuncDataTemplate<EpisodeRenameEntry>((entry, _) =>
            {
                var panel = new StackPanel { Spacing = 4 };
                if (entry is null) return panel;
                var row = FileColumns();
                AddCell(row, Path.GetFileName(entry.Episode.VideoPath), 0, entry.Episode.VideoPath);
                AddCell(row, entry.Target.Length == 0 ? "—" : Path.GetFileName(entry.Target), 1, entry.Target, bold: true);
                var status = AddCell(row, Locale.T(entry.Status switch
                {
                    EpisodeRenameStatus.Ready => "Bereit",
                    EpisodeRenameStatus.MissingFile or EpisodeRenameStatus.Conflict or EpisodeRenameStatus.InvalidName => "Blockiert",
                    _ => "Übersprungen"
                }), 2, StatusText(entry.Status));
                status.FontSize = 12;
                panel.Children.Add(row);
                if (entry.Status is not (EpisodeRenameStatus.Ready or EpisodeRenameStatus.AlreadyNamed))
                    panel.Children.Add(new TextBlock { Text = StatusText(entry.Status), FontSize = 12, TextWrapping = TextWrapping.Wrap });
                var sidecars = entry.Files.Where(file => !LibrarySources.PathComparer.Equals(file.Source, entry.Episode.VideoPath)).ToArray();
                if (sidecars.Length > 0)
                {
                    var details = new StackPanel { Spacing = 6 };
                    foreach (var file in sidecars)
                    {
                        var detail = FileColumns();
                        AddCell(detail, Path.GetFileName(file.Source), 0, file.Source);
                        AddCell(detail, Path.GetFileName(file.Target), 1, file.Target);
                        details.Children.Add(detail);
                    }
                    panel.Children.Add(new Expander
                    {
                        Header = Locale.T($"{sidecars.Length} Begleitdateien"), Content = details,
                        HorizontalAlignment = HorizontalAlignment.Stretch, FontSize = 12
                    });
                }
                return panel;
            })
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        list.Styles.Add(new Style(selector => selector.OfType<ListBoxItem>())
        {
            Setters = { new Setter(PaddingProperty, new Thickness(8, 10)),
                new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch) }
        });
        Grid.SetRow(list, 2); root.Children.Add(list);
        var summary = new TextBlock
        {
            Text = Locale.T($"{plan.Entries.Count(entry => entry.Status == EpisodeRenameStatus.Ready)} Episoden bereit, {plan.Entries.Count(entry => entry.Status != EpisodeRenameStatus.Ready)} übersprungen oder blockiert."),
            TextWrapping = TextWrapping.Wrap
        };
        Grid.SetRow(summary, 3); root.Children.Add(summary);
        var notes = new Expander
        {
            Header = Locale.T("Hinweise zur Umbenennung"), HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new TextBlock
            {
                Text = Locale.T("Format: Serientitel - S01E01 - Episodentitel. Metadaten bitte vorher speichern. NFOs, Episodenbilder und zugehörige Untertitel werden mit umbenannt. Serien- und Staffelordner bleiben unverändert."),
                TextWrapping = TextWrapping.Wrap, FontSize = 12
            }
        };
        Grid.SetRow(notes, 4); root.Children.Add(notes);
        var cancel = new Button { Content = Locale.T("Abbrechen"), IsCancel = true };
        var accept = new Button { Name = "RenameButton", Content = Locale.T("Umbenennen"), IsEnabled = plan.CanApply };
        accept.Classes.Add("primary");
        cancel.Click += (_, _) => Close();
        accept.Click += (_, _) => { IsAccepted = true; Close(); };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { cancel, accept } };
        Grid.SetRow(buttons, 5); root.Children.Add(buttons);
        Content = root;
    }

    private static Grid FileColumns() => new() { ColumnDefinitions = new("*,*,100"), ColumnSpacing = 12 };

    private static TextBlock AddCell(Grid row, string text, int column, string? tooltip = null, bool bold = false)
    {
        var cell = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap,
            FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal };
        if (!string.IsNullOrEmpty(tooltip)) ToolTip.SetTip(cell, tooltip);
        Grid.SetColumn(cell, column); row.Children.Add(cell);
        return cell;
    }

    private static string StatusText(EpisodeRenameStatus status) => Locale.T(status switch
    {
        EpisodeRenameStatus.Ready => "Bereit",
        EpisodeRenameStatus.MissingMetadata => "Übersprungen: Zuerst Serien- und Episodenmetadaten mit Titel und Nummern speichern.",
        EpisodeRenameStatus.MultipleEpisodes => "Übersprungen: Datei enthält möglicherweise mehrere Episoden.",
        EpisodeRenameStatus.AlreadyNamed => "Übersprungen: Dateiname stimmt bereits.",
        EpisodeRenameStatus.MissingFile => "Blockiert: Videodatei nicht gefunden.",
        EpisodeRenameStatus.Conflict => "Blockiert: Zieldatei existiert bereits oder mehrere Episoden erhalten denselben Namen.",
        _ => "Blockiert: Der neue Dateiname ist leer oder zu lang."
    });
}
