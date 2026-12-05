using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using MovieScrap2000;
using VideoScrap2000.Localization;

namespace VideoScrap2000.Views;

public sealed class MovieLanguageWindow : Window
{
    private readonly ScrapeLanguageChoices languages;
    public bool IsAccepted { get; private set; }
    public string? LanguageOverride => languages.SelectedCode;

    public MovieLanguageWindow(string defaultLanguage, string? languageOverride,
        IEnumerable<string>? recentLanguages = null, Action<string>? rememberLanguage = null)
    {
        Title = Locale.T("Suchsprache für diesen Film …");
        Width = 440;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var picker = new ComboBox
        {
            Name = "LanguagePicker", HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var filter = new TextBox { Name = "LanguageFilter", PlaceholderText = Locale.T("Sprachen filtern …") };
        languages = new(picker, filter, defaultLanguage, languageOverride, recentLanguages, rememberLanguage);
        var languageRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,150") };
        Grid.SetColumn(filter, 2);
        languageRow.Children.Add(picker);
        languageRow.Children.Add(filter);
        var cancel = new Button { Name = "CancelButton", Content = Locale.T("Abbrechen"), IsCancel = true };
        var accept = new Button { Name = "AcceptButton", Content = Locale.T("Übernehmen") };
        accept.Classes.Add("primary");
        cancel.Click += (_, _) => Close();
        accept.Click += (_, _) => { IsAccepted = true; Close(); };
        Content = new StackPanel
        {
            Margin = new Thickness(24), Spacing = 16,
            Children =
            {
                new TextBlock { Text = Locale.T("Suchsprache") }, languageRow,
                new TextBlock { Text = Locale.T("Die Auswahl wird mit den Änderungen des Films gespeichert."), TextWrapping = Avalonia.Media.TextWrapping.Wrap, FontSize = 12 },
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { cancel, accept } }
            }
        };
    }
}
